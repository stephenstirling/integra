using Integra.Services;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.UI;

namespace Integra.Shell;

/// <summary>
/// Draws an app's picture at one size, made for the screen's scale. A logo that would disappear into the row gets a quiet
/// rounded tile behind it, in dark or light mode only as needed; the logo itself is never recoloured.
/// </summary>
public sealed partial class AppIcon : Grid
{
    /// <summary>On a tile the logo is drawn a little smaller, so the tile shows around it.</summary>
    private const double OnTile = 0.8;

    private static readonly SolidColorBrush TileDark = new(Color.FromArgb(0x60, 0xFF, 0xFF, 0xFF));
    private static readonly SolidColorBrush TileLight = new(Color.FromArgb(0x60, 0, 0, 0));

    private readonly Image _image = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    private (AppPicture?, double, bool)? _shown;

    public AppIcon()
    {
        Children.Add(_image);
        ActualThemeChanged += (_, _) => Draw();
        Loaded += (_, _) => Draw();
    }

    public static readonly DependencyProperty PictureProperty = DependencyProperty.Register(
        nameof(Picture), typeof(AppPicture), typeof(AppIcon), new PropertyMetadata(null, (d, _) => ((AppIcon)d).Draw()));
    public AppPicture? Picture { get => (AppPicture?)GetValue(PictureProperty); set => SetValue(PictureProperty, value); }

    public static readonly DependencyProperty SizeProperty = DependencyProperty.Register(
        nameof(Size), typeof(double), typeof(AppIcon), new PropertyMetadata(48d, (d, _) => ((AppIcon)d).Draw()));
    public double Size { get => (double)GetValue(SizeProperty); set => SetValue(SizeProperty, value); }

    private void Draw()
    {
        bool dark = ActualTheme == ElementTheme.Dark;
        bool tile = Picture is { } p && (dark ? p.TileOnDark : p.TileOnLight);
        Width = Height = Size;
        CornerRadius = new CornerRadius(Size * IconArt.Corner);
        Background = tile ? dark ? TileDark : TileLight : null;
        if (_shown == (Picture, Size, tile)) return;
        _shown = (Picture, Size, tile);

        int size = (int)Math.Round(tile ? Size * OnTile : Size);
        _image.Width = _image.Height = size;
        _image.Source = Picture switch
        {
            { Png: { } png } => SharpIcon.FromBytes(png, size),
            { File: { } file } => SharpIcon.FromFile(file, size),
            _ => null,
        };
    }
}
