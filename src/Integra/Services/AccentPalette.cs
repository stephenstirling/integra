namespace Integra.Services;

public readonly record struct Rgb(byte R, byte G, byte B)
{
    public static Rgb From(int hex) => new((byte)(hex >> 16), (byte)(hex >> 8), (byte)hex);

    public double Luminance
    {
        get
        {
            static double Linear(byte v) => v / 255.0 is var x && x <= 0.04045 ? x / 12.92 : Math.Pow((x + 0.055) / 1.055, 2.4);
            return 0.2126 * Linear(R) + 0.7152 * Linear(G) + 0.0722 * Linear(B);
        }
    }

    public static double Contrast(Rgb a, Rgb b)
    {
        double x = a.Luminance + 0.05, y = b.Luminance + 0.05;
        return x > y ? x / y : y / x;
    }

    public Rgb Toward(Rgb other, double part) =>
        new((byte)Math.Round(R + (other.R - R) * part), (byte)Math.Round(G + (other.G - G) * part), (byte)Math.Round(B + (other.B - B) * part));
}

/// <summary>
/// "Accent color": Integra's own blue, from its logo, or the Windows accent color, made readable in dark and light mode.
/// Green, amber and red are not part of it: they always mean a status.
/// </summary>
/// <param name="Fill">Behind the main button's text.</param>
/// <param name="OnFill">That text.</param>
/// <param name="Text">Links.</param>
/// <param name="Mark">Switches, progress, badges and the bar beside the selected app.</param>
public sealed record AccentPalette(Rgb Fill, Rgb OnFill, Rgb Text, Rgb Mark)
{
    public static readonly Rgb Blue = Rgb.From(0x3B6FE0);
    private static readonly Rgb White = new(255, 255, 255), Black = new(0, 0, 0);

    /// <summary>What it is seen on: the window, then its cards.</summary>
    public static Rgb[] Backgrounds(bool light) => light ? [Rgb.From(0xF3F3F3), White] : [Rgb.From(0x202020), Rgb.From(0x2D2D2D)];

    /// <param name="windows">The Windows accent color, or null for Integra's own.</param>
    public static AccentPalette For(Rgb? windows, bool light)
    {
        if (windows is not { } accent)
            return light ? new(Blue, White, Rgb.From(0x2F5FCB), Blue) : new(Blue, White, Rgb.From(0x8FB0FA), Rgb.From(0x5F8BF0));
        var on = Rgb.Contrast(accent, White) >= 4.5 ? White : Rgb.Contrast(accent, Black) >= 4.5 ? Black : White;
        return new(accent, on, Readable(accent, light, 4.5), Readable(accent, light, 3));
    }

    /// <summary>As much lighter (dark mode) or darker (light mode) as it takes to be seen on every background.</summary>
    private static Rgb Readable(Rgb color, bool light, double contrast)
    {
        for (var part = 0.0; ; part += 0.02)
        {
            var shade = color.Toward(light ? Black : White, Math.Min(1, part));
            if (part >= 1 || Backgrounds(light).All(b => Rgb.Contrast(shade, b) >= contrast)) return shade;
        }
    }
}
