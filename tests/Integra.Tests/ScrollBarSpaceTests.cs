using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Xunit;

namespace Integra.Tests;

/// <summary>
/// Scroll areas fill the window to its right edge, like Windows Settings, so the scroll bar sits there and never covers
/// buttons or text, while the content keeps its column. The mouse wheel works anywhere, the empty area included.
/// </summary>
public class ScrollBarSpaceTests
{
    private static string RepoFile(string relative, [CallerFilePath] string here = "") =>
        File.ReadAllText(Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", relative))).Replace("\r\n", "\n");

    [Fact]
    public void The_updates_page_scrolls_across_the_whole_window_with_the_content_in_its_column()
    {
        var page = RepoFile("src/Integra/Pages/UpdatesPage.xaml");
        // The scroll area fills the window, so its bar is at the window's right edge, and it takes the wheel over empty space.
        Assert.Contains("<ScrollViewer x:Name=\"PageScroller\" Grid.Row=\"2\" VerticalScrollBarVisibility=\"Auto\" Background=\"Transparent\">", page);
        Assert.DoesNotContain("MaxWidth=\"900\" HorizontalAlignment=\"Left\"", page);
        Assert.DoesNotContain("Margin=\"0,0,-20,0\"", page);
        // Header, progress and content share one column: at most 836 wide, 32 in from both sides (900 in all, as before).
        Assert.Equal(3, Regex.Matches(page, "<ColumnDefinition Width=\"\\*\" MaxWidth=\"836\" />").Count);
        Assert.Equal(2, Regex.Matches(page, "<Grid( Grid.Row=\"1\")? Margin=\"32,0,32,0\">").Count);
        Assert.Contains("<Grid Margin=\"32,0,32,16\">", page);
        // The header above the scroll area passes the wheel on.
        Assert.Contains("PointerWheelChanged=\"Page_PointerWheelChanged\"", page);
        Assert.Contains("PageScroller.ChangeView(null, PageScroller.VerticalOffset - delta, null);", RepoFile("src/Integra/Pages/UpdatesPage.xaml.cs"));
    }

    [Fact]
    public void The_updates_page_has_one_scroll_bar_and_its_lists_scroll_with_the_page()
    {
        var page = RepoFile("src/Integra/Pages/UpdatesPage.xaml");
        Assert.Single(Regex.Matches(page, "<ScrollViewer "));
        Assert.Equal(Regex.Matches(page, "<ListView ").Count,
            Regex.Matches(page, "ScrollViewer.VerticalScrollMode=\"Disabled\" ScrollViewer.VerticalScrollBarVisibility=\"Disabled\"").Count);
        Assert.DoesNotContain("MaxHeight=\"420\"", page);   // Recent activity no longer scrolls by itself
        Assert.Contains("Content=\"Show more\" Click=\"ShowMoreActivity_Click\"", page);
    }

    [Fact]
    public void Every_list_on_the_updates_page_stretches_its_rows_so_text_wraps()
    {
        var page = RepoFile("src/Integra/Pages/UpdatesPage.xaml");
        var lists = Regex.Matches(page, "<ListView ").Count;
        Assert.Equal(5, lists);
        Assert.Equal(lists, Regex.Matches(page, "ItemContainerStyle=\"\\{StaticResource UpdatesListItemStyle\\}\"").Count);
        Assert.Contains("<Setter Property=\"HorizontalContentAlignment\" Value=\"Stretch\" />", page);
    }

    [Fact]
    public void The_app_list_and_dialogs_keep_clear_of_their_scroll_bars()
    {
        Assert.Contains("Padding=\"12,2,20,12\"", RepoFile("src/Integra/Pages/AppsPage.xaml"));
        var code = RepoFile("src/Integra/Pages/AppsPage.xaml.cs");
        Assert.Contains("Content = panel, MaxHeight = 420, Padding = new Thickness(0, 0, 16, 0),", code);
        Assert.Contains("Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Transparent),", code);
        Assert.Contains("MaxHeight = 320, MinHeight = 60, Padding = new Thickness(0, 0, 16, 0) }", code);
        Assert.Contains("TextWrapping = TextWrapping.Wrap,\n                    });", code);
    }

    [Fact]
    public void Settings_and_app_details_fill_the_window_keep_their_column_and_take_the_wheel_over_empty_space()
    {
        Assert.Contains("<ScrollViewer VerticalScrollBarVisibility=\"Auto\" Background=\"Transparent\">\n        <StackPanel Spacing=\"22\" Padding=\"32,24,32,32\" MaxWidth=\"640\" HorizontalAlignment=\"Left\">",
            RepoFile("src/Integra/Pages/SettingsPage.xaml"));
        Assert.Contains("<ScrollViewer VerticalScrollBarVisibility=\"Auto\" Background=\"Transparent\">\n                <StackPanel Spacing=\"0\" Padding=\"36,32,36,28\" MaxWidth=\"900\"",
            RepoFile("src/Integra/Pages/AppsPage.xaml"));
    }
}
