using Godot;
using MegaCrit.Sts2.Core.Assets;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.CommonUi;

namespace IndependentRun;

internal sealed class CompeteEntryView
{
    internal Button Host { get; }
    internal Button Join { get; }
    internal Button Back { get; }
    internal Control Loading { get; }

    internal CompeteEntryView(Control page)
    {
        var composition = new VBoxContainer
        {
            Name = "CompeteEntry",
            AnchorLeft = 0.13f,
            AnchorRight = 0.87f,
            AnchorTop = 0.16f,
            AnchorBottom = 0.16f,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        composition.AddThemeConstantOverride("separation", 32);
        page.AddChild(composition);
        var title = CompeteStyle.Label(MainFile.ModeName, 61, "f5d28b");
        title.HorizontalAlignment = HorizontalAlignment.Center;
        composition.AddChild(title);

        var gallery = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        gallery.AddThemeConstantOverride("separation", 14);
        composition.AddChild(gallery);
        CharacterModel[] heroes = RaceRules.Heroes().Take(6).ToArray();
        for (int index = 0; index < heroes.Length; index++)
        {
            gallery.AddChild(Portrait(heroes[index], index));
        }

        var actions = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        actions.AddThemeConstantOverride("separation", 26);
        composition.AddChild(actions);
        Host = ActionButton("CompeteHost", MainFile.Text("Create", "创建"), primary: true);
        actions.AddChild(Host);
        Host.Owner = page;
        Host.UniqueNameInOwner = true;
        Join = ActionButton("CompeteJoin", MainFile.Text("Join", "加入"), primary: false);
        actions.AddChild(Join);
        Back = CompeteStyle.Button(MainFile.Text("Back", "返回"), "314451");
        Back.Name = "CompeteBack";
        Back.Position = new Vector2(32, 850);
        page.AddChild(Back);

        Loading = CompeteStyle.Label(MainFile.Text("Creating…", "创建中…"), 23, "b4ccd2");
        ((Label)Loading).HorizontalAlignment = HorizontalAlignment.Center;
        Loading.Hide();
        composition.AddChild(Loading);
    }

    private static Control Portrait(CharacterModel hero, int index)
    {
        var column = new VBoxContainer
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        column.AddThemeConstantOverride("separation", 0);
        var spacer = new Control
        {
            CustomMinimumSize = new Vector2(0, (int)(Math.Abs(index - 2.5f) * 20)),
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        column.AddChild(spacer);
        var tile = new PanelContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        tile.AddThemeStyleboxOverride("panel", CompeteStyle.Surface("253640", 13, 9));
        column.AddChild(tile);

        var content = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        content.AddThemeConstantOverride("separation", 10);
        tile.AddChild(content);
        var art = new TextureRect
        {
            Texture = hero.CharacterSelectIcon,
            CustomMinimumSize = new Vector2(0, 287 - spacer.CustomMinimumSize.Y),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCovered,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        content.AddChild(art);
        content.AddChild(new ColorRect
        {
            Color = hero.NameColor,
            CustomMinimumSize = new Vector2(0, 4),
            MouseFilter = Control.MouseFilterEnum.Ignore,
        });
        var name = CompeteStyle.Label(CompeteStyle.HeroName(hero), 24, "e4e9e8");
        name.HorizontalAlignment = HorizontalAlignment.Center;
        name.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
        content.AddChild(name);
        return column;
    }

    private static Button ActionButton(string name, string text, bool primary)
    {
        var portrait = PreloadManager.Cache.GetTexture2D(NSubmenuPortrait.GetIconPath(primary ? "host" : "join"));
        Vector2 size = portrait.GetSize();
        var button = new Button
        {
            Name = name,
            Text = text,
            CustomMinimumSize = new Vector2(440, 190),
            Icon = new AtlasTexture
            {
                Atlas = portrait,
                Region = new Rect2(size * new Vector2(0.03f, 0.08f), size * new Vector2(0.94f, 0.84f)),
                FilterClip = true,
            },
            ExpandIcon = true,
            IconAlignment = HorizontalAlignment.Left,
        };
        button.AddThemeFontSizeOverride("font_size", 42);
        button.AddThemeConstantOverride("icon_max_width", 232);
        button.AddThemeConstantOverride("h_separation", 24);
        Color textColor = new(primary ? "2e2017" : "e3f3f1");
        foreach (string state in new[] { "font_color", "font_hover_color", "font_pressed_color", "font_focus_color" })
        {
            button.AddThemeColorOverride(state, textColor);
        }
        button.AddThemeStyleboxOverride("normal", ActionSurface(
            primary ? "e5b76b" : "294852", primary ? "a36b35" : "426d77", 5));
        button.AddThemeStyleboxOverride("hover", ActionSurface(
            primary ? "f5cb83" : "345c64", primary ? "b88144" : "6b9e9e", 6));
        button.AddThemeStyleboxOverride("pressed", ActionSurface(
            primary ? "cd974f" : "203e48", primary ? "925b2c" : "355963", 2));

        var focus = CompeteStyle.Surface("ffffff00", 15);
        focus.BorderColor = new Color(primary ? "ffe0a5" : "a5d4cc");
        focus.SetBorderWidthAll(2);
        focus.SetExpandMarginAll(3);
        button.AddThemeStyleboxOverride("focus", focus);
        return button;
    }

    private static StyleBoxFlat ActionSurface(string fill, string edge, int shadowSize)
    {
        var style = CompeteStyle.Surface(fill, 15, 18);
        style.BorderColor = new Color(edge);
        style.SetBorderWidthAll(1);
        style.BorderWidthBottom = 4;
        style.ShadowColor = new Color("10151a99");
        style.ShadowSize = shadowSize;
        style.ShadowOffset = new Vector2(0, shadowSize);
        return style;
    }
}
