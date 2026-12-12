using System.Globalization;
using System.Text.RegularExpressions;

namespace Notcho.Platform;

/// <summary>
/// Reading what <c>pactl</c> prints (PulseAudio's, and PipeWire's pipewire-pulse, untranslated with <c>LC_ALL=C</c>) into
/// sound devices: <c>pactl list sinks</c> and <c>pactl list sources</c>, <c>pactl info</c> for the defaults, and which
/// <c>pactl subscribe</c> events are about them. Plain text in, devices out, so the Linux head's
/// <see cref="ISoundDevices"/> can be tested without a sound server.
/// </summary>
public static partial class PulseAudioList
{
    /// <summary>
    /// The devices in a <c>pactl list sinks</c> (<see cref="AudioDirection.Output"/>) or <c>pactl list sources</c>
    /// (<see cref="AudioDirection.Input"/>) listing, in its order. A source that only monitors a sink (what's playing, to
    /// record it) isn't a microphone, and is left out.
    /// </summary>
    /// <param name="defaultName">The default sink's or source's name, from <see cref="Defaults"/>.</param>
    public static IReadOnlyList<SoundDeviceInfo> Parse(string listing, AudioDirection direction, string? defaultName)
    {
        var heading = direction == AudioDirection.Output ? "Sink #" : "Source #";
        var devices = new List<SoundDeviceInfo>();
        Dictionary<string, string>? fields = null;
        foreach (var line in listing.Split('\n').Select(l => l.TrimEnd('\r')))
        {
            if (line.StartsWith(heading, StringComparison.Ordinal))
            {
                Add(devices, fields, direction, defaultName);
                fields = [];
            }
            else if (fields != null && Field(line) is { } field)
            {
                fields.TryAdd(field.Key, field.Value);
            }
        }
        Add(devices, fields, direction, defaultName);
        return devices;
    }

    /// <summary>The default sink's and source's names in <c>pactl info</c>, either null when it doesn't say.</summary>
    public static (string? Sink, string? Source) Defaults(string info)
    {
        string? sink = null;
        string? source = null;
        foreach (var field in info.Split('\n').Select(l => Field("\t" + l.Trim())).OfType<KeyValuePair<string, string>>())
        {
            if (field.Key == "Default Sink")
                sink = field.Value;
            else if (field.Key == "Default Source")
                source = field.Value;
        }
        return (Blank(sink), Blank(source));
    }

    /// <summary>
    /// A <c>pactl subscribe</c> line about the devices: a sink, a source, a card (a headset's profile) or the server (a
    /// default moving). Not every app's own stream (<c>sink-input</c>, <c>source-output</c>), which change all the time.
    /// </summary>
    public static bool Matters(string line)
        => line.Contains(" on sink #", StringComparison.Ordinal)
            || line.Contains(" on source #", StringComparison.Ordinal)
            || line.Contains(" on card #", StringComparison.Ordinal)
            || line.Contains(" on server", StringComparison.Ordinal);

    /// <summary>A level as <c>pactl set-sink-volume</c> takes it: a whole percentage.</summary>
    public static string Percent(float volume) => $"{(int)Math.Round(Math.Clamp(volume, 0f, 1f) * 100)}%";

    /// <summary>The device a block of fields describes, unless it's a monitor or has no name.</summary>
    static void Add(List<SoundDeviceInfo> devices, Dictionary<string, string>? fields, AudioDirection direction, string? defaultName)
    {
        if (fields == null || !fields.TryGetValue("Name", out var name) || name.Length == 0)
            return;
        // "Monitor of Sink: n/a" on a real source; a sink's name on its monitor.
        if (fields.TryGetValue("Monitor of Sink", out var monitors) && monitors != "n/a")
            return;
        var description = fields.TryGetValue("Description", out var d) && d.Length > 0 ? d : name;
        var volume = fields.TryGetValue("Volume", out var levels) ? Level(levels) : null;
        var canMute = fields.TryGetValue("Mute", out var mute);
        devices.Add(new SoundDeviceInfo(name, description, direction, name == defaultName, volume, canMute, mute == "yes"));
    }

    /// <summary>
    /// The loudest channel's level, 0..1, from "front-left: 26214 /  40% / -23.88 dB,   front-right: …" (a level past 100%,
    /// which PulseAudio allows, counts as all the way up). Null when there's no percentage.
    /// </summary>
    static float? Level(string levels)
    {
        var percents = PercentPattern().Matches(levels).Select(m => Int32.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture)).ToList();
        return percents.Count == 0 ? null : Math.Clamp(percents.Max() / 100f, 0f, 1f);
    }

    /// <summary>A device's own field ("\tName: value"), not a property or port under it (two tabs in) or a line that carries one on.</summary>
    static KeyValuePair<string, string>? Field(string line)
    {
        if (line.Length < 2 || line[0] != '\t' || line[1] == '\t' || line[1] == ' ')
            return null;
        var colon = line.IndexOf(':');
        if (colon < 0)
            return null;
        return new(line[1..colon].Trim(), line[(colon + 1)..].Trim());
    }

    static string? Blank(string? value) => String.IsNullOrWhiteSpace(value) ? null : value;

    [GeneratedRegex(@"(\d+)%")]
    private static partial Regex PercentPattern();
}
