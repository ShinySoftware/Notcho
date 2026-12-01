namespace Shiny.DocumentConvert;

public abstract class Block;


public enum TextAlignment
{
    Left,
    Center,
    Right,
    Justify
}


public class Heading : Block
{
    public Heading() { }
    public Heading(int level, string text)
    {
        this.Level = level;
        this.Inlines.Add(new TextRun(text));
    }

    /// <summary>1 (largest) to 6</summary>
    public int Level { get; set; } = 1;
    public List<Inline> Inlines { get; } = [];
    public string Text => Inline.ToText(this.Inlines);
}


public class Paragraph : Block
{
    public Paragraph() { }
    public Paragraph(string text) => this.Inlines.Add(new TextRun(text));

    public List<Inline> Inlines { get; } = [];
    public TextAlignment Alignment { get; set; }

    /// <summary>Preformatted / code block - whitespace is significant</summary>
    public bool IsPreformatted { get; set; }
    public string Text => Inline.ToText(this.Inlines);
}


public class ListBlock : Block
{
    public bool Ordered { get; set; }
    public List<ListItem> Items { get; } = [];
}


public class ListItem
{
    public ListItem() { }
    public ListItem(string text, int level = 0)
    {
        this.Level = level;
        this.Inlines.Add(new TextRun(text));
    }

    /// <summary>Nesting depth, 0 = top level</summary>
    public int Level { get; set; }
    public List<Inline> Inlines { get; } = [];
    public string Text => Inline.ToText(this.Inlines);
}


public class Table : Block
{
    /// <summary>Sheet name for spreadsheets / caption for documents</summary>
    public string? Name { get; set; }
    public List<TableRow> Rows { get; } = [];

    public int ColumnCount => this.Rows.Count == 0 ? 0 : this.Rows.Max(x => x.Cells.Sum(c => Math.Max(1, c.ColumnSpan)));
}


public class TableRow
{
    public TableRow() { }
    public TableRow(params string[] cells)
    {
        foreach (var cell in cells)
            this.Cells.Add(new TableCell(cell));
    }

    public bool IsHeader { get; set; }
    public List<TableCell> Cells { get; } = [];
}


public class TableCell
{
    public TableCell() { }
    public TableCell(string text) => this.Inlines.Add(new TextRun(text));
    public TableCell(object? value, string text)
    {
        this.Value = value;
        this.Inlines.Add(new TextRun(text));
    }

    public List<Inline> Inlines { get; } = [];

    /// <summary>
    /// Typed value for spreadsheets: double, decimal, int, long, bool, DateTime or string. Null means use the text.
    /// </summary>
    public object? Value { get; set; }
    public int ColumnSpan { get; set; } = 1;
    public string Text => Inline.ToText(this.Inlines);
}


public class ImageBlock : Block
{
    public required byte[] Data { get; set; }

    /// <summary>image/png, image/jpeg...</summary>
    public required string ContentType { get; set; }
    public string? AltText { get; set; }

    /// <summary>Display width in points (1/72 inch), null for natural size</summary>
    public double? Width { get; set; }

    /// <summary>Display height in points (1/72 inch), null for natural size</summary>
    public double? Height { get; set; }
}


public class PageBreak : Block;


public class HorizontalRule : Block;
