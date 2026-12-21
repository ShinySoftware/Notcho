using System.Globalization;

namespace Notcho.Services;

/// <summary>One row of a clean in the history: which, by its id, the bytes it freed and the files it deleted.</summary>
/// <param name="Files">0 when it isn't known: a clean from before files were counted, or one another program did (Finder, Xcode).</param>
public sealed record TidyRunRow(string Id, long Bytes, int Files = 0);

/// <summary>
/// A clean that ran, as the tab's History lists it: when, whether by itself, and what each row freed. A clean that found
/// nothing is kept too, so an automatic one can be seen to have run.
/// </summary>
/// <param name="ByItself">An automatic clean, rather than one asked for on the tab.</param>
/// <param name="Stopped">Stop ended it before its end: what it had freed by then is counted.</param>
/// <param name="Failed">The files that couldn't be deleted, and stayed.</param>
/// <param name="Rows">
/// The rows that freed something, in the order cleaned; and the Mac's Trash with no bytes when Finder emptied it, as its
/// size can't be known.
/// </param>
public sealed record TidyRun(DateTimeOffset At, bool ByItself, bool Stopped, int Failed, IReadOnlyList<TidyRunRow> Rows)
{
    /// <summary>The most runs kept: the oldest go first.</summary>
    public const int MostKept = 100;

    /// <summary>What the whole clean freed, in bytes.</summary>
    public long Bytes => this.Rows.Sum(r => r.Bytes);

    /// <summary>The files the whole clean deleted, or 0 when they weren't counted.</summary>
    public int Files => this.Rows.Sum(r => r.Files);

    /// <summary>It emptied a Trash whose size couldn't be read, so it freed more than <see cref="Bytes"/> says.</summary>
    public bool EmptiedTrash => this.Rows.Any(r => r is { Id: TidyService.TrashId, Bytes: 0, Files: 0 });

    /// <summary>The history with a run added: newest first, and no more than <see cref="MostKept"/>.</summary>
    public static IReadOnlyList<TidyRun> Add(IReadOnlyList<TidyRun> history, TidyRun run) => [run, .. history.Take(MostKept - 1)];

    /// <summary>
    /// The run as one stored line: when (Unix seconds), by itself, stopped, the files left, and its rows (comma separated,
    /// each <c>id:bytes:files</c>, or <c>id:bytes</c> from before files were counted). A row id never holds a bar, a comma or a colon.
    /// </summary>
    public string ToLine() => String.Join('|',
        this.At.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture),
        this.ByItself ? "1" : "0",
        this.Stopped ? "1" : "0",
        this.Failed.ToString(CultureInfo.InvariantCulture),
        String.Join(',', this.Rows.Select(r => String.Create(CultureInfo.InvariantCulture, $"{r.Id}:{r.Bytes}:{r.Files}"))));

    /// <summary>A stored line back as a run, or null when it isn't one (a damaged line is dropped, not guessed at).</summary>
    public static TidyRun? Parse(string line)
    {
        var parts = line.Split('|');
        if (parts.Length < 5
            || !Int64.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var seconds)
            || seconds > DateTimeOffset.MaxValue.ToUnixTimeSeconds()
            || !Int32.TryParse(parts[3], NumberStyles.None, CultureInfo.InvariantCulture, out var failed))
            return null;
        var rows = parts[4].Split(',', StringSplitOptions.RemoveEmptyEntries).Select(ParseRow).OfType<TidyRunRow>().ToList();
        return new TidyRun(DateTimeOffset.FromUnixTimeSeconds(seconds), parts[1] == "1", parts[2] == "1", failed, rows);
    }

    static TidyRunRow? ParseRow(string text)
    {
        var parts = text.Split(':');
        var files = 0;
        return parts.Length is 2 or 3 && parts[0].Length > 0
            && Int64.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var bytes)
            && (parts.Length == 2 || Int32.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out files))
            ? new TidyRunRow(parts[0], bytes, files)
            : null;
    }
}
