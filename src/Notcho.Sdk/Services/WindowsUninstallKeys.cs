using System.Globalization;
using Notcho.Platform;

namespace Notcho.Services;

/// <summary>One key under a registry Uninstall key, as it was read: where it is, and its values by name.</summary>
/// <param name="Hive">Which part of the registry, for the program's id: <c>HKLM</c>, <c>HKLM32</c> (WOW6432Node) or <c>HKCU</c>.</param>
/// <param name="Name">The key's own name (a product code, or the program's name).</param>
/// <param name="Values">Its values: strings, and DWORDs as <see cref="int"/>, QWORDs as <see cref="long"/>.</param>
public sealed record UninstallKey(string Hive, string Name, IReadOnlyDictionary<string, object?> Values);

/// <summary>
/// The installed programs Windows lists in Settings ▸ Apps, read from the registry's Uninstall keys (the machine's, its
/// 32-bit view and the user's): which keys are programs a person installed, what each is called and how big it is, and
/// how its uninstaller's command line splits into the program and its arguments. Plain work on values already read, so
/// it's tested on a Mac against fixtures; the Windows head only reads the keys.
/// </summary>
public static class WindowsUninstallKeys
{
    /// <summary>Release types of an update to a program, listed as a key of their own: never programs.</summary>
    static readonly string[] UpdateTypes = ["Update", "Hotfix", "Security Update", "Service Pack"];

    /// <summary>The programs among <paramref name="keys"/>, each once however many views list it.</summary>
    public static IReadOnlyList<InstalledApp> Read(IEnumerable<UninstallKey> keys)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var apps = new List<InstalledApp>();
        foreach (var app in keys.Select(Program).OfType<InstalledApp>().Where(a => seen.Add($"{a.Name}|{a.Version}|{a.Publisher}")))
            apps.Add(app);
        return apps;
    }

    /// <summary>The program a key describes, or null when it isn't one (an update, a key without a name or an uninstaller).</summary>
    public static InstalledApp? Program(UninstallKey key)
    {
        var name = Text(key, "DisplayName");
        var uninstall = Text(key, "UninstallString");
        if (name == null || uninstall == null)
            return null;
        if (Text(key, "ParentKeyName") != null)
            return null;
        var releaseType = Text(key, "ReleaseType");
        if (releaseType != null && UpdateTypes.Contains(releaseType, StringComparer.OrdinalIgnoreCase))
            return null;

        var system = Number(key, "SystemComponent") == 1 || Number(key, "NoRemove") == 1;
        var kilobytes = Number(key, "EstimatedSize");
        return new InstalledApp(
            Id: $"{key.Hive}\\{key.Name}",
            Name: name,
            Version: Text(key, "DisplayVersion"),
            BundleId: null,
            Publisher: Text(key, "Publisher"),
            Path: Folder(Text(key, "InstallLocation")),
            Bytes: kilobytes is > 0 ? kilobytes.Value * 1024 : -1,
            LastOpened: null,
            Installed: Date(Text(key, "InstallDate")),
            Architecture: AppArchitecture.Unknown,
            IsSystem: system,
            UninstallCommand: uninstall);
    }

    /// <summary>
    /// A command line split into the program to start and its arguments: a quoted program, or an unquoted one up to its
    /// <c>.exe</c> (an uninstaller under Program Files is often written without quotes, spaces and all). Null when empty.
    /// </summary>
    public static (string File, string Arguments)? SplitCommand(string? command)
    {
        var line = command?.Trim();
        if (String.IsNullOrEmpty(line))
            return null;
        if (line[0] == '"')
        {
            var close = line.IndexOf('"', 1);
            return close < 0 ? (line[1..], "") : (line[1..close], line[(close + 1)..].Trim());
        }
        var exe = line.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        var end = exe < 0 ? -1 : exe + 4;
        if (end > 0 && (end == line.Length || line[end] == ' '))
            return (line[..end], line[end..].Trim());
        var space = line.IndexOf(' ');
        return space < 0 ? (line, "") : (line[..space], line[(space + 1)..].Trim());
    }

    static string? Text(UninstallKey key, string name)
        => key.Values.TryGetValue(name, out var value) && value is string text && text.Trim() is { Length: > 0 } trimmed ? trimmed : null;

    static long? Number(UninstallKey key, string name)
    {
        if (!key.Values.TryGetValue(name, out var value))
            return null;
        return value switch
        {
            int i => i,
            long l => l,
            // Some installers write a number as a string.
            string s when Int64.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) => parsed,
            _ => null
        };
    }

    /// <summary>An install folder without quotes or a trailing separator; null when there's none.</summary>
    static string? Folder(string? location)
    {
        var folder = location?.Trim('"', ' ').TrimEnd('\\', '/');
        return String.IsNullOrEmpty(folder) ? null : folder;
    }

    /// <summary>The install date, written <c>yyyyMMdd</c>; null when it's missing or written some other way.</summary>
    static DateTimeOffset? Date(string? text)
        => DateTime.TryParseExact(text, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)
            ? new DateTimeOffset(day, TimeSpan.Zero)
            : null;
}
