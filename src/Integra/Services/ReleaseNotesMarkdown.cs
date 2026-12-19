using System.Text.RegularExpressions;

namespace Integra.Services;

/// <summary>
/// Reads the small part of Markdown that release notes use (headings, bullet and numbered lists, quotes, bold, links,
/// `code` and code blocks) into blocks the Updates page draws as formatted text. Other Markdown shows as plain text,
/// without its symbols.
/// </summary>
public static partial class ReleaseNotesMarkdown
{
    public enum BlockKind { Heading, Bullet, Paragraph, Code }
    public enum SpanKind { Text, Bold, Code, Link }

    public sealed record Span(SpanKind Kind, string Text, string? Url = null);

    /// <summary>One line or paragraph. <paramref name="Marker"/> is "•" or "1." for list items, empty otherwise.</summary>
    public sealed record Block(BlockKind Kind, IReadOnlyList<Span> Spans, string Marker = "")
    {
        public string Text => string.Concat(Spans.Select(s => s.Text));
    }

    public static IReadOnlyList<Block> Parse(string? markdown)
    {
        var blocks = new List<Block>();
        var paragraph = new List<string>();
        List<string>? code = null;

        void Flush()
        {
            if (paragraph.Count > 0) blocks.Add(new Block(BlockKind.Paragraph, Inline(string.Join(" ", paragraph))));
            paragraph.Clear();
        }

        foreach (var raw in (markdown ?? "").Replace("\r\n", "\n").Split('\n'))
        {
            if (raw.TrimStart().StartsWith("```"))
            {
                if (code is null) { Flush(); code = new List<string>(); }
                else
                {
                    if (code.Count > 0) blocks.Add(new Block(BlockKind.Code, new[] { new Span(SpanKind.Code, string.Join("\n", code)) }));
                    code = null;
                }
                continue;
            }
            if (code is not null) { code.Add(raw.TrimEnd()); continue; }

            var line = raw.Trim();
            while (line.StartsWith('>')) line = line[1..].TrimStart();   // quotes read as ordinary text

            if (line.Length == 0 || HorizontalRule().IsMatch(line) || line.StartsWith("<!--")) { Flush(); continue; }

            var heading = Heading().Match(line);
            if (heading.Success)
            {
                Flush();
                blocks.Add(new Block(BlockKind.Heading, Inline(heading.Groups[1].Value)));
                continue;
            }

            var item = ListItem().Match(line);
            if (item.Success)
            {
                Flush();
                var marker = char.IsDigit(item.Groups[1].Value[0]) ? item.Groups[1].Value : "•";
                blocks.Add(new Block(BlockKind.Bullet, Inline(item.Groups[2].Value), marker));
                continue;
            }

            paragraph.Add(line);
        }
        Flush();
        if (code is { Count: > 0 }) blocks.Add(new Block(BlockKind.Code, new[] { new Span(SpanKind.Code, string.Join("\n", code)) }));
        return blocks;
    }

    /// <summary>The notes as plain text, one block per line, list items starting with their marker.</summary>
    public static string ToPlainText(string? markdown) =>
        string.Join("\n", Parse(markdown).Select(b => b.Marker.Length > 0 ? b.Marker + " " + b.Text : b.Text));

    /// <summary>Bold, `code`, [links](https://…) and *emphasis* (shown plain) within one line.</summary>
    internal static IReadOnlyList<Span> Inline(string text)
    {
        var spans = new List<Span>();
        var at = 0;
        foreach (Match m in InlineMarkup().Matches(text))
        {
            if (m.Index > at) spans.Add(new Span(SpanKind.Text, Unescape(text[at..m.Index])));
            if (m.Groups["bold"].Success) spans.Add(new Span(SpanKind.Bold, Plain(m.Groups["bold"].Value)));
            else if (m.Groups["code"].Success) spans.Add(new Span(SpanKind.Code, m.Groups["code"].Value));
            else if (m.Groups["label"].Success)
            {
                var label = Plain(m.Groups["label"].Value);
                var url = m.Groups["url"].Value;
                spans.Add(Uri.TryCreate(url, UriKind.Absolute, out var u) && (u.Scheme == Uri.UriSchemeHttps || u.Scheme == Uri.UriSchemeHttp)
                    ? new Span(SpanKind.Link, label, u.AbsoluteUri)
                    : new Span(SpanKind.Text, label));
            }
            else spans.Add(new Span(SpanKind.Text, Plain(m.Groups["em"].Value)));
            at = m.Index + m.Length;
        }
        if (at < text.Length) spans.Add(new Span(SpanKind.Text, Unescape(text[at..])));
        return spans;
    }

    private static string Plain(string text) => string.Concat(Inline(text).Select(s => s.Text));

    private static string Unescape(string text) => Escaped().Replace(text, "$1");

    [GeneratedRegex(@"^#{1,6}\s+(.*?)\s*#*$")]
    private static partial Regex Heading();

    [GeneratedRegex(@"^([-*+]|\d{1,3}\.)\s+(.*)$")]
    private static partial Regex ListItem();

    [GeneratedRegex(@"^([-*_])(\s*\1){2,}$")]
    private static partial Regex HorizontalRule();

    [GeneratedRegex(@"\*\*(?<bold>.+?)\*\*|__(?<bold>.+?)__|`(?<code>[^`]+)`|\[(?<label>[^\]]+)\]\((?<url>[^)\s]+)\)|(?<![\w*\\])\*(?<em>[^*\s](?:[^*]*[^*\s\\])?)\*(?![\w*])")]
    private static partial Regex InlineMarkup();

    [GeneratedRegex(@"\\([\\`*_{}\[\]()#+\-.!>|])")]
    private static partial Regex Escaped();
}
