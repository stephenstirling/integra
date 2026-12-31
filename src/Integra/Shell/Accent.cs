using Integra.Models;
using Integra.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.UI;
using Windows.UI.ViewManagement;

namespace Integra.Shell;

/// <summary>Puts the chosen accent color into the brushes every page and dialog uses. High contrast keeps Windows' own colors.</summary>
internal static class Accent
{
    private static readonly string[] Fill = ["AccentFillColorDefaultBrush", "AccentFillColorSecondaryBrush", "AccentFillColorTertiaryBrush", "AccentFillColorSelectedTextBackgroundBrush"];
    private static readonly string[] OnFill = ["TextOnAccentFillColorPrimaryBrush", "TextOnAccentFillColorSecondaryBrush", "TextOnAccentFillColorSelectedTextBrush"];
    private static readonly string[] Text = ["AccentTextFillColorPrimaryBrush", "AccentTextFillColorSecondaryBrush", "AccentTextFillColorTertiaryBrush", "SystemFillColorAttentionBrush"];

    public static Rgb Windows => new UISettings().GetColorValue(UIColorType.Accent) is var c ? new(c.R, c.G, c.B) : default;

    public static void Apply(AccentChoice choice)
    {
        Rgb? windows = choice == AccentChoice.Windows ? Windows : null;
        var controls = Application.Current.Resources.MergedDictionaries[0];
        var own = Application.Current.Resources.MergedDictionaries[1]; // App.xaml: switches, progress and the selection bar
        foreach (var light in new[] { false, true })
        {
            var mode = light ? "Light" : "Default";
            if (!controls.ThemeDictionaries.TryGetValue(mode, out var found) || found is not ResourceDictionary themed) continue;
            var palette = AccentPalette.For(windows, light);
            Recolor(themed, Fill, palette.Fill);
            Recolor(themed, OnFill, palette.OnFill);
            Recolor(themed, Text, palette.Text);
            if (themed.TryGetValue("TextControlElevationBorderFocusedBrush", out var line) && line is GradientBrush gradient) gradient.GradientStops[0].Color = Color(palette.Mark);
            if (own.ThemeDictionaries.TryGetValue(mode, out var mine) && mine is ResourceDictionary marks) Recolor(marks, ["IntegraMarkBrush"], palette.Mark);
        }
    }

    private static void Recolor(ResourceDictionary themed, string[] keys, Rgb color)
    {
        foreach (var key in keys)
            if (themed.TryGetValue(key, out var brush) && brush is SolidColorBrush solid) solid.Color = Color(color);
    }

    private static Color Color(Rgb c) => global::Windows.UI.Color.FromArgb(255, c.R, c.G, c.B);
}
