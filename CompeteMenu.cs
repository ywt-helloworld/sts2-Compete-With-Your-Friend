using Godot;
using HarmonyLib;
using MegaCrit.Sts2.addons.mega_text;
using MegaCrit.Sts2.Core.Multiplayer.Connection;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using MegaCrit.Sts2.Core.Nodes.Screens.MainMenu;
using MegaCrit.Sts2.Core.Nodes.Screens.ScreenContext;
using MegaCrit.Sts2.Core.Platform.Steam;

namespace IndependentRun;

internal sealed class CompeteMenu(NMainMenuSubmenuStack stack)
{
    internal const string PageMeta = "IndependentRunPage";
    private CancellationTokenSource? _operation;
    private NSubmenu? _operationPage;

    internal void Open()
    {
        if (NMultiplayerSubmenu.Create() is not { } page)
        {
            MainFile.Log.Warn("Could not create the competition menu scene.");
            return;
        }
        AddPage(page, "CompeteWithFriendsMenu");

        page.GetNode<Control>("ButtonContainer").Hide();
        page.GetNodeOrNull<Control>("BackButton")?.Hide();
        page.GetNode<Control>("%LoadingOverlay").Hide();
        var entry = new CompeteEntryView(page);
        entry.Host.Pressed += () => _ = RunAsync(page, entry.Loading, ct => RoomFlow.HostAsync(stack, page, ct));
        entry.Join.Pressed += () =>
        {
            if (_operation == null && IsCurrent(page))
            {
                OpenFriends();
            }
        };
        entry.Back.Pressed += () => stack.Pop();
        stack.Push(page);
    }

    private void OpenFriends()
    {
        if (NJoinFriendScreen.Create() is not { } page)
        {
            MainFile.Log.Warn("Could not create the competition friends scene.");
            return;
        }
        AddPage(page, "CompeteWithFriendsJoin");
        page.GetNode<Control>("%LoadingOverlay").Hide();
        var refresh = page.GetNode<NJoinFriendRefreshButton>("%RefreshButton");
        var released = NClickableControl.SignalName.Released;
        foreach (var connection in refresh.GetSignalConnectionList(released))
        {
            refresh.Disconnect(released, connection["callable"].AsCallable());
        }
        refresh.Released += releasedButton => _ = RefreshFriendsAsync(page);
        stack.Push(page);
        _ = RefreshFriendsAsync(page);
    }

    private Task RefreshFriendsAsync(NJoinFriendScreen page)
    {
        var loading = page.GetNode<Control>("%LoadingIndicator");
        return RunAsync(page, loading, async ct =>
        {
            var entries = page.GetNode<Control>("%ButtonContainer");
            var empty = page.GetNode<MegaLabel>("%NoFriendsText");
            foreach (Node entry in entries.GetChildren())
            {
                entries.RemoveChild(entry);
                entry.QueueFree();
            }
            empty.Hide();

            if (!SteamInitializer.Initialized)
            {
                empty.SetTextAutoSize(MainFile.Text("Launch the game through Steam.", "请从 Steam 启动游戏。"));
                empty.Show();
                return;
            }

            var rooms = await RoomFlow.FindFriendsAsync(ct);
            ct.ThrowIfCancellationRequested();
            if (!IsCurrent(page))
            {
                return;
            }

            foreach (var room in rooms)
            {
                var button = NJoinFriendButton.Create(room.Owner.m_SteamID);
                entries.AddChild(button);
                button.Released += ignored => _ = RunAsync(page, page.GetNode<Control>("%LoadingOverlay"),
                    ct => RoomFlow.JoinAsync(stack, page, room, ct));
            }

            empty.SetTextAutoSize(MainFile.Text("No friends have an open room in this mode.",
                "暂无好友创建本模式的房间。"));
            empty.Visible = rooms.Count == 0;
            ActiveScreenContext.Instance.Update();
        });
    }

    private void AddPage(NSubmenu page, string name)
    {
        page.Name = name;
        page.SetMeta(PageMeta, true);
        page.Hide();
        page.SubmenuClosed += () =>
        {
            if (ReferenceEquals(_operationPage, page))
            {
                _operation?.Cancel();
                _operation = null;
                _operationPage = null;
            }
            page.QueueFree();
        };
        page.TreeExiting += () =>
        {
            if (ReferenceEquals(_operationPage, page))
            {
                _operation?.Cancel();
            }
        };
        stack.AddChild(page);
    }

    private bool IsCurrent(NSubmenu page) => GodotObject.IsInstanceValid(page) &&
        GodotObject.IsInstanceValid(stack) && stack.SubmenusOpen && ReferenceEquals(stack.Peek(), page);

    private async Task RunAsync(NSubmenu page, Control loading, Func<CancellationToken, Task> action)
    {
        if (_operation != null || !IsCurrent(page))
        {
            return;
        }

        using var operation = new CancellationTokenSource();
        _operation = operation;
        _operationPage = page;
        loading.Show();
        try
        {
            await action(operation.Token);
        }
        catch (Exception) when (operation.IsCancellationRequested)
        {
        }
        catch (RoomFlowException error)
        {
            ShowError(page, error.Message);
        }
        catch (ClientConnectionFailedException error)
        {
            ShowError(page, error.info.GetErrorString());
        }
        catch (Exception error)
        {
            MainFile.Log.Error(error.ToString());
            ShowError(page, MainFile.Text("Could not complete the request. See the game log.", "操作未完成，请查看游戏日志。"));
        }
        finally
        {
            if (ReferenceEquals(_operation, operation))
            {
                _operation = null;
                _operationPage = null;
            }
            if (GodotObject.IsInstanceValid(loading))
            {
                loading.Hide();
            }
        }
    }

    private void ShowError(NSubmenu page, string message)
    {
        if (IsCurrent(page) && NModalContainer.Instance is { OpenModal: null } modal &&
            NErrorPopup.Create(MainFile.ModeName, message, false) is { } popup)
        {
            modal.Add(popup, true);
        }
    }

}

[HarmonyPatch(typeof(NMultiplayerSubmenu))]
internal static class CompeteEntryViewPatches
{
    [HarmonyPrefix]
    [HarmonyPatch("UpdateButtons")]
    private static bool BeforeUpdateButtons(NMultiplayerSubmenu __instance) => !__instance.HasMeta(CompeteMenu.PageMeta);

    [HarmonyPrefix]
    [HarmonyPatch("OnSubmenuShown")]
    private static bool BeforeShown(NMultiplayerSubmenu __instance) => !__instance.HasMeta(CompeteMenu.PageMeta);

    [HarmonyPrefix]
    [HarmonyPatch("get_InitialFocusedControl")]
    private static bool BeforeInitialFocus(NMultiplayerSubmenu __instance, ref Control __result)
    {
        if (!__instance.HasMeta(CompeteMenu.PageMeta))
        {
            return true;
        }
        __result = __instance.GetNodeOrNull<Control>("%CompeteHost") ??
            __instance.GetNode<NSubmenuButton>("ButtonContainer/HostButton");
        return false;
    }
}

[HarmonyPatch(typeof(NJoinFriendScreen), nameof(NJoinFriendScreen.OnSubmenuOpened))]
internal static class CompeteFriendsViewPatch
{
    private static bool Prefix(NJoinFriendScreen __instance) => !__instance.HasMeta(CompeteMenu.PageMeta);
}
