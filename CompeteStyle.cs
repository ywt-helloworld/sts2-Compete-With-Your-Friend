using Godot;
using MegaCrit.Sts2.Core.Models;

namespace IndependentRun;

internal static class CompeteStyle
{
    internal static string HeroName(CharacterModel hero)
    {
        string officialName = hero.Title.GetFormattedText();
        string nickname = hero.Id.Entry switch
        {
            "IRONCLAD" => "战士",
            "SILENT" => "猎宝",
            "REGENT" => "储君",
            "NECROBINDER" => "骨妹",
            "DEFECT" => "鸡煲",
            "FOOL" => "奶龙",
            _ => officialName,
        };
        return MainFile.Text(officialName, nickname);
    }

    internal static StyleBoxFlat Surface(string color, int corner, int padding = 0)
    {
        var style = new StyleBoxFlat { BgColor = new Color(color) };
        style.SetCornerRadiusAll(corner);
        style.ContentMarginLeft = style.ContentMarginRight = padding;
        style.ContentMarginTop = style.ContentMarginBottom = padding;
        return style;
    }

    internal static Label Label(string text, int size, string color)
    {
        var label = new Label { Text = text, MouseFilter = Control.MouseFilterEnum.Ignore };
        label.AddThemeFontSizeOverride("font_size", size);
        label.AddThemeColorOverride("font_color", new Color(color));
        return label;
    }

    internal static Button Button(string text, string color)
    {
        var button = new Button { Text = text, CustomMinimumSize = new Vector2(170, 54) };
        button.AddThemeFontSizeOverride("font_size", 26);
        StyleInput(button, color);
        return button;
    }

    internal static void StyleInput(Control control, string color)
    {
        control.AddThemeStyleboxOverride("normal", Surface(color, 10, 12));
        control.AddThemeStyleboxOverride("hover", Surface("47757f", 10, 12));
        control.AddThemeStyleboxOverride("pressed", Surface("28505b", 10, 12));
        control.AddThemeStyleboxOverride("disabled", Surface("263943", 10, 12));
        control.AddThemeStyleboxOverride("read_only", Surface("263943", 10, 12));
        var focus = Surface("ffffff00", 10);
        focus.BorderColor = new Color("e4bb70");
        focus.SetBorderWidthAll(2);
        control.AddThemeStyleboxOverride("focus", focus);
    }
}
