using System.Runtime.CompilerServices;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Multiplayer.Game.Lobby;
using MegaCrit.Sts2.Core.Nodes;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using MegaCrit.Sts2.Core.Nodes.Screens.CharacterSelect;
using MegaCrit.Sts2.Core.Nodes.Screens.CustomRun;
using MegaCrit.Sts2.Core.Platform;

namespace IndependentRun;

[HarmonyPatch(typeof(NCustomRunScreen))]
internal static class RaceLobbyOptionsPatch
{
    private static readonly ConditionalWeakTable<NCustomRunScreen, RaceLobbyOptions> Options = new();

    [HarmonyPostfix]
    [HarmonyPatch(nameof(NCustomRunScreen.OnSubmenuOpened))]
    private static void Open(NCustomRunScreen __instance)
    {
        if (RaceRules.Marker(__instance.Lobby) is { } marker)
        {
            var options = Options.GetValue(__instance, screen => new RaceLobbyOptions(screen));
            try
            {
                options.Refresh(marker);
                options.Attach();
                NGame.Instance?.RemoteCursorContainer?.Deinitialize();
            }
            catch
            {
                Options.Remove(__instance);
                options.Close();
                throw;
            }
        }
    }

    internal static void Refresh(NCustomRunScreen screen)
    {
        if (Options.TryGetValue(screen, out var options) && RaceRules.Marker(screen.Lobby) is { } marker)
        {
            options.Refresh(marker);
        }
    }

    [HarmonyPrefix]
    [HarmonyPatch(nameof(NCustomRunScreen.OnSubmenuClosed))]
    private static void Remove(NCustomRunScreen __instance)
    {
        if (Options.TryGetValue(__instance, out var options))
        {
            options.Close();
            Options.Remove(__instance);
        }
    }

    [HarmonyPrefix]
    [HarmonyPatch("get_InitialFocusedControl")]
    private static bool FocusLobby(NCustomRunScreen __instance, ref Control __result)
    {
        if (Options.TryGetValue(__instance, out var options))
        {
            __result = options.InitialFocus;
            return false;
        }
        return true;
    }

    [HarmonyPrefix]
    [HarmonyPatch("OnEmbarkPressed")]
    private static bool Embark(NCustomRunScreen __instance)
    {
        if (Options.TryGetValue(__instance, out var options))
        {
            options.SetReady(true);
            return false;
        }
        return true;
    }

    [HarmonyPrefix]
    [HarmonyPatch("OnUnreadyPressed")]
    private static bool Unready(NCustomRunScreen __instance)
    {
        if (Options.TryGetValue(__instance, out var options))
        {
            options.SetReady(false);
            return false;
        }
        return true;
    }

    [HarmonyPrefix]
    [HarmonyPatch("OnRandomizePressed")]
    private static bool SkipStockOptions(NCustomRunScreen __instance) => RaceRules.Marker(__instance.Lobby) == null;

    [HarmonyPrefix]
    [HarmonyPatch("TryFocusOnModifiersList")]
    private static bool SkipStockFocus(NCustomRunScreen __instance) => SkipStockOptions(__instance);
}

[HarmonyPatch]
internal static class RaceLobbyOptionsRefreshPatch
{
    private static IEnumerable<System.Reflection.MethodBase> TargetMethods()
    {
        foreach (string method in new[]
        {
            nameof(NCustomRunScreen.ModifiersChanged), nameof(NCustomRunScreen.PlayerConnected),
            nameof(NCustomRunScreen.PlayerChanged), nameof(NCustomRunScreen.RemotePlayerDisconnected),
        })
        {
            yield return AccessTools.Method(typeof(NCustomRunScreen), method);
        }
    }

    private static void Postfix(NCustomRunScreen __instance) => RaceLobbyOptionsPatch.Refresh(__instance);
}

internal sealed class RaceLobbyOptions
{
    private sealed record HeroTile(CharacterModel Hero, Button Button, ColorRect Accent);

    private static readonly AccessTools.FieldRef<NCustomRunScreen, Control> CharacterButtonContainer =
        AccessTools.FieldRefAccess<NCustomRunScreen, Control>("_charButtonContainer");

    private readonly NCustomRunScreen _screen;
    private readonly Control _background;
    private readonly VBoxContainer _layout;
    private readonly OptionButton _difficulty;
    private readonly OptionButton _heroRule;
    private readonly RaceLobbyRoster _roster;
    private readonly Label _heroHeading;
    private readonly Label _status;
    private readonly Button _ready;
    private readonly Button _back;
    private readonly HeroTile[] _tiles;
    private readonly Dictionary<string, NCharacterSelectButton> _stockHeroes;
    private readonly Dictionary<Control, bool> _stockVisibility = new();
    private string? _backgroundPath;
    private Control? _heroBackdrop;

    internal Control InitialFocus
    {
        get
        {
            if (!_difficulty.Disabled)
            {
                return _difficulty;
            }
            return _tiles.FirstOrDefault(tile => !tile.Button.Disabled)?.Button ?? (_ready.Disabled ? _back : _ready);
        }
    }

    internal RaceLobbyOptions(NCustomRunScreen screen)
    {
        _screen = screen;
        // Libraries may reparent the character buttons after the game has cached their container.
        _stockHeroes = new Dictionary<string, NCharacterSelectButton>();
        if (CharacterButtonContainer(screen) is { } stock)
        {
            foreach (var button in stock.GetChildren().OfType<NCharacterSelectButton>())
            {
                if (button.Character is { } hero)
                {
                    _stockHeroes.TryAdd(hero.Id.Entry, button);
                }
            }
        }

        _background = new Control { Name = "CompeteHeroBackground", MouseFilter = Control.MouseFilterEnum.Ignore };
        _background.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        _layout = new VBoxContainer
        {
            Name = "CompeteRaceOptions",
            AnchorLeft = 0.14f,
            AnchorRight = 0.86f,
            AnchorTop = 0.105f,
            AnchorBottom = 0.105f,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        _layout.AddThemeConstantOverride("separation", 22);
        _layout.AddChild(CompeteStyle.Label(MainFile.ModeName, 48, "f3ce86"));

        var upper = new HBoxContainer();
        upper.AddThemeConstantOverride("separation", 22);
        _layout.AddChild(upper);
        _roster = new RaceLobbyRoster(AddPanel(upper, 1.16f, "CompeteRacePlayers"), Invite);
        var settings = AddPanel(upper, 1f, "CompeteRaceSettings");
        settings.AddChild(CompeteStyle.Label(MainFile.Text("Room settings", "房间设置"), 27, "f2ce8a"));
        _difficulty = AddOptions(settings, "CompeteDifficulty", MainFile.Text("Ascension", "进阶难度"),
            Enumerable.Range(0, RaceRules.MaxDifficulty + 1).Select(level => level.ToString()));
        _heroRule = AddOptions(settings, "CompeteHeroRule", MainFile.Text("Hero rule", "英雄规则"),
        [
            MainFile.Text("Host picks the same hero", "房主指定同一英雄"),
            MainFile.Text("Players pick their own hero", "玩家自己选择"),
        ]);
        _heroRule.SetItemId(0, (int)HeroRule.HostChoice);
        _heroRule.SetItemId(1, (int)HeroRule.Individual);

        var heroSection = new VBoxContainer();
        heroSection.AddThemeConstantOverride("separation", 10);
        _layout.AddChild(heroSection);
        _heroHeading = CompeteStyle.Label("", 27, "f2ce8a");
        heroSection.AddChild(_heroHeading);
        var heroRow = new HBoxContainer { Name = "CompeteHeroCards" };
        heroRow.AddThemeConstantOverride("separation", 13);
        heroSection.AddChild(heroRow);
        _tiles = RaceRules.Heroes().Select(hero => AddHero(heroRow, hero)).ToArray();

        var footer = new HBoxContainer();
        footer.AddThemeConstantOverride("separation", 16);
        _layout.AddChild(footer);
        _back = CompeteStyle.Button(MainFile.Text("Back", "返回"), "314451");
        _back.Name = "CompeteLobbyBack";
        _back.Pressed += () =>
        {
            if (_screen.Lobby != null)
            {
                var stock = _screen.GetNode<NBackButton>("BackButton");
                stock.EmitSignal(NClickableControl.SignalName.Released, stock);
            }
        };
        footer.AddChild(_back);
        _status = CompeteStyle.Label("", 24, "c9dadd");
        _status.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        _status.HorizontalAlignment = HorizontalAlignment.Right;
        footer.AddChild(_status);
        _ready = CompeteStyle.Button("", "d6a660");
        _ready.Name = "CompeteLobbyReady";
        _ready.CustomMinimumSize = new Vector2(206, 62);
        _ready.AddThemeStyleboxOverride("hover", CompeteStyle.Surface("ebbd75", 10, 12));
        _ready.AddThemeStyleboxOverride("pressed", CompeteStyle.Surface("bb8a49", 10, 12));
        foreach (string state in new[] { "font_color", "font_hover_color", "font_pressed_color", "font_focus_color" })
        {
            _ready.AddThemeColorOverride(state, new Color("2e2017"));
        }
        _ready.Pressed += () =>
        {
            if (_screen.Lobby is { } lobby)
            {
                SetReady(!lobby.LocalPlayer.isReady);
            }
        };
        footer.AddChild(_ready);

        _difficulty.ItemSelected += level => ChangeDifficulty((int)level);
        _heroRule.ItemSelected += index => ChangeHeroRule((HeroRule)_heroRule.GetItemId((int)index));
    }

    internal void Attach()
    {
        if (_layout.GetParent() != null)
        {
            return;
        }
        _screen.AddChild(_background);
        _screen.AddChild(_layout);
        foreach (string path in new[]
        {
            "LeftContainer", "%RemotePlayerContainer", "%CustomModeTitle", "%Disclaimer",
            "%ModifiersTitle", "%ModifiersList", "%ModifiersHotkeyIcon", "%CustomRunRandomizeButton",
            "%ReadyAndWaitingPanel", "BackButton", "ConfirmButton", "UnreadyButton", "%SeedLabel", "%SeedInput",
        })
        {
            HideStock(_screen.GetNodeOrNull<Control>(path));
        }
        if (CharacterButtonContainer(_screen) is { } stock)
        {
            HideStock(stock.GetParent() is Control group && group != _screen ? group : stock);
        }
    }

    internal void Refresh(IndependentRunMarker marker)
    {
        StartRunLobby lobby = _screen.Lobby;
        bool starting = lobby.IsAboutToBeginGame();
        bool canEdit = CanEdit(lobby);
        var local = lobby.LocalPlayer;
        var rule = (HeroRule)marker.HeroRule;
        var sharedHero = rule == HeroRule.HostChoice
            ? _tiles.FirstOrDefault(tile => tile.Hero.Id.Entry == marker.SharedHero)?.Hero
            : null;
        var selectedHero = rule == HeroRule.Individual ? local.character : sharedHero;
        UpdateBackground(selectedHero);
        _roster.Refresh(lobby, rule, sharedHero, starting);
        _difficulty.Select(marker.Difficulty);
        _heroRule.Select(_heroRule.GetItemIndex(marker.HeroRule));
        _difficulty.Disabled = _heroRule.Disabled = !canEdit;

        _heroHeading.Text = rule == HeroRule.HostChoice
            ? MainFile.Text("Shared hero", "共同英雄")
            : MainFile.Text("Choose a hero", "选择英雄");
        foreach (var tile in _tiles)
        {
            bool selected = selectedHero?.Id == tile.Hero.Id;
            bool available = rule == HeroRule.Individual
                ? !local.isReady && _stockHeroes.TryGetValue(tile.Hero.Id.Entry, out var stock) && !stock.IsLocked
                : rule == HeroRule.HostChoice && canEdit;
            tile.Accent.Modulate = new Color(1, 1, 1, selected ? 1f : 0.28f);
            tile.Button.SetPressedNoSignal(selected);
            tile.Button.Disabled = !available;
            tile.Button.Modulate = available || selected ? Colors.White : new Color("b5c4cccf");
        }

        int ready = lobby.Players.Count(player => player.isReady);
        _status.Text = lobby.Players.Count < RaceRules.MinimumPlayers
            ? ""
            : MainFile.Text($"{ready}/{lobby.Players.Count} ready", $"{ready}/{lobby.Players.Count} 人已准备");
        _ready.Text = starting ? MainFile.Text("Starting…", "即将开局…")
            : local.isReady ? MainFile.Text("Cancel ready", "取消准备") : MainFile.Text("Ready", "准备");
        _ready.Disabled = starting || (!local.isReady && lobby.Players.Count < RaceRules.MinimumPlayers);
        _back.Disabled = starting;
    }

    internal void SetReady(bool ready)
    {
        if (_screen.Lobby is { } lobby && !lobby.IsAboutToBeginGame() && lobby.LocalPlayer.isReady != ready &&
            (!ready || lobby.Players.Count >= RaceRules.MinimumPlayers))
        {
            lobby.SetReady(ready);
        }
    }

    internal void Close()
    {
        _background.Hide();
        _background.QueueFree();
        _layout.Hide();
        _layout.QueueFree();
        foreach (var (control, visible) in _stockVisibility)
        {
            control.Visible = visible;
        }
    }

    private void UpdateBackground(CharacterModel? hero)
    {
        string? path = hero?.CharacterSelectBg;
        if (path == _backgroundPath)
        {
            return;
        }

        _backgroundPath = path;
        _heroBackdrop?.Hide();
        _heroBackdrop?.QueueFree();
        _heroBackdrop = null;
        if (path is { Length: > 0 } && ResourceLoader.Exists(path, "PackedScene"))
        {
            _heroBackdrop = ResourceLoader.Load<PackedScene>(path)?.InstantiateOrNull<Control>();
            if (_heroBackdrop is { } backdrop)
            {
                backdrop.MouseFilter = Control.MouseFilterEnum.Ignore;
                backdrop.Modulate = new Color(0.84f, 0.84f, 0.84f);
                _background.AddChild(backdrop);
            }
        }
    }

    private void HideStock(Control? control)
    {
        if (control != null && _stockVisibility.TryAdd(control, control.Visible))
        {
            control.Hide();
        }
    }

    private void ChangeDifficulty(int difficulty)
    {
        if (_screen.Lobby is { } lobby && CanEdit(lobby) && RaceRules.Marker(lobby) is { } marker)
        {
            lobby.SetModifiers([RaceRules.Create((HeroRule)marker.HeroRule, marker.SharedHero, difficulty)]);
        }
    }

    private void ChangeHeroRule(HeroRule rule)
    {
        if (_screen.Lobby is { } lobby && CanEdit(lobby) && RaceRules.Marker(lobby) is { } marker)
        {
            var hero = _tiles.FirstOrDefault(tile => tile.Hero.Id == lobby.LocalPlayer.character?.Id) ?? _tiles[0];
            lobby.SetModifiers([RaceRules.Create(rule, rule == HeroRule.HostChoice ? hero.Hero.Id.Entry : "", marker.Difficulty)]);
        }
    }

    private void ChooseHero(CharacterModel hero)
    {
        if (_screen.Lobby is not { } lobby || RaceRules.Marker(lobby) is not { } marker)
        {
            return;
        }

        if ((HeroRule)marker.HeroRule == HeroRule.Individual && !lobby.LocalPlayer.isReady &&
            _stockHeroes.TryGetValue(hero.Id.Entry, out var stock) && !stock.IsLocked)
        {
            stock.Select();
        }
        else if ((HeroRule)marker.HeroRule == HeroRule.HostChoice && CanEdit(lobby))
        {
            lobby.SetModifiers([RaceRules.Create(HeroRule.HostChoice, hero.Id.Entry, marker.Difficulty)]);
        }
        // A card can be pressed again without clearing the currently selected hero.
        RaceLobbyOptionsPatch.Refresh(_screen);
    }

    private void Invite()
    {
        if (_screen.Lobby is { } lobby && !PlatformUtil.TryOpenInviteDialog(lobby.NetService) &&
            NModalContainer.Instance is { OpenModal: null } modal &&
            NErrorPopup.Create(MainFile.Text("Invite friends", "邀请好友"),
                MainFile.Text("Could not open the Steam invite dialog.", "无法打开 Steam 邀请界面。"), false) is { } popup)
        {
            modal.Add(popup, true);
        }
    }

    private static bool CanEdit(StartRunLobby lobby) =>
        lobby.NetService.Type == NetGameType.Host && !lobby.Players.Any(player => player.isReady);

    private static VBoxContainer AddPanel(HBoxContainer parent, float ratio, string name)
    {
        var panel = new PanelContainer
        {
            Name = name,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            SizeFlagsStretchRatio = ratio,
        };
        panel.AddThemeStyleboxOverride("panel", CompeteStyle.Surface("22343eea", 17, 21));
        parent.AddChild(panel);
        var content = new VBoxContainer();
        content.AddThemeConstantOverride("separation", 8);
        panel.AddChild(content);
        return content;
    }

    private static OptionButton AddOptions(VBoxContainer parent, string name, string label, IEnumerable<string> items)
    {
        parent.AddChild(CompeteStyle.Label(label, 22, "bacdd3"));
        var options = new OptionButton { Name = name, FitToLongestItem = false, CustomMinimumSize = new Vector2(0, 58) };
        options.AddThemeFontSizeOverride("font_size", 26);
        CompeteStyle.StyleInput(options, "314a55");
        foreach (string item in items)
        {
            options.AddItem(item);
        }
        options.GetPopup().AddThemeFontSizeOverride("font_size", 25);
        parent.AddChild(options);
        return options;
    }

    private HeroTile AddHero(HBoxContainer parent, CharacterModel hero)
    {
        var button = new Button
        {
            Name = hero.Id.Entry,
            ToggleMode = true,
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            CustomMinimumSize = new Vector2(0, 233),
        };
        CompeteStyle.StyleInput(button, "263b45");
        button.AddThemeStyleboxOverride("pressed", CompeteStyle.Surface("4f5447", 11));
        button.AddThemeStyleboxOverride("hover_pressed", CompeteStyle.Surface("5c5c4d", 11));
        parent.AddChild(button);

        var contents = new VBoxContainer
        {
            AnchorRight = 1,
            AnchorBottom = 1,
            OffsetLeft = 8,
            OffsetRight = -8,
            OffsetTop = 8,
            OffsetBottom = -7,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        contents.AddThemeConstantOverride("separation", 5);
        button.AddChild(contents);
        contents.AddChild(new TextureRect
        {
            Texture = hero.CharacterSelectIcon,
            SizeFlagsVertical = Control.SizeFlags.ExpandFill,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCovered,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        });
        var accent = new ColorRect
        {
            Color = hero.NameColor,
            CustomMinimumSize = new Vector2(0, 4),
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        contents.AddChild(accent);
        var label = CompeteStyle.Label(CompeteStyle.HeroName(hero), 22, "e7efee");
        label.HorizontalAlignment = HorizontalAlignment.Center;
        label.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        contents.AddChild(label);
        button.Pressed += () => ChooseHero(hero);
        return new HeroTile(hero, button, accent);
    }
}
