using Microsoft.UI.Xaml.Media.Imaging;

namespace Integra.Shell;

/// <summary>
/// Pictures made for exactly the size they are drawn at, at the screen's own scale (40 is 40, 50 or 60 pixels at 100%,
/// 125% or 150%), from the large original. Without a size Windows shrinks the full picture on the fly, and an .ico
/// gives whichever small frame it finds first; both look blurry.
/// </summary>
internal static class SharpIcon
{
    /// <summary>An empty picture for that size; the size must be set before the source.</summary>
    public static BitmapImage At(int size) => new() { DecodePixelType = DecodePixelType.Logical, DecodePixelWidth = size };

    /// <summary>From a picture in memory.</summary>
    public static BitmapImage FromBytes(byte[] picture, int size)
    {
        var bitmap = At(size);
        _ = bitmap.SetSourceAsync(new MemoryStream(picture).AsRandomAccessStream());
        return bitmap;
    }

    public static BitmapImage? FromFile(string path, int size)
    {
        if (!File.Exists(path)) return null;
        try
        {
            var bitmap = At(size);
            bitmap.UriSource = new Uri(path);
            return bitmap;
        }
        catch { return null; }
    }
}
