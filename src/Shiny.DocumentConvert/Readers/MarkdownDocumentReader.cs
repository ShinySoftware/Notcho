using System.Text;
using System.Text.RegularExpressions;
using Shiny.DocumentConvert.Internals;

namespace Shiny.DocumentConvert.Readers;

/// <summary>
/// CommonMark/GFM subset: headings, paragraphs, emphasis, code, links, lists, tables, rules, fenced code,
/// data-URI images and YAML front matter (title/author/date/description/keywords).
/// </summary>
sealed partial class MarkdownDocumentReader : IDocumentReader
{
    public Document Read(byte[] data, DocumentConvertOptions options)
    {
        var lines = TextDecoder.Decode(data, options.Encoding).Replace("\r\n", "\n").Split('\n');
        var doc = new Document();
        var start = ReadFrontMatter(lines, out var metadata);
        doc.Metadata = metadata;

        var paragraph = new List<string>();
        ListBlock? list = null;

        void FlushParagraph()
        {
            if (paragraph.Count == 0)
                return;

            var p = new Paragraph();
            for (var i = 0; i < paragraph.Count; i++)
            {
                var line = paragraph[i];
                // two trailing spaces or a backslash = hard break
                var hardBreak = line.EndsWith("  ") || line.EndsWith('\\');
                p.Inlines.AddRange(ParseInlines(hardBreak ? line.TrimEnd(' ', '\\') : line.Trim()));
                if (i < paragraph.Count - 1)
                    p.Inlines.Add(hardBreak ? new LineBreak() : new TextRun(" "));
            }
            doc.Blocks.Add(p);
            paragraph.Clear();
        }

        void FlushList()
        {
            if (list != null)
                doc.Blocks.Add(list);
            list = null;
        }

        for (var i = start; i < lines.Length; i++)
        {
            var line = lines[i];
            var trimmed = line.Trim();

            if (trimmed.Length == 0)
            {
                FlushParagraph();
                FlushList();
                continue;
            }

            // fenced code
            if (trimmed.StartsWith("```") || trimmed.StartsWith("~~~"))
            {
                FlushParagraph();
                FlushList();
                var fence = trimmed[..3];
                var code = new StringBuilder();
                for (i++; i < lines.Length && !lines[i].Trim().StartsWith(fence); i++)
                    code.Append(code.Length > 0 ? "\n" : "").Append(lines[i]);

                var p = new Paragraph { IsPreformatted = true };
                p.Inlines.Add(new TextRun(code.ToString()) { Code = true });
                doc.Blocks.Add(p);
                continue;
            }

            var heading = HeadingRegex().Match(trimmed);
            if (heading.Success)
            {
                FlushParagraph();
                FlushList();
                var h = new Heading { Level = heading.Groups[1].Length };
                h.Inlines.AddRange(ParseInlines(heading.Groups[2].Value.TrimEnd('#', ' ')));
                doc.Blocks.Add(h);
                continue;
            }

            if (RuleRegex().IsMatch(trimmed) && paragraph.Count == 0)
            {
                FlushList();
                doc.Blocks.Add(new HorizontalRule());
                continue;
            }

            // setext headings (underlined with === or ---)
            if (paragraph.Count == 1 && (SetextRegex().IsMatch(trimmed)))
            {
                var h = new Heading { Level = trimmed[0] == '=' ? 1 : 2 };
                h.Inlines.AddRange(ParseInlines(paragraph[0].Trim()));
                doc.Blocks.Add(h);
                paragraph.Clear();
                continue;
            }

            // table: header row followed by |---|---|
            if (trimmed.StartsWith('|') && i + 1 < lines.Length && TableSeparatorRegex().IsMatch(lines[i + 1].Trim()))
            {
                FlushParagraph();
                FlushList();
                var table = new Table();

                // the writer puts a table's name in a bold line right above it
                if (doc.Blocks.Count > 0 && doc.Blocks[^1] is Paragraph { Inlines: [TextRun { Bold: true } caption] })
                {
                    table.Name = caption.Text;
                    doc.Blocks.RemoveAt(doc.Blocks.Count - 1);
                }
                table.Rows.Add(ParseTableRow(trimmed, true));
                for (i += 2; i < lines.Length && lines[i].Trim().StartsWith('|'); i++)
                    table.Rows.Add(ParseTableRow(lines[i].Trim(), false));
                i--;
                doc.Blocks.Add(table);
                continue;
            }

            var item = ListItemRegex().Match(line);
            if (item.Success && (paragraph.Count == 0 || list != null))
            {
                FlushParagraph();
                var ordered = Char.IsDigit(item.Groups[2].Value[0]);
                if (list == null || (list.Ordered != ordered && item.Groups[1].Length == 0))
                {
                    FlushList();
                    list = new ListBlock { Ordered = ordered };
                }
                var li = new ListItem { Level = item.Groups[1].Value.Replace("\t", "    ").Length / 2 };
                li.Inlines.AddRange(ParseInlines(item.Groups[3].Value.Trim()));
                list.Items.Add(li);
                continue;
            }

            if (list != null && line.StartsWith("  ") && list.Items.Count > 0)
            {
                // lazy continuation of the previous list item
                var last = list.Items[^1];
                last.Inlines.Add(new TextRun(" "));
                last.Inlines.AddRange(ParseInlines(trimmed));
                continue;
            }

            var image = ImageLineRegex().Match(trimmed);
            if (image.Success && options.IncludeImages && DataUri.TryParse(image.Groups[2].Value, out var bytes, out var contentType))
            {
                FlushParagraph();
                FlushList();
                doc.Blocks.Add(new ImageBlock { Data = bytes, ContentType = contentType, AltText = image.Groups[1].Value });
                continue;
            }

            FlushList();
            paragraph.Add(trimmed.StartsWith('>') ? trimmed.TrimStart('>', ' ') : line);
        }
        FlushParagraph();
        FlushList();
        return doc;
    }


    public DocumentMetadata ReadMetadata(byte[] data, DocumentConvertOptions options)
    {
        var lines = TextDecoder.Decode(data, options.Encoding).Replace("\r\n", "\n").Split('\n');
        ReadFrontMatter(lines, out var metadata);
        return metadata;
    }


    static int ReadFrontMatter(string[] lines, out DocumentMetadata metadata)
    {
        metadata = new DocumentMetadata();
        if (lines.Length == 0 || lines[0].Trim() != "---")
            return 0;

        var end = Array.FindIndex(lines, 1, x => x.Trim() is "---" or "...");
        if (end < 0)
            return 0;

        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 1; i < end; i++)
        {
            var idx = lines[i].IndexOf(':');
            if (idx > 0)
                values[lines[i][..idx].Trim()] = lines[i][(idx + 1)..].Trim().Trim('"', '\'');
        }

        DateTimeOffset? date = values.TryGetValue("date", out var d) && DateTimeOffset.TryParse(d, out var parsed) ? parsed : null;
        var known = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "title", "author", "date", "description", "subject", "keywords", "tags", "category" };
        metadata = new DocumentMetadata
        {
            Title = values.GetValueOrDefault("title"),
            Author = values.GetValueOrDefault("author"),
            Subject = values.GetValueOrDefault("subject"),
            Description = values.GetValueOrDefault("description"),
            Keywords = (values.GetValueOrDefault("keywords") ?? values.GetValueOrDefault("tags"))?.Trim('[', ']'),
            Category = values.GetValueOrDefault("category"),
            Created = date,
            Custom = values.Where(x => !known.Contains(x.Key)).ToDictionary(x => x.Key, x => x.Value)
        };
        return end + 1;
    }


    static TableRow ParseTableRow(string line, bool header)
    {
        var row = new TableRow { IsHeader = header };
        var cells = line.Trim().Trim('|').Split('|');
        foreach (var cell in cells)
        {
            var c = new TableCell();
            c.Inlines.AddRange(ParseInlines(cell.Trim().Replace("\\|", "|")));
            row.Cells.Add(c);
        }
        return row;
    }


    /// <summary>
    /// Emphasis, strong, strikethrough, code spans and links. Nested markers are supported.
    /// </summary>
    public static List<Inline> ParseInlines(string text)
    {
        var result = new List<Inline>();
        Parse(text, new TextRun(), result);
        return Merge(result);
    }


    static void Parse(string text, TextRun style, List<Inline> output)
    {
        var buffer = new StringBuilder();

        void Flush()
        {
            if (buffer.Length > 0)
                output.Add(style.CloneWith(buffer.ToString()));
            buffer.Clear();
        }

        var i = 0;
        while (i < text.Length)
        {
            var c = text[i];

            if (c == '\\' && i + 1 < text.Length && "\\`*_{}[]()#+-.!|~<>".Contains(text[i + 1]))
            {
                buffer.Append(text[i + 1]);
                i += 2;
                continue;
            }

            if (c == '`')
            {
                var end = text.IndexOf('`', i + 1);
                if (end > i)
                {
                    Flush();
                    var code = style.CloneWith(text[(i + 1)..end]);
                    code.Code = true;
                    output.Add(code);
                    i = end + 1;
                    continue;
                }
            }

            if (c == '[' || (c == '!' && i + 1 < text.Length && text[i + 1] == '['))
            {
                var link = LinkRegex().Match(text, i);
                if (link.Success && link.Index == i)
                {
                    Flush();
                    if (c == '!')
                    {
                        // inline image - keep the alt text
                        buffer.Append(link.Groups[2].Value);
                    }
                    else
                    {
                        var linked = style.CloneWith("");
                        linked.Hyperlink = link.Groups[3].Value.Split(' ')[0];
                        Parse(link.Groups[2].Value, linked, output);
                    }
                    i = link.Index + link.Length;
                    continue;
                }
            }

            string? marker = null;
            if (text.AsSpan(i).StartsWith("**") || text.AsSpan(i).StartsWith("__"))
                marker = text.Substring(i, 2);
            else if (text.AsSpan(i).StartsWith("~~"))
                marker = "~~";
            else if (c is '*' or '_')
                marker = c.ToString();

            if (marker != null)
            {
                var close = text.IndexOf(marker, i + marker.Length, StringComparison.Ordinal);
                // _ inside words (snake_case) is not emphasis
                var intraword = marker[0] == '_' && i > 0 && Char.IsLetterOrDigit(text[i - 1]);
                if (close > i + marker.Length && !intraword)
                {
                    Flush();
                    var inner = style.CloneWith("");
                    switch (marker)
                    {
                        case "**" or "__": inner.Bold = true; break;
                        case "~~": inner.Strikethrough = true; break;
                        default: inner.Italic = true; break;
                    }
                    Parse(text[(i + marker.Length)..close], inner, output);
                    i = close + marker.Length;
                    continue;
                }
            }

            buffer.Append(c);
            i++;
        }
        Flush();
    }


    static List<Inline> Merge(List<Inline> inlines)
    {
        var merged = new List<Inline>();
        foreach (var inline in inlines)
        {
            if (inline is TextRun run && merged.Count > 0 && merged[^1] is TextRun prev && prev.SameFormat(run))
                prev.Text += run.Text;
            else
                merged.Add(inline);
        }
        return merged;
    }


    [GeneratedRegex(@"^(#{1,6})\s+(.*)$")]
    private static partial Regex HeadingRegex();

    [GeneratedRegex(@"^([-*_])(\s*\1){2,}$")]
    private static partial Regex RuleRegex();

    [GeneratedRegex(@"^(=+|-+)$")]
    private static partial Regex SetextRegex();

    [GeneratedRegex(@"^\|?\s*:?-{3,}:?\s*(\|\s*:?-{3,}:?\s*)*\|?$")]
    private static partial Regex TableSeparatorRegex();

    [GeneratedRegex(@"^(\s*)([-*+]|\d+[.)])\s+(.*)$")]
    private static partial Regex ListItemRegex();

    [GeneratedRegex(@"^!\[([^\]]*)\]\(([^)\s]+)\)$")]
    private static partial Regex ImageLineRegex();

    [GeneratedRegex(@"(!?)\[([^\]]*)\]\(([^)]*)\)")]
    private static partial Regex LinkRegex();
}
