using System.Globalization;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using XCellValues = DocumentFormat.OpenXml.Spreadsheet.CellValues;
using Shiny.DocumentConvert.Internals;
using M = Shiny.DocumentConvert;

namespace Shiny.DocumentConvert.Readers;

/// <summary>
/// Every worksheet becomes a <see cref="M.Table"/> named after the sheet. Formulas are read as their cached values.
/// </summary>
sealed class XlsxDocumentReader : IDocumentReader
{
    public M.Document Read(byte[] data, DocumentConvertOptions options)
    {
        using var ms = new MemoryStream(data, false);
        using var xlsx = SpreadsheetDocument.Open(ms, false);
        var workbook = xlsx.WorkbookPart ?? throw new InvalidDataException("The file has no workbook part");

        var doc = new M.Document { Metadata = OpenXmlMetadata.Read(xlsx) };
        var strings = workbook.SharedStringTablePart?.SharedStringTable?.Elements<SharedStringItem>().Select(x => x.InnerText).ToArray() ?? [];
        var dateStyles = DateStyleIndexes(workbook);

        foreach (var sheet in workbook.Workbook?.Sheets?.Elements<Sheet>() ?? [])
        {
            if (sheet.Id?.Value is not { } id || workbook.GetPartById(id) is not WorksheetPart part)
                continue; // chart sheets etc.

            doc.Blocks.Add(ReadSheet(sheet.Name?.Value ?? "Sheet", part, strings, dateStyles));
        }
        return doc;
    }


    public DocumentMetadata ReadMetadata(byte[] data, DocumentConvertOptions options)
    {
        using var ms = new MemoryStream(data, false);
        using var xlsx = SpreadsheetDocument.Open(ms, false);
        return OpenXmlMetadata.Read(xlsx);
    }


    static M.Table ReadSheet(string name, WorksheetPart part, string[] strings, HashSet<uint> dateStyles)
    {
        var table = new M.Table { Name = name };
        var sheetData = part.Worksheet?.GetFirstChild<SheetData>();
        if (sheetData == null)
            return table;

        var rows = new SortedDictionary<uint, SortedDictionary<int, M.TableCell>>();
        uint nextRow = 1;
        foreach (var row in sheetData.Elements<Row>())
        {
            var rowIndex = row.RowIndex?.Value ?? nextRow;
            nextRow = rowIndex + 1;
            var cells = new SortedDictionary<int, M.TableCell>();
            var nextCol = 0;

            foreach (var cell in row.Elements<Cell>())
            {
                var col = cell.CellReference?.Value is { } r ? ColumnIndex(r) : nextCol;
                nextCol = col + 1;
                var value = ReadValue(cell, strings, dateStyles);
                if (value != null)
                    cells[col] = new M.TableCell(value, CellText.Format(value));
            }
            if (cells.Count > 0)
                rows[rowIndex] = cells;
        }

        if (rows.Count == 0)
            return table;

        // pad to a rectangle from the first used row/column
        var minCol = rows.Values.Min(x => x.Keys.Min());
        var maxCol = rows.Values.Max(x => x.Keys.Max());
        var firstRow = rows.Keys.First();
        for (var r = firstRow; r <= rows.Keys.Last(); r++)
        {
            var tr = new M.TableRow();
            rows.TryGetValue(r, out var cells);
            for (var c = minCol; c <= maxCol; c++)
                tr.Cells.Add(cells != null && cells.TryGetValue(c, out var cell) ? cell : new M.TableCell(""));
            table.Rows.Add(tr);
        }

        // a first row of all text over typed data reads as a header
        if (table.Rows.Count > 1 && table.Rows[0].Cells.All(x => x.Value is string or null) && table.Rows[0].Cells.Any(x => x.Text.Length > 0))
            table.Rows[0].IsHeader = true;

        return table;
    }


    static object? ReadValue(Cell cell, string[] strings, HashSet<uint> dateStyles)
    {
        var type = cell.DataType?.Value;
        if (type == XCellValues.InlineString)
            return cell.InlineString?.InnerText;

        var raw = cell.CellValue?.Text;
        if (raw == null)
            return null;

        if (type == XCellValues.SharedString)
            return int.TryParse(raw, out var idx) && idx >= 0 && idx < strings.Length ? strings[idx] : null;

        if (type == XCellValues.Boolean)
            return raw == "1";

        if (type == XCellValues.String || type == XCellValues.Error)
            return raw;

        if (type == XCellValues.Date)
            return DateTime.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var iso) ? iso : raw;

        if (!double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var number))
            return raw;

        if (cell.StyleIndex?.Value is { } style && dateStyles.Contains(style) && number is > -657435 and < 2958466)
            return DateTime.FromOADate(number);

        return number;
    }


    /// <summary>
    /// Cell format indexes whose number format is a date/time (built-in 14-22, 45-47 or a custom format with date tokens).
    /// </summary>
    static HashSet<uint> DateStyleIndexes(WorkbookPart workbook)
    {
        var result = new HashSet<uint>();
        var stylesheet = workbook.WorkbookStylesPart?.Stylesheet;
        var formats = stylesheet?.CellFormats?.Elements<CellFormat>().ToList();
        if (formats == null)
            return result;

        var custom = stylesheet!.NumberingFormats?.Elements<NumberingFormat>()
            .Where(x => x.NumberFormatId?.Value != null)
            .ToDictionary(x => x.NumberFormatId!.Value, x => x.FormatCode?.Value ?? "") ?? [];

        for (var i = 0; i < formats.Count; i++)
        {
            var id = formats[i].NumberFormatId?.Value ?? 0;
            var isDate = id is >= 14 and <= 22 or >= 45 and <= 47
                || (custom.TryGetValue(id, out var code) && IsDateFormat(code));
            if (isDate)
                result.Add((uint)i);
        }
        return result;
    }


    static bool IsDateFormat(string code)
    {
        // strip quoted literals and [colour]/[locale] sections, then look for date tokens
        var cleaned = System.Text.RegularExpressions.Regex.Replace(code, "\"[^\"]*\"|\\[[^\\]]*\\]|\\\\.", "").ToLowerInvariant();
        return cleaned.IndexOfAny(['y', 'd']) >= 0 || (cleaned.Contains('m') && (cleaned.Contains('h') || cleaned.Contains('s')));
    }


    public static int ColumnIndex(string reference)
    {
        var col = 0;
        foreach (var c in reference)
        {
            if (!Char.IsLetter(c))
                break;
            col = col * 26 + (Char.ToUpperInvariant(c) - 'A' + 1);
        }
        return col - 1;
    }
}
