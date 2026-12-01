using System.Globalization;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using XCellValues = DocumentFormat.OpenXml.Spreadsheet.CellValues;
using Shiny.DocumentConvert.Internals;
using M = Shiny.DocumentConvert;

namespace Shiny.DocumentConvert.Writers;

/// <summary>
/// Each table becomes a worksheet. A document without tables gets one sheet with a row per paragraph.
/// </summary>
sealed class XlsxDocumentWriter : IDocumentWriter, IMetadataWriter
{
    // cell format indexes in the stylesheet below
    const uint StyleBold = 1;
    const uint StyleDate = 2;
    const uint StyleDateTime = 3;


    public void Write(M.Document document, Stream output, DocumentConvertOptions options)
    {
        var tables = document.Tables.ToList();
        if (tables.Count == 0)
            tables.Add(TextAsTable(document));

        using var ms = new MemoryStream();
        using (var xlsx = SpreadsheetDocument.Create(ms, SpreadsheetDocumentType.Workbook))
        {
            var workbookPart = xlsx.AddWorkbookPart();
            workbookPart.Workbook = new Workbook();
            var sheets = workbookPart.Workbook.AppendChild(new Sheets());
            AddStylesheet(workbookPart);

            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            uint sheetId = 1;
            foreach (var table in tables)
            {
                var part = workbookPart.AddNewPart<WorksheetPart>();
                part.Worksheet = BuildWorksheet(table);
                part.Worksheet.Save();

                sheets.AppendChild(new Sheet
                {
                    Id = workbookPart.GetIdOfPart(part),
                    SheetId = sheetId,
                    Name = SheetName(table.Name, sheetId, names)
                });
                sheetId++;
            }
            workbookPart.Workbook.Save();

            var metadata = document.Metadata;
            OpenXmlMetadata.Write(xlsx, metadata with { Creator = metadata.Creator ?? "Shiny.DocumentConvert" });
        }
        ms.Position = 0;
        ms.CopyTo(output);
    }


    public void WriteMetadata(byte[] data, Stream output, DocumentMetadata metadata)
        => OpenXmlMetadata.Rewrite(data, output, metadata, word: false);


    static M.Table TextAsTable(M.Document document)
    {
        var table = new M.Table();
        foreach (var block in document.Blocks)
        {
            switch (block)
            {
                case Heading h:
                    var cell = new M.TableCell();
                    cell.Inlines.Add(new TextRun(h.Text) { Bold = true });
                    var row = new M.TableRow();
                    row.Cells.Add(cell);
                    table.Rows.Add(row);
                    break;

                case M.Paragraph p:
                    foreach (var line in p.Text.Split('\n'))
                        table.Rows.Add(new M.TableRow(line));
                    break;

                case ListBlock list:
                    foreach (var item in list.Items)
                        table.Rows.Add(new M.TableRow(new string(' ', item.Level * 2) + item.Text));
                    break;
            }
        }
        return table;
    }


    static Worksheet BuildWorksheet(M.Table table)
    {
        var cols = Math.Max(1, table.ColumnCount);
        var widths = new double[cols];
        var sheetData = new SheetData();

        uint rowIndex = 1;
        foreach (var row in table.Rows)
        {
            var xr = new Row { RowIndex = rowIndex };
            var col = 0;
            foreach (var cell in row.Cells)
            {
                if (col >= cols)
                    break;

                var reference = ColumnName(col) + rowIndex;
                var bold = row.IsHeader || cell.Inlines.OfType<TextRun>().Any(x => x.Bold) && cell.Inlines.OfType<TextRun>().All(x => x.Bold || x.Text.Trim().Length == 0);
                var (xc, length) = BuildCell(cell, reference, bold);
                if (xc != null)
                    xr.AppendChild(xc);

                widths[col] = Math.Max(widths[col], Math.Min(60, length));
                col += Math.Max(1, cell.ColumnSpan);
            }
            sheetData.AppendChild(xr);
            rowIndex++;
        }

        var worksheet = new Worksheet();
        var columns = new Columns();
        for (var i = 0; i < cols; i++)
        {
            columns.AppendChild(new Column
            {
                Min = (uint)(i + 1),
                Max = (uint)(i + 1),
                Width = Math.Max(8, widths[i] + 2),
                CustomWidth = true
            });
        }

        // keep the header row visible while scrolling
        if (table.Rows.Count > 1 && table.Rows[0].IsHeader)
        {
            worksheet.AppendChild(new SheetViews(new SheetView(
                new Pane { VerticalSplit = 1, TopLeftCell = "A2", ActivePane = PaneValues.BottomLeft, State = PaneStateValues.Frozen }
            ) { WorkbookViewId = 0 }));
        }
        worksheet.AppendChild(columns);
        worksheet.AppendChild(sheetData);
        return worksheet;
    }


    static (Cell? Cell, double Length) BuildCell(M.TableCell cell, string reference, bool bold)
    {
        var value = cell.Value ?? (cell.Inlines.Count == 0 ? null : (object)cell.Text);
        if (value is string s && s.Length == 0)
            return (null, 0);

        var xc = new Cell { CellReference = reference };
        double length;
        switch (value)
        {
            case null:
                return (null, 0);

            case bool b:
                xc.DataType = XCellValues.Boolean;
                xc.CellValue = new CellValue(b ? "1" : "0");
                length = 5;
                break;

            case DateTime dt:
                xc.CellValue = new CellValue(dt.ToOADate().ToString("R", CultureInfo.InvariantCulture));
                xc.StyleIndex = dt.TimeOfDay == TimeSpan.Zero ? StyleDate : StyleDateTime;
                length = dt.TimeOfDay == TimeSpan.Zero ? 10 : 19;
                break;

            case DateTimeOffset dto:
                xc.CellValue = new CellValue(dto.UtcDateTime.ToOADate().ToString("R", CultureInfo.InvariantCulture));
                xc.StyleIndex = StyleDateTime;
                length = 19;
                break;

            case double or float or decimal or int or long or short or byte or uint or ulong:
                var number = Convert.ToDouble(value, CultureInfo.InvariantCulture);
                var text = number.ToString("R", CultureInfo.InvariantCulture);
                xc.CellValue = new CellValue(text);
                length = text.Length;
                break;

            default:
                var str = value.ToString() ?? "";
                xc.DataType = XCellValues.InlineString;
                xc.InlineString = new InlineString(new Text(str) { Space = SpaceProcessingModeValues.Preserve });
                length = str.Split('\n').Max(x => x.Length);
                break;
        }

        if (bold && xc.StyleIndex == null)
            xc.StyleIndex = StyleBold;

        return (xc, length);
    }


    static void AddStylesheet(WorkbookPart workbook)
    {
        var part = workbook.AddNewPart<WorkbookStylesPart>();
        part.Stylesheet = new Stylesheet(
            new NumberingFormats(new NumberingFormat { NumberFormatId = 164, FormatCode = "yyyy-mm-dd hh:mm:ss" }) { Count = 1 },
            new Fonts(
                new Font(new FontSize { Val = 11 }, new FontName { Val = "Calibri" }),
                new Font(new Bold(), new FontSize { Val = 11 }, new FontName { Val = "Calibri" })
            ) { Count = 2 },
            new Fills(
                new Fill(new PatternFill { PatternType = PatternValues.None }),
                new Fill(new PatternFill { PatternType = PatternValues.Gray125 })
            ) { Count = 2 },
            new Borders(new Border(new LeftBorder(), new RightBorder(), new TopBorder(), new BottomBorder(), new DiagonalBorder())) { Count = 1 },
            new CellStyleFormats(new CellFormat { NumberFormatId = 0, FontId = 0, FillId = 0, BorderId = 0 }) { Count = 1 },
            new CellFormats(
                new CellFormat { NumberFormatId = 0, FontId = 0, FillId = 0, BorderId = 0, FormatId = 0 },
                new CellFormat { NumberFormatId = 0, FontId = 1, FillId = 0, BorderId = 0, FormatId = 0, ApplyFont = true },
                new CellFormat { NumberFormatId = 14, FontId = 0, FillId = 0, BorderId = 0, FormatId = 0, ApplyNumberFormat = true },
                new CellFormat { NumberFormatId = 164, FontId = 0, FillId = 0, BorderId = 0, FormatId = 0, ApplyNumberFormat = true }
            ) { Count = 4 },
            new CellStyles(new CellStyle { Name = "Normal", FormatId = 0, BuiltinId = 0 }) { Count = 1 }
        );
        part.Stylesheet.Save();
    }


    static string SheetName(string? name, uint index, HashSet<string> used)
    {
        var clean = new string((name ?? "").Where(c => c is not ('[' or ']' or ':' or '*' or '?' or '/' or '\\')).ToArray()).Trim('\'').Trim();
        if (clean.Length == 0)
            clean = $"Sheet{index}";
        if (clean.Length > 31)
            clean = clean[..31];

        var candidate = clean;
        for (var i = 2; !used.Add(candidate); i++)
        {
            var suffix = $" ({i})";
            candidate = (clean.Length + suffix.Length > 31 ? clean[..(31 - suffix.Length)] : clean) + suffix;
        }
        return candidate;
    }


    public static string ColumnName(int index)
    {
        var name = "";
        for (index++; index > 0; index = (index - 1) / 26)
            name = (char)('A' + (index - 1) % 26) + name;
        return name;
    }
}
