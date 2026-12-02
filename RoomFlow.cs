using System.Globalization;
using System.Runtime.CompilerServices;
using Godot;
using MegaCrit.Sts2.Core.Entities.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Multiplayer;
using MegaCrit.Sts2.Core.Multiplayer.Connection;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Multiplayer.Game.Lobby;
using MegaCrit.Sts2.Core.Multiplayer.Transport.Steam;
using MegaCrit.Sts2.Core.Nodes.Screens.CustomRun;
using MegaCrit.Sts2.Core.Nodes.Screens.MainMenu;
using MegaCrit.Sts2.Core.Platform.Steam;
using Steamworks;

namespace IndependentRun;

internal static class RoomFlow
{
    private const int MaxPlayers = RaceRules.MaximumPlayers;
    private const string LobbyKey = "ywt_independent_run";
    private const string OwnerKey = "ywt_independent_run_owner";
    private const string Protocol = "4";
    private static readonly SemaphoreSlim ConnectionGate = new(1);
    private static readonly ConditionalWeakTable<SteamHost, PublishedRoom> PublishedRooms = new();
    private static readonly ConditionalWeakTable<INetGameService, PublishedRoom> LobbyIds = new();

    private sealed record PublishedRoom(CSteamID Id);
    internal sealed record FriendRoom(CSteamID Lobby, CSteamID Owner);

    internal static async Task HostAsync(NMainMenuSubmenuStack stack, NSubmenu page, CancellationToken cancellation)
    {
        RequireSteam();
        if (!ModelDb.Contains(typeof(IndependentRunMarker)))
        {
            throw new InvalidOperationException("The game did not register the competition mode marker.");
        }

        var network = new NetHostGameService(RaceModPolicy.CheckedVersion());
        NCustomRunScreen? screen = null;
        bool handedOff = false;
        await ConnectionGate.WaitAsync(cancellation);
        try
        {
            var error = await network.StartSteamHost(MaxPlayers);
            cancellation.ThrowIfCancellationRequested();
            if (error is { } failure)
            {
                throw new RoomFlowException(failure.GetErrorString());
            }

            if (network.NetHost is not SteamHost steamHost || steamHost.LobbyId is not { } lobbyId)
            {
                throw new InvalidOperationException("Steam did not return a lobby ID.");
            }

            if (!SetRoomVisibility(lobbyId))
            {
                throw new RoomFlowException(MainFile.Text("Could not set the room's Steam visibility.", "无法设置 Steam 房间的可见性。"));
            }

            screen = PrepareScreen(stack, page);
            screen.InitializeMultiplayerAsHost(network, MaxPlayers);
            var marker = ModelDb.GetById<IndependentRunMarker>(IndependentRunMarker.MarkerId).ToMutable();
            screen.Lobby.SetModifiers([.. screen.Lobby.Modifiers, marker]);
            if (!SteamMatchmaking.SetLobbyData(lobbyId, OwnerKey, network.NetId.ToString(CultureInfo.InvariantCulture)) ||
                !SteamMatchmaking.SetLobbyData(lobbyId, LobbyKey, Protocol))
            {
                throw new RoomFlowException(MainFile.Text("Could not publish the room to friends.", "无法将房间发布给好友。"));
            }

            PublishedRooms.Add(steamHost, new PublishedRoom(lobbyId));
            LobbyIds.Add(network, new PublishedRoom(lobbyId));
            PushLobby(stack, screen);
            handedOff = true;
            MainFile.Log.Info("Independent Run room opened as host.");
        }
        finally
        {
            try
            {
                if (!handedOff)
                {
                    CleanUpUnopenedLobby(screen, network);
                }
            }
            finally
            {
                ConnectionGate.Release();
            }
        }
    }

    internal static async Task JoinAsync(NMainMenuSubmenuStack stack, NSubmenu page, FriendRoom room, CancellationToken cancellation)
    {
        RequireSteam();
        var network = new NetClientGameService(RaceModPolicy.CheckedVersion());
        NCustomRunScreen? screen = null;
        bool handedOff = false;
        await ConnectionGate.WaitAsync(cancellation);
        try
        {
            var flow = new JoinFlow(network, SteamClientConnectionInitializer.FromLobby(room.Lobby.m_SteamID));
            using var cancelJoin = cancellation.Register(flow.CancelToken.Cancel);
            var result = await flow.Begin(stack.GetTree());
            cancellation.ThrowIfCancellationRequested();
            if (network.HostNetId != room.Owner.m_SteamID ||
                result.sessionState != RunSessionState.InLobby ||
                !result.isCustom ||
                result.joinResponse is not { } response ||
                !response.isCustom ||
                response.modifiers?.Any(modifier => modifier.Id == IndependentRunMarker.MarkerId) != true)
            {
                throw new RoomFlowException(MainFile.Text(
                    "This friend no longer has a compatible room. Refresh the list.",
                    "该好友已没有可加入的房间，请刷新列表。"));
            }

            screen = PrepareScreen(stack, page);
            screen.InitializeMultiplayerAsClient(network, response);
            LobbyIds.Add(network, new PublishedRoom(room.Lobby));
            screen.ModifiersChanged();
            PushLobby(stack, screen);
            handedOff = true;
            MainFile.Log.Info("Joined a lobby with a verified Independent Run marker.");
        }
        finally
        {
            try
            {
                if (!handedOff)
                {
                    CleanUpUnopenedLobby(screen, network);
                }
            }
            finally
            {
                ConnectionGate.Release();
            }
        }
    }

    internal static async Task<IReadOnlyList<FriendRoom>> FindFriendsAsync(CancellationToken cancellation)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation, SteamInitializer.DisconnectToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        SteamMatchmaking.AddRequestLobbyListStringFilter(LobbyKey, Protocol, ELobbyComparison.k_ELobbyComparisonEqual);
        SteamMatchmaking.AddRequestLobbyListDistanceFilter(ELobbyDistanceFilter.k_ELobbyDistanceFilterWorldwide);
        SteamMatchmaking.AddRequestLobbyListFilterSlotsAvailable(1);
        using var request = new SteamCallResult<LobbyMatchList_t>(SteamMatchmaking.RequestLobbyList(), timeout.Token);
        LobbyMatchList_t result;
        try
        {
            result = await request.Task;
        }
        catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
        {
            throw new RoomFlowException(MainFile.Text(
                "Steam did not return the room list. Try refreshing.",
                "Steam 未返回房间列表，请点击刷新重试。"));
        }

        var rooms = new Dictionary<ulong, FriendRoom>();
        var self = SteamUser.GetSteamID();
        for (int i = 0; i < result.m_nLobbiesMatching; i++)
        {
            var lobby = SteamMatchmaking.GetLobbyByIndex(i);
            string host = SteamMatchmaking.GetLobbyData(lobby, OwnerKey);
            if (!ulong.TryParse(host, NumberStyles.None, CultureInfo.InvariantCulture, out ulong id))
            {
                continue;
            }
            var owner = new CSteamID(id);
            if (owner != self && SteamFriends.HasFriend(owner, EFriendFlags.k_EFriendFlagImmediate))
            {
                rooms.TryAdd(id, new FriendRoom(lobby, owner));
            }
        }

        return rooms.Values.OrderBy(room => SteamFriends.GetFriendPersonaName(room.Owner), StringComparer.CurrentCultureIgnoreCase).ToArray();
    }

    internal static bool IsPublishedRoom(SteamHost host, CSteamID id) =>
        PublishedRooms.TryGetValue(host, out var room) && room.Id == id;

    internal static CSteamID? GetLobbyId(INetGameService network) =>
        LobbyIds.TryGetValue(network, out var room) ? room.Id : null;

    internal static bool SetRoomVisibility(CSteamID id) =>
        SteamMatchmaking.SetLobbyType(id, ELobbyType.k_ELobbyTypeInvisible);

    private static void RequireSteam()
    {
        if (!SteamInitializer.Initialized)
        {
            throw new RoomFlowException(MainFile.Text("Start the game through Steam to play with friends.", "请通过 Steam 启动游戏，以便和好友一起玩。"));
        }
    }

    private static NCustomRunScreen PrepareScreen(NMainMenuSubmenuStack stack, NSubmenu page)
    {
        if (!GodotObject.IsInstanceValid(stack) || !stack.SubmenusOpen || !ReferenceEquals(stack.Peek(), page))
        {
            throw new OperationCanceledException();
        }

        return stack.GetSubmenuType<NCustomRunScreen>();
    }

    private static void PushLobby(NMainMenuSubmenuStack stack, NCustomRunScreen screen)
    {
        try
        {
            stack.Push(screen);
        }
        catch
        {
            // Push can update the stack before the new screen's open callback fails.
            if (stack.SubmenusOpen && ReferenceEquals(stack.Peek(), screen))
            {
                stack.Pop();
            }
            throw;
        }
    }

    private static void CleanUpUnopenedLobby(NCustomRunScreen? screen, INetGameService network)
    {
        if (screen?.Lobby is StartRunLobby lobby && ReferenceEquals(lobby.NetService, network))
        {
            lobby.CleanUp(disconnectSession: true, NetError.Quit);
        }
        else if (network.IsConnected)
        {
            network.Disconnect(NetError.Quit, now: true);
        }
    }
}

internal sealed class RoomFlowException(string message) : Exception(message);
