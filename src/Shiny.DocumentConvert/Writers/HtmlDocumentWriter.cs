using System.Globalization;
using AngleSharp;
using System.Net;
using System.Text;
using Shiny.DocumentConvert.Internals;

namespace Shiny.DocumentConvert.Writers;

sealed class HtmlDocumentWriter : IDocumentWriter, IMetadataWriter
{
    public void Write(Document document, Stream output, DocumentConvertOptions options)
        => output.Write(new UTF8Encoding(false).GetBytes(Render(document, options)));


    /// <param name="printCss">Extra CSS appended after the defaults (the PDF writer adds @page rules)</param>
    /// <param name="textBullets">Write bullets as text instead of list-style markers (drawn shapes in a PDF), so
    /// the list survives copy/paste and reading the PDF back</param>
    public static string Render(Document document, DocumentConvertOptions options, string? printCss = null, bool textBullets = false)
    {
        var sb = new StringBuilder();
        sb.Append("<!DOCTYPE html>\n<html>\n<head>\n<meta charset=\"utf-8\">\n");
        sb.Append("<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">\n");
        AppendMetadata(sb, document.Metadata);
        sb.Append("<style>\n")
          .Append("body{font-family:").Append(Css(options.FontFamily)).Append(",sans-serif;font-size:").Append(options.FontSize.ToString(CultureInfo.InvariantCulture)).Append("pt;line-height:1.5;max-width:60em;margin:2em auto;padding:0 1em}\n")
          .Append("table{border-collapse:collapse;margin:1em 0}th,td{border:1px solid #bbb;padding:4px 8px;text-align:left;vertical-align:top}th{background:#f0f0f0}\n")
          .Append("pre{background:#f6f6f6;padding:.75em;overflow:auto}code{font-family:monospace}img{max-width:100%}\n")
          .Append(".page-break{break-after:page}\n")
          .Append(textBullets ? "ul{list-style:none;padding-left:1.5em}\n" : "")
          .Append(printCss)
          .Append("</style>\n</head>\n<body>\n");

        foreach (var block in document.Blocks)
            AppendBlock(sb, block, textBullets);

        sb.Append("</body>\n</html>\n");
        return sb.ToString();
    }


    public void WriteMetadata(byte[] data, Stream output, DocumentMetadata metadata)
    {
        // replace the <title>/<meta> elements in place, leaving the rest of the markup byte-for-byte
        var html = TextDecoder.Decode(data, null);
        var parser = new AngleSharp.Html.Parser.HtmlParser();
        var dom = parser.ParseDocument(html);
        var existing = new Readers.HtmlDocumentReader().ReadMetadata(data, DocumentConvertOptions.Default);
        var merged = existing.Merge(metadata);

        var head = dom.Head ?? throw new InvalidDataException("HTML has no <head>");
        foreach (var el in head.QuerySelectorAll("title").ToList())
            el.Remove();
        foreach (var el in head.QuerySelectorAll("meta[name]").ToList())
        {
            var name = el.GetAttribute("name")!;
            if (ManagedNames.Contains(name) || existing.Custom.ContainsKey(name))
                el.Remove();
        }

        var sb = new StringBuilder();
        AppendMetadata(sb, merged);
        var fragment = parser.ParseFragment(sb.ToString(), head);
        foreach (var node in fragment.ToList())
            head.AppendChild(node);

        output.Write(new UTF8Encoding(false).GetBytes(dom.ToHtml()));
    }


    static readonly HashSet<string> ManagedNames = new(StringComparer.OrdinalIgnoreCase) {"author", "description", "keywords", "subject", "category", "generator", "created", "modified", "dcterms.created", "dcterms.modified" };


    static void AppendMetadata(StringBuilder sb, DocumentMetadata m)
    {
        if (m.Title != null)
            sb.Append("<title>").Append(Encode(m.Title)).Append("</title>\n");

        void Meta(string name, string? value)
        {
            if (!String.IsNullOrEmpty(value))
                sb.Append("<meta name=\"").Append(Encode(name)).Append("\" content=\"").Append(Encode(value)).Append("\">\n");
        }

        Meta("author", m.Author);
        Meta("description", m.Description);
        Meta("keywords", m.Keywords);
        Meta("subject", m.Subject);
        Meta("category", m.Category);
        Meta("generator", m.Creator);
        Meta("dcterms.created", m.Created?.ToString("o", CultureInfo.InvariantCulture));
        Meta("dcterms.modified", m.Modified?.ToString("o", CultureInfo.InvariantCulture));
        foreach (var (key, value) in m.Custom)
            Meta(key, value);
    }


    static void AppendBlock(StringBuilder sb, Block block, bool textBullets = false)
    {
        switch (block)
        {
            case Heading h:
                var level = Math.Clamp(h.Level, 1, 6);
                sb.Append("<h").Append(level).Append('>');
                AppendInlines(sb, h.Inlines);
                sb.Append("</h").Append(level).Append(">\n");
                break;

            case Paragraph { IsPreformatted: true } pre:
                sb.Append("<pre><code>").Append(Encode(pre.Text)).Append("</code></pre>\n");
                break;

            case Paragraph p:
                sb.Append(p.Alignment switch
                {
                    TextAlignment.Center => "<p style=\"text-align:center\">",
                    TextAlignment.Right => "<p style=\"text-align:right\">",
                    TextAlignment.Justify => "<p style=\"text-align:justify\">",
                    _ => "<p>"
                });
                AppendInlines(sb, p.Inlines);
                sb.Append("</p>\n");
                break;

            case ListBlock list:
                AppendList(sb, list, textBullets);
                break;

            case Table table:
                AppendTable(sb, table);
                break;

            case ImageBlock img:
                sb.Append("<p><img src=\"").Append(DataUri.Create(img.Data, img.ContentType)).Append('"');
                if (img.AltText != null)
                    sb.Append(" alt=\"").Append(Encode(img.AltText)).Append('"');
                if (img.Width != null)
                    sb.Append(" width=\"").Append(((int)Math.Round(img.Width.Value / 0.75)).ToString(CultureInfo.InvariantCulture)).Append('"');
                if (img.Height != null)
                    sb.Append(" height=\"").Append(((int)Math.Round(img.Height.Value / 0.75)).ToString(CultureInfo.InvariantCulture)).Append('"');
                sb.Append("></p>\n");
                break;

            case PageBreak:
                sb.Append("<div class=\"page-break\" style=\"break-after:page;page-break-after:always\"></div>\n");
                break;

            case HorizontalRule:
                sb.Append("<hr>\n");
                break;
        }
    }


    static void AppendList(StringBuilder sb, ListBlock list, bool textBullets)
    {
        var tag = list.Ordered ? "ol" : "ul";
        var depth = -1;
        foreach (var item in list.Items)
        {
            var level = Math.Max(0, item.Level);
            if (level > depth)
            {
                // open lists down to this level (inside the previous <li>)
                for (; depth < level; depth++)
                {
                    if (depth >= 0)
                    {
                        // nest inside the previous item
                        if (sb.ToString().EndsWith("</li>\n"))
                            sb.Length -= "</li>\n".Length;
                        else
                            sb.Append("<li>");
                    }
                    sb.Append('<').Append(tag).Append(">\n");
                }
            }
            else
            {
                for (; depth > level; depth--)
                    sb.Append("</").Append(tag).Append(">\n</li>\n");
            }

            sb.Append("<li>");
            if (textBullets && !list.Ordered)
                sb.Append(level % 2 == 0 ? "•" : "◦").Append("&nbsp;&nbsp;");
            AppendInlines(sb, item.Inlines);
            sb.Append("</li>\n");
        }
        for (; depth > 0; depth--)
            sb.Append("</").Append(tag).Append(">\n</li>\n");
        if (depth == 0)
            sb.Append("</").Append(tag).Append(">\n");
    }


    static void AppendTable(StringBuilder sb, Table table)
    {
        sb.Append("<table>\n");
        if (table.Name != null)
            sb.Append("<caption>").Append(Encode(table.Name)).Append("</caption>\n");

        var headerRows = table.Rows.TakeWhile(x => x.IsHeader).ToList();
        if (headerRows.Count > 0)
        {
            sb.Append("<thead>\n");
            foreach (var row in headerRows)
                AppendRow(sb, row, "th");
            sb.Append("</thead>\n");
        }

        sb.Append("<tbody>\n");
        foreach (var row in table.Rows.Skip(headerRows.Count))
            AppendRow(sb, row, row.IsHeader ? "th" : "td");
        sb.Append("</tbody>\n</table>\n");
    }


    static void AppendRow(StringBuilder sb, TableRow row, string cellTag)
    {
        sb.Append("<tr>");
        foreach (var cell in row.Cells)
        {
            sb.Append('<').Append(cellTag);
            if (cell.ColumnSpan > 1)
                sb.Append(" colspan=\"").Append(cell.ColumnSpan).Append('"');
            sb.Append('>');

            if (cell.Inlines.Count == 0 && cell.Value != null)
                sb.Append(Encode(CellText.Format(cell.Value)));
            else
                AppendInlines(sb, cell.Inlines);

            sb.Append("</").Append(cellTag).Append('>');
        }
        sb.Append("</tr>\n");
    }


    static void AppendInlines(StringBuilder sb, IEnumerable<Inline> inlines)
    {
        foreach (var inline in inlines)
        {
            if (inline is LineBreak)
            {
                sb.Append("<br>");
                continue;
            }
            if (inline is not TextRun run || run.Text.Length == 0)
                continue;

            var open = new StringBuilder();
            var close = new StringBuilder();
            void Wrap(bool on, string tag, string? attrs = null)
            {
                if (!on)
                    return;
                open.Append('<').Append(tag).Append(attrs).Append('>');
                close.Insert(0, $"</{tag}>");
            }

            var link = SafeLink(run.Hyperlink);
            Wrap(link != null, "a", link == null ? null : $" href=\"{Encode(link)}\"");
            Wrap(run.Bold, "strong");
            Wrap(run.Italic, "em");
            Wrap(run.Underline, "u");
            Wrap(run.Strikethrough, "s");
            Wrap(run.Code, "code");

            sb.Append(open).Append(Encode(run.Text)).Append(close);
        }
    }


    static string Encode(string value) => WebUtility.HtmlEncode(value);

    // a link from the document only when it goes somewhere ordinary: javascript: and the like would run in the page
    static string? SafeLink(string? link)
    {
        var trimmed = link?.Trim();
        if (String.IsNullOrEmpty(trimmed))
            return null;
        var colon = trimmed.IndexOf(':');
        var slash = trimmed.IndexOfAny(['/', '?', '#']);
        var relative = colon < 0 || (slash >= 0 && slash < colon);
        if (relative)
            return trimmed;
        var scheme = trimmed[..colon];
        return scheme.Equals("http", StringComparison.OrdinalIgnoreCase) || scheme.Equals("https", StringComparison.OrdinalIgnoreCase) || scheme.Equals("mailto", StringComparison.OrdinalIgnoreCase) || scheme.Equals("tel", StringComparison.OrdinalIgnoreCase)
            ? trimmed
            : null;
    }
    static string Css(string family) => family.Contains(' ') ? $"'{family.Replace("'", "")}'" : family;
}
