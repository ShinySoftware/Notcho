namespace Shiny.DocumentConvert;

/// <summary>
/// Format-neutral document. Every reader produces one and every writer consumes one, so any input format can be
/// written to any output format. You can also build one in code and write it out.
/// </summary>
public class Document
{
    public DocumentMetadata Metadata { get; set; } = new();
    public List<Block> Blocks { get; } = [];


    public IEnumerable<Table> Tables => this.Blocks.OfType<Table>();


    /// <summary>
    /// All text with blocks separated by blank lines.
    /// </summary>
    public string ToPlainText() => Writers.TextDocumentWriter.Render(this);
}
