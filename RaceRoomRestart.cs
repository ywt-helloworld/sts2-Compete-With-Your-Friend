using System.Text.Json;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.addons.mega_text;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using MegaCrit.Sts2.Core.Nodes.Screens.PauseMenu;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;

namespace IndependentRun;

internal static class RaceRoomRestart
{
    private sealed record Checkpoint(byte[] Data, int Act, MapCoord Coord);
    private static Checkpoint? _checkpoint;

    internal static bool IsRestarting { get; private set; }

    internal static bool CanRestart
    {
        get
        {
            var run = RunManager.Instance;
            return RaceSaveIsolation.IsActive && !IsRestarting && !run.IsChangingRooms && !run.HasRunEnded &&
                RacePresence.Current?.Board.Dissolved != true &&
                _checkpoint is { } checkpoint &&
                run.DebugOnlyGetState() is { CurrentRoom: not null and not MapRoom } state &&
                state.CurrentActIndex == checkpoint.Act && state.CurrentMapCoord == checkpoint.Coord;
        }
    }

    internal static void TryCapture(AbstractRoom? preFinishedRoom)
    {
        var run = RunManager.Instance;
        if (IsRestarting || preFinishedRoom != null || !run.IsChangingRooms ||
            run.DebugOnlyGetState() is not { CurrentRoom: null, CurrentMapCoord: { } coord } state)
        {
            return;
        }

        // Native autosave runs before room selection, so the room roll and its RNG can be replayed.
        Clear();
        try
        {
            byte[] data = JsonSerializer.SerializeToUtf8Bytes(run.ToSave(null),
                JsonSerializationUtility.GetTypeInfo<SerializableRun>());
            _checkpoint = new Checkpoint(data, state.CurrentActIndex, coord);
        }
        catch (Exception error)
        {
            MainFile.Log.Error($"Could not capture current room: {error}");
        }
    }

    internal static void Clear() => _checkpoint = null;

    internal static async Task RestartAsync()
    {
        if (!CanRestart || _checkpoint is not { } checkpoint || NGame.Instance is not { } game)
        {
            return;
        }

        IsRestarting = true;
        var run = RunManager.Instance;
        try
        {
            var save = JsonSerializer.Deserialize(checkpoint.Data, JsonSerializationUtility.GetTypeInfo<SerializableRun>())
                ?? throw new InvalidOperationException("The competition room checkpoint is empty.");
            // Retrying a room does not rewind the run clock.
            save.RunTime = run.RunTime;
            var state = RunState.FromSerializable(save);
            await game.Transition.FadeOut(0.35f);
            RacePresence.Current?.Scoring.RestartRoom(checkpoint.Act, checkpoint.Coord);
            run.CleanUp(graceful: false);
            await run.SetUpSavedSingleplayer(state, save);
            await game.LoadRun(state, save.PreFinishedRoom);
            await game.Transition.FadeIn(0.35f);
            MainFile.Log.Info($"Restarted competition room at act {checkpoint.Act + 1}, {checkpoint.Coord}.");
        }
        catch (Exception error)
        {
            MainFile.Log.Error(error.ToString());
            IsRestarting = false;
            await game.ReturnToMainMenuWithInternalError(error);
        }
        finally
        {
            IsRestarting = false;
            if (!run.IsInProgress)
            {
                Clear();
                RaceSaveIsolation.End();
            }
        }
    }
}

[HarmonyPatch(typeof(NPauseMenu), nameof(NPauseMenu.OnSubmenuOpened))]
internal static class RaceRoomRestartPausePatch
{
    private const string RestartButtonName = "CompeteRestartRoom";

    private static void Postfix(NPauseMenu __instance)
    {
        if (!RaceSaveIsolation.IsActive ||
            __instance.GetNodeOrNull<Control>("%ButtonContainer") is not { } container)
        {
            return;
        }

        container.GetNodeOrNull<Control>("SaveAndQuit")?.Hide();
        container.GetNodeOrNull<Control>("GiveUp")?.Hide();

        if (RacePresence.Current is { } session)
        {
            AddAction(container, "CompeteForfeit", MainFile.Text("Forfeit race", "放弃比赛"), session.CanForfeit,
                () => RaceResultsView.Confirm(__instance, MainFile.Text("Forfeit race", "放弃比赛"),
                    MainFile.Text("Your current score will count toward the results.", "将以当前积分结算。"),
                    session.Forfeit));
            AddAction(container, "CompeteDissolve", MainFile.Text("Dissolve room", "解散房间"),
                session.IsHost && !session.Board.Dissolved,
                () => RaceResultsView.Confirm(__instance, MainFile.Text("Dissolve room", "解散房间"),
                    MainFile.Text("Players still racing will return to the results.", "仍在爬塔的玩家会返回结算界面。"),
                    session.Dissolve));
        }

        var button = container.GetNodeOrNull<NPauseMenuButton>(RestartButtonName);
        if (button == null && container.GetNodeOrNull<NPauseMenuButton>("Resume") is { } resume)
        {
            const Node.DuplicateFlags flags = Node.DuplicateFlags.Groups |
                Node.DuplicateFlags.Scripts | Node.DuplicateFlags.UseInstantiation;
            button = (NPauseMenuButton)resume.Duplicate((int)flags);
            button.Name = RestartButtonName;
            container.AddChild(button);
            container.MoveChild(button, resume.GetIndex() + 1);
            button.GetNode<MegaLabel>("Label").SetTextAutoSize(MainFile.Text("Restart room (SL) −2 pts", "重开房间（SL）扣 2 分"));
            button.Released += released =>
            {
                if (RaceRoomRestart.CanRestart)
                {
                    foreach (var entry in container.GetChildren().OfType<NClickableControl>())
                    {
                        entry.Disable();
                    }
                    _ = TaskHelper.RunSafely(RaceRoomRestart.RestartAsync());
                }
            };
        }

        if (button != null)
        {
            button.Visible = RaceRoomRestart.CanRestart;
            if (button.Visible)
            {
                button.Enable();
            }
        }
    }

    private static void AddAction(Control container, string name, string text, bool visible, Action action)
    {
        var button = container.GetNodeOrNull<NPauseMenuButton>(name);
        if (button == null && visible && container.GetNodeOrNull<NPauseMenuButton>("Resume") is { } resume)
        {
            const Node.DuplicateFlags flags = Node.DuplicateFlags.Groups |
                Node.DuplicateFlags.Scripts | Node.DuplicateFlags.UseInstantiation;
            button = (NPauseMenuButton)resume.Duplicate((int)flags);
            button.Name = name;
            container.AddChild(button);
            button.GetNode<MegaLabel>("Label").SetTextAutoSize(text);
            button.Released += _ => action();
        }
        if (button != null)
        {
            button.Visible = visible;
            button.SetEnabled(visible);
        }
    }
}
