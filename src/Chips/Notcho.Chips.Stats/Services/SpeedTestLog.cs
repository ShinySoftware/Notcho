namespace Notcho.Services;

/// <summary>
/// The speed tests kept for the System tab's history: each as <see cref="SpeedTestResult.Serialize"/> writes it, oldest
/// first, the newest <see cref="Keep"/>. Before there was a history only the last test was kept, so it starts the list.
/// </summary>
public static class SpeedTestLog
{
    /// <summary>How many tests are kept: enough to see a connection getting worse, few enough for bars to be told apart.</summary>
    public const int Keep = 20;

    /// <summary>The tests kept, oldest first; the last test alone when there's no list yet (or an empty one), and nothing unreadable.</summary>
    public static IReadOnlyList<SpeedTestResult> Read(string[]? stored, SpeedTestResult? last)
        => stored is null or { Length: 0 }
            ? last == null ? [] : [last]
            : stored.Select(SpeedTestResult.Parse).OfType<SpeedTestResult>().OrderBy(r => r.When).TakeLast(Keep).ToList();

    /// <summary>The list with <paramref name="result"/> added at its end and the oldest let go past <see cref="Keep"/>.</summary>
    public static string[] Add(string[]? stored, SpeedTestResult? last, SpeedTestResult result)
        => Read(stored, last).Append(result).TakeLast(Keep).Select(r => r.Serialize()).ToArray();
}
