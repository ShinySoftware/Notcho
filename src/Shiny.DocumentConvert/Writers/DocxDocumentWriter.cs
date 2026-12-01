using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using Shiny.DocumentConvert.Internals;
using A = DocumentFormat.OpenXml.Drawing;
using DW = DocumentFormat.OpenXml.Drawing.Wordprocessing;
using PIC = DocumentFormat.OpenXml.Drawing.Pictures;
using W = DocumentFormat.OpenXml.Wordprocessing;
using M = Shiny.DocumentConvert;

namespace Shiny.DocumentConvert.Writers;

sealed class DocxDocumentWriter : IDocumentWriter, IMetadataWriter
{
    const int BulletAbstractId = 1;
    const int DecimalAbstractId = 2;


    public void Write(M.Document document, Stream output, DocumentConvertOptions options)
    {
        using var ms = new MemoryStream();
        using (var word = WordprocessingDocument.Create(ms, WordprocessingDocumentType.Document))
        {
            var main = word.AddMainDocumentPart();
            main.Document = new W.Document(new Body());
            AddStyles(main, options);
            var numbering = AddNumbering(main);

            var ctx = new Context(main, numbering, options);
            var body = main.Document.Body!;
            foreach (var block in document.Blocks)
                ctx.Write(body, block);

            body.AppendChild(SectionProperties(options));
            main.Document.Save();

            var metadata = document.Metadata;
            OpenXmlMetadata.Write(word, metadata with { Creator = metadata.Creator ?? "Shiny.DocumentConvert" });
        }
        ms.Position = 0;
        ms.CopyTo(output);
    }


    public void WriteMetadata(byte[] data, Stream output, DocumentMetadata metadata)
        => OpenXmlMetadata.Rewrite(data, output, metadata, word: true);


    sealed class Context(MainDocumentPart main, Numbering numbering, DocumentConvertOptions options)
    {
        int nextNumId = 1;
        uint nextDrawingId = 1;
        readonly double contentWidth = PageSizes.Points(options.PageSize, options.PageOrientation).Width - options.PageMargin * 2;


        public void Write(Body body, Block block)
        {
            switch (block)
            {
                case Heading h:
                    var hp = Paragraph($"Heading{Math.Clamp(h.Level, 1, 6)}");
                    this.AppendInlines(hp, h.Inlines);
                    body.AppendChild(hp);
                    break;

                case M.Paragraph { IsPreformatted: true } pre:
                    var code = Paragraph("Code");
                    var lines = pre.Text.Split('\n');
                    var run = new W.Run();
                    for (var i = 0; i < lines.Length; i++)
                    {
                        if (i > 0)
                            run.AppendChild(new W.Break());
                        run.AppendChild(new W.Text(lines[i]) { Space = SpaceProcessingModeValues.Preserve });
                    }
                    code.AppendChild(run);
                    body.AppendChild(code);
                    break;

                case M.Paragraph p:
                    var para = Paragraph(null);
                    if (p.Alignment != TextAlignment.Left)
                    {
                        para.ParagraphProperties ??= new ParagraphProperties();
                        para.ParagraphProperties.Justification = new Justification
                        {
                            Val = p.Alignment switch
                            {
                                TextAlignment.Center => JustificationValues.Center,
                                TextAlignment.Right => JustificationValues.Right,
                                _ => JustificationValues.Both
                            }
                        };
                    }
                    this.AppendInlines(para, p.Inlines);
                    body.AppendChild(para);
                    break;

                case ListBlock list:
                    var numId = this.NewNumbering(list.Ordered);
                    foreach (var item in list.Items)
                    {
                        var li = Paragraph("ListParagraph");
                        li.ParagraphProperties!.NumberingProperties = new NumberingProperties(
                            new NumberingLevelReference { Val = Math.Clamp(item.Level, 0, 8) },
                            new NumberingId { Val = numId }
                        );
                        this.AppendInlines(li, item.Inlines);
                        body.AppendChild(li);
                    }
                    break;

                case M.Table table:
                    if (table.Name != null)
                    {
                        var caption = Paragraph("Caption");
                        caption.AppendChild(new W.Run(new W.Text(table.Name)));
                        body.AppendChild(caption);
                    }
                    body.AppendChild(this.Table(table));
                    body.AppendChild(new W.Paragraph()); // Word needs a paragraph between adjacent tables
                    break;

                case ImageBlock img:
                    if (this.Image(img) is { } drawing)
                        body.AppendChild(new W.Paragraph(new W.Run(drawing)));
                    break;

                case PageBreak:
                    body.AppendChild(new W.Paragraph(new W.Run(new W.Break { Type = BreakValues.Page })));
                    break;

                case HorizontalRule:
                    body.AppendChild(new W.Paragraph(new ParagraphProperties(
                        new ParagraphBorders(new BottomBorder { Val = BorderValues.Single, Size = 6, Space = 1, Color = "999999" })
                    )));
                    break;
            }
        }


        static W.Paragraph Paragraph(string? styleId)
        {
            var p = new W.Paragraph();
            if (styleId != null)
                p.ParagraphProperties = new ParagraphProperties(new ParagraphStyleId { Val = styleId });
            return p;
        }


        void AppendInlines(OpenXmlElement parent, IEnumerable<Inline> inlines)
        {
            foreach (var inline in inlines)
            {
                if (inline is LineBreak)
                {
                    parent.AppendChild(new W.Run(new W.Break()));
                    continue;
                }
                if (inline is not TextRun tr || tr.Text.Length == 0)
                    continue;

                var run = new W.Run();
                var rp = new RunProperties();
                if (tr.Hyperlink != null)
                    rp.AppendChild(new RunStyle { Val = "Hyperlink" });
                if (tr.Code)
                    rp.AppendChild(new RunFonts { Ascii = "Courier New", HighAnsi = "Courier New", ComplexScript = "Courier New" });
                if (tr.Bold)
                    rp.AppendChild(new Bold());
                if (tr.Italic)
                    rp.AppendChild(new Italic());
                if (tr.Strikethrough)
                    rp.AppendChild(new Strike());
                if (tr.Underline)
                    rp.AppendChild(new Underline { Val = UnderlineValues.Single });
                if (rp.HasChildren)
                    run.AppendChild(rp);

                var parts = tr.Text.Split('\t');
                for (var i = 0; i < parts.Length; i++)
                {
                    if (i > 0)
                        run.AppendChild(new TabChar());
                    if (parts[i].Length > 0)
                        run.AppendChild(new W.Text(parts[i]) { Space = SpaceProcessingModeValues.Preserve });
                }

                if (tr.Hyperlink != null && Uri.TryCreate(tr.Hyperlink, UriKind.RelativeOrAbsolute, out var uri))
                {
                    if (tr.Hyperlink.StartsWith('#'))
                    {
                        parent.AppendChild(new W.Hyperlink(run) { Anchor = tr.Hyperlink[1..] });
                    }
                    else
                    {
                        var rel = main.AddHyperlinkRelationship(uri, true);
                        parent.AppendChild(new W.Hyperlink(run) { Id = rel.Id });
                    }
                }
                else
                {
                    parent.AppendChild(run);
                }
            }
        }


        W.Table Table(M.Table table)
        {
            var cols = Math.Max(1, table.ColumnCount);
            var colWidth = (int)(this.contentWidth * 20 / cols); // twips

            var t = new W.Table();
            t.AppendChild(new TableProperties(
                new TableStyle { Val = "TableGrid" },
                new TableWidth { Width = "5000", Type = TableWidthUnitValues.Pct }
            ));
            var grid = new TableGrid();
            for (var i = 0; i < cols; i++)
                grid.AppendChild(new GridColumn { Width = colWidth.ToString() });
            t.AppendChild(grid);

            foreach (var row in table.Rows)
            {
                var tr = new W.TableRow();
                if (row.IsHeader)
                    tr.AppendChild(new TableRowProperties(new TableHeader()));

                var used = 0;
                foreach (var cell in row.Cells)
                {
                    var tc = new W.TableCell();
                    var tcp = new TableCellProperties(new TableCellWidth { Width = (colWidth * cell.ColumnSpan).ToString(), Type = TableWidthUnitValues.Dxa });
                    if (cell.ColumnSpan > 1)
                        tcp.AppendChild(new GridSpan { Val = cell.ColumnSpan });
                    if (row.IsHeader)
                        tcp.AppendChild(new Shading { Val = ShadingPatternValues.Clear, Fill = "F0F0F0" });
                    tc.AppendChild(tcp);

                    var p = new W.Paragraph();
                    var inlines = cell.Inlines.Count == 0 && cell.Value != null
                        ? [new TextRun(CellText.Format(cell.Value))]
                        : cell.Inlines;
                    this.AppendInlines(p, row.IsHeader ? inlines.Select(x => x is TextRun r ? MakeBold(r) : x) : inlines);
                    tc.AppendChild(p);
                    tr.AppendChild(tc);
                    used += Math.Max(1, cell.ColumnSpan);
                }

                // every row must fill the grid
                for (; used < cols; used++)
                    tr.AppendChild(new W.TableCell(new W.Paragraph()));

                t.AppendChild(tr);
            }
            return t;
        }


        static TextRun MakeBold(TextRun run)
        {
            var copy = run.CloneWith(run.Text);
            copy.Bold = true;
            return copy;
        }


        int NewNumbering(bool ordered)
        {
            var numId = this.nextNumId++;
            var instance = new NumberingInstance(new AbstractNumId { Val = ordered ? DecimalAbstractId : BulletAbstractId }) { NumberID = numId };
            if (ordered)
                instance.AppendChild(new LevelOverride(new StartOverrideNumberingValue { Val = 1 }) { LevelIndex = 0 });
            numbering.AppendChild(instance);
            return numId;
        }


        W.Drawing? Image(ImageBlock img)
        {
            var contentType = ImageSize.DetectContentType(img.Data) ?? img.ContentType;
            PartTypeInfo? type = contentType switch
            {
                "image/png" => ImagePartType.Png,
                "image/jpeg" => ImagePartType.Jpeg,
                "image/gif" => ImagePartType.Gif,
                "image/bmp" => ImagePartType.Bmp,
                "image/tiff" => ImagePartType.Tiff,
                _ => null
            };
            if (type == null)
                return null; // Word can't show it (e.g. webp)

            var part = main.AddImagePart(type.Value);
            using (var ms = new MemoryStream(img.Data, false))
                part.FeedData(ms);

            var (w, h) = ImageSize.Fit(img, this.contentWidth);
            var cx = (long)(w * 12700);
            var cy = (long)(h * 12700);
            var id = this.nextDrawingId++;
            var name = $"Picture {id}";
            var relId = main.GetIdOfPart(part);

            return new W.Drawing(
                new DW.Inline(
                    new DW.Extent { Cx = cx, Cy = cy },
                    new DW.EffectExtent { LeftEdge = 0, TopEdge = 0, RightEdge = 0, BottomEdge = 0 },
                    new DW.DocProperties { Id = id, Name = name, Description = img.AltText },
                    new DW.NonVisualGraphicFrameDrawingProperties(new A.GraphicFrameLocks { NoChangeAspect = true }),
                    new A.Graphic(
                        new A.GraphicData(
                            new PIC.Picture(
                                new PIC.NonVisualPictureProperties(
                                    new PIC.NonVisualDrawingProperties { Id = id, Name = name },
                                    new PIC.NonVisualPictureDrawingProperties()
                                ),
                                new PIC.BlipFill(
                                    new A.Blip { Embed = relId },
                                    new A.Stretch(new A.FillRectangle())
                                ),
                                new PIC.ShapeProperties(
                                    new A.Transform2D(new A.Offset { X = 0, Y = 0 }, new A.Extents { Cx = cx, Cy = cy }),
                                    new A.PresetGeometry(new A.AdjustValueList()) { Preset = A.ShapeTypeValues.Rectangle }
                                )
                            )
                        ) { Uri = "http://schemas.openxmlformats.org/drawingml/2006/picture" }
                    )
                ) { DistanceFromTop = 0, DistanceFromBottom = 0, DistanceFromLeft = 0, DistanceFromRight = 0 }
            );
        }
    }


    static SectionProperties SectionProperties(DocumentConvertOptions options)
    {
        var (w, h) = PageSizes.Points(options.PageSize, options.PageOrientation);
        var margin = (int)(options.PageMargin * 20);
        return new SectionProperties(
            new W.PageSize
            {
                Width = (uint)(w * 20),
                Height = (uint)(h * 20),
                Orient = options.PageOrientation == PageOrientation.Landscape ? PageOrientationValues.Landscape : PageOrientationValues.Portrait
            },
            new PageMargin { Top = margin, Bottom = margin, Left = (uint)margin, Right = (uint)margin, Header = 708, Footer = 708, Gutter = 0 }
        );
    }


    static void AddStyles(MainDocumentPart main, DocumentConvertOptions options)
    {
        var part = main.AddNewPart<StyleDefinitionsPart>();
        var size = ((int)Math.Round(options.FontSize * 2)).ToString(); // half-points
        var font = options.FontFamily;

        var styles = new Styles(
            new DocDefaults(
                new RunPropertiesDefault(new RunPropertiesBaseStyle(
                    new RunFonts { Ascii = font, HighAnsi = font, ComplexScript = font, EastAsia = font },
                    new FontSize { Val = size },
                    new FontSizeComplexScript { Val = size }
                )),
                new ParagraphPropertiesDefault(new ParagraphPropertiesBaseStyle(
                    new SpacingBetweenLines { After = "160", Line = "264", LineRule = LineSpacingRuleValues.Auto }
                ))
            ),
            new Style(new StyleName { Val = "Normal" }, new PrimaryStyle()) { Type = StyleValues.Paragraph, StyleId = "Normal", Default = true }
        );

        double[] headingSizes = [20, 16, 14, 13, 12, 11];
        for (var i = 0; i < 6; i++)
        {
            var hs = ((int)(headingSizes[i] * 2)).ToString();
            styles.AppendChild(new Style(
                new StyleName { Val = $"heading {i + 1}" },
                new BasedOn { Val = "Normal" },
                new NextParagraphStyle { Val = "Normal" },
                new PrimaryStyle(),
                new StyleParagraphProperties(
                    new KeepNext(),
                    new SpacingBetweenLines { Before = i == 0 ? "360" : "240", After = "120" },
                    new OutlineLevel { Val = i }
                ),
                new StyleRunProperties(new Bold(), new FontSize { Val = hs }, new FontSizeComplexScript { Val = hs })
            ) { Type = StyleValues.Paragraph, StyleId = $"Heading{i + 1}" });
        }

        styles.AppendChild(new Style(
            new StyleName { Val = "List Paragraph" },
            new BasedOn { Val = "Normal" },
            new StyleParagraphProperties(new SpacingBetweenLines { After = "60" }, new ContextualSpacing())
        ) { Type = StyleValues.Paragraph, StyleId = "ListParagraph" });

        styles.AppendChild(new Style(
            new StyleName { Val = "Code" },
            new BasedOn { Val = "Normal" },
            new StyleParagraphProperties(
                new Shading { Val = ShadingPatternValues.Clear, Fill = "F6F6F6" },
                new SpacingBetweenLines { After = "120", Line = "240", LineRule = LineSpacingRuleValues.Auto }
            ),
            new StyleRunProperties(new RunFonts { Ascii = "Courier New", HighAnsi = "Courier New", ComplexScript = "Courier New" }, new FontSize { Val = "18" })
        ) { Type = StyleValues.Paragraph, StyleId = "Code" });

        styles.AppendChild(new Style(
            new StyleName { Val = "caption" },
            new BasedOn { Val = "Normal" },
            new StyleParagraphProperties(new KeepNext(), new SpacingBetweenLines { After = "60" }),
            new StyleRunProperties(new Bold())
        ) { Type = StyleValues.Paragraph, StyleId = "Caption" });

        styles.AppendChild(new Style(
            new StyleName { Val = "Hyperlink" },
            new StyleRunProperties(new W.Color { Val = "0563C1" }, new Underline { Val = UnderlineValues.Single })
        ) { Type = StyleValues.Character, StyleId = "Hyperlink" });

        var border = () => new BorderType[]
        {
            new TopBorder { Val = BorderValues.Single, Size = 4, Color = "AAAAAA" },
            new LeftBorder { Val = BorderValues.Single, Size = 4, Color = "AAAAAA" },
            new BottomBorder { Val = BorderValues.Single, Size = 4, Color = "AAAAAA" },
            new RightBorder { Val = BorderValues.Single, Size = 4, Color = "AAAAAA" },
            new InsideHorizontalBorder { Val = BorderValues.Single, Size = 4, Color = "AAAAAA" },
            new InsideVerticalBorder { Val = BorderValues.Single, Size = 4, Color = "AAAAAA" }
        };
        styles.AppendChild(new Style(
            new StyleName { Val = "Table Grid" },
            new StyleParagraphProperties(new SpacingBetweenLines { After = "0" }),
            new StyleTableProperties(
                new TableBorders(border()),
                new TableCellMarginDefault(
                    new TopMargin { Width = "40", Type = TableWidthUnitValues.Dxa },
                    new TableCellLeftMargin { Width = 100, Type = TableWidthValues.Dxa },
                    new BottomMargin { Width = "40", Type = TableWidthUnitValues.Dxa },
                    new TableCellRightMargin { Width = 100, Type = TableWidthValues.Dxa }
                )
            )
        ) { Type = StyleValues.Table, StyleId = "TableGrid" });

        part.Styles = styles;
        styles.Save();
    }


    static Numbering AddNumbering(MainDocumentPart main)
    {
        var part = main.AddNewPart<NumberingDefinitionsPart>();
        var numbering = new Numbering();

        AbstractNum Build(int id, bool ordered)
        {
            var abs = new AbstractNum(new MultiLevelType { Val = MultiLevelValues.HybridMultilevel }) { AbstractNumberId = id };
            string[] bullets = ["•", "o", "▪"];
            NumberFormatValues[] formats = [NumberFormatValues.Decimal, NumberFormatValues.LowerLetter, NumberFormatValues.LowerRoman];
            for (var lvl = 0; lvl < 9; lvl++)
            {
                var indent = 720 * (lvl + 1);
                var level = new Level(
                    new StartNumberingValue { Val = 1 },
                    new NumberingFormat { Val = ordered ? formats[lvl % 3] : NumberFormatValues.Bullet },
                    new LevelText { Val = ordered ? $"%{lvl + 1}." : bullets[lvl % 3] },
                    new LevelJustification { Val = LevelJustificationValues.Left },
                    new PreviousParagraphProperties(new Indentation { Left = indent.ToString(), Hanging = "360" })
                ) { LevelIndex = lvl };

                if (!ordered && lvl % 3 != 1)
                    level.AppendChild(new NumberingSymbolRunProperties(new RunFonts { Ascii = "Arial", HighAnsi = "Arial", Hint = FontTypeHintValues.Default }));

                abs.AppendChild(level);
            }
            return abs;
        }

        numbering.AppendChild(Build(BulletAbstractId, false));
        numbering.AppendChild(Build(DecimalAbstractId, true));
        part.Numbering = numbering;
        return numbering;
    }
}
