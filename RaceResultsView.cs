using Godot;
using MegaCrit.Sts2.Core.Entities.Multiplayer;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.CommonUi;

namespace IndependentRun;

internal sealed class RaceResultsView
{
    private readonly RacePresence _session;
    private readonly CanvasLayer _layer;
    private readonly Control _backdrop;
    private readonly Label _heading;
    private readonly Label _status;
    private readonly VBoxContainer _rows;
    private readonly Button _leave;
    private readonly Button? _dissolve;

    internal RaceResultsView(NGame game, RacePresence session)
    {
        _session = session;
        _layer = new CanvasLayer { Name = "CompeteResults", Layer = 20 };
        game.AddChild(_layer);

        _backdrop = new ColorRect { Color = new Color("101b26db"), MouseFilter = Control.MouseFilterEnum.Stop };
        Fill(_backdrop);
        _layer.AddChild(_backdrop);
        NHotkeyManager.Instance?.AddBlockingScreen(_backdrop);

        var center = new CenterContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        Fill(center);
        _backdrop.AddChild(center);
        var panel = new PanelContainer { CustomMinimumSize = new Vector2(730, 0) };
        panel.AddThemeStyleboxOverride("panel", CompeteStyle.Surface("233744", 20, 28));
        center.AddChild(panel);
        var layout = new VBoxContainer();
        layout.AddThemeConstantOverride("separation", 19);
        panel.AddChild(layout);

        _heading = CompeteStyle.Label("", 39, "f3ce78");
        _status = CompeteStyle.Label("", 22, "b4ccd2");
        layout.AddChild(_heading);
        layout.AddChild(_status);
        _rows = new VBoxContainer();
        _rows.AddThemeConstantOverride("separation", 7);
        layout.AddChild(_rows);

        var actions = new HBoxContainer();
        actions.AddThemeConstantOverride("separation", 12);
        layout.AddChild(actions);
        if (session.IsHost)
        {
            _dissolve = CompeteStyle.Button(MainFile.Text("Dissolve room", "解散房间"), "8e4d47");
            _dissolve.Pressed += () => Confirm(panel, MainFile.Text("Dissolve room", "解散房间"),
                MainFile.Text("Players still racing will return to the results.", "仍在爬塔的玩家会返回结算界面。"),
                session.Dissolve);
            actions.AddChild(_dissolve);
        }
        _leave = CompeteStyle.Button(MainFile.Text("Leave room", "退出房间"), "36626c");
        _leave.Pressed += RacePresence.End;
        actions.AddChild(_leave);
        Refresh();
        (_dissolve?.Visible == true ? _dissolve : _leave).GrabFocus();
    }

    internal void Refresh()
    {
        var board = _session.Board;
        bool someoneClimbing = board.Entries.Any(entry => entry.Status == RacePlayerStatus.Racing);
        _heading.Text = board.Winners.Length == 0
            ? MainFile.Text("Race results", "竞速成绩")
            : _session.WinnerText();
        _status.Text = RoomStatus(board, someoneClimbing);
        if (_dissolve != null)
        {
            _dissolve.Visible = !_session.RoomClosed && someoneClimbing;
        }
        _leave.Visible = !_session.IsHost || _session.RoomClosed || !someoneClimbing;
        _leave.Text = _session.RoomClosed || !someoneClimbing
            ? MainFile.Text("Back to main menu", "返回主菜单")
            : MainFile.Text("Leave room", "退出房间");

        foreach (var child in _rows.GetChildren())
        {
            _rows.RemoveChild(child);
            child.QueueFree();
        }
        foreach (var entry in board.Entries.OrderByDescending(entry => entry.Score.Total))
        {
            var row = new HBoxContainer();
            row.AddThemeConstantOverride("separation", 14);
            var name = CompeteStyle.Label(_session.PlayerName(entry.Id), 24, "ebeeee");
            name.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            name.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
            row.AddChild(name);
            var score = entry.Score;
            var total = CompeteStyle.Label(MainFile.Text($"{score.Total} pts", $"{score.Total} 分"), 24, "f3ce78");
            total.CustomMinimumSize = new Vector2(105, 0);
            total.HorizontalAlignment = HorizontalAlignment.Right;
            total.MouseFilter = Control.MouseFilterEnum.Pass;
            string[] badges = score.Badges.Select(BadgeTitle).ToArray();
            total.TooltipText = MainFile.Text(
                $"Rooms {score.RoomPoints} · Badges +{badges.Length * RaceScore.BadgePoints} · SL −{score.Restarts * RaceScore.RestartCost}",
                $"房间 {score.RoomPoints} · 徽章 +{badges.Length * RaceScore.BadgePoints} · SL −{score.Restarts * RaceScore.RestartCost}");
            if (badges.Length > 0)
            {
                total.TooltipText += "\n" + string.Join(MainFile.Text(", ", "、"), badges);
            }
            row.AddChild(total);
            var status = CompeteStyle.Label(_session.RoomClosed && entry.Status == RacePlayerStatus.Racing
                ? board.Dissolved ? MainFile.Text("Stopped", "已结束") : MainFile.Text("Last synced", "离线前记录")
                : StatusText(entry.Status), 22, "b4ccd2");
            status.CustomMinimumSize = new Vector2(120, 0);
            status.HorizontalAlignment = HorizontalAlignment.Right;
            row.AddChild(status);
            _rows.AddChild(row);
        }
    }

    private string RoomStatus(RaceBoard board, bool someoneClimbing)
    {
        if (board.Dissolved)
        {
            return MainFile.Text("The host dissolved the room", "房主已解散房间");
        }
        if (!someoneClimbing)
        {
            return MainFile.Text("Race complete", "比赛结束");
        }
        return _session.ConnectionError switch
        {
            NetError.Timeout => MainFile.Text("Room connection timed out", "房间连接超时"),
            not null => MainFile.Text("Lost connection to the room", "房间连接已中断"),
            _ => MainFile.Text("Waiting for other players", "等待其他玩家结束"),
        };
    }

    private static string BadgeTitle(string id)
    {
        string key = id + ".title";
        if (!LocString.Exists("badges", key))
        {
            return id;
        }
        return new LocString("badges", key).GetFormattedText();
    }

    internal void Close()
    {
        NHotkeyManager.Instance?.RemoveBlockingScreen(_backdrop);
        _layer.QueueFree();
    }

    internal static string StatusText(RacePlayerStatus status) => status switch
    {
        RacePlayerStatus.Forfeited => MainFile.Text("Forfeited", "已放弃"),
        RacePlayerStatus.Summited => MainFile.Text("Summited", "已登顶"),
        RacePlayerStatus.Disconnected => MainFile.Text("Disconnected", "已离开"),
        _ => MainFile.Text("Climbing", "爬塔中"),
    };

    internal static void Confirm(Node parent, string action, string body, Action confirmed)
    {
        var dialog = new ConfirmationDialog
        {
            Title = action,
            DialogText = body,
            OkButtonText = action,
            CancelButtonText = MainFile.Text("Cancel", "取消"),
        };
        parent.AddChild(dialog);
        dialog.Confirmed += () =>
        {
            dialog.QueueFree();
            confirmed();
        };
        dialog.Canceled += dialog.QueueFree;
        dialog.PopupCentered(new Vector2I(500, 180));
    }

    private static void Fill(Control node)
    {
        node.AnchorRight = node.AnchorBottom = 1f;
    }
}
