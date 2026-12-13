namespace Notcho.Services;

/// <summary>A presentation mode as the Presentation tab lists it: its id (kept in settings and deck keys) and its name.</summary>
public sealed record PresentMode(string Id, string Name);

/// <summary>
/// A mode offered to add with one click, with the options it turns on, by setting name (each step's default-mode setting:
/// see <see cref="IPresentationOption.Name"/>). Every option it doesn't name starts off.
/// </summary>
public sealed record PresentStarter(string Id, IReadOnlyDictionary<string, string> Options);

/// <summary>
/// The presentation modes kept in <see cref="DesktopSettings.PresentProfiles"/>, kept apart from the service so they can
/// be tested: reading and writing the list, a new mode's id, and the starters.
/// </summary>
public static class PresentModes
{
    /// <summary>The longest name a mode keeps.</summary>
    public const int MaxName = 40;

    /// <summary>A talk in a room: slides, Remote and the slide keys, a clean desktop, Focus, the key light, awake.</summary>
    public const string Talk = "talk";

    /// <summary>A video call: the key light, Focus, awake.</summary>
    public const string VideoCall = "call";

    /// <summary>Recording the screen: a clean desktop, Focus, the lights, awake.</summary>
    public const string Recording = "recording";

    const string On = "true";

    /// <summary>
    /// The starters, in the order they're offered. Their options are other chips' setting names, written out: the
    /// Presentation chip sees no other chip. <c>PresentationProfileTests</c> checks each names an option some step has.
    /// </summary>
    public static readonly IReadOnlyList<PresentStarter> Starters =
    [
        new(Talk, new Dictionary<string, string>
        {
            ["PresentRemote"] = On,
            ["PresentSlideKeys"] = On,
            ["PresentHideIcons"] = On,
            ["PresentHideDock"] = On,
            ["PresentFocus"] = On,
            ["PresentKeepAwake"] = On,
            ["PresentStartSlideShow"] = On,
            ["LightsPresent"] = On
        }),
        new(VideoCall, new Dictionary<string, string>
        {
            ["LightsPresent"] = On,
            ["PresentFocus"] = On,
            ["PresentKeepAwake"] = On
        }),
        new(Recording, new Dictionary<string, string>
        {
            ["PresentHideIcons"] = On,
            ["PresentHideDock"] = On,
            ["PresentFocus"] = On,
            ["LightsPresent"] = On,
            ["PresentKeepAwake"] = On
        })
    ];

    /// <summary>
    /// The modes, the first always first under <paramref name="defaultName"/> unless it was renamed. A line that can't be
    /// read, or a second of the same id, is left out.
    /// </summary>
    public static IReadOnlyList<PresentMode> Parse(IReadOnlyList<string> lines, string defaultName)
    {
        var modes = lines.Select(ParseLine).OfType<PresentMode>().DistinctBy(m => m.Id).ToList();
        var first = modes.FirstOrDefault(m => m.Id == PresentationProfiles.Default) ?? new PresentMode(PresentationProfiles.Default, defaultName);
        return [first, .. modes.Where(m => m.Id != PresentationProfiles.Default)];
    }

    /// <summary>The list to keep: the first only when it has a name of its own, so an unnamed one follows the language.</summary>
    public static string[] Format(IReadOnlyList<PresentMode> modes, string defaultName)
        => modes.Where(m => m.Id != PresentationProfiles.Default || m.Name != defaultName).Select(m => $"{m.Id}|{m.Name}").ToArray();

    /// <summary>A name as kept: trimmed, without the separator, and no longer than <see cref="MaxName"/>.</summary>
    public static string CleanName(string name)
    {
        var clean = name.Replace('|', ' ').Trim();
        return clean.Length > MaxName ? clean[..MaxName].TrimEnd() : clean;
    }

    /// <summary>An id for a mode made here: "mode-1", or the next one free.</summary>
    public static string NewId(IReadOnlyList<PresentMode> modes)
    {
        var taken = modes.Select(m => m.Id).ToHashSet(StringComparer.Ordinal);
        return Enumerable.Range(1, modes.Count + 1).Select(n => $"mode-{n}").First(id => !taken.Contains(id));
    }

    static PresentMode? ParseLine(string line)
    {
        var bar = line.IndexOf('|');
        if (bar <= 0)
            return null;
        var id = line[..bar];
        var name = CleanName(line[(bar + 1)..]);
        return PresentationProfiles.IsValidId(id) && name.Length > 0 ? new PresentMode(id, name) : null;
    }
}
