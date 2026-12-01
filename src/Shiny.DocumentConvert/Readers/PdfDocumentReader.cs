using System.Text.RegularExpressions;
using Shiny.DocumentConvert.Internals;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.DocumentLayoutAnalysis;
using UglyToad.PdfPig.DocumentLayoutAnalysis.PageSegmenter;
using UglyToad.PdfPig.DocumentLayoutAnalysis.WordExtractor;
using M = Shiny.DocumentConvert;

namespace Shiny.DocumentConvert.Readers;

/// <summary>
/// PDF has no structure, only positioned glyphs. Words are grouped into text blocks (Docstrum), put into reading
/// order by geometry (XY-cut), then classified: larger-than-body text becomes headings, bullet/number prefixed lines
/// become lists (nested by indentation) and aligned rows of single-line cells become tables.
/// </summary>
sealed partial class PdfDocumentReader : IDocumentReader
{
    public M.Document Read(byte[] data, DocumentConvertOptions options)
    {
        using var pdf = PdfDocument.Open(data);
        var doc = new M.Document { Metadata = ReadMetadata(pdf) };

        var pages = pdf.GetPages().ToList();
        var bodySize = BodyFontSize(pages);

        for (var i = 0; i < pages.Count; i++)
        {
            if (i > 0)
                doc.Blocks.Add(new PageBreak());

            var page = pages[i];
            var words = NearestNeighbourWordExtractor.Instance.GetWords(page.Letters).ToList();
            var blocks = words.Count == 0 ? [] : DocstrumBoundingBoxes.Instance.GetBlocks(words);
            var blockLines = blocks.Select(b => ByBaseline(b).ToList()).ToList();
            var marked = JoinListMarkers(blockLines);
            var segments = blockLines.SelectMany(b => Split(b, marked)).ToList();
            var list = new ListState();

            var items = new List<PageItem>();
            foreach (var (table, box, used) in DetectTables(segments, marked))
            {
                foreach (var segment in segments)
                    segment.RemoveAll(used.Contains);
                segments.RemoveAll(x => x.Count == 0);
                items.Add(new PageItem(box, () =>
                {
                    list.Flush(doc);
                    doc.Blocks.Add(table);
                }));
            }
            foreach (var segment in segments)
                items.Add(new PageItem(BoxOf(segment), () => AddTextBlock(doc, segment, bodySize, list, marked)));

            if (options.IncludeImages)
            {
                foreach (var image in SafeImages(page))
                {
                    if (ToImageBlock(image) is { } img)
                    {
                        var b = image.BoundingBox;
                        items.Add(new PageItem(new Box(b.Left, b.Bottom, b.Right, b.Top), () =>
                        {
                            list.Flush(doc);
                            doc.Blocks.Add(img);
                        }));
                    }
                }
            }

            // generators don't draw in reading order (PeachPDF draws tables and lists first), so order by geometry
            foreach (var item in XyCut(items))
                item.Emit();
            list.Flush(doc);
        }
        return doc;
    }


    record struct Box(double Left, double Bottom, double Right, double Top)
    {
        public double CenterX => (this.Left + this.Right) / 2;
        public Box Union(Box other) => new(Math.Min(this.Left, other.Left), Math.Min(this.Bottom, other.Bottom), Math.Max(this.Right, other.Right), Math.Max(this.Top, other.Top));
    }


    record PageItem(Box Box, Action Emit);


    sealed class ListState
    {
        public ListBlock? Block;
        public List<double> Indents = [];

        public void Flush(M.Document doc)
        {
            if (this.Block != null)
                doc.Blocks.Add(this.Block);
            this.Block = null;
            this.Indents = [];
        }

        /// <summary>
        /// Nesting comes from indentation: each distinct left edge (within a few points) is one level deeper.
        /// </summary>
        public int Level(double left)
        {
            var index = this.Indents.FindIndex(x => Math.Abs(x - left) < 4);
            if (index < 0)
            {
                this.Indents.Add(left);
                this.Indents.Sort();
                index = this.Indents.FindIndex(x => Math.Abs(x - left) < 4);
            }
            return index;
        }
    }


    static Box BoxOf(List<TextLine> lines)
        => lines.Select(l => new Box(l.BoundingBox.Left, l.BoundingBox.Bottom, l.BoundingBox.Right, l.BoundingBox.Top)).Aggregate((a, b) => a.Union(b));


    /// <summary>
    /// Recursive XY-cut: split at the widest horizontal or vertical band of whitespace, top-to-bottom /
    /// left-to-right, until nothing more can be split. Columns come out one after the other.
    /// </summary>
    static List<PageItem> XyCut(List<PageItem> items)
    {
        if (items.Count <= 1)
            return items;

        // widest gap between vertical extents (rows)
        var byTop = items.OrderByDescending(x => x.Box.Top).ToList();
        double hGap = 0, hAt = 0, lowest = byTop[0].Box.Bottom;
        foreach (var item in byTop.Skip(1))
        {
            if (lowest - item.Box.Top > hGap)
            {
                hGap = lowest - item.Box.Top;
                hAt = lowest;
            }
            lowest = Math.Min(lowest, item.Box.Bottom);
        }

        // widest gap between horizontal extents (columns)
        var byLeft = items.OrderBy(x => x.Box.Left).ToList();
        double vGap = 0, vAt = 0, rightmost = byLeft[0].Box.Right;
        foreach (var item in byLeft.Skip(1))
        {
            if (item.Box.Left - rightmost > vGap)
            {
                vGap = item.Box.Left - rightmost;
                vAt = rightmost;
            }
            rightmost = Math.Max(rightmost, item.Box.Right);
        }

        // a column gutter has to be wider than the gap between words
        if (vGap > 10 && vGap > hGap)
            return [.. XyCut(byLeft.Where(x => x.Box.Left < vAt + 0.01).ToList()), .. XyCut(byLeft.Where(x => x.Box.Left >= vAt + 0.01).ToList())];

        if (hGap > 0)
            return [.. XyCut(byTop.Where(x => x.Box.Top > hAt - 0.01).ToList()), .. XyCut(byTop.Where(x => x.Box.Top <= hAt - 0.01).ToList())];

        return items.OrderByDescending(x => x.Box.Top).ThenBy(x => x.Box.Left).ToList();
    }


    /// <summary>
    /// A table is two or more consecutive rows of single-line cells with the same number of columns, where each
    /// column lines up (left, right or centre) from row to row. Cells inside one text line are split at wide gaps.
    /// Lines of a multi-line block only take part when they have such gaps (Docstrum merged a whole table), so
    /// side-by-side text columns don't turn into tables. Multi-line cells aren't recognised.
    /// </summary>
    static IEnumerable<(Table Table, Box Box, HashSet<TextLine> Used)> DetectTables(List<List<TextLine>> segments, HashSet<TextLine> marked)
    {
        var cells = new List<Cell>();
        var others = new List<Box>();
        foreach (var segment in segments)
        {
            foreach (var line in segment)
            {
                var phrases = new List<List<Word>>();
                var phrase = new List<Word>();
                foreach (var word in line.Words.OrderBy(w => w.BoundingBox.Left))
                {
                    // a cell gap is wider than a space (about a quarter em)
                    if (phrase.Count > 0 && word.BoundingBox.Left - phrase[^1].BoundingBox.Right > Math.Max(WordSize(word), WordSize(phrase[^1])) * 0.5)
                    {
                        phrases.Add(phrase);
                        phrase = [];
                    }
                    phrase.Add(word);
                }
                if (phrase.Count > 0)
                    phrases.Add(phrase);

                // a bullet tabbed away from its text isn't a column
                if ((segment.Count == 1 || phrases.Count > 1) && !ListItem(line, marked, out _, out _))
                    cells.AddRange(phrases.Select(x => new Cell(line, x, PhraseBox(x))));
                else
                    others.Add(new Box(line.BoundingBox.Left, line.BoundingBox.Bottom, line.BoundingBox.Right, line.BoundingBox.Top));
            }
        }

        // rows: cells sharing a baseline
        var rows = new List<List<Cell>>();
        foreach (var cell in cells.OrderByDescending(x => x.Box.Bottom))
        {
            var row = rows.FirstOrDefault(r => Math.Abs(r[0].Box.Bottom - cell.Box.Bottom) < Math.Min(r[0].Box.Top - r[0].Box.Bottom, cell.Box.Top - cell.Box.Bottom) * 0.5);
            if (row == null)
                rows.Add([cell]);
            else
                row.Add(cell);
        }
        foreach (var row in rows)
            row.Sort((a, b) => a.Box.Left.CompareTo(b.Box.Left));

        var candidates = rows.Where(r => r.Count >= 2).ToList();
        others.AddRange(rows.Where(r => r.Count < 2).Select(r => r[0].Box));

        var start = 0;
        while (start < candidates.Count)
        {
            var end = start + 1;
            while (end < candidates.Count && Continues(candidates[end - 1], candidates[end], others))
                end++;

            if (end - start >= 2)
            {
                var table = new Table();
                var box = candidates[start][0].Box;
                var used = new HashSet<TextLine>();
                foreach (var r in candidates.Skip(start).Take(end - start))
                {
                    var row = new TableRow { IsHeader = r.All(c => c.Words.SelectMany(w => w.Letters).Count(IsBold) > c.Words.Sum(w => w.Letters.Count) / 2) };
                    foreach (var c in r)
                    {
                        var text = String.Join(" ", c.Words.Select(w => w.Text));
                        row.Cells.Add(CellText.Detect(text) is { } value ? new TableCell(value, text) : new TableCell(text));
                        box = box.Union(c.Box);
                        used.Add(c.Line);
                    }
                    table.Rows.Add(row);
                }
                // a header row only counts at the top
                for (var j = 1; j < table.Rows.Count; j++)
                    table.Rows[j].IsHeader = table.Rows[j].IsHeader && table.Rows[j - 1].IsHeader;

                yield return (table, box, used);
            }
            start = end;
        }
    }


    record Cell(TextLine Line, List<Word> Words, Box Box);


    static double WordSize(Word word) => word.Letters.Count == 0 ? word.BoundingBox.Height : word.Letters.Max(x => x.PointSize);


    static Box PhraseBox(List<Word> words)
        => words.Select(w => new Box(w.BoundingBox.Left, w.BoundingBox.Bottom, w.BoundingBox.Right, w.BoundingBox.Top)).Aggregate((a, b) => a.Union(b));


    static bool Continues(List<Cell> above, List<Cell> below, List<Box> others)
    {
        if (above.Count != below.Count)
            return false;

        var height = above.Max(x => x.Box.Top - x.Box.Bottom);
        var gap = above.Min(x => x.Box.Bottom) - below.Max(x => x.Box.Top);
        if (gap > height * 3)
            return false;

        for (var i = 0; i < above.Count; i++)
        {
            var a = above[i].Box;
            var b = below[i].Box;
            if (Math.Abs(a.Left - b.Left) > 4 && Math.Abs(a.Right - b.Right) > 4 && Math.Abs(a.CenterX - b.CenterX) > 4)
                return false;
        }

        // nothing else between the two rows
        var top = above.Min(x => x.Box.Bottom);
        var bottom = below.Max(x => x.Box.Top);
        return !others.Any(o => (o.Top + o.Bottom) / 2 < top && (o.Top + o.Bottom) / 2 > bottom);
    }


    public DocumentMetadata ReadMetadata(byte[] data, DocumentConvertOptions options)
    {
        using var pdf = PdfDocument.Open(data);
        return ReadMetadata(pdf);
    }


    static DocumentMetadata ReadMetadata(PdfDocument pdf)
    {
        var info = pdf.Information;
        var custom = new Dictionary<string, string>();
        string[] standard = ["Title", "Author", "Subject", "Keywords", "Creator", "Producer", "CreationDate", "ModDate", "Trapped"];
        foreach (var (key, token) in info.DocumentInformationDictionary?.Data ?? new Dictionary<string, UglyToad.PdfPig.Tokens.IToken>())
        {
            if (standard.Contains(key))
                continue;
            if (token is UglyToad.PdfPig.Tokens.StringToken s)
                custom[key] = s.Data;
            else if (token is UglyToad.PdfPig.Tokens.HexToken h)
                custom[key] = h.Data;
        }

        return new DocumentMetadata
        {
            Title = Clean(info.Title),
            Author = Clean(info.Author),
            Subject = Clean(info.Subject),
            Keywords = Clean(info.Keywords),
            Creator = Clean(info.Creator),
            Producer = Clean(info.Producer),
            Created = info.GetCreatedDateTimeOffset(),
            Modified = info.GetModifiedDateTimeOffset(),
            PageCount = pdf.NumberOfPages,
            Custom = custom
        };
    }


    static string? Clean(string? value) => String.IsNullOrWhiteSpace(value) ? null : value.Trim();


    /// <summary>
    /// Docstrum happily merges a heading with the paragraph below it. Split a block wherever the font size or weight
    /// changes, the line gap opens up, or a new list item starts.
    /// </summary>
    static IEnumerable<List<TextLine>> Split(List<TextLine> blockLines, HashSet<TextLine> marked)
    {
        var current = new List<TextLine>();
        TextLine? previous = null;
        foreach (var line in blockLines)
        {
            if (previous != null)
            {
                var prevSize = AverageSize(previous);
                var size = AverageSize(line);
                var gap = previous.BoundingBox.Bottom - line.BoundingBox.Top;
                var newParagraph = Math.Abs(size - prevSize) > prevSize * 0.1
                    || IsBoldLine(line) != IsBoldLine(previous)
                    || gap > Math.Max(previous.BoundingBox.Height, line.BoundingBox.Height) * 0.9
                    || ListItem(line, marked, out _, out _);

                if (newParagraph && current.Count > 0)
                {
                    yield return current;
                    current = [];
                }
            }
            current.Add(line);
            previous = line;
        }
        if (current.Count > 0)
            yield return current;
    }


    /// <summary>
    /// Word processors tab the text away from its bullet or number, and Docstrum then puts the markers in a column of
    /// their own. Join each marker-only line to the text on the same baseline just right of it. Returns the joined
    /// lines, whose first word is the marker (a bare "1" doesn't match the prefix pattern by itself).
    /// </summary>
    static HashSet<TextLine> JoinListMarkers(List<List<TextLine>> blockLines)
    {
        var marked = new HashSet<TextLine>();
        var all = blockLines.SelectMany((lines, b) => lines.Select(l => (Block: b, Line: l))).ToList();
        foreach (var (markerBlock, marker) in all.Where(x => MarkerOnlyRegex().IsMatch(x.Line.Text.Trim())).ToList())
        {
            var size = AverageSize(marker);

            // a marker starts its line - a number with text to its left is a table cell
            if (all.Any(x => x.Line != marker && Math.Abs(x.Line.BoundingBox.Bottom - marker.BoundingBox.Bottom) < size * 0.4 && x.Line.BoundingBox.Right <= marker.BoundingBox.Left))
                continue;

            var target = all
                .Where(x => x.Line != marker
                    && blockLines[x.Block].Contains(x.Line)
                    && !MarkerOnlyRegex().IsMatch(x.Line.Text.Trim())
                    && Math.Abs(x.Line.BoundingBox.Bottom - marker.BoundingBox.Bottom) < size * 0.4
                    && x.Line.BoundingBox.Left > marker.BoundingBox.Right
                    && x.Line.BoundingBox.Left - marker.BoundingBox.Right < size * 4)
                .OrderBy(x => x.Line.BoundingBox.Left)
                .FirstOrDefault();
            if (target.Line == null)
                continue;

            var joined = new TextLine([.. marker.Words, .. target.Line.Words]);
            var lines = blockLines[target.Block];
            lines[lines.IndexOf(target.Line)] = joined;
            blockLines[markerBlock].Remove(marker);
            marked.Add(joined);
            all[all.FindIndex(x => x.Line == target.Line)] = (target.Block, joined);
        }
        blockLines.RemoveAll(x => x.Count == 0);
        return marked;
    }


    static bool ListItem(TextLine line, HashSet<TextLine> marked, out bool ordered, out string text)
    {
        if (marked.Contains(line))
        {
            ordered = Char.IsDigit(line.Words[0].Text[0]);
            text = String.Join(" ", line.Words.Skip(1).Select(w => w.Text));
            return true;
        }
        text = line.Text.Trim();
        var match = ListPrefixRegex().Match(text);
        ordered = match.Success && Char.IsDigit(text[0]);
        if (match.Success)
            text = text[match.Length..].Trim();
        return match.Success;
    }


    // Docstrum can put a short line and the heading above it in one TextLine, or split one row of a table into
    // several TextLines - regroup the block's words by baseline
    static IEnumerable<TextLine> ByBaseline(TextBlock block)
    {
        var groups = new List<List<Word>>();
        foreach (var word in block.TextLines.SelectMany(l => l.Words).OrderByDescending(w => w.BoundingBox.Bottom).ThenBy(w => w.BoundingBox.Left))
        {
            var group = groups.FirstOrDefault(g => Math.Abs(g[0].BoundingBox.Bottom - word.BoundingBox.Bottom) < Math.Min(g[0].BoundingBox.Height, word.BoundingBox.Height) * 0.5);
            if (group == null)
                groups.Add([word]);
            else
                group.Add(word);
        }
        return groups.Select(g => new TextLine(g.OrderBy(w => w.BoundingBox.Left).ToList()));
    }


    static double AverageSize(TextLine line)
    {
        var letters = line.Words.SelectMany(w => w.Letters).Where(l => !String.IsNullOrWhiteSpace(l.Value)).ToList();
        return letters.Count == 0 ? 0 : letters.Average(x => x.PointSize);
    }


    static bool IsBoldLine(TextLine line)
    {
        var letters = line.Words.SelectMany(w => w.Letters).ToList();
        return letters.Count > 0 && letters.Count(IsBold) > letters.Count / 2;
    }


    static void AddTextBlock(M.Document doc, List<TextLine> textLines, double bodySize, ListState list, HashSet<TextLine> marked)
    {
        var letters = textLines.SelectMany(l => l.Words).SelectMany(w => w.Letters).Where(l => !String.IsNullOrWhiteSpace(l.Value)).ToList();
        if (letters.Count == 0)
            return;

        var size = letters.Average(x => x.PointSize);
        var bold = letters.Count(IsBold) > letters.Count / 2;
        var lines = textLines.Select(l => (Text: l.Text.Trim(), l.BoundingBox.Left)).Where(x => x.Text.Length > 0).ToList();

        // list items: every line that starts with a bullet or number starts an item
        if (ListItem(textLines[0], marked, out var ordered, out _))
        {
            if (list.Block == null || (list.Block.Ordered != ordered && list.Level(textLines[0].BoundingBox.Left) == 0))
            {
                list.Flush(doc);
                list.Block = new ListBlock { Ordered = ordered };
            }
            foreach (var line in textLines)
            {
                if (ListItem(line, marked, out _, out var itemText))
                    list.Block.Items.Add(new M.ListItem(itemText, list.Level(line.BoundingBox.Left)));
                else if (list.Block.Items.Count > 0)
                    list.Block.Items[^1].Inlines.Add(new TextRun(" " + line.Text.Trim()));
            }
            return;
        }

        list.Flush(doc);

        var text = JoinLines(lines.Select(x => x.Text).ToList());
        var level = size >= bodySize * 1.6 ? 1
            : size >= bodySize * 1.3 ? 2
            : size >= bodySize * 1.12 || (bold && lines.Count == 1 && text.Length < 120) ? 3
            : 0;

        if (level > 0 && text.Length < 200)
        {
            doc.Blocks.Add(new Heading(level, text));
            return;
        }

        var p = new M.Paragraph();
        p.Inlines.Add(new TextRun(text) { Bold = bold });
        doc.Blocks.Add(p);
    }


    // re-join hyphenated line ends
    static string JoinLines(List<string> lines)
    {
        var sb = new System.Text.StringBuilder();
        foreach (var line in lines)
        {
            if (sb.Length > 0)
            {
                if (sb[^1] == '-' && sb.Length > 1 && Char.IsLetter(sb[^2]) && line.Length > 0 && Char.IsLower(line[0]))
                    sb.Length--;
                else
                    sb.Append(' ');
            }
            sb.Append(line);
        }
        return sb.ToString();
    }


    static bool IsBold(Letter letter)
        => letter.FontDetails?.IsBold == true
        || (letter.FontName?.Contains("Bold", StringComparison.OrdinalIgnoreCase) ?? false)
        || (letter.FontName?.Contains("Black", StringComparison.OrdinalIgnoreCase) ?? false);


    /// <summary>
    /// The most common glyph size across the document is the body text size.
    /// </summary>
    static double BodyFontSize(List<Page> pages)
    {
        var sizes = pages
            .SelectMany(p => p.Letters)
            .Where(l => !String.IsNullOrWhiteSpace(l.Value))
            .GroupBy(l => Math.Round(l.PointSize * 2) / 2)
            .OrderByDescending(g => g.Count())
            .FirstOrDefault();

        return sizes?.Key is > 0 and var s ? s : 11;
    }


    static IEnumerable<IPdfImage> SafeImages(Page page)
    {
        try
        {
            return page.GetImages().ToList();
        }
        catch (Exception)
        {
            return []; // malformed image streams shouldn't stop the text
        }
    }


    static ImageBlock? ToImageBlock(IPdfImage image)
    {
        byte[]? bytes = null;
        string contentType = "image/png";

        if (image.TryGetPng(out var png))
        {
            bytes = png;
        }
        else
        {
            var raw = image.RawBytes.ToArray();
            if (raw.Length > 3 && raw[0] == 0xFF && raw[1] == 0xD8)
            {
                bytes = raw;
                contentType = "image/jpeg";
            }
        }
        if (bytes == null)
            return null;

        return new ImageBlock
        {
            Data = bytes,
            ContentType = contentType,
            Width = image.BoundingBox.Width,
            Height = image.BoundingBox.Height
        };
    }


    [GeneratedRegex(@"^([•◦▪▫●○■□‣⁃·–\-\*]|\d{1,3}[.)])\s+")]
    private static partial Regex ListPrefixRegex();


    [GeneratedRegex(@"^([•◦▪▫●○■□‣⁃·–\-\*]|\d{1,3}[.)]?)$")]
    private static partial Regex MarkerOnlyRegex();
}
