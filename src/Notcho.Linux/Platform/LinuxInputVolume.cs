using System.Globalization;
using System.Text.RegularExpressions;
using Shiny;
using Notcho.Platform;

namespace Notcho.Linux;

/// <summary>The default source's level through <c>pactl</c>, which PulseAudio and PipeWire both answer.</summary>
[Singleton]
sealed partial class LinuxInputVolume : IInputVolume
{
    const string Source = "@DEFAULT_SOURCE@";

    public float? Volume
    {
        get
        {
            var output = Command.Read("pactl", "get-source-volume", Source);
            var match = output == null ? null : Percent().Match(output);
            return match is { Success: true } m ? Math.Clamp(Int32.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) / 100f, 0f, 1f) : null;
        }
    }

    public void SetVolume(float value)
        => Command.Read("pactl", "set-source-volume", Source, $"{(int)Math.Round(Math.Clamp(value, 0f, 1f) * 100)}%");

    [GeneratedRegex(@"(\d+)%")]
    private static partial Regex Percent();
}
