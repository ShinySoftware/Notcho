namespace Shiny.DocumentConvert;

public enum PageSize
{
    A4,
    Letter,
    Legal,
    A3,
    A5
}


public enum PageOrientation
{
    Portrait,
    Landscape
}


public record DocumentConvertOptions
{
    // ---- reading -----------------------------------------------------------------------------------

    /// <summary>CSV field delimiter. Null detects comma, semicolon, tab or pipe from the first line.</summary>
    public char? CsvDelimiter { get; init; }

    /// <summary>Treat the first CSV row as a header row.</summary>
    public bool CsvHasHeader { get; init; } = true;

    /// <summary>
    /// Convert numeric, boolean and ISO date text from CSV into typed cells (so Excel output gets real numbers).
    /// </summary>
    public bool DetectCellTypes { get; init; } = true;

    /// <summary>Extract embedded images from Word, HTML (data URIs) and PDF.</summary>
    public bool IncludeImages { get; init; } = true;

    /// <summary>Text encoding for CSV, HTML, Markdown and text input. Null detects from the BOM, falling back to UTF-8.</summary>
    public System.Text.Encoding? Encoding { get; init; }

    // ---- writing -----------------------------------------------------------------------------------

    /// <summary>
    /// Which table (spreadsheet sheet) to write when the output is CSV, which holds a single table. Defaults to the first.
    /// </summary>
    public int CsvTableIndex { get; init; }

    /// <summary>CSV output delimiter. Defaults to comma.</summary>
    public char CsvOutputDelimiter { get; init; } = ',';

    public PageSize PageSize { get; init; } = PageSize.A4;
    public PageOrientation PageOrientation { get; init; } = PageOrientation.Portrait;

    /// <summary>Page margin in points (1/72 inch) for PDF and Word output.</summary>
    public double PageMargin { get; init; } = 56; // ~2cm

    /// <summary>Body font for PDF and Word output.</summary>
    public string FontFamily { get; init; } = "Arial";

    /// <summary>Body font size in points.</summary>
    public double FontSize { get; init; } = 11;

    // ---- metadata ----------------------------------------------------------------------------------

    /// <summary>Copy the source metadata (title, author, dates...) to the output.</summary>
    public bool PreserveMetadata { get; init; } = true;

    /// <summary>Values written on top of (or instead of) the source metadata.</summary>
    public DocumentMetadata? MetadataOverrides { get; init; }


    public static DocumentConvertOptions Default { get; } = new();
}
