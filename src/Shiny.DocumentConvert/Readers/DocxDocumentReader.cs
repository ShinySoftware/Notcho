using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using Shiny.DocumentConvert.Internals;
using A = DocumentFormat.OpenXml.Drawing;
using DW = DocumentFormat.OpenXml.Drawing.Wordprocessing;
using W = DocumentFormat.OpenXml.Wordprocessing;

namespace Shiny.DocumentConvert.Readers;

sealed class DocxDocumentReader : IDocumentReader
{
    public Document Read(byte[] data, DocumentConvertOptions options)
    {
        using var ms = new MemoryStream(data, false);
        using var word = WordprocessingDocument.Open(ms, false);
        var main = word.MainDocumentPart ?? throw new InvalidDataException("The file has no main document part");

        var ctx = new Context(main, options);
        var doc = new Document { Metadata = OpenXmlMetadata.Read(word) };
        var body = main.Document?.Body;
        if (body != null)
            ctx.ReadBlocks(body, doc.Blocks);

        ctx.FlushList(doc.Blocks);
        ListInference.Apply(doc.Blocks);
        return doc;
    }


    public DocumentMetadata ReadMetadata(byte[] data, DocumentConvertOptions options)
    {
        using var ms = new MemoryStream(data, false);
        using var word = WordprocessingDocument.Open(ms, false);
        return OpenXmlMetadata.Read(word);
    }


    sealed class Context(MainDocumentPart main, DocumentConvertOptions options)
    {
        readonly Dictionary<string, string> styleNames = main.StyleDefinitionsPart?.Styles?.Elements<Style>()
            .Where(x => x.StyleId?.Value != null)
            .GroupBy(x => x.StyleId!.Value!)
            .ToDictionary(x => x.Key, x => x.First().StyleName?.Val?.Value ?? x.Key)
            ?? [];

        ListBlock? list;
        int? listNumId;

        // most common run size (half-points) - text noticeably larger than this, with no heading style, is a heading
        readonly int bodySize = main.Document?.Body?.Descendants<W.Run>()
            .Select(r => (Size: RunSize(r) ?? DefaultSize(main), Length: r.InnerText.Length))
            .GroupBy(x => x.Size)
            .OrderByDescending(g => g.Sum(x => x.Length))
            .Select(g => g.Key)
            .FirstOrDefault() ?? DefaultSize(main);


        static int? RunSize(W.Run run) => int.TryParse(run.RunProperties?.FontSize?.Val?.Value, out var size) ? size : null;


        static int DefaultSize(MainDocumentPart main)
            => int.TryParse(main.StyleDefinitionsPart?.Styles?.DocDefaults?.RunPropertiesDefault?.RunPropertiesBaseStyle?.FontSize?.Val?.Value, out var size) ? size : 22;


        /// <summary>
        /// Documents formatted by hand (and Apple's Cocoa writer) make headings with big bold text instead of
        /// heading styles. A short, fully bold paragraph at least 15% larger than body text counts.
        /// </summary>
        int? InferredHeadingLevel(W.Paragraph p, List<Inline> inlines)
        {
            var runs = p.Descendants<W.Run>().Where(r => r.InnerText.Trim().Length > 0).ToList();
            if (runs.Count == 0 || inlines.OfType<TextRun>().Any(x => x.Text.Trim().Length > 0 && !x.Bold) || Inline.ToText(inlines).Length > 120)
                return null;
            if (runs.Select(RunSize).Distinct().ToList() is not [{ } size])
                return null;

            var ratio = size / (double)this.bodySize;
            return ratio >= 1.6 ? 1 : ratio >= 1.3 ? 2 : ratio >= 1.15 ? 3 : null;
        }


        public void FlushList(List<Block> blocks)
        {
            if (this.list != null)
                blocks.Add(this.list);
            this.list = null;
            this.listNumId = null;
        }


        public void ReadBlocks(OpenXmlElement container, List<Block> blocks)
        {
            foreach (var el in container.Elements())
            {
                switch (el)
                {
                    case W.Paragraph p:
                        this.ReadParagraph(p, blocks);
                        break;

                    case W.Table t:
                        this.FlushList(blocks);
                        blocks.Add(this.ReadTable(t));
                        break;

                    case SdtBlock sdt when sdt.SdtContentBlock != null:
                        this.ReadBlocks(sdt.SdtContentBlock, blocks);
                        break;

                    case CustomXmlBlock or InsertedRun:
                        this.ReadBlocks(el, blocks);
                        break;
                }
            }
        }


        void ReadParagraph(W.Paragraph p, List<Block> blocks)
        {
            var props = p.ParagraphProperties;
            var styleId = props?.ParagraphStyleId?.Val?.Value;
            var styleName = styleId != null && this.styleNames.TryGetValue(styleId, out var n) ? n : styleId ?? "";

            if (props?.PageBreakBefore != null && props.PageBreakBefore.Val?.Value != false)
            {
                this.FlushList(blocks);
                blocks.Add(new PageBreak());
            }

            var inlines = new List<Inline>();
            var trailing = new List<Block>();
            this.ReadInlines(p, inlines, trailing);

            // list item: direct numbering or a "List Bullet"/"List Number" style
            var numbering = props?.NumberingProperties;
            var numId = numbering?.NumberingId?.Val?.Value;
            var isListStyle = styleName.StartsWith("List Bullet", StringComparison.OrdinalIgnoreCase) || styleName.StartsWith("List Number", StringComparison.OrdinalIgnoreCase);
            if ((numId != null && numId != 0) || isListStyle)
            {
                var level = numbering?.NumberingLevelReference?.Val?.Value ?? 0;
                var ordered = numId != null
                    ? this.IsOrdered(numId.Value, level)
                    : styleName.StartsWith("List Number", StringComparison.OrdinalIgnoreCase);

                if (this.list == null || this.list.Ordered != ordered || (numId != null && this.listNumId != null && numId != this.listNumId && level == 0))
                {
                    this.FlushList(blocks);
                    this.list = new ListBlock { Ordered = ordered };
                    this.listNumId = numId;
                }
                var item = new ListItem { Level = level };
                item.Inlines.AddRange(inlines);
                this.list.Items.Add(item);
                blocks.AddRange(trailing);
                return;
            }

            this.FlushList(blocks);
            var headingLevel = HeadingLevel(styleName) ?? (props?.OutlineLevel?.Val?.Value is { } outline && outline < 6 ? outline + 1 : null);
            if (headingLevel == null && (styleName.Length == 0 || styleName.Equals("Normal", StringComparison.OrdinalIgnoreCase)))
            {
                headingLevel = this.InferredHeadingLevel(p, inlines);
                // the bold was what made it look like a heading
                foreach (var run in inlines.OfType<TextRun>().Where(_ => headingLevel != null))
                    run.Bold = false;
            }
            if (headingLevel != null && inlines.Count > 0)
            {
                var h = new Heading { Level = headingLevel.Value };
                // heading styles are bold already - don't double up
                h.Inlines.AddRange(inlines);
                blocks.Add(h);
            }
            else if (inlines.Count > 0)
            {
                var para = new Shiny.DocumentConvert.Paragraph
                {
                    Alignment = props?.Justification?.Val?.Value switch
                    {
                        var j when j == JustificationValues.Center => TextAlignment.Center,
                        var j when j == JustificationValues.Right || j == JustificationValues.End => TextAlignment.Right,
                        var j when j == JustificationValues.Both || j == JustificationValues.Distribute => TextAlignment.Justify,
                        _ => TextAlignment.Left
                    },
                    IsPreformatted = styleName.Contains("Code", StringComparison.OrdinalIgnoreCase) || styleName.Equals("HTML Preformatted", StringComparison.OrdinalIgnoreCase)
                };
                para.Inlines.AddRange(inlines);
                blocks.Add(para);
            }
            blocks.AddRange(trailing);
        }


        static int? HeadingLevel(string styleName)
        {
            if (styleName.Equals("Title", StringComparison.OrdinalIgnoreCase))
                return 1;
            if (styleName.Equals("Subtitle", StringComparison.OrdinalIgnoreCase))
                return 2;

            var name = styleName.Replace(" ", "");
            if (name.StartsWith("heading", StringComparison.OrdinalIgnoreCase) && int.TryParse(name[7..], out var level) && level is >= 1 and <= 9)
                return Math.Min(level, 6);

            return null;
        }


        bool IsOrdered(int numId, int level)
        {
            var numbering = main.NumberingDefinitionsPart?.Numbering;
            if (numbering == null)
                return false;

            var instance = numbering.Elements<NumberingInstance>().FirstOrDefault(x => x.NumberID?.Value == numId);
            var abstractId = instance?.AbstractNumId?.Val?.Value;
            var abstractNum = numbering.Elements<AbstractNum>().FirstOrDefault(x => x.AbstractNumberId?.Value == abstractId);
            var lvl = abstractNum?.Elements<Level>().FirstOrDefault(x => x.LevelIndex?.Value == level);
            var format = lvl?.NumberingFormat?.Val?.Value;
            return format != null && format != NumberFormatValues.Bullet && format != NumberFormatValues.None;
        }


        /// <summary>
        /// Runs, hyperlinks, fields and drawings. Page breaks and images become blocks after the paragraph.
        /// </summary>
        void ReadInlines(OpenXmlElement parent, List<Inline> inlines, List<Block> trailing, string? hyperlink = null)
        {
            foreach (var el in parent.Elements())
            {
                switch (el)
                {
                    case W.Run run:
                        this.ReadRun(run, inlines, trailing, hyperlink);
                        break;

                    case W.Hyperlink link:
                        var url = link.Id?.Value is { } id
                            ? main.HyperlinkRelationships.FirstOrDefault(x => x.Id == id)?.Uri.ToString()
                            : link.Anchor?.Value is { } anchor ? "#" + anchor : null;
                        this.ReadInlines(link, inlines, trailing, url);
                        break;

                    case SimpleField or InsertedRun or SdtRun or SdtContentRun or CustomXmlRun:
                        this.ReadInlines(el, inlines, trailing, hyperlink);
                        break;
                }
            }
        }


        void ReadRun(W.Run run, List<Inline> inlines, List<Block> trailing, string? hyperlink)
        {
            var rp = run.RunProperties;
            var font = rp?.RunFonts?.Ascii?.Value ?? "";
            var style = new TextRun
            {
                Bold = On(rp?.Bold),
                Italic = On(rp?.Italic),
                Underline = rp?.Underline?.Val?.Value is { } u && u != UnderlineValues.None,
                Strikethrough = On(rp?.Strike) || On(rp?.DoubleStrike),
                Code = font.Contains("Courier", StringComparison.OrdinalIgnoreCase) || font.Contains("Consolas", StringComparison.OrdinalIgnoreCase) || font.Contains("Mono", StringComparison.OrdinalIgnoreCase),
                Hyperlink = hyperlink
            };

            foreach (var child in run.Elements())
            {
                switch (child)
                {
                    case W.Text text:
                        Append(inlines, style, text.Text);
                        break;

                    case TabChar:
                        Append(inlines, style, "\t");
                        break;

                    case W.Break br when br.Type?.Value == BreakValues.Page:
                        trailing.Add(new PageBreak());
                        break;

                    case W.Break or CarriageReturn:
                        inlines.Add(new LineBreak());
                        break;

                    case NoBreakHyphen:
                        Append(inlines, style, "‑");
                        break;

                    case W.Drawing drawing when options.IncludeImages:
                        if (this.ReadImage(drawing) is { } image)
                            trailing.Add(image);
                        break;
                }
            }
        }


        ImageBlock? ReadImage(W.Drawing drawing)
        {
            var blip = drawing.Descendants<A.Blip>().FirstOrDefault();
            if (blip?.Embed?.Value is not { } rel)
                return null;

            if (main.GetPartById(rel) is not ImagePart part)
                return null;

            using var stream = part.GetStream();
            using var copy = new MemoryStream();
            stream.CopyTo(copy);

            var extent = drawing.Descendants<DW.Extent>().FirstOrDefault();
            var docProps = drawing.Descendants<DW.DocProperties>().FirstOrDefault();
            return new ImageBlock
            {
                Data = copy.ToArray(),
                ContentType = part.ContentType,
                AltText = docProps?.Description?.Value ?? docProps?.Title?.Value,
                Width = extent?.Cx?.Value is { } cx ? cx / 12700.0 : null,   // EMU -> points
                Height = extent?.Cy?.Value is { } cy ? cy / 12700.0 : null
            };
        }


        Table ReadTable(W.Table t)
        {
            var table = new Table();
            foreach (var tr in t.Elements<W.TableRow>())
            {
                var row = new Shiny.DocumentConvert.TableRow
                {
                    IsHeader = tr.TableRowProperties?.GetFirstChild<TableHeader>() != null
                };
                foreach (var tc in tr.Elements<W.TableCell>())
                {
                    var cell = new Shiny.DocumentConvert.TableCell
                    {
                        ColumnSpan = tc.TableCellProperties?.GridSpan?.Val?.Value ?? 1
                    };

                    // vertically merged continuation cells stay empty
                    var vMerge = tc.TableCellProperties?.VerticalMerge;
                    if (vMerge == null || vMerge.Val?.Value == MergedCellValues.Restart)
                    {
                        var first = true;
                        foreach (var p in tc.Elements<W.Paragraph>())
                        {
                            if (!first)
                                cell.Inlines.Add(new LineBreak());
                            first = false;
                            this.ReadInlines(p, cell.Inlines, []);
                        }
                    }
                    row.Cells.Add(cell);
                }
                table.Rows.Add(row);
            }
            return table;
        }


        static bool On(OnOffType? value) => value != null && (value.Val == null || value.Val.Value);


        static void Append(List<Inline> inlines, TextRun style, string text)
        {
            if (text.Length == 0)
                return;

            if (inlines.Count > 0 && inlines[^1] is TextRun prev && prev.SameFormat(style))
                prev.Text += text;
            else
                inlines.Add(style.CloneWith(text));
        }
    }
}
