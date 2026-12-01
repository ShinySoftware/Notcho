# Shiny.DocumentConvert

Convert between Word (docx), Excel (xlsx), CSV, HTML, PDF, Markdown and plain text, and read/write document properties. Pure managed code on MIT/Apache/BSD-licensed libraries (Open XML SDK, PdfPig, PeachPDF, AngleSharp), so it runs anywhere .NET runs.

```csharp
services.AddDocumentConvert();

// IDocumentConverter converter
await converter.ConvertFileAsync("report.docx", "report.pdf", new DocumentConvertOptions
{
    PageSize = PageSize.Letter,
    MetadataOverrides = new DocumentMetadata { Author = "Finance" }
});

await converter.ConvertFileAsync("data.csv", "data.xlsx");          // numbers/dates become typed cells
var doc = await converter.ReadFileAsync("page.html");               // format-neutral Document model
await converter.WriteFileAsync(doc, "page.md");

var props = await converter.GetMetadataAsync("report.docx");        // title, author, dates, page count...
await converter.WriteMetadataAsync("report.pdf", new DocumentMetadata { Title = "Q3" });
```

Every reader produces a `Document` (headings, paragraphs with bold/italic/links, lists, tables, images, page breaks) and every writer consumes one, so any input converts to any output. You can also build a `Document` in code.

PDF output is rendered by [PeachPDF](https://github.com/jhaygood86/PeachPDF), a pure .NET HTML/CSS layout engine: the document is turned into the same HTML the HTML writer produces and laid out with CSS paged media (page size, margins, headers repeating across pages, bookmarks from headings, XMP metadata). System fonts are discovered automatically; add your own with `PdfFonts.Add(bytes)` / `PdfFonts.MapFamily("Arial", "Roboto")` - recommended on iOS.

PDF metadata updates are appended as a standard PDF incremental update: the original bytes are never rewritten, so forms, bookmarks, tagging and signatures' covered ranges stay intact. Encrypted PDFs are refused.

Fidelity notes: PDF input is text-based - structure is inferred from the layout: headings from font size, lists from bullets / numbers (nested by indentation), tables from rows of aligned single-line cells, and reading order from the page geometry (columns one after another). Multi-line table cells, inline bold/italic and scanned pages (no OCR) don't come through. Word and HTML input also recognise hand-made structure (big bold text without a heading style, paragraphs starting with "•" or "1", "2", ...). Word/PDF output uses clean built-in styles rather than reproducing the source layout pixel for pixel.
