using System.Globalization;
using System.Text;
using Shiny.DocumentConvert.Internals;

namespace Shiny.DocumentConvert.Writers;

/// <summary>
/// GitHub-flavoured Markdown with YAML front matter for the metadata.
/// </summary>
sealed partial class MarkdownDocumentWriter : IDocumentWriter
{
    public void Write(Document document, Stream output, DocumentConvertOptions options)
    {
        var sb = new StringBuilder();
        AppendFrontMatter(sb, document.Metadata);

        foreach (var block in document.Blocks)
        {
            switch (block)
            {
                case Heading h:
                    sb.Append(new string('#', Math.Clamp(h.Level, 1, 6))).Append(' ').Append(Inlines(h.Inlines)).Append("\n\n");
                    break;

                case Paragraph { IsPreformatted: true } pre:
                    sb.Append("```\n").Append(pre.Text).Append("\n```\n\n");
                    break;

                case Paragraph p:
                    var text = EscapeLineStarts(Inlines(p.Inlines));
                    if (text.Length > 0)
                        sb.Append(text).Append("\n\n");
                    break;

                case ListBlock list:
                    var numbers = new int[16];
                    foreach (var item in list.Items)
                    {
                        var level = Math.Clamp(item.Level, 0, numbers.Length - 1);
                        numbers[level]++;
                        Array.Clear(numbers, level + 1, numbers.Length - level - 1);
                        sb.Append(new string(' ', level * (list.Ordered ? 3 : 2)))
                          .Append(list.Ordered ? $"{numbers[level]}. " : "- ")
                          .Append(EscapeLineStarts(Inlines(item.Inlines)))
                          .Append('\n');
                    }
                    sb.Append('\n');
                    break;

                case Table table:
                    AppendTable(sb, table);
                    break;

                case ImageBlock img:
                    sb.Append("![").Append(Escape(img.AltText ?? "")).Append("](").Append(DataUri.Create(img.Data, img.ContentType)).Append(")\n\n");
                    break;

                case PageBreak:
                case HorizontalRule:
                    sb.Append("---\n\n");
                    break;
            }
        }

        output.Write(new UTF8Encoding(false).GetBytes(sb.ToString().TrimEnd('\n') + "\n"));
    }


    static void AppendFrontMatter(StringBuilder sb, DocumentMetadata m)
    {
        var values = new List<(string, string?)>
        {
            ("title", m.Title),
            ("author", m.Author),
            ("subject", m.Subject),
            ("description", m.Description),
            ("keywords", m.Keywords),
            ("category", m.Category),
            ("date", m.Created?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))
        };
        values.AddRange(m.Custom.Select(x => (x.Key, (string?)x.Value)));

        var present = values.Where(x => !String.IsNullOrEmpty(x.Item2)).ToList();
        if (present.Count == 0)
            return;

        sb.Append("---\n");
        foreach (var (key, value) in present)
            sb.Append(key).Append(": ").Append(Yaml(value!)).Append('\n');
        sb.Append("---\n\n");
    }


    static string Yaml(string value)
        => value.IndexOfAny([':', '#', '"', '\'', '\n']) >= 0 || value.StartsWith(' ')
            ? "\"" + value.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", " ") + "\""
            : value;


    static void AppendTable(StringBuilder sb, Table table)
    {
        if (table.Rows.Count == 0)
            return;

        if (table.Name != null)
            sb.Append("**").Append(Escape(table.Name)).Append("**\n\n");

        var cols = Math.Max(1, table.ColumnCount);
        var rows = table.Rows.ToList();

        // markdown tables need exactly one header row - use the first row
        sb.Append(Row(rows[0], cols)).Append('\n');
        sb.Append('|').Append(String.Concat(Enumerable.Repeat(" --- |", cols))).Append('\n');
        foreach (var row in rows.Skip(1))
            sb.Append(Row(row, cols)).Append('\n');
        sb.Append('\n');
    }


    static string Row(TableRow row, int cols)
    {
        var cells = new List<string>();
        foreach (var cell in row.Cells)
        {
            var text = cell.Inlines.Count == 0 && cell.Value != null ? Escape(CellText.Format(cell.Value)) : Inlines(cell.Inlines);
            cells.Add(text.Replace("|", "\\|").Replace("\n", "<br>"));
            for (var i = 1; i < cell.ColumnSpan; i++)
                cells.Add("");
        }
        while (cells.Count < cols)
            cells.Add("");

        return "| " + String.Join(" | ", cells) + " |";
    }


    public static string Inlines(IEnumerable<Inline> inlines)
    {
        var sb = new StringBuilder();
        foreach (var inline in inlines)
        {
            if (inline is LineBreak)
            {
                sb.Append("  \n");
                continue;
            }
            if (inline is not TextRun run || run.Text.Length == 0)
                continue;

            // markers must hug the text: move surrounding spaces outside
            var text = run.Text;
            var lead = text.Length - text.TrimStart().Length;
            var trail = text.Length - text.TrimEnd().Length;
            var core = text.Trim();
            if (core.Length == 0)
            {
                sb.Append(text);
                continue;
            }

            var formatted = run.Code ? "`" + core.Replace("`", "") + "`" : Escape(core);
            if (run.Strikethrough)
                formatted = "~~" + formatted + "~~";
            if (run.Italic)
                formatted = "*" + formatted + "*";
            if (run.Bold)
                formatted = "**" + formatted + "**";
            if (run.Underline && !run.Bold && !run.Italic)
                formatted = "<u>" + formatted + "</u>";
            if (run.Hyperlink != null)
                formatted = "[" + formatted + "](" + run.Hyperlink.Replace(" ", "%20").Replace(")", "%29") + ")";

            sb.Append(text, 0, lead).Append(formatted).Append(text, text.Length - trail, trail);
        }
        return sb.ToString();
    }


    /// <summary>
    /// Text that happens to start like a list item, heading, quote or rule would be read back as one.
    /// </summary>
    static string EscapeLineStarts(string text)
        => String.Join("\n", text.Split('\n').Select(line => LineStartRegex().Replace(line, m =>
            m.Groups["num"].Success
                ? m.Groups["lead"].Value + m.Groups["num"].Value + "\\" + m.Groups["mark"].Value
                : m.Groups["lead"].Value + "\\" + m.Groups["mark"].Value)));


    [System.Text.RegularExpressions.GeneratedRegex(@"^(?<lead>\s*)(?:(?<num>\d{1,9})(?<mark>[.)])(?=\s|$)|(?<mark>[-+*#=|])(?=[\s#=|-]|$))")]
    private static partial System.Text.RegularExpressions.Regex LineStartRegex();


    static string Escape(string text)
    {
        var sb = new StringBuilder(text.Length);
        foreach (var c in text)
        {
            if (c is '\\' or '*' or '_' or '`' or '[' or ']' or '<' or '>')
                sb.Append('\\');
            sb.Append(c);
        }
        return sb.ToString();
    }
}
