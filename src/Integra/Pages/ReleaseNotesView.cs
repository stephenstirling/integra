using Integra.Services;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;

namespace Integra.Pages;

/// <summary>
/// Shows release notes written in Markdown as formatted text in a RichTextBlock:
/// <c>pages:ReleaseNotesView.Markdown="{x:Bind ReleaseNotesText, Mode=OneWay}"</c>. Links open in the browser.
/// </summary>
public static class ReleaseNotesView
{
    public static readonly DependencyProperty MarkdownProperty = DependencyProperty.RegisterAttached(
        "Markdown", typeof(string), typeof(ReleaseNotesView), new PropertyMetadata("", (d, e) => Render((RichTextBlock)d, e.NewValue as string)));

    public static string GetMarkdown(RichTextBlock target) => (string)target.GetValue(MarkdownProperty);
    public static void SetMarkdown(RichTextBlock target, string value) => target.SetValue(MarkdownProperty, value);

    private static readonly FontFamily Mono = new("Consolas");

    private static void Render(RichTextBlock target, string? markdown)
    {
        target.Blocks.Clear();
        var first = true;
        foreach (var block in ReleaseNotesMarkdown.Parse(markdown))
        {
            var p = new Paragraph { Margin = new Thickness(0, first || block.Kind == ReleaseNotesMarkdown.BlockKind.Bullet ? 0 : 6, 0, 0) };
            switch (block.Kind)
            {
                case ReleaseNotesMarkdown.BlockKind.Heading:
                    p.FontWeight = FontWeights.SemiBold;
                    break;
                case ReleaseNotesMarkdown.BlockKind.Bullet:
                    p.Margin = new Thickness(14, 2, 0, 0);
                    p.TextIndent = -14;
                    p.Inlines.Add(new Run { Text = block.Marker + " " });
                    break;
                case ReleaseNotesMarkdown.BlockKind.Code:
                    p.FontFamily = Mono;
                    break;
            }
            foreach (var span in block.Spans) p.Inlines.Add(ToInline(span));
            target.Blocks.Add(p);
            first = false;
        }
    }

    private static Inline ToInline(ReleaseNotesMarkdown.Span span)
    {
        var run = new Run { Text = span.Text };
        switch (span.Kind)
        {
            case ReleaseNotesMarkdown.SpanKind.Bold:
                var bold = new Bold();
                bold.Inlines.Add(run);
                return bold;
            case ReleaseNotesMarkdown.SpanKind.Code:
                run.FontFamily = Mono;
                return run;
            case ReleaseNotesMarkdown.SpanKind.Link:
                var link = new Hyperlink { NavigateUri = new Uri(span.Url!) };
                link.Inlines.Add(run);
                return link;
            default:
                return run;
        }
    }
}
