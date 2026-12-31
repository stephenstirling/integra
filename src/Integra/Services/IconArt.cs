namespace Integra.Services;

/// <summary>
/// Tidies a third-party app's picture so it sits well in a row. Pixels are blue, green, red, alpha (not premultiplied).
/// Only the corners of a square picture change; the logo and its colours stay as their owner made them.
/// </summary>
public static class IconArt
{
    /// <summary>The corner radius of square pictures and of the tile, as a part of the width.</summary>
    public const double Corner = 0.22;

    /// <summary>About the colours of a row in dark and light mode.</summary>
    private const byte DarkRow = 36, LightRow = 243;

    /// <summary>
    /// Rounds a square picture's corners and cuts away white ones. A picture with clear corners isn't touched.
    /// True when it is a full square, which shows as a shape of its own and needs no tile.
    /// </summary>
    public static bool TidyCorners(byte[] px, int w, int h)
    {
        int[] corners = { 0, w - 1, (h - 1) * w, h * w - 1 };
        if (corners.Count(c => px[c * 4 + 3] > 200) < 3) return false;
        if (corners.All(c => IsWhite(px, c)) && WhiteFromCorners(px, w, h, corners) is { } white)
        {
            CutAway(px, w, h, white);
            return false;
        }
        Round(px, w, h);
        return true;
    }

    /// <summary>
    /// True when a good part of the logo's rim would disappear into a row of that mode. What's further in doesn't count:
    /// a white face on a blue disc is easy to see on white.
    /// </summary>
    public static bool NeedsTile(byte[] px, int w, int h, bool dark)
    {
        const int n = 64, rim = 5;
        var seen = new bool[n, n];
        var light = new double[n, n];
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                double a = 0, sum = 0; int count = 0;
                for (int sy = y * h / n; sy < Math.Max((y + 1) * h / n, y * h / n + 1); sy++)
                    for (int sx = x * w / n; sx < Math.Max((x + 1) * w / n, x * w / n + 1); sx++, count++)
                    {
                        int i = (sy * w + sx) * 4;
                        a += px[i + 3];
                        sum += px[i + 3] * Luminance(px[i + 2], px[i + 1], px[i]);
                    }
                seen[x, y] = a / count > 128;
                light[x, y] = a > 0 ? sum / a : 0;
            }
        double row = Luminance(dark ? DarkRow : LightRow, dark ? DarkRow : LightRow, dark ? DarkRow : LightRow);
        int inRim = 0, lost = 0;
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                if (!seen[x, y] || !NearClear(x, y)) continue;
                inRim++;
                double l = light[x, y];
                if ((Math.Max(l, row) + 0.05) / (Math.Min(l, row) + 0.05) < 1.35) lost++;
            }
        return inRim > 0 && lost > inRim * 0.09;

        bool NearClear(int cx, int cy)
        {
            for (int y = cy - rim; y <= cy + rim; y++)
                for (int x = cx - rim; x <= cx + rim; x++)
                    if (x < 0 || y < 0 || x >= n || y >= n || !seen[x, y]) return true;
            return false;
        }
    }

    private static double Luminance(byte r, byte g, byte b)
    {
        static double Linear(byte v) { double c = v / 255.0; return c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4); }
        return 0.2126 * Linear(r) + 0.7152 * Linear(g) + 0.0722 * Linear(b);
    }

    private static bool IsWhite(byte[] px, int p) =>
        px[p * 4 + 3] > 200 && Math.Min(px[p * 4], Math.Min(px[p * 4 + 1], px[p * 4 + 2])) >= 235;

    /// <summary>
    /// The white joined to the corners, or null when it's so much that the picture is a logo on a white square: that
    /// square belongs to the logo and is only rounded.
    /// </summary>
    private static bool[]? WhiteFromCorners(byte[] px, int w, int h, int[] corners)
    {
        var white = new bool[w * h];
        var todo = new Stack<int>(corners);
        int count = 0;
        while (todo.TryPop(out int p))
        {
            if (white[p] || !IsWhite(px, p)) continue;
            white[p] = true;
            count++;
            int x = p % w;
            if (x > 0) todo.Push(p - 1);
            if (x < w - 1) todo.Push(p + 1);
            if (p >= w) todo.Push(p - w);
            if (p < w * (h - 1)) todo.Push(p + w);
        }
        return count <= w * h * 0.35 ? white : null;
    }

    /// <summary>Clears the white, and takes the white out of the soft edge beside it so that no pale line is left.</summary>
    private static void CutAway(byte[] px, int w, int h, bool[] white)
    {
        const int soft = 3, reach = 7;
        var before = (byte[])px.Clone();
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int i = (y * w + x) * 4;
                if (white[y * w + x]) { px[i + 3] = 0; continue; }
                if (!Soft(x, y)) continue;
                // The logo's own colour here: the nearest pixel clear of the soft edge.
                int own = -1, nearest = int.MaxValue;
                for (int ny = Math.Max(0, y - reach); ny <= Math.Min(h - 1, y + reach); ny++)
                    for (int nx = Math.Max(0, x - reach); nx <= Math.Min(w - 1, x + reach); nx++)
                    {
                        int d = (nx - x) * (nx - x) + (ny - y) * (ny - y);
                        if (d < nearest && !Soft(nx, ny)) { nearest = d; own = (ny * w + nx) * 4; }
                    }
                if (own < 0) continue;
                int c = Enumerable.Range(0, 3).MinBy(k => before[own + k]);   // the channel furthest from white
                double room = 255 - before[own + c];
                if (room < 40) continue;                                      // a white logo: nothing to tell apart
                double part = Math.Clamp((255 - before[i + c]) / room, 0, 1);
                if (part > 0.95) continue;
                for (int k = 0; k < 3; k++) px[i + k] = before[own + k];
                px[i + 3] = (byte)Math.Round(before[i + 3] * part);
            }

        // Where a curve touches the picture's edge, its last pixels are a little white with no white beside them.
        bool Soft(int cx, int cy) => cx == 0 || cy == 0 || cx == w - 1 || cy == h - 1 || WhiteWithin(cx, cy, soft);

        bool WhiteWithin(int cx, int cy, int r)
        {
            for (int y = Math.Max(0, cy - r); y <= Math.Min(h - 1, cy + r); y++)
                for (int x = Math.Max(0, cx - r); x <= Math.Min(w - 1, cx + r); x++)
                    if (white[y * w + x]) return true;
            return false;
        }
    }

    private static void Round(byte[] px, int w, int h)
    {
        double r = Math.Min(w, h) * Corner;
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                double dx = Math.Max(0, Math.Max(r - (x + 0.5), x + 0.5 - (w - r)));
                double dy = Math.Max(0, Math.Max(r - (y + 0.5), y + 0.5 - (h - r)));
                if (dx == 0 || dy == 0) continue;
                double cover = Math.Clamp(r + 0.5 - Math.Sqrt(dx * dx + dy * dy), 0, 1);
                int a = (y * w + x) * 4 + 3;
                px[a] = (byte)Math.Round(px[a] * cover);
            }
    }
}
