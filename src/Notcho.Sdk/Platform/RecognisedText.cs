namespace Notcho.Platform;

/// <summary>A run of text found in a picture, with where it was: from the picture's top-left, in any unit, as long as all agree.</summary>
public readonly record struct TextRun(string Text, double X, double Y, double Width, double Height)
{
    public double MidY => this.Y + this.Height / 2;
}

/// <summary>
/// Putting the runs a text recogniser finds back into reading order: runs side by side (two columns of a table, a label
/// and its value) are one line, joined by a space, left to right; lines go top to bottom. Pure, so it's unit tested;
/// macOS's Vision hands back runs in no promised order, where Windows' OCR already gives lines.
/// </summary>
public static class RecognisedText
{
    /// <summary>
    /// The runs as lines of text. Two runs are on one line when the middle of each is within the other's height, so a
    /// slightly tilted line or a bigger word stays on its line while the next line down doesn't join it.
    /// </summary>
    public static string Join(IEnumerable<TextRun> runs)
    {
        var lines = new List<List<TextRun>>();
        foreach (var run in runs.Where(r => !String.IsNullOrWhiteSpace(r.Text)).OrderBy(r => r.MidY))
        {
            var line = lines.LastOrDefault();
            if (line != null && SameLine(line, run))
                line.Add(run);
            else
                lines.Add([run]);
        }
        return String.Join("\n", lines.Select(l => String.Join(" ", l.OrderBy(r => r.X).Select(r => r.Text.Trim()))));
    }

    static bool SameLine(List<TextRun> line, TextRun run)
    {
        var top = line.Min(r => r.Y);
        var bottom = line.Max(r => r.Y + r.Height);
        var middle = (top + bottom) / 2;
        return run.MidY >= top && run.MidY <= bottom && middle >= run.Y && middle <= run.Y + run.Height;
    }

    /// <summary>The first line with anything on it, for the confirmation: cut to <paramref name="max"/> characters with an ellipsis.</summary>
    public static string FirstLine(string text, int max = 60)
    {
        var first = text.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0) ?? "";
        return first.Length > max ? first[..(max - 1)].TrimEnd() + "…" : first;
    }
}
