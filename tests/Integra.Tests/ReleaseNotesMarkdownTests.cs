using System.Runtime.CompilerServices;
using Integra.Services;
using Xunit;
using static Integra.Services.ReleaseNotesMarkdown;

namespace Integra.Tests;

/// <summary>The Updates page shows release notes formatted, never as raw Markdown symbols.</summary>
public class ReleaseNotesMarkdownTests
{
    private const string Notes = """
        > **In plain words:** the app list now uses a neutral icon.

        ## What's changed since v0.5.6

        - Bundle only the VLC logo (#44)
        - Release notes: mention `gh attestation verify` only when there is one (#41)

        ## Verify your download

        - **Who built it:** see the [GitHub CLI](https://cli.github.com/) for details.
        1. First step
          The certificate thumbprint should be:

        ```
        2CB5396B04F94B7A17477E1E1525E81C8132AAAE
        ```
        ---
        """;

    [Fact]
    public void Headings_bullets_bold_links_and_code_are_recognised()
    {
        var blocks = Parse(Notes);

        Assert.Equal(new[]
        {
            BlockKind.Paragraph, BlockKind.Heading, BlockKind.Bullet, BlockKind.Bullet,
            BlockKind.Heading, BlockKind.Bullet, BlockKind.Bullet, BlockKind.Paragraph, BlockKind.Code,
        }, blocks.Select(b => b.Kind));

        Assert.Equal(new Span(SpanKind.Bold, "In plain words:"), blocks[0].Spans[0]);
        Assert.Equal("What's changed since v0.5.6", blocks[1].Text);
        Assert.Equal("•", blocks[2].Marker);
        Assert.Contains(new Span(SpanKind.Code, "gh attestation verify"), blocks[3].Spans);
        Assert.Contains(new Span(SpanKind.Link, "GitHub CLI", "https://cli.github.com/"), blocks[5].Spans);
        Assert.Equal("1.", blocks[6].Marker);
        Assert.Equal("2CB5396B04F94B7A17477E1E1525E81C8132AAAE", blocks[8].Text);
    }

    [Fact]
    public void No_markdown_symbols_are_left_in_the_text()
    {
        var plain = ToPlainText(Notes);
        foreach (var symbol in new[] { "##", "**", "`", "](", "> ", "---" })
            Assert.DoesNotContain(symbol, plain);
        Assert.Contains("• Bundle only the VLC logo (#44)", plain);
        Assert.Contains("In plain words: the app list now uses a neutral icon.", plain);
    }

    [Theory]
    [InlineData("[run this](javascript:alert(1))")]
    [InlineData("[local](file:///C:/Windows)")]
    [InlineData("[relative](docs/readme.md)")]
    public void Only_web_links_become_links(string markdown)
    {
        var spans = Inline(markdown);
        Assert.DoesNotContain(spans, s => s.Kind == SpanKind.Link);
        Assert.DoesNotContain("](", string.Concat(spans.Select(s => s.Text)));
    }

    [Fact]
    public void Emphasis_and_escapes_show_as_plain_text_and_names_with_underscores_stay_whole()
    {
        Assert.Equal("an important fix in snake_case_name and 2 * 3 * 4 and a *star*",
            string.Concat(Inline(@"an *important* fix in snake_case_name and 2 * 3 * 4 and a \*star\*").Select(s => s.Text)));
    }

    [Fact]
    public void Empty_notes_have_no_blocks()
    {
        Assert.Empty(Parse(null));
        Assert.Empty(Parse("  \r\n\r\n"));
    }

    [Fact]
    public void The_updates_page_draws_notes_formatted_and_does_not_promise_overnight_releases()
    {
        var page = File.ReadAllText(RepoFile("src/Integra/Pages/UpdatesPage.xaml"));
        Assert.Contains("pages:ReleaseNotesView.Markdown=\"{x:Bind ReleaseNotesText", page);
        Assert.DoesNotContain("<TextBlock Text=\"{x:Bind ReleaseNotesText", page);
        Assert.DoesNotContain("overnight", page, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("choose Release now, or start a release on GitHub", page);
    }

    private static string RepoFile(string relative, [CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", relative));
}
