using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Xunit;

namespace Integra.Tests;

/// <summary>
/// Every scrolling area keeps a strip on the right for its scroll bar, so the bar never covers buttons or text,
/// whether it is showing or not.
/// </summary>
public class ScrollBarSpaceTests
{
    private static string RepoFile(string relative, [CallerFilePath] string here = "") =>
        File.ReadAllText(Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", relative)));

    [Fact]
    public void The_updates_page_scroll_bar_has_its_own_strip_in_the_page_margin()
    {
        var page = RepoFile("src/Integra/Pages/UpdatesPage.xaml");
        Assert.Contains("<Grid Padding=\"32,24,32,16\"", page);   // the 20px strip fits inside the page's right margin
        Assert.Contains("<ScrollViewer Grid.Row=\"2\" VerticalScrollBarVisibility=\"Auto\" Margin=\"0,0,-20,0\" Padding=\"0,0,20,0\">", page);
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
        Assert.Contains("new ScrollViewer { Content = panel, MaxHeight = 420, Padding = new Thickness(0, 0, 16, 0) }", code);
        Assert.Contains("MaxHeight = 320, MinHeight = 60, Padding = new Thickness(0, 0, 16, 0) }", code);
        Assert.Contains("TextWrapping = TextWrapping.Wrap,\r\n                    });".Replace("\r\n", Environment.NewLine), code.Replace("\r\n", Environment.NewLine));
    }

    [Fact]
    public void Settings_and_app_details_already_keep_their_content_inside_a_wide_right_margin()
    {
        Assert.Contains("<ScrollViewer VerticalScrollBarVisibility=\"Auto\">\r\n        <StackPanel Spacing=\"22\" Padding=\"32,24,32,32\"".Replace("\r\n", "\n"),
            RepoFile("src/Integra/Pages/SettingsPage.xaml").Replace("\r\n", "\n"));
        Assert.Contains("<ScrollViewer VerticalScrollBarVisibility=\"Auto\">\n                <StackPanel Spacing=\"0\" Padding=\"36,32,36,28\"",
            RepoFile("src/Integra/Pages/AppsPage.xaml").Replace("\r\n", "\n"));
    }
}
