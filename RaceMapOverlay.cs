using System.Runtime.CompilerServices;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Nodes.Screens.Map;
using MegaCrit.Sts2.Core.Runs;

namespace IndependentRun;

[HarmonyPatch(typeof(NMapScreen))]
internal sealed class RaceMapOverlay
{
    private static readonly ConditionalWeakTable<NMapScreen, RaceMapOverlay> Overlays = new();
    private static readonly AccessTools.FieldRef<NMapScreen, Control> GetMapContainer =
        AccessTools.FieldRefAccess<NMapScreen, Control>("_mapContainer");
    private static readonly AccessTools.FieldRef<NMapScreen, Dictionary<MapCoord, NMapPoint>> GetPoints =
        AccessTools.FieldRefAccess<NMapScreen, Dictionary<MapCoord, NMapPoint>>("_mapPointDictionary");
    private static readonly Color[] Colors =
        [new("79def3"), new("ff9eaa"), new("b2ef99"), new("e0b9ff")];

    private readonly Node2D _paths;
    private readonly HBoxContainer _roster;
    private readonly Label _winner;

    private RaceMapOverlay(NMapScreen screen)
    {
        _paths = new Node2D { Name = "CompetePaths" };
        GetMapContainer(screen).AddChild(_paths);
        var legend = new PanelContainer
        {
            Name = "CompeteMapStatus",
            AnchorLeft = 0.18f,
            AnchorRight = 0.82f,
            OffsetTop = 100,
            OffsetBottom = 100,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        legend.AddThemeStyleboxOverride("panel", new StyleBoxFlat
        {
            BgColor = new Color("15232af2"),
            CornerRadiusTopLeft = 10,
            CornerRadiusTopRight = 10,
            CornerRadiusBottomLeft = 10,
            CornerRadiusBottomRight = 10,
            ContentMarginLeft = 16,
            ContentMarginRight = 16,
            ContentMarginTop = 12,
            ContentMarginBottom = 12,
        });
        var body = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        body.AddThemeConstantOverride("separation", 9);
        legend.AddChild(body);
        _winner = new Label
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        _winner.AddThemeFontSizeOverride("font_size", 22);
        _winner.AddThemeColorOverride("font_color", new Color("f5ce70"));
        body.AddChild(_winner);
        _roster = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        _roster.AddThemeConstantOverride("separation", 20);
        body.AddChild(_roster);
        screen.AddChild(legend);
    }

    [HarmonyPostfix]
    [HarmonyPatch(nameof(NMapScreen.Open))]
    private static void OnMapOpened(NMapScreen __instance) => Refresh(__instance);

    [HarmonyPostfix]
    [HarmonyPatch(nameof(NMapScreen.SetMap))]
    private static void OnMapBuilt(NMapScreen __instance) => Refresh(__instance);

    internal static void Refresh(NMapScreen screen)
    {
        if (RaceSaveIsolation.IsActive && RacePresence.Current is { } session &&
            RunManager.Instance.DebugOnlyGetState() is { } state)
        {
            Overlays.GetValue(screen, node => new RaceMapOverlay(node)).Render(screen, state, session);
        }
    }

    private void Render(NMapScreen screen, RunState state, RacePresence session)
    {
        Clear(_paths);
        Clear(_roster);
        int ownScore = session.Scoring.Snapshot().Total;
        _winner.Text = session.Board.Winners.Length > 0 ? session.WinnerText()
            : MainFile.Text($"Your score · {ownScore}", $"你的积分 · {ownScore}");
        foreach (var opponent in session.Members.Where(member => !session.IsLocal(member.Id)))
        {
            var entry = session.Entry(opponent.Id);
            Color color = Colors[Math.Abs(opponent.Slot % Colors.Length)];
            if (entry.Status != RacePlayerStatus.Racing)
            {
                color.A = 0.75f;
            }
            var player = new VBoxContainer
            {
                MouseFilter = Control.MouseFilterEnum.Ignore,
                SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            };
            var title = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
            player.AddChild(title);
            var name = StatusLabel(opponent.Name, color, 23);
            name.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            title.AddChild(name);
            title.AddChild(StatusLabel(MainFile.Text($"{entry.Score.Total} pts", $"{entry.Score.Total} 分"), color, 23));
            if (entry.Position is { } position)
            {
                string location = MainFile.Text($"Act {position.Act + 1} · Floor {position.Floor}",
                    $"第 {position.Act + 1} 幕 · 第 {position.Floor} 层");
                string hp = MainFile.Text($"{position.Hp}/{position.MaxHp} HP", $"{position.Hp}/{position.MaxHp} 血");
                player.AddChild(StatusLabel($"{location}   {hp}", new Color("e8eeee"), 20));
                if (state.CurrentActIndex < position.Paths.Length)
                {
                    DrawPath(screen, state, opponent.Slot, position, color, entry.Status == RacePlayerStatus.Racing);
                }
            }
            if (entry.Position == null || entry.Status != RacePlayerStatus.Racing)
            {
                player.AddChild(StatusLabel(entry.Position == null && entry.Status == RacePlayerStatus.Racing
                    ? MainFile.Text("Syncing HP…", "血量同步中…")
                    : RaceResultsView.StatusText(entry.Status), new Color("d1dcdd"), 19));
            }
            _roster.AddChild(player);
        }
    }

    private static Label StatusLabel(string value, Color color, int size)
    {
        var label = new Label
        {
            Text = value,
            TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        label.AddThemeFontSizeOverride("font_size", size);
        label.AddThemeColorOverride("font_color", color);
        return label;
    }

    private void DrawPath(NMapScreen screen, RunState state, int slot, RacePosition position, Color color, bool active)
    {
        MapCoord[] route = position.Paths[state.CurrentActIndex].Select(RacePosition.Unpack).ToArray();
        if (route.Length == 0 && position.Act == state.CurrentActIndex && state.Map.StartingMapPoint is { } start)
        {
            route = [start.coord];
        }
        var points = GetPoints(screen);
        var coordinates = new List<Vector2>();
        var offset = new Vector2((slot - 1.5f) * 15f, 13f);
        var toOverlay = _paths.GetGlobalTransform().AffineInverse();
        foreach (MapCoord coord in route)
        {
            if (points.TryGetValue(coord, out var point))
            {
                coordinates.Add(toOverlay * (point.GetGlobalTransform() * (point.Size / 2)) + offset);
            }
        }
        if (coordinates.Count >= 2)
        {
            _paths.AddChild(new Line2D
            {
                Points = coordinates.ToArray(),
                Width = 4,
                DefaultColor = color,
                Antialiased = true,
                JointMode = Line2D.LineJointMode.Round,
            });
        }
        if (coordinates.Count > 0 && position.Act == state.CurrentActIndex && active)
        {
            var pin = new Panel
            {
                Position = coordinates[^1] - new Vector2(10, 10),
                Size = new Vector2(20, 20),
                MouseFilter = Control.MouseFilterEnum.Ignore,
            };
            var style = new StyleBoxFlat { BgColor = color, BorderColor = new Color("18222b") };
            style.SetBorderWidthAll(3);
            style.SetCornerRadiusAll(10);
            pin.AddThemeStyleboxOverride("panel", style);
            _paths.AddChild(pin);
        }
    }

    private static void Clear(Node parent)
    {
        foreach (var child in parent.GetChildren())
        {
            parent.RemoveChild(child);
            child.QueueFree();
        }
    }
}
