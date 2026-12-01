using System.Text;

namespace Shiny.DocumentConvert;

public abstract class Inline
{
    public static string ToText(IEnumerable<Inline> inlines)
    {
        var sb = new StringBuilder();
        foreach (var inline in inlines)
        {
            switch (inline)
            {
                case TextRun run:
                    sb.Append(run.Text);
                    break;

                case LineBreak:
                    sb.Append('\n');
                    break;
            }
        }
        return sb.ToString();
    }
}


public class TextRun : Inline
{
    public TextRun() { }
    public TextRun(string text) => this.Text = text;

    public string Text { get; set; } = "";
    public bool Bold { get; set; }
    public bool Italic { get; set; }
    public bool Underline { get; set; }
    public bool Strikethrough { get; set; }

    /// <summary>Inline code / monospace</summary>
    public bool Code { get; set; }
    public string? Hyperlink { get; set; }


    public TextRun CloneWith(string text) => new()
    {
        Text = text,
        Bold = this.Bold,
        Italic = this.Italic,
        Underline = this.Underline,
        Strikethrough = this.Strikethrough,
        Code = this.Code,
        Hyperlink = this.Hyperlink
    };


    public bool SameFormat(TextRun other)
        => this.Bold == other.Bold
        && this.Italic == other.Italic
        && this.Underline == other.Underline
        && this.Strikethrough == other.Strikethrough
        && this.Code == other.Code
        && this.Hyperlink == other.Hyperlink;
}


public class LineBreak : Inline;
