using Integra.Services;
using Xunit;

namespace Integra.Tests;

/// <summary>Square corners, white corners and tiles, with made-up pictures only (docs/TRADEMARKS.md).</summary>
public class IconArtTests
{
    private const int N = 128;
    private static readonly (byte R, byte G, byte B) White = (255, 255, 255), Teal = (20, 150, 140), Black = (18, 18, 18);

    /// <summary>A picture drawn with soft edges: each pixel is the average of 16 points. Null is clear.</summary>
    private static byte[] Draw(Func<double, double, (byte R, byte G, byte B)?> at)
    {
        var px = new byte[N * N * 4];
        for (int y = 0; y < N; y++)
            for (int x = 0; x < N; x++)
            {
                double r = 0, g = 0, b = 0; int seen = 0;
                for (int s = 0; s < 16; s++)
                    if (at((x + (s % 4 + 0.5) / 4) / N, (y + (s / 4 + 0.5) / 4) / N) is { } c) { r += c.R; g += c.G; b += c.B; seen++; }
                if (seen == 0) continue;
                int i = (y * N + x) * 4;
                (px[i], px[i + 1], px[i + 2], px[i + 3]) = ((byte)(b / seen), (byte)(g / seen), (byte)(r / seen), (byte)(255 * seen / 16));
            }
        return px;
    }

    private static double FromMiddle(double x, double y) => Math.Sqrt((x - 0.5) * (x - 0.5) + (y - 0.5) * (y - 0.5));
    private static byte Alpha(byte[] px, int x, int y) => px[(y * N + x) * 4 + 3];

    [Theory]
    [InlineData(0.5)]    // a disc that touches the edges
    [InlineData(0.47)]   // and one with a little white all around
    public void White_corners_around_a_disc_disappear_completely(double radius)
    {
        var px = Draw((x, y) => FromMiddle(x, y) < 0.2 ? White : FromMiddle(x, y) < radius ? Teal : White);
        Assert.False(IconArt.TidyCorners(px, N, N));
        for (int y = 0; y < N; y++)
            for (int x = 0; x < N; x++)
            {
                double far = FromMiddle((x + 0.5) / N, (y + 0.5) / N);
                int i = (y * N + x) * 4;
                if (far > radius + 1.0 / N) Assert.Equal(0, px[i + 3]);
                // No pale line is left on the rim: whatever still shows there is the disc's own colour.
                else if (far > 0.3 && px[i + 3] > 0) Assert.InRange(px[i + 2], 0, 40);
                else if (far < 0.17) Assert.Equal((255, 255), (px[i], px[i + 3]));   // the white inside stays
            }
    }

    [Fact]
    public void A_square_picture_is_rounded_and_keeps_its_colours()
    {
        var px = Draw((x, _) => x < 0.5 ? Teal : Black);
        var before = (byte[])px.Clone();
        Assert.True(IconArt.TidyCorners(px, N, N));
        foreach (var (x, y) in new[] { (0, 0), (N - 1, 0), (0, N - 1), (N - 1, N - 1) }) Assert.Equal(0, Alpha(px, x, y));
        Assert.Equal(255, Alpha(px, N / 2, 0));
        Assert.Equal(255, Alpha(px, N / 2, N / 2));
        for (int i = 0; i < px.Length; i++) if (i % 4 != 3) Assert.Equal(before[i], px[i]);
    }

    [Fact]
    public void A_logo_on_a_white_square_keeps_its_square()
    {
        var px = Draw((x, y) => FromMiddle(x, y) < 0.25 ? Teal : White);
        Assert.True(IconArt.TidyCorners(px, N, N));
        Assert.Equal(0, Alpha(px, 0, 0));
        Assert.Equal(255, Alpha(px, N / 2, 2));
    }

    [Fact]
    public void A_picture_with_clear_corners_is_not_touched()
    {
        var px = Draw((x, y) => Math.Abs(x - 0.5) < y * 0.45 ? Teal : null);   // a cone
        var before = (byte[])px.Clone();
        Assert.False(IconArt.TidyCorners(px, N, N));
        Assert.Equal(before, px);
    }

    [Fact]
    public void A_dark_letter_with_a_thin_white_outline_gets_a_tile_on_dark()
    {
        static double V(double x, double y) => Math.Abs(Math.Abs(x - 0.5) - (0.9 - y) * 0.45);
        var px = Draw((x, y) => y is < 0.1 or > 0.9 || V(x, y) > 0.13 ? null : V(x, y) > 0.1 ? White : Black);
        Assert.True(IconArt.NeedsTile(px, N, N, dark: true));
    }

    [Fact]
    public void Plain_dark_and_plain_white_logos_get_a_tile_only_where_they_disappear()
    {
        var dark = Draw((x, y) => FromMiddle(x, y) < 0.45 ? Black : null);
        var white = Draw((x, y) => FromMiddle(x, y) < 0.45 ? White : null);
        Assert.True(IconArt.NeedsTile(dark, N, N, dark: true));
        Assert.False(IconArt.NeedsTile(dark, N, N, dark: false));
        Assert.False(IconArt.NeedsTile(white, N, N, dark: true));
        Assert.True(IconArt.NeedsTile(white, N, N, dark: false));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_coloured_logo_needs_no_tile_whatever_is_drawn_inside_it(bool dark)
    {
        var px = Draw((x, y) => FromMiddle(x, y) is var d && d < 0.15 ? Black : d < 0.3 ? White : d < 0.5 ? Teal : null);
        Assert.False(IconArt.NeedsTile(px, N, N, dark));
    }

    [Fact]
    public void The_largest_picture_in_a_program_icon_is_chosen()
    {
        // Entries of 14 bytes: width, height, colours, 0, planes, bits, length, id. A width of 0 is 256.
        static byte[] Entry(byte size, byte bits, byte id) => new byte[] { size, size, 0, 0, 1, 0, bits, 0, 0, 0, 0, 0, id, 0 };
        var group = new byte[] { 0, 0, 1, 0, 4, 0 }.Concat(Entry(32, 32, 1)).Concat(Entry(0, 8, 2)).Concat(Entry(0, 32, 3)).Concat(Entry(48, 32, 4)).ToArray();
        Assert.Equal((34, 256, (ushort)3), ProgramIcon.LargestInGroup(group));
        Assert.Null(ProgramIcon.LargestInGroup(new byte[] { 0, 0, 1, 0, 0, 0 }));
    }

    [Fact]
    public void A_program_icon_is_read_as_a_one_picture_icon_file()
    {
        // Windows' own explorer.exe stands in for an installed app: every Windows PC has it, and nothing is copied or run.
        var icon = ProgramIcon.Largest(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"));
        Assert.NotNull(icon);
        Assert.Equal(new byte[] { 0, 0, 1, 0, 1, 0 }, icon.Value.Ico[..6]);
        Assert.Equal(icon.Value.Ico.Length, 22 + BitConverter.ToInt32(icon.Value.Ico, 14));
        Assert.Null(ProgramIcon.Largest(Path.Combine(Path.GetTempPath(), "no-such-program.exe")));
    }
}
