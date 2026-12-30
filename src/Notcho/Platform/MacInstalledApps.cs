using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using Shiny;
using Notcho.Platform;
using Notcho.Services;

namespace Notcho.MacOS;

/// <summary>
/// The Mac's apps for the Apps part of the Clean tab: the bundles in <c>/Applications</c>, <c>~/Applications</c> and the
/// Applications folder of any other volume Notcho may write to, each with its Info.plist's name, id and version, its main
/// executable's processors (<see cref="MachOHeader"/>), and Spotlight's last opening and size (one <c>mdls</c> for them all,
/// the executable's access time where Spotlight has none). The system's own (<c>/System/Applications</c>, and Apple's apps
/// that the system protects, Safari's link among them) are listed as such, never offered. An app is asked to quit as its
/// Quit menu would ask, never forced. What only an administrator may move goes to the Trash through <c>do shell script …
/// with administrator privileges</c> (the system's own password prompt, as the Hosts chip writes <c>/etc/hosts</c>), as
/// <c>mv</c> into <c>~/.Trash</c>, so it can be put back.
/// </summary>
[Singleton]
sealed partial class MacInstalledApps : IInstalledApps
{
    const string LibSystem = "/usr/lib/libSystem.dylib";

    /// <summary><c>SF_RESTRICTED</c>: the system protects it (System Integrity Protection), so nothing may change it.</summary>
    const uint Restricted = 0x80000;

    /// <summary>How many apps go to one <c>mdls</c>, to keep its command line short.</summary>
    const int MdlsBatch = 64;

    public bool RunsUninstallers => false;

    public IReadOnlyList<InstalledApp> List()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var offered = new List<string> { "/Applications", Path.Combine(home, "Applications") };
        offered.AddRange(OtherVolumes());
        var bundles = offered.SelectMany(Bundles).Select(b => (Path: b, System: false))
            .Concat(new[] { "/System/Applications" }.SelectMany(Bundles).Select(b => (Path: b, System: true)))
            .DistinctBy(b => b.Path, StringComparer.Ordinal)
            .ToList();

        var apps = bundles.Select(b => Read(b.Path, b.System)).OfType<InstalledApp>().ToList();
        var spotlight = Spotlight(apps.Select(a => a.Path!).ToList());
        return apps.Select((a, i) => spotlight[i] is { } found
            ? a with { Bytes = found.Bytes > 0 ? found.Bytes : a.Bytes, LastOpened = found.LastUsed ?? a.LastOpened }
            : a).ToList();
    }

    public InstalledAppDetail Detail(InstalledApp app)
    {
        var bundle = app.Path ?? "";
        var library = Path.Combine(bundle, "Contents", "Library");
        var extensions = HasEntries(Path.Combine(library, "SystemExtensions")) || HasEntries(Path.Combine(library, "DriverExtensions"));
        return new InstalledAppDetail(TeamId(bundle), DiskSize.Of(bundle), extensions);
    }

    public IReadOnlySet<string>? KnownBundleIds()
    {
        var result = Run("/usr/bin/mdfind", "-0", "-attr", "kMDItemCFBundleIdentifier", "kMDItemCFBundleIdentifier == '*'");
        if (result is not { ExitCode: 0 } done)
            return null;
        var ids = MacAppQueries.ParseBundleIds(done.Output);
        return ids.Count == 0 ? null : ids;
    }

    public bool ProgramMissing(string launchPlist)
    {
        using var plist = Foundation.NSMutableDictionary.FromFile(launchPlist);
        if (plist == null)
            return false;
        var program = plist["Program"]?.ToString();
        if (program == null && plist["ProgramArguments"] is Foundation.NSArray { Count: > 0 } arguments)
            program = arguments.GetItem<Foundation.NSObject>((nuint)0)?.ToString();
        // A program named relative to an app's bundle (BundleProgram) can't be told from here: taken for present.
        return program is { Length: > 0 } && Path.IsPathRooted(program) && !File.Exists(program) && !Directory.Exists(program);
    }

    public async Task<QuitOutcome> QuitAsync(InstalledApp app, TimeSpan wait)
    {
        var running = Running(app);
        if (running.Count == 0)
            return QuitOutcome.Quit;
        // As its own Quit does: it may ask to save first, and is never forced.
        foreach (var each in running)
            each.Terminate();
        var until = DateTime.UtcNow + wait;
        while (DateTime.UtcNow < until && running.Any(r => !r.Terminated))
            await Task.Delay(250).ConfigureAwait(false);
        var left = running.Any(r => !r.Terminated);
        foreach (var each in running)
            each.Dispose();
        return left ? QuitOutcome.StillRunning : QuitOutcome.Quit;
    }

    public async Task<AdminTrashResult> TrashAsAdministratorAsync(IReadOnlyList<string> paths, string prompt)
    {
        if (paths.Count == 0)
            return new AdminTrashResult(AdminTrashOutcome.Done, []);
        var trash = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".Trash");
        var pairs = Destinations(paths, trash);
        // Every value goes in as an argument and is quoted by AppleScript itself, never pasted into the script.
        var args = new List<string>
        {
            "-e", "on run argv",
            "-e", "set command to \"/bin/sh -c \" & quoted form of item 1 of argv & \" sh\"",
            "-e", "repeat with i from 2 to ((count of argv) - 1)",
            "-e", "set command to command & \" \" & quoted form of item i of argv",
            "-e", "end repeat",
            "-e", "do shell script command with prompt (item -1 of argv) with administrator privileges",
            "-e", "end run",
            TrashScript, getuid().ToString(CultureInfo.InvariantCulture)
        };
        foreach (var (from, to) in pairs)
        {
            args.Add(from);
            args.Add(to);
        }
        args.Add(prompt);

        var result = await Task.Run(() => Run("/usr/bin/osascript", [.. args])).ConfigureAwait(false);
        if (result is not { } done)
            return new AdminTrashResult(AdminTrashOutcome.Failed, paths, "osascript");
        if (done.ExitCode != 0)
        {
            var cancelled = done.Error.Contains("(-128)", StringComparison.Ordinal);
            return new AdminTrashResult(cancelled ? AdminTrashOutcome.Cancelled : AdminTrashOutcome.Failed, paths, done.Error.Trim());
        }
        var left = done.Output.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .Where(l => l.StartsWith("left:", StringComparison.Ordinal))
            .Select(l => l["left:".Length..])
            .ToList();
        return new AdminTrashResult(AdminTrashOutcome.Done, left);
    }

    /// <summary>
    /// $1 the person's uid, then pairs of what to move and where in their Trash. Never overwrites (<c>mv -n</c>, and a
    /// name already in the Trash is left alone), gives each what it moved to the person so the Trash can be emptied or
    /// put back without asking again, and prints <c>left:</c> and the path of anything still where it was.
    /// </summary>
    const string TrashScript = """
        uid="$1"
        shift
        while [ "$#" -ge 2 ]; do
          src="$1"; dest="$2"; shift 2
          if [ ! -e "$dest" ] && [ ! -L "$dest" ] && /bin/mv -n "$src" "$dest"; then
            /usr/sbin/chown -Rh "$uid" "$dest"
          fi
          if [ -e "$src" ] || [ -L "$src" ]; then echo "left:$src"; fi
        done
        """;

    /// <summary>Where each goes in the Trash: its own name, or with the time after it when the Trash has one of that name.</summary>
    static IReadOnlyList<(string From, string To)> Destinations(IReadOnlyList<string> paths, string trash)
    {
        var stamp = DateTime.Now.ToString("HH.mm.ss", CultureInfo.InvariantCulture);
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var pairs = new List<(string, string)>();
        foreach (var path in paths)
        {
            var name = Path.GetFileName(path.TrimEnd('/'));
            var stem = Path.GetFileNameWithoutExtension(name);
            var extension = Path.GetExtension(name);
            var to = Path.Combine(trash, name);
            for (var n = 1; !taken.Add(to) || File.Exists(to) || Directory.Exists(to); n++)
                to = Path.Combine(trash, n == 1 ? $"{stem} {stamp}{extension}" : $"{stem} {stamp} {n}{extension}");
            pairs.Add((path, to));
        }
        return pairs;
    }

    /// <summary>The Applications folder of each other volume mounted, when it's a real folder Notcho may write to.</summary>
    static IEnumerable<string> OtherVolumes()
    {
        try
        {
            // The startup disk is a link to / in /Volumes: passed over, as its Applications is already listed.
            return Directory.EnumerateDirectories("/Volumes")
                .Where(v => !IsLink(v))
                .Select(v => Path.Combine(v, "Applications"))
                .Where(a => Directory.Exists(a) && !IsLink(a) && access(a, WriteOk) == 0)
                .ToList();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    /// <summary>The bundles in a folder, and in its folders that aren't bundles (Utilities, a suite's folder), never through a link.</summary>
    static IEnumerable<string> Bundles(string folder)
    {
        var entries = Entries(folder).Where(e => !IsLink(e)).ToList();
        var here = entries.Where(IsBundle);
        var below = entries.Where(e => !IsBundle(e) && Directory.Exists(e)).SelectMany(Entries).Where(e => !IsLink(e) && IsBundle(e));
        return here.Concat(below);
    }

    static bool IsBundle(string path) => path.EndsWith(".app", StringComparison.OrdinalIgnoreCase) && Directory.Exists(path);

    static IReadOnlyList<string> Entries(string folder)
    {
        try
        {
            return Directory.Exists(folder) ? Directory.EnumerateFileSystemEntries(folder).ToList() : [];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    /// <summary>One bundle's Info.plist and executable; null when it has no Info.plist (an iPhone app's wrapper, a broken bundle).</summary>
    static InstalledApp? Read(string bundle, bool system)
    {
        var info = Path.Combine(bundle, "Contents", "Info.plist");
        using var plist = File.Exists(info) ? Foundation.NSMutableDictionary.FromFile(info) : null;
        if (plist == null)
            return null;
        var id = plist["CFBundleIdentifier"]?.ToString();
        var version = plist["CFBundleShortVersionString"]?.ToString() ?? plist["CFBundleVersion"]?.ToString();
        var executable = plist["CFBundleExecutable"]?.ToString();
        var binary = executable is { Length: > 0 } ? Path.Combine(bundle, "Contents", "MacOS", executable) : null;
        var architecture = binary != null ? MachOHeader.ReadFile(binary) : AppArchitecture.Unknown;
        // Spotlight's is better; the executable's last read is the next best idea of when it was last opened.
        DateTimeOffset? opened = binary != null && File.Exists(binary) ? new DateTimeOffset(File.GetLastAccessTimeUtc(binary), TimeSpan.Zero) : null;
        var apple = id?.StartsWith("com.apple.", StringComparison.OrdinalIgnoreCase) == true;
        // Apple's own that the system protects (Safari), or one of Apple's that didn't come from the App Store.
        var protectedBySystem = system || IsRestricted(bundle) || (apple && !Directory.Exists(Path.Combine(bundle, "Contents", "_MASReceipt")));
        return new InstalledApp(
            Id: bundle,
            Name: Path.GetFileNameWithoutExtension(bundle),
            Version: version,
            BundleId: id,
            Publisher: null,
            Path: bundle,
            Bytes: -1,
            LastOpened: opened,
            Installed: null,
            Architecture: architecture,
            IsSystem: protectedBySystem);
    }

    /// <summary>Spotlight's last opening and size for each bundle, in order; nulls where it couldn't be read.</summary>
    static IReadOnlyList<SpotlightAppInfo?> Spotlight(IReadOnlyList<string> bundles)
    {
        var all = new List<SpotlightAppInfo?>(bundles.Count);
        foreach (var batch in bundles.Chunk(MdlsBatch))
        {
            var args = new List<string> { "-raw" };
            foreach (var name in MacAppQueries.MdlsNames)
            {
                args.Add("-name");
                args.Add(name);
            }
            args.AddRange(batch);
            var result = Run("/usr/bin/mdls", [.. args]);
            var parsed = result is { ExitCode: 0 } done ? MacAppQueries.ParseMdls(done.Output, batch.Length) : null;
            all.AddRange(parsed?.Select(p => (SpotlightAppInfo?)p) ?? batch.Select(_ => (SpotlightAppInfo?)null));
        }
        return all;
    }

    /// <summary>The signer's team identifier, as <c>codesign</c> reads it; null for an app that isn't signed by a team.</summary>
    static string? TeamId(string bundle)
    {
        var result = Run("/usr/bin/codesign", "-dv", "--verbose=2", bundle);
        var line = result?.Error.Split('\n').FirstOrDefault(l => l.StartsWith("TeamIdentifier=", StringComparison.Ordinal));
        var team = line?["TeamIdentifier=".Length..].Trim();
        return team is { Length: 10 } ? team : null;
    }

    /// <summary>The copies of the app running from this very bundle (another copy of the same app is left alone).</summary>
    static IReadOnlyList<AppKit.NSRunningApplication> Running(InstalledApp app)
    {
        var bundle = app.Path?.TrimEnd('/');
        var candidates = app.BundleId is { Length: > 0 } id
            ? AppKit.NSRunningApplication.GetRunningApplications(id)
            : AppKit.NSWorkspace.SharedWorkspace.RunningApplications;
        return candidates.Where(r => r.BundleUrl?.Path?.TrimEnd('/') is { } path && String.Equals(path, bundle, StringComparison.Ordinal) && r.ProcessIdentifier != Environment.ProcessId).ToList();
    }

    static bool HasEntries(string folder)
    {
        try
        {
            return Directory.Exists(folder) && Directory.EnumerateFileSystemEntries(folder).Any();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    static bool IsLink(string path) => new FileInfo(path).LinkTarget != null || new DirectoryInfo(path).LinkTarget != null;

    /// <summary>Whether the system protects it: the <c>restricted</c> flag (<c>st_flags</c> of <c>struct stat</c>, at 116 on arm64).</summary>
    static bool IsRestricted(string path)
    {
        var stat = new byte[144];
        return lstat(path, stat) == 0 && (BitConverter.ToUInt32(stat, 116) & Restricted) != 0;
    }

    static (int ExitCode, string Output, string Error)? Run(string file, params string[] args)
    {
        try
        {
            var info = new ProcessStartInfo(file) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
            foreach (var arg in args)
                info.ArgumentList.Add(arg);
            using var process = Process.Start(info);
            if (process == null)
                return null;
            var output = process.StandardOutput.ReadToEndAsync();
            var error = process.StandardError.ReadToEndAsync();
            process.WaitForExit();
            return (process.ExitCode, output.Result, error.Result);
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            return null;
        }
    }

    const int WriteOk = 2;

    [LibraryImport(LibSystem, StringMarshalling = StringMarshalling.Utf8)]
    private static partial int access(string path, int mode);

    [LibraryImport(LibSystem, StringMarshalling = StringMarshalling.Utf8)]
    private static partial int lstat(string path, byte[] buffer);

    [LibraryImport(LibSystem)]
    private static partial uint getuid();
}
