using Integra.Services;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace Integra.Shell;

/// <summary>An app's picture at full size, and whether it needs a tile behind it to be seen in dark or light mode.</summary>
public sealed class AppPicture
{
    /// <summary>A picture file shown as it is.</summary>
    public string? File { get; private init; }
    /// <summary>A tidied picture, as a PNG in memory. It is never written to disk.</summary>
    public byte[]? Png { get; private init; }
    public bool TileOnDark { get; private init; }
    public bool TileOnLight { get; private init; }

    public static AppPicture FromFile(string path) => new() { File = path };

    /// <summary>
    /// A third-party app's picture: its logo file, or its installed program's own icon when there is no logo file or the
    /// program's is sharper than a file under 256 pixels. Null when neither can be read.
    /// </summary>
    public static async Task<AppPicture?> ThirdPartyAsync(string? logoFile, string? exe)
    {
        try
        {
            var logo = logoFile is null ? null : await DecodeAsync(await System.IO.File.ReadAllBytesAsync(logoFile).ConfigureAwait(false)).ConfigureAwait(false);
            if ((logo is null || logo.Value.W < 256) && exe is not null && ProgramIcon.Largest(exe) is { } own && (logo is null || own.Size > logo.Value.W))
                logo = await DecodeAsync(own.Ico).ConfigureAwait(false) ?? logo;
            if (logo is not { } art) return null;

            bool square = IconArt.TidyCorners(art.Px, art.W, art.H);
            using var stream = new InMemoryRandomAccessStream();
            var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, stream).AsTask().ConfigureAwait(false);
            encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Straight, (uint)art.W, (uint)art.H, 96, 96, art.Px);
            await encoder.FlushAsync().AsTask().ConfigureAwait(false);
            var png = new byte[stream.Size];
            stream.Seek(0);
            await stream.AsStreamForRead().ReadExactlyAsync(png).ConfigureAwait(false);
            return new AppPicture
            {
                Png = png,
                TileOnDark = !square && IconArt.NeedsTile(art.Px, art.W, art.H, dark: true),
                TileOnLight = !square && IconArt.NeedsTile(art.Px, art.W, art.H, dark: false),
            };
        }
        catch { return null; } // the neutral icon stays
    }

    private static async Task<(byte[] Px, int W, int H)?> DecodeAsync(byte[] file)
    {
        try
        {
            using var stream = new MemoryStream(file).AsRandomAccessStream();
            var decoder = await BitmapDecoder.CreateAsync(stream).AsTask().ConfigureAwait(false);
            var pixels = await decoder.GetPixelDataAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Straight, new BitmapTransform(),
                ExifOrientationMode.IgnoreExifOrientation, ColorManagementMode.DoNotColorManage).AsTask().ConfigureAwait(false);
            return (pixels.DetachPixelData(), (int)decoder.PixelWidth, (int)decoder.PixelHeight);
        }
        catch { return null; }
    }
}
