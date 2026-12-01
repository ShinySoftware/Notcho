using System.Text.RegularExpressions;

namespace Shiny.DocumentConvert.Internals;

/// <summary>
/// Some writers (Apple's Cocoa text system, text pasted from elsewhere) type the bullet or number into the
/// paragraph instead of using real list markup. Turns runs of such paragraphs into lists: any paragraph starting with
/// a bullet glyph, and two or more consecutively numbered paragraphs ("1 Plan", "2. Execute").
/// </summary>
static partial class ListInference
{
    public static void Apply(List<Block> blocks)
    {
        for (var i = 0; i < blocks.Count; i++)
        {
            if (Marker(blocks[i]) is not { } first)
                continue;

            var run = new List<(Paragraph Paragraph, Match Match)> { ((Paragraph)blocks[i], first) };
            var ordered = first.Groups["n"].Success;
            for (var j = i + 1; j < blocks.Count && Marker(blocks[j]) is { } next && next.Groups["n"].Success == ordered; j++)
            {
                if (ordered && int.Parse(next.Groups["n"].Value) != int.Parse(run[^1].Match.Groups["n"].Value) + 1)
                    break;
                run.Add(((Paragraph)blocks[j], next));
            }

            // a lone "3 apples" is a sentence, not a list
            if (ordered && run.Count < 2)
                continue;

            var list = new ListBlock { Ordered = ordered };
            foreach (var (paragraph, match) in run)
            {
                var item = new ListItem();
                item.Inlines.AddRange(Strip(paragraph.Inlines, match.Length));
                list.Items.Add(item);
            }
            blocks.RemoveRange(i, run.Count);
            blocks.Insert(i, list);
        }
    }


    static Match? Marker(Block block)
    {
        if (block is not Paragraph { IsPreformatted: false } p)
            return null;
        var match = MarkerRegex().Match(p.Text);
        return match.Success ? match : null;
    }


    // drop the first `count` characters, keeping the formatting of what's left
    static IEnumerable<Inline> Strip(List<Inline> inlines, int count)
    {
        foreach (var inline in inlines)
        {
            if (count > 0 && inline is TextRun run)
            {
                if (run.Text.Length <= count)
                {
                    count -= run.Text.Length;
                    continue;
                }
                yield return run.CloneWith(run.Text[count..]);
                count = 0;
                continue;
            }
            if (count > 0 && inline is LineBreak)
            {
                count--;
                continue;
            }
            yield return inline;
        }
    }


    [GeneratedRegex(@"^\s*(?:[•◦▪▫●○■□‣⁃·]|(?<n>\d{1,3})[.)]?)\s+(?=\S)")]
    private static partial Regex MarkerRegex();
}
