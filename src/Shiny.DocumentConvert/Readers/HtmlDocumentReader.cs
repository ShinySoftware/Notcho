using AngleSharp.Dom;
using AngleSharp.Html.Parser;
using Shiny.DocumentConvert.Internals;

namespace Shiny.DocumentConvert.Readers;

sealed class HtmlDocumentReader : IDocumentReader
{
    static readonly HashSet<string> BlockContainers = new(StringComparer.OrdinalIgnoreCase)
    {
        "div", "section", "article", "main", "header", "footer", "nav", "aside", "body", "form", "figure", "center", "dl", "dd", "dt", "address", "details", "summary"
    };


    public Document Read(byte[] data, DocumentConvertOptions options)
    {
        var html = TextDecoder.Decode(data, options.Encoding);
        var dom = new HtmlParser().ParseDocument(html);
        var doc = new Document { Metadata = ReadMetadata(dom) };

        var walker = new Walker(doc, options);
        if (dom.Body != null)
            walker.Blocks(dom.Body);

        walker.FlushParagraph();
        ListInference.Apply(doc.Blocks);
        return doc;
    }


    public DocumentMetadata ReadMetadata(byte[] data, DocumentConvertOptions options)
    {
        var html = TextDecoder.Decode(data, options.Encoding);
        return ReadMetadata(new HtmlParser().ParseDocument(html));
    }


    static DocumentMetadata ReadMetadata(IDocument dom)
    {
        var meta = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var el in dom.QuerySelectorAll("meta[name][content]"))
            meta.TryAdd(el.GetAttribute("name")!, el.GetAttribute("content")!);

        DateTimeOffset? Date(params string[] keys)
        {
            foreach (var key in keys)
            {
                if (meta.TryGetValue(key, out var v) && DateTimeOffset.TryParse(v, out var d))
                    return d;
            }
            return null;
        }

        var known = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "author", "description", "keywords", "subject", "generator", "category", "created", "date", "modified", "last-modified", "viewport", "dcterms.created", "dcterms.modified" };
        var title = dom.Title;
        return new DocumentMetadata
        {
            Title = String.IsNullOrWhiteSpace(title) ? null : title.Trim(),
            Author = meta.GetValueOrDefault("author"),
            Description = meta.GetValueOrDefault("description"),
            Keywords = meta.GetValueOrDefault("keywords"),
            Subject = meta.GetValueOrDefault("subject"),
            Category = meta.GetValueOrDefault("category"),
            Creator = meta.GetValueOrDefault("generator"),
            Created = Date("created", "dcterms.created", "date"),
            Modified = Date("modified", "dcterms.modified", "last-modified"),
            Custom = meta.Where(x => !known.Contains(x.Key)).ToDictionary(x => x.Key, x => x.Value)
        };
    }


    sealed class Walker(Document doc, DocumentConvertOptions options)
    {
        Paragraph? current;


        public void FlushParagraph()
        {
            if (this.current == null)
                return;

            Trim(this.current.Inlines);
            if (this.current.Inlines.Count > 0)
                doc.Blocks.Add(this.current);
            this.current = null;
        }


        public void Blocks(INode parent)
        {
            foreach (var node in parent.ChildNodes)
            {
                if (node is IElement el)
                    this.Element(el);
                else if (node is IText text)
                    this.LooseText(text.Data);
            }
        }


        void LooseText(string text)
        {
            if (String.IsNullOrWhiteSpace(text) && this.current == null)
                return;

            this.current ??= new Paragraph();
            AddText(this.current.Inlines, text, new TextRun());
        }


        void Element(IElement el)
        {
            var tag = el.LocalName;
            switch (tag)
            {
                case "script" or "style" or "head" or "template" or "noscript":
                    return;

                case "h1" or "h2" or "h3" or "h4" or "h5" or "h6":
                    this.FlushParagraph();
                    var h = new Heading { Level = tag[1] - '0' };
                    Inlines(el, h.Inlines, new TextRun());
                    Trim(h.Inlines);
                    doc.Blocks.Add(h);
                    return;

                case "p" or "blockquote":
                    this.FlushParagraph();
                    if (el.QuerySelector("table, ul, ol, h1, h2, h3, h4, h5, h6, div") != null || (options.IncludeImages && el.QuerySelector("img[src^='data:']") != null))
                    {
                        this.Blocks(el);
                        this.FlushParagraph();
                        return;
                    }
                    var p = new Paragraph { Alignment = Alignment(el) };
                    Inlines(el, p.Inlines, new TextRun { Italic = tag == "blockquote" });
                    Trim(p.Inlines);
                    if (p.Inlines.Count > 0)
                        doc.Blocks.Add(p);
                    return;

                case "pre":
                    this.FlushParagraph();
                    var pre = new Paragraph { IsPreformatted = true };
                    pre.Inlines.Add(new TextRun(el.TextContent.TrimEnd('\n')) { Code = true });
                    doc.Blocks.Add(pre);
                    return;

                case "ul" or "ol":
                    this.FlushParagraph();
                    var list = new ListBlock { Ordered = tag == "ol" };
                    this.ListItems(el, list, 0);
                    doc.Blocks.Add(list);
                    return;

                case "table":
                    this.FlushParagraph();
                    doc.Blocks.Add(ReadTable(el));
                    return;

                case "hr":
                    this.FlushParagraph();
                    doc.Blocks.Add(new HorizontalRule());
                    return;

                case "img":
                    this.FlushParagraph();
                    this.Image(el);
                    return;

                case "br":
                    this.current ??= new Paragraph();
                    this.current.Inlines.Add(new LineBreak());
                    return;
            }

            if (BlockContainers.Contains(tag) || el.QuerySelector("p, div, table, ul, ol, h1, h2, h3, h4, h5, h6") != null)
            {
                var style = el.GetAttribute("style")?.Replace(" ", "").ToLowerInvariant() ?? "";
                this.FlushParagraph();
                if (style.Contains("page-break-before:always") || style.Contains("break-before:page"))
                    this.AddPageBreak();
                this.Blocks(el);
                this.FlushParagraph();
                if (style.Contains("page-break-after:always") || style.Contains("break-after:page"))
                    this.AddPageBreak();
                return;
            }

            // inline element at block level (span, a, strong...) - joins the loose paragraph
            this.current ??= new Paragraph();
            InlineElement(el, this.current.Inlines, new TextRun());
        }


        void AddPageBreak()
        {
            if (doc.Blocks.Count > 0 && doc.Blocks[^1] is not PageBreak)
                doc.Blocks.Add(new PageBreak());
        }


        void ListItems(IElement listElement, ListBlock list, int level)
        {
            foreach (var li in listElement.Children.Where(x => x.LocalName == "li"))
            {
                var item = new ListItem { Level = level };
                foreach (var child in li.ChildNodes)
                {
                    if (child is IElement { LocalName: "ul" or "ol" })
                        continue;
                    if (child is IElement ce)
                        InlineElement(ce, item.Inlines, new TextRun());
                    else if (child is IText t)
                        AddText(item.Inlines, t.Data, new TextRun());
                }
                Trim(item.Inlines);
                list.Items.Add(item);

                foreach (var nested in li.Children.Where(x => x.LocalName is "ul" or "ol"))
                    this.ListItems(nested, list, level + 1);
            }
        }


        void Image(IElement el)
        {
            if (!options.IncludeImages)
                return;

            var src = el.GetAttribute("src") ?? "";
            if (!DataUri.TryParse(src, out var bytes, out var contentType))
                return; // remote images are not fetched

            doc.Blocks.Add(new ImageBlock
            {
                Data = bytes,
                ContentType = contentType,
                AltText = el.GetAttribute("alt"),
                Width = Pixels(el.GetAttribute("width")),
                Height = Pixels(el.GetAttribute("height"))
            });
        }


        static double? Pixels(string? value)
            => double.TryParse(value?.Replace("px", ""), System.Globalization.CultureInfo.InvariantCulture, out var px)
                ? px * 0.75 // CSS px -> points
                : null;
    }


    static Table ReadTable(IElement el)
    {
        var table = new Table { Name = el.QuerySelector("caption")?.TextContent.Trim() };
        foreach (var tr in el.QuerySelectorAll("tr"))
        {
            // skip rows of nested tables
            if (tr.Closest("table") != el)
                continue;

            var row = new TableRow { IsHeader = tr.ParentElement?.LocalName == "thead" || (tr.Children.Length > 0 && tr.Children.All(x => x.LocalName == "th")) };
            foreach (var td in tr.Children.Where(x => x.LocalName is "td" or "th"))
            {
                var cell = new TableCell
                {
                    ColumnSpan = int.TryParse(td.GetAttribute("colspan"), out var span) && span > 0 ? span : 1
                };
                Inlines(td, cell.Inlines, new TextRun { Bold = td.LocalName == "th" && !row.IsHeader });
                Trim(cell.Inlines);
                row.Cells.Add(cell);
            }
            table.Rows.Add(row);
        }
        return table;
    }


    static TextAlignment Alignment(IElement el)
    {
        var style = (el.GetAttribute("style") ?? "").Replace(" ", "").ToLowerInvariant();
        var align = el.GetAttribute("align")?.ToLowerInvariant();
        if (style.Contains("text-align:center") || align == "center")
            return TextAlignment.Center;
        if (style.Contains("text-align:right") || align == "right")
            return TextAlignment.Right;
        if (style.Contains("text-align:justify") || align == "justify")
            return TextAlignment.Justify;
        return TextAlignment.Left;
    }


    static void Inlines(INode parent, List<Inline> output, TextRun style)
    {
        foreach (var node in parent.ChildNodes)
        {
            if (node is IElement el)
                InlineElement(el, output, style);
            else if (node is IText text)
                AddText(output, text.Data, style);
        }
    }


    static void InlineElement(IElement el, List<Inline> output, TextRun style)
    {
        var s = style.CloneWith("");
        switch (el.LocalName)
        {
            case "br":
                output.Add(new LineBreak());
                return;
            case "script" or "style":
                return;
            case "img":
                var alt = el.GetAttribute("alt");
                if (!String.IsNullOrEmpty(alt))
                    AddText(output, alt, style);
                return;
            case "b" or "strong" or "th":
                s.Bold = true;
                break;
            case "i" or "em" or "cite" or "var":
                s.Italic = true;
                break;
            case "u" or "ins":
                s.Underline = true;
                break;
            case "s" or "strike" or "del":
                s.Strikethrough = true;
                break;
            case "code" or "kbd" or "samp" or "tt":
                s.Code = true;
                break;
            case "a":
                s.Hyperlink = el.GetAttribute("href");
                break;
        }

        var css = (el.GetAttribute("style") ?? "").Replace(" ", "").ToLowerInvariant();
        if (css.Contains("font-weight:bold") || css.Contains("font-weight:700"))
            s.Bold = true;
        if (css.Contains("font-style:italic"))
            s.Italic = true;
        if (css.Contains("text-decoration:underline"))
            s.Underline = true;

        Inlines(el, output, s);
    }


    /// <summary>
    /// Collapses whitespace the way a browser would and merges runs with identical formatting.
    /// </summary>
    static void AddText(List<Inline> output, string text, TextRun style)
    {
        var collapsed = System.Text.RegularExpressions.Regex.Replace(text, @"\s+", " ");
        if (collapsed.Length == 0)
            return;

        // no double spaces across run boundaries
        if (collapsed[0] == ' ' && (output.Count == 0 || output[^1] is LineBreak || (output[^1] is TextRun prevRun && prevRun.Text.EndsWith(' '))))
            collapsed = collapsed[1..];
        if (collapsed.Length == 0)
            return;

        if (output.Count > 0 && output[^1] is TextRun prev && prev.SameFormat(style))
            prev.Text += collapsed;
        else
            output.Add(style.CloneWith(collapsed));
    }


    static void Trim(List<Inline> inlines)
    {
        while (inlines.Count > 0 && inlines[0] is TextRun first && String.IsNullOrWhiteSpace(first.Text))
            inlines.RemoveAt(0);
        while (inlines.Count > 0 && inlines[^1] is TextRun last && String.IsNullOrWhiteSpace(last.Text))
            inlines.RemoveAt(inlines.Count - 1);
        while (inlines.Count > 0 && inlines[^1] is LineBreak)
            inlines.RemoveAt(inlines.Count - 1);

        if (inlines.Count > 0 && inlines[0] is TextRun f)
            f.Text = f.Text.TrimStart();
        if (inlines.Count > 0 && inlines[^1] is TextRun l)
            l.Text = l.Text.TrimEnd();
    }
}
