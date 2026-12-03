using System.Text.Json;
using Godot;
using MegaCrit.Sts2.Core.Entities.Multiplayer;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Multiplayer;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Multiplayer.Game.Lobby;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.Screens.Map;
using MegaCrit.Sts2.Core.Platform;
using MegaCrit.Sts2.Core.Platform.Steam;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using Steamworks;

namespace IndependentRun;

internal sealed record RaceMember(ulong Id, int Slot, string Name);

internal sealed partial class RacePresence
{
    private readonly NGame _game;
    private readonly INetGameService _network;
    private readonly INetHostGameService? _host;
    private readonly RaceStandings? _standings;
    private readonly Godot.Timer _timer;
    private readonly Dictionary<int, int[]> _paths = new();
    private readonly ulong _hostId;
    private readonly RaceLaunch _launch;
    private readonly ulong _localId;
    private bool _boardDirty = true;
    private RaceBoard _board;
    private ulong _nextProgress;
    private ulong _nextBoard;
    private string _lastProgress = "";
    private string _lastBoardReceived = "";
    private RacePlayerStatus _localStatus;
    private NetErrorInfo? _connectionError;
    private RaceResultsView? _view;

    internal static RacePresence? Current { get; private set; }
    internal RaceMember[] Members { get; }
    internal RaceBoard Board => _board;
    internal RaceScoring Scoring { get; } = new();
    internal bool IsHost => _host != null;
    internal bool IsRestartingAttempt { get; private set; }
    internal bool IsReviewing { get; private set; }
    internal bool RoomClosed => _board.Dissolved || _connectionError.HasValue;
    internal NetError? ConnectionError => _connectionError?.GetReason();
    internal bool TracksScore => !IsReviewing && !RoomClosed && _localStatus == RacePlayerStatus.Racing;
    internal bool CanForfeit => TracksScore && !IsRestartingAttempt &&
        RunManager.Instance.IsInProgress && !RunManager.Instance.HasRunEnded;

    private RacePresence(NGame game, StartRunLobby lobby, RaceLaunch launch)
    {
        _game = game;
        _network = lobby.NetService;
        _launch = launch;
        _localId = _network.NetId;
        _host = _network as INetHostGameService;
        _hostId = _network is NetClientGameService client ? client.HostNetId : _localId;
        Members = lobby.Players.OrderBy(player => player.slotId)
            .Select(player => new RaceMember(player.id, player.slotId, PlayerName(player.id, player.slotId))).ToArray();
        var ids = Members.Select(member => member.Id);
        _standings = IsHost ? new RaceStandings(ids) : null;
        _board = new RaceBoard(ids.Select(id => new RaceEntry(id, RaceScore.Empty)).ToArray(), [], false);
        _timer = new Godot.Timer { WaitTime = 0.02, ProcessMode = Node.ProcessModeEnum.Always };
        _timer.Timeout += Poll;
        _network.RegisterMessageHandler<RaceWireMessage>(OnMessage);
        _network.RegisterMessageHandler<RaceCardMessage>(OnCardMessage);
        _network.Disconnected += OnDisconnected;
        if (_host != null)
        {
            _host.ClientDisconnected += OnClientDisconnected;
        }
    }

    internal static RacePresence Begin(NGame game, StartRunLobby lobby, RaceLaunch launch)
    {
        End();
        return Current = new RacePresence(game, lobby, launch);
    }

    internal void Attach()
    {
        _game.RemoteCursorContainer?.Deinitialize();
        if (IsHost && SteamInitializer.Initialized && RoomFlow.GetLobbyId(_network) is { } room)
        {
            SteamMatchmaking.SetLobbyJoinable(room, false);
        }
        _game.AddChild(_timer);
        RunManager.Instance.RoomEntered += OnRoomEntered;
        _timer.Start();
    }

    internal static void End()
    {
        if (Current is not { } session)
        {
            return;
        }
        Current = null;
        session._timer.Stop();
        session._timer.QueueFree();
        RunManager.Instance.RoomEntered -= session.OnRoomEntered;
        session._network.UnregisterMessageHandler<RaceWireMessage>(session.OnMessage);
        session._network.UnregisterMessageHandler<RaceCardMessage>(session.OnCardMessage);
        session._network.Disconnected -= session.OnDisconnected;
        if (session._host != null)
        {
            session._host.ClientDisconnected -= session.OnClientDisconnected;
        }
        if (session._network.IsConnected)
        {
            session._network.Disconnect(NetError.Quit);
        }
        session._view?.Close();
    }

    internal RaceEntry Entry(ulong id) => _board.Entries.Single(entry => entry.Id == id);
    internal bool IsLocal(ulong id) => id == _localId;
    internal string PlayerName(ulong id) => Members.Single(member => member.Id == id).Name;

    private string PlayerName(ulong id, int slot)
    {
        string name = PlatformUtil.GetPlayerNameRaw(_network.Platform, id) ?? "";
        return !string.IsNullOrWhiteSpace(name) ? name : MainFile.Text($"Player {slot + 1}", $"玩家 {slot + 1}");
    }

    private void OnRoomEntered()
    {
        if (TracksScore && RaceSaveIsolation.IsActive &&
            RunManager.Instance.DebugOnlyGetState() is { CurrentRoom: not null and not MapRoom } state)
        {
            Scoring.EnterRoom(state);
        }
    }

    private void Poll()
    {
        if (_network.IsConnected)
        {
            _network.Update();
        }
        if (!ReferenceEquals(Current, this))
        {
            return;
        }
        if (RoomClosed && !IsReviewing && !IsRestartingAttempt && !RaceRoomRestart.IsRestarting &&
            !RunManager.Instance.IsChangingRooms && RaceSaveIsolation.IsActive)
        {
            _ = TaskHelper.RunSafely(ReviewAsync());
        }
        ulong now = Time.GetTicksMsec();
        if (now >= _nextProgress && TracksScore && !IsRestartingAttempt && !RaceRoomRestart.IsRestarting)
        {
            _nextProgress = now + 300;
            PublishLocal(RacePlayerStatus.Racing);
        }
        if (IsHost && (_boardDirty || now >= _nextBoard))
        {
            Broadcast();
        }
    }

    private void PublishLocal(RacePlayerStatus status)
    {
        if (!RaceSaveIsolation.IsActive || RunManager.Instance.DebugOnlyGetState() is not { } state ||
            state.Players.FirstOrDefault() is not { } player)
        {
            return;
        }
        _paths[state.CurrentActIndex] = state.VisitedMapCoords.Select(RacePosition.Pack).ToArray();
        var paths = Enumerable.Range(0, state.CurrentActIndex + 1)
            .Select(index => _paths.GetValueOrDefault(index) ?? []).ToArray();
        var report = new RaceReport(status, new RacePosition(state.CurrentActIndex, state.TotalFloor,
            player.Creature.CurrentHp, player.Creature.MaxHp, paths), Scoring.Snapshot());
        string payload = JsonSerializer.Serialize(report);
        if (payload == _lastProgress)
        {
            return;
        }
        if (IsHost)
        {
            AcceptReport(_localId, report);
            _lastProgress = payload;
        }
        else if (_network.IsConnected)
        {
            _network.SendMessage(new RaceWireMessage(false, payload));
            _lastProgress = payload;
        }
    }

    private void OnMessage(RaceWireMessage message, ulong sender)
    {
        if (IsHost)
        {
            if (!message.IsBoard && sender != _localId && message.Read<RaceReport>() is { } report)
            {
                AcceptReport(sender, report);
            }
            return;
        }
        if (message.IsBoard && sender == _hostId && !_board.Dissolved &&
            message.Read<RaceBoard>() is { } board && board.Entries?.Length == Members.Length &&
            board.Winners != null && Members.All(member => board.Entries.Count(entry => entry?.Id == member.Id) == 1) &&
            board.Entries.All(entry => entry.Score?.IsValid() == true && (entry.Position == null || entry.Position.IsValid())) &&
            board.Winners.All(id => Members.Any(member => member.Id == id)))
        {
            // The periodic resend also covers peers which were still loading when the board first changed.
            if (message.Payload != _lastBoardReceived)
            {
                _lastBoardReceived = message.Payload;
                _board = board;
                Repaint();
            }
        }
    }

    private void AcceptReport(ulong sender, RaceReport report)
    {
        if (_standings?.Apply(sender, report) == true)
        {
            UpdateBoard();
        }
    }

    private void OnClientDisconnected(ulong id, NetErrorInfo error)
    {
        if (_standings?.Disconnect(id) == true)
        {
            MainFile.Log.Info($"Competition peer {id} disconnected ({error.GetReason()}). The host room remains open.");
            UpdateBoard();
        }
    }

    private void OnDisconnected(NetErrorInfo error)
    {
        if (_connectionError.HasValue)
        {
            return;
        }
        // Dissolution is carried by a board from the host, independently of transport failures.
        _connectionError = error;
        MainFile.Log.Info($"Competition transport disconnected: {error.GetReason()}.");
        Repaint();
    }

    private void UpdateBoard()
    {
        _board = _standings!.Snapshot();
        _boardDirty = true;
        Repaint();
    }

    private void Broadcast()
    {
        _boardDirty = false;
        _nextBoard = Time.GetTicksMsec() + 2000;
        if (_network.IsConnected)
        {
            _network.SendMessage(new RaceWireMessage(true, JsonSerializer.Serialize(_board)));
        }
    }

    private void Repaint()
    {
        if (NMapScreen.Instance is { IsOpen: true } map)
        {
            RaceMapOverlay.Refresh(map);
        }
        _view?.Refresh();
    }
}
