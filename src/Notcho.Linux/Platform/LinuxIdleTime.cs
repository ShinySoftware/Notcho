using System.Globalization;
using System.Text.RegularExpressions;
using Shiny;
using Notcho.Platform;

namespace Notcho.Linux;

/// <summary>
/// The time since the last input, from GNOME's idle monitor over D-Bus (Mutter's, under Wayland and X11 alike). Other
/// desktops don't offer it, and say nothing; work that waits for idle then goes by the processor alone.
/// </summary>
[Singleton]
sealed partial class LinuxIdleTime : IIdleTime
{
    /// <summary>gdbus prints the reply as a tuple: <c>(uint64 12345,)</c>, in milliseconds.</summary>
    [GeneratedRegex(@"uint64 (\d+)")]
    private static partial Regex Reply();

    public TimeSpan? SinceInput()
    {
        var output = Command.Read(
            "gdbus", "call", "--session",
            "--dest", "org.gnome.Mutter.IdleMonitor",
            "--object-path", "/org/gnome/Mutter/IdleMonitor/Core",
            "--method", "org.gnome.Mutter.IdleMonitor.GetIdletime");
        var match = output == null ? null : Reply().Match(output);
        if (match is not { Success: true } || !UInt64.TryParse(match.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var ms))
            return null;
        return TimeSpan.FromMilliseconds(ms);
    }
}
