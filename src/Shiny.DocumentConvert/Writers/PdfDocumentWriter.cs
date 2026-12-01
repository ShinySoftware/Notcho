using PeachPDF;
using Shiny.DocumentConvert.Internals;
using M = Shiny.DocumentConvert;

namespace Shiny.DocumentConvert.Writers;

/// <summary>
/// Renders the document's HTML (the same markup the HTML writer produces) to PDF with PeachPDF, a pure .NET HTML/CSS
/// layout engine. Page size, orientation and margins come through CSS paged media (@page).
/// </summary>
sealed class PdfDocumentWriter : IDocumentWriter, IMetadataWriter
{
    readonly PdfMetadataWriter metadataWriter = new();


    public void Write(M.Document document, Stream output, DocumentConvertOptions options)
    {
        var (width, height) = PageSizes.Points(options.PageSize, options.PageOrientation);
        var printCss = FormattableString.Invariant($"@page{{size:{width}pt {height}pt;margin:{options.PageMargin}pt}}\n") +
            "body{max-width:none;margin:0;padding:0}\n" +
            "h1,h2,h3,h4,h5,h6{break-after:avoid}\ntr,img{break-inside:avoid}\nthead{display:table-header-group}\n";

        var html = HtmlDocumentWriter.Render(document, options, printCss, textBullets: true);

        var m = document.Metadata;
        var config = new PdfGenerateConfig
        {
            PageSize = PeachPDF.PageSize.Undefined,
            ManualPageWidth = width,
            ManualPageHeight = height,
            PageOrientation = PeachPDF.PageOrientation.Portrait, // size above is already oriented
            EnableXmpMetadata = true, // PDF 2.0 readers prefer XMP over the Info dictionary
            Metadata = new PdfDocumentMetadata
            {
                Title = m.Title,
                Author = m.Author,
                Subject = m.Subject,
                Keywords = m.Keywords,
                Creator = m.Creator ?? "Shiny.DocumentConvert",
                CreationDate = (m.Created ?? DateTimeOffset.UtcNow).UtcDateTime // XMP requires one
            }
        };
        config.SetMargins(0);

        var generator = new PdfGenerator();
        PdfFonts.Apply(generator).GetAwaiter().GetResult();

        // PeachPDF is async but does no I/O for self-contained HTML - this writer runs on a worker thread already
        var pdf = generator.GeneratePdf(html, config, null).GetAwaiter().GetResult();

        using var rendered = new MemoryStream();
        pdf.Save(rendered);

        // custom properties and dates go into the Info dictionary as an incremental update
        if (m.Custom.Count > 0 || m.Modified != null || m.Description != null || m.Category != null)
            this.metadataWriter.WriteMetadata(rendered.ToArray(), output, m);
        else
            rendered.WriteTo(output);
    }


    public void WriteMetadata(byte[] data, Stream output, DocumentMetadata metadata)
        => this.metadataWriter.WriteMetadata(data, output, metadata);
}
