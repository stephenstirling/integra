using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using Integra.Models;
using Integra.Services;
using Integra.ViewModels;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Color = Windows.UI.Color;

/// <summary>
/// Runs inside the real Integra.exe: fills it with made-up releases, switches Windows through its four contrast themes and
/// measures every text on every page. It changes the colors of the whole PC, so it does that only on a GitHub build machine;
/// anywhere else it is a dry run in the colors that are there. Nothing is installed and nothing is downloaded.
/// </summary>
internal static class StartupHook
{
    public static readonly string Out = Environment.GetEnvironmentVariable("INTEGRA_CONTRAST_OUT");
    public static readonly bool Real = Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true";

    public static void Say(string line) => File.AppendAllText(Path.Combine(Out, "log.txt"), line + "\n");

    [DllImport("advapi32")] private static extern int RegOverridePredefKey(IntPtr key, IntPtr to);

    public static void Initialize()
    {
        if (Out is null || Path.GetFileName(Environment.ProcessPath) != "Integra.exe") return;
        var data = Directory.CreateDirectory(Path.Combine(Out, "data")).FullName;
        File.WriteAllText(Path.Combine(data, "settings.json"), """{"AutoUpdate":false,"AutoUpdateIntegra":false,"AutoUpdateDefaultApplied":true,"StartupDefaultApplied":true}""");
        if (!Real)
        {
            // On somebody's own PC, Integra's registry entries must not be touched.
            var scratch = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(@"Software\IntegraContrastDryRun");
            if (RegOverridePredefKey(unchecked((IntPtr)(int)0x80000001), scratch.Handle.DangerousGetHandle()) != 0) Environment.Exit(1);
        }
        typeof(AppPaths).GetProperty("Root").SetValue(null, data);
        StartupDiagnostics.Initialize(Path.Combine(Out, "applog"));
        var ui = new Thread(() =>
        {
            try
            {
                WinRT.ComWrappersSupport.InitializeComWrappers();
                Application.Start(start =>
                {
                    SynchronizationContext.SetSynchronizationContext(new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread()));
                    new ContrastApp();
                });
            }
            catch (Exception ex) { Say("FAIL " + ex); }
        });
        ui.SetApartmentState(ApartmentState.STA);
        ui.Start();
        ui.Join();
        Environment.Exit(0);
    }
}

internal sealed class ContrastApp : Integra.App
{
    private const BindingFlags Any = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance;
    private static void Say(string line) => StartupHook.Say(line);
    private static object Field(object o, string name) => o.GetType().GetField(name, Any).GetValue(o);
    private static void Call(object o, string name) => o.GetType().GetMethod(name, Any, []).Invoke(o, null);

    private Integra.MainWindow _window;
    private Grid _root;
    private NavigationView _nav;
    private IntPtr _handle;
    private ContrastTheme _theme;

    protected override async void OnLaunched(LaunchActivatedEventArgs args)
    {
        try
        {
            UnhandledException += (_, e) => { Say("FAIL " + e.Exception); e.Handled = true; };
            var suite = Suite;
            suite.Settings.Current.CustomApps = null; // ends the start-up work at once: nothing is looked for on this PC or on GitHub
            _window = new Integra.MainWindow();
            typeof(Integra.App).GetProperty("MainWindow").SetValue(null, _window);
            await Task.Delay(500);
            suite.Settings.Current.CustomApps = new();
            FillWithSamples(suite);
            _root = (Grid)Field(_window, "RootGrid");
            _nav = (NavigationView)Field(_window, "Nav");
            _handle = (IntPtr)_window.AppWindow.Id.Value;
            _window.AppWindow.MoveAndResize(new(0, 0, 1180, 760));
            _window.Activate();
            await Task.Delay(700);

            Say($"text boxes: app={Current.HighContrastAdjustment}, window={_root.HighContrastAdjustment}, texts={string.Join("/", All(_root).OfType<TextBlock>().Select(t => t.HighContrastAdjustment).Distinct())}");
            if (!StartupHook.Real) await EveryPage("dry");
            else
                foreach (var theme in ContrastTheme.All)
                {
                    _theme = theme;
                    theme.TurnOn(); // while Integra is open, as a person would
                    await Task.Delay(1500);
                    Say($"theme {theme.Name}: on={new Windows.UI.ViewManagement.AccessibilitySettings().HighContrast} highlight={ContrastTheme.Now(13)}");
                    Theme(ThemeChoice.System);
                    await EveryPage(theme.Name);
                    // Integra's own Dark or Light switch must not get in the way.
                    foreach (var own in new[] { ThemeChoice.Dark, ThemeChoice.Light }) { Theme(own); await Task.Delay(300); await AppsAndUpdates($"{theme.Name}-{own}"); }
                }
            Say("done");
        }
        catch (Exception ex) { Say("FAIL " + ex); }
        finally { if (StartupHook.Real) ContrastTheme.TurnOff(); }
        Environment.Exit(0);
    }

    private static void Theme(ThemeChoice choice) => Suite.Settings.Update(s => s.Theme = choice);

    private static void FillWithSamples(SuiteManager suite)
    {
        var now = DateTimeOffset.UtcNow;
        var apps = JsonFile.Load(Path.Combine(AppPaths.AssetsDir, "catalog.json"), () => new List<CatalogEntry>()).Where(c => !c.IsThirdParty).ToList();
        apps.Add(new CatalogEntry { Id = "sampleplayer", Name = "Sample Player", Description = "Plays music and video", Owner = "example", Repo = "player", Source = "thirdParty", Publisher = "Example Media", License = "MIT", WingetId = "Example.Player", Order = 90 });
        var items = (System.Collections.IList)Field(suite, "_allItems");
        foreach (var entry in apps.OrderBy(c => c.IsThirdParty).ThenBy(c => c.Order))
        {
            var (have, latest) = entry.Id switch { "porta" => ("1.0.0", "1.1.0"), "capta" => ("1.1.0", "1.1.0"), "arca" => (null, "1.0.0"), _ => ("1.0.0", "1.2.0") };
            var item = new AppItem(entry)
            {
                Latest = new() { Tag = "v" + latest, Version = latest, HtmlUrl = "https://github.com/example/app/releases", Body = "## New\n- The menu opens faster.\n- See [the guide](https://example.com)." },
                Check = CheckState.Ok,
            };
            if (have is not null) item.Record = new() { Id = entry.Id, Version = have, Kind = InstallKind.Portable, Path = $@"C:\Sample\{entry.Id}\{entry.Id}.exe", ExeName = entry.Id + ".exe", InstalledAt = now.AddHours(-4), Origin = entry.IsThirdParty ? "detected" : "" };
            if (entry.Id == "scripta") typeof(AppItem).GetField("_actionError", Any).SetValue(item, "The download stopped. Try again.");
            items.Add(item);
        }
        Call(suite, "RefillApps");
        suite.GetType().GetField("_ui", Any)?.SetValue(suite, DispatcherQueue.GetForCurrentThread());
        suite.Activity.Add(new ActivityEntry { When = now, AppId = "porta", AppName = "Porta", Kind = ActivityKind.Updated, From = "0.9.0", To = "1.0.0" });
        suite.Activity.Add(new ActivityEntry { When = now, AppId = "scripta", AppName = "Scripta", Kind = ActivityKind.Updated, Error = "The download stopped." });
        foreach (var refresh in new[] { "RebuildActivity", "RebuildUpdatable", "Notify" }) Call(suite, refresh);
    }

    // ----- pages -----

    private async Task EveryPage(string theme)
    {
        await AppsAndUpdates(theme);
        foreach (var id in new[] { "arca", "capta", "scripta", "sampleplayer" }) { await Pick(id); await Measure($"{theme}-apps-{id}"); }

        await Pick("porta");
        var other = new Window(); // Integra's title is drawn differently while another window is in front
        other.Activate();
        await Task.Delay(400);
        await Measure($"{theme}-apps-behind");
        other.Close();
        _window.Activate();

        _nav.SelectedItem = _nav.SettingsItem;
        await Task.Delay(500);
        var page = ((Frame)Field(_window, "ContentFrame")).Content;
        var sections = (ListView)Field(page, "Sections");
        for (int i = 0; i < sections.Items.Count; i++) { sections.SelectedIndex = i; await Task.Delay(250); await Measure($"{theme}-settings{i}"); }
    }

    private async Task AppsAndUpdates(string theme)
    {
        _nav.SelectedItem = Field(_window, "UpdatesItem");
        await Task.Delay(500);
        await Measure($"{theme}-updates");
        await Hover(Rows().FirstOrDefault(), $"{theme}-updates-hover");
        _nav.SelectedItem = Field(_window, "AppsItem");
        await Task.Delay(500);
        await Pick("porta");
        await Measure($"{theme}-apps-porta");
        await Hover(Rows().FirstOrDefault(r => r.Content is AppItem { Id: "scripta" }), $"{theme}-apps-hover");
    }

    private async Task Pick(string id)
    {
        foreach (var list in All(_root).OfType<ListView>().ToList())
            if (list.Items.OfType<AppItem>().FirstOrDefault(a => a.Id == id) is { } item) { list.SelectedItem = item; list.ScrollIntoView(item); }
        await Task.Delay(400);
    }

    private IEnumerable<ListViewItem> Rows() => All(_root).OfType<ListViewItem>().Where(r => r.Content is AppItem && r.ActualHeight > 0);

    /// <summary>With the real mouse, on the build machine only.</summary>
    private async Task Hover(ListViewItem row, string name)
    {
        if (!StartupHook.Real) return;
        if (row is null) { Say($"FAIL {name}: no row"); return; }
        var at = row.TransformToVisual(_root).TransformPoint(new(row.ActualWidth / 2, 8));
        var origin = new Native.Point();
        Native.ClientToScreen(_handle, ref origin);
        Native.SetCursorPos(origin.X + (int)at.X, origin.Y + (int)at.Y);
        for (int i = 0; i < 4; i++) { Native.mouse_event(1, i % 2 == 0 ? 3 : -3, 0, 0, 0); await Task.Delay(100); }
        await Measure(name);
        Native.SetCursorPos(origin.X + 600, origin.Y + 6);
        Native.mouse_event(1, 2, 0, 0, 0);
        await Task.Delay(200);
    }

    // ----- measuring -----

    private static IEnumerable<DependencyObject> All(DependencyObject o)
    {
        yield return o;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++)
            foreach (var child in All(VisualTreeHelper.GetChild(o, i))) yield return child;
    }

    private static double Light(Color c)
    {
        static double Part(byte b) { var v = b / 255.0; return v <= .03928 ? v / 12.92 : Math.Pow((v + .055) / 1.055, 2.4); }
        return .2126 * Part(c.R) + .7152 * Part(c.G) + .0722 * Part(c.B);
    }
    private static double Ratio(Color a, Color b) { double x = Light(a), y = Light(b); return (Math.Max(x, y) + .05) / (Math.Min(x, y) + .05); }
    private static Color Pixel(int argb) => Color.FromArgb(255, (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb);
    private static Color Over(Color top, double opacity, Color under)
    {
        var a = top.A / 255.0 * opacity;
        byte Mix(byte t, byte u) => (byte)Math.Round(t * a + u * (1 - a));
        return Color.FromArgb(255, Mix(top.R, under.R), Mix(top.G, under.G), Mix(top.B, under.B));
    }

    /// <summary>
    /// The background is the commonest color behind each text in the picture of the window. The text must reach 4.5:1 on it by
    /// its own color, and the strongest pixel of its letters 3:1, so that text that isn't drawn at all is noticed too (small
    /// letters are softened at the edges, so their pixels stay below the color itself).
    /// </summary>
    private async Task Measure(string name)
    {
        // Pages and buttons fade in; what counts is how they look once they stand still.
        var (seen, bad) = await MeasureOnce(name);
        for (int again = 0; again < 2 && bad.Count > 0; again++) { await Task.Delay(600); (seen, bad) = await MeasureOnce(name); }
        Say($"{name}: {seen} texts, {bad.Count} hard to read");
        foreach (var line in bad) Say($"BAD {name} {line}");
    }

    private async Task<(int, List<string>)> MeasureOnce(string name)
    {
        _root.UpdateLayout();
        await Task.Delay(150);
        var (pixels, width, height) = await Picture(name);
        int seen = 0;
        var bad = new List<string>();
        if (_theme is not null)
        {
            // The picture must really be in this theme: the page in its window color and, on Apps, the selected row filled with its highlight color.
            var all = new Dictionary<int, int>();
            for (int i = 0; i < pixels.Length; i += 4) { int c = BitConverter.ToInt32(pixels, i) & 0xFFFFFF; all[c] = all.GetValueOrDefault(c) + 1; }
            if (all.MaxBy(c => c.Value).Key != _theme.Window) bad.Add($"the page is {Pixel(all.MaxBy(c => c.Value).Key)}, not {_theme.Name}'s window color");
            if (name.Contains("-apps") && all.GetValueOrDefault(_theme.Highlight) < 5000) bad.Add($"the selected row isn't filled with {_theme.Name}'s highlight color");
        }
        foreach (var text in All(_root).OfType<FrameworkElement>().Where(t => t is TextBlock or RichTextBlock).ToList())
        {
            var (words, inks) = text is TextBlock block ? (block.Text, new[] { block.Foreground }) : Rich((RichTextBlock)text);
            if (words.Trim().Length == 0 || text.ActualWidth <= 0 || text.Name == "IconBackground") continue; // that one is the round shape behind an InfoBar's sign
            double opacity = 1;
            bool shown = true, enabled = true;
            var box = text.TransformToVisual(_root).TransformBounds(new(0, 0, text.ActualWidth, text.ActualHeight));
            for (DependencyObject p = text; p is not null; p = VisualTreeHelper.GetParent(p))
            {
                if (p is Control { IsEnabled: false }) enabled = false;
                if (p is not FrameworkElement u) continue;
                shown &= u.Visibility == Visibility.Visible;
                opacity *= u.Opacity;
                if (u is ScrollContentPresenter && !ReferenceEquals(u, text)) box.Intersect(u.TransformToVisual(_root).TransformBounds(new(0, 0, u.ActualWidth, u.ActualHeight)));
                if (box.IsEmpty) break;
            }
            if (!shown || opacity == 0 || box.IsEmpty) continue;
            double scale = _root.XamlRoot.RasterizationScale;
            int x0 = Math.Max(0, (int)(box.Left * scale)), x1 = Math.Min(width, (int)(box.Right * scale)), y0 = Math.Max(0, (int)(box.Top * scale)), y1 = Math.Min(height, (int)(box.Bottom * scale));
            if (x1 - x0 < 4 || y1 - y0 < 8) continue;
            var count = new Dictionary<int, int>();
            for (int y = y0; y < y1; y++)
                for (int x = x0; x < x1; x++) { int c = BitConverter.ToInt32(pixels, (y * width + x) * 4) & 0xFFFFFF; count[c] = count.GetValueOrDefault(c) + 1; }
            var back = Pixel(count.MaxBy(c => c.Value).Key);
            // An InfoBar draws its sign on top of a round one, which fills only part of the space.
            if (text.Name == "StandardIcon" && VisualTreeHelper.GetParent(text) is Panel sign && sign.Children.OfType<TextBlock>().FirstOrDefault(c => c.Name == "IconBackground") is { Foreground: SolidColorBrush disc }) back = disc.Color;
            seen++;
            var drawn = count.Keys.Max(c => Ratio(Pixel(c), back));
            var label = $"'{words.ReplaceLineEndings(" ")[..Math.Min(40, words.Length)]}'{(enabled ? "" : " (disabled)")} on {back}";
            foreach (var ink in inks.OfType<SolidColorBrush>().Select(b => Over(b.Color, opacity * b.Opacity, back)).Distinct())
                if (Ratio(ink, back) < 4.5) bad.Add($"{label}: {ink} is {Ratio(ink, back):0.00}:1");
            if (drawn < 3) bad.Add($"{label}: drawn at only {drawn:0.00}:1");
        }
        return (seen, bad);
    }

    private static (string, Brush[]) Rich(RichTextBlock text)
    {
        var inlines = text.Blocks.OfType<Paragraph>().SelectMany(p => Flat(p.Inlines)).ToList();
        return (string.Concat(inlines.OfType<Run>().Select(r => r.Text)), [text.Foreground, .. inlines.Select(i => i.Foreground)]);
        static IEnumerable<Inline> Flat(IEnumerable<Inline> list) => list.SelectMany(i => i is Span s ? Flat(s.Inlines).Prepend(i) : [i]);
    }

    /// <summary>The window as Windows shows it, from its top left corner. In a dry run, which may be on a desktop nobody sees, as Integra draws it.</summary>
    private async Task<(byte[], int, int)> Picture(string name)
    {
        byte[] pixels;
        int width, height;
        if (StartupHook.Real)
        {
            Native.GetWindowRect(_handle, out var r);
            Native.GetClientRect(_handle, out var inside);
            var origin = new Native.Point();
            Native.ClientToScreen(_handle, ref origin);
            (width, height) = (r.Right - r.Left, r.Bottom - r.Top);
            var screen = Native.GetDC(0);
            var dc = Native.CreateCompatibleDC(screen);
            var header = new Native.BitmapHeader { Size = 40, Width = width, Height = -height, Planes = 1, Bits = 32 };
            var bitmap = Native.CreateDIBSection(dc, ref header, 0, out var bits, 0, 0);
            var old = Native.SelectObject(dc, bitmap);
            if (!Native.PrintWindow(_handle, dc, 2)) Say($"FAIL {name}: no picture");
            var whole = new byte[width * height * 4];
            Marshal.Copy(bits, whole, 0, whole.Length);
            Native.SelectObject(dc, old);
            Native.DeleteObject(bitmap);
            Native.DeleteDC(dc);
            Native.ReleaseDC(0, screen);
            int left = origin.X - r.Left, top = origin.Y - r.Top, stride = width * 4;
            (width, height) = (inside.Right, inside.Bottom);
            pixels = new byte[width * height * 4];
            for (int y = 0; y < height; y++) Array.Copy(whole, (y + top) * stride + left * 4, pixels, y * width * 4, width * 4);
        }
        else
        {
            var shot = new RenderTargetBitmap();
            await shot.RenderAsync(_root);
            pixels = (await shot.GetPixelsAsync()).ToArray();
            (width, height) = (shot.PixelWidth, shot.PixelHeight);
        }
        for (int i = 3; i < pixels.Length; i += 4) pixels[i] = 255;
        using var file = File.Create(Path.Combine(StartupHook.Out, name + ".png"));
        var encoder = await Windows.Graphics.Imaging.BitmapEncoder.CreateAsync(Windows.Graphics.Imaging.BitmapEncoder.PngEncoderId, file.AsRandomAccessStream());
        encoder.SetPixelData(Windows.Graphics.Imaging.BitmapPixelFormat.Bgra8, Windows.Graphics.Imaging.BitmapAlphaMode.Ignore, (uint)width, (uint)height, 96, 96, pixels);
        await encoder.FlushAsync();
        return (pixels, width, height);
    }
}

/// <summary>Windows 11's four contrast themes, with the colors from its own .theme files.</summary>
internal sealed record ContrastTheme(string Name, int Window, int WindowText, int ButtonFace, int ButtonText, int Highlight, int HighlightText, int GrayText, int Hotlight)
{
    public static readonly ContrastTheme[] All =
    [
        new("Aquatic", 0x202020, 0xFFFFFF, 0x202020, 0xFFFFFF, 0x8EE3F0, 0x263B50, 0xA6A6A6, 0x75E9FC),
        new("Desert", 0xFFFAEF, 0x3D3D3D, 0xFFFAEF, 0x202020, 0x903909, 0xFFF5E3, 0x676767, 0x1C5E75),
        new("Dusk", 0x2D3236, 0xFFFFFF, 0x2D3236, 0xB6F6F0, 0xA1BFDE, 0x212D3B, 0xA6A6A6, 0x70EBDE),
        new("NightSky", 0x000000, 0xFFFFFF, 0x000000, 0xFFEE32, 0xD6B4FD, 0x2B2B2B, 0xA6A6A6, 0x8080FF),
    ];

    private static int Swap(int rgb) => (rgb & 0xFF) << 16 | rgb & 0xFF00 | rgb >> 16;
    public static string Now(int index) => $"#{Swap(Native.GetSysColor(index)):X6}";

    public void TurnOn()
    {
        Switch(on: true);
        Thread.Sleep(1000); // Windows first puts its own colors in
        int[] which = [5, 8, 15, 18, 13, 14, 17, 26, 1], colors = [Window, WindowText, ButtonFace, ButtonText, Highlight, HighlightText, GrayText, Hotlight, Window];
        if (!Native.SetSysColors(which.Length, which, colors.Select(Swap).ToArray())) StartupHook.Say("FAIL the colors weren't taken");
        foreach (var message in new[] { 0x15, 0x1A, 0x31A }) Native.SendMessageTimeout(0xFFFF, message, 0, 0, 2, 2000, out _); // colors, settings and theme changed, to every window
    }

    public static void TurnOff() => Switch(on: false);

    private static void Switch(bool on)
    {
        var contrast = new Native.HighContrast { Size = Marshal.SizeOf<Native.HighContrast>(), Flags = on ? 1 : 0 };
        if (!Native.SystemParametersInfo(0x43, contrast.Size, ref contrast, 3)) StartupHook.Say($"FAIL high contrast {(on ? "on" : "off")}: {Marshal.GetLastWin32Error()}");
    }
}

internal static class Native
{
    [StructLayout(LayoutKind.Sequential)] public struct Point { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] public struct Rect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] public struct HighContrast { public int Size, Flags; public IntPtr Scheme; }
    [StructLayout(LayoutKind.Sequential)] public struct BitmapHeader { public int Size, Width, Height; public short Planes, Bits; public int Compression, ImageSize, PerMeterX, PerMeterY, Used, Important; }

    [DllImport("user32", EntryPoint = "SystemParametersInfoW", SetLastError = true)] public static extern bool SystemParametersInfo(int action, int size, ref HighContrast value, int save);
    [DllImport("user32")] public static extern bool SetSysColors(int count, int[] which, int[] colors);
    [DllImport("user32")] public static extern int GetSysColor(int index);
    [DllImport("user32", EntryPoint = "SendMessageTimeoutW")] public static extern IntPtr SendMessageTimeout(IntPtr window, int message, IntPtr w, IntPtr l, int flags, int wait, out IntPtr result);
    [DllImport("user32")] public static extern bool SetCursorPos(int x, int y);
    [DllImport("user32")] public static extern void mouse_event(int flags, int x, int y, int data, IntPtr extra);
    [DllImport("user32")] public static extern bool ClientToScreen(IntPtr window, ref Point point);
    [DllImport("user32")] public static extern bool GetWindowRect(IntPtr window, out Rect rect);
    [DllImport("user32")] public static extern bool GetClientRect(IntPtr window, out Rect rect);
    [DllImport("user32")] public static extern bool PrintWindow(IntPtr window, IntPtr dc, int flags);
    [DllImport("user32")] public static extern IntPtr GetDC(IntPtr window);
    [DllImport("user32")] public static extern int ReleaseDC(IntPtr window, IntPtr dc);
    [DllImport("gdi32")] public static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32")] public static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32")] public static extern IntPtr SelectObject(IntPtr dc, IntPtr item);
    [DllImport("gdi32")] public static extern bool DeleteObject(IntPtr item);
    [DllImport("gdi32")] public static extern IntPtr CreateDIBSection(IntPtr dc, ref BitmapHeader header, int usage, out IntPtr bits, IntPtr section, int offset);
}
