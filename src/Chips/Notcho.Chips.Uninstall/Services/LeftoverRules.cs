using System.Text;
using Notcho.Platform;

namespace Notcho.Services;

/// <summary>How sure Notcho is that something is an app's: it decides what's ticked to start with.</summary>
public enum LeftoverTier
{
    /// <summary>Named by the app's bundle id exactly, where the system files things by it: ticked.</summary>
    Guaranteed,

    /// <summary>Named by the app's own name (or its id with more after it) where apps keep their data: ticked.</summary>
    VeryLikely,

    /// <summary>A looser match (a name that starts the same, a helper from the same vendor): never ticked to start with.</summary>
    Possible
}

/// <summary>What an app is known by, for matching its leftovers: its name, and on a Mac its bundle id and team.</summary>
public sealed record AppIdentity(string Name, string? BundleId, string? TeamId = null, string? Publisher = null)
{
    public static AppIdentity Of(InstalledApp app, string? teamId = null) => new(app.Name, app.BundleId, teamId, app.Publisher);
}

/// <summary>Something an app left behind, found by <see cref="LeftoverRules"/>.</summary>
/// <param name="Shared">For every user (<c>/Library</c>, <c>%PROGRAMDATA%</c>), not the person's own.</param>
/// <param name="NeedsAdmin">Only an administrator may move it.</param>
/// <param name="Bytes">Its size, or -1 until it's measured.</param>
public sealed record Leftover(string Path, LeftoverTier Tier, PlaceKind Kind, bool Shared, bool NeedsAdmin, long Bytes = -1);

/// <summary>
/// Which files and folders are an app's leftovers, and how sure that is. Plain rules over names (<see cref="Tier"/>), and a
/// walk of one level of each place's folder (<see cref="Find"/>), so tests run them against a pretend library in a
/// temporary folder. Never offers what another installed app's id or name also matches, nor what
/// <see cref="ProtectedPlaces"/> refuses, nor a link's target (only the link is ever listed).
/// </summary>
public static class LeftoverRules
{
    /// <summary>Leftovers of an app already gone are offered only once untouched this long: anything newer is in use.</summary>
    public static readonly TimeSpan OrphanUntouched = TimeSpan.FromDays(30);

    /// <summary>A name shorter than this, once its spaces and punctuation are taken out, is never matched loosely.</summary>
    const int LeastLooseName = 4;

    /// <summary>Words a program's name ends in on Windows that aren't its name: its version, its processor.</summary>
    static readonly string[] Architectures = ["x64", "x86", "64-bit", "32-bit", "amd64", "arm64", "(x64)", "(x86)"];

    /// <summary>What a publisher's name ends in that isn't the name its folders are under.</summary>
    static readonly string[] CompanyWords = ["inc", "inc.", "corporation", "corp", "corp.", "ltd", "ltd.", "llc", "gmbh", "co.", "limited", "s.a.", "ag", "b.v.", "pty", "llc."];

    /// <summary>
    /// How sure it is that the entry <paramref name="name"/> in a <paramref name="kind"/> folder is <paramref name="app"/>'s,
    /// or null when it isn't. <paramref name="parent"/> is the folder it's in on Windows when that's a publisher's folder,
    /// else null.
    /// </summary>
    public static LeftoverTier? Tier(string name, string? parent, PlaceKind kind, AppIdentity app)
        => kind == PlaceKind.WindowsData ? WindowsTier(name, parent, app) : MacTier(name, kind, app);

    /// <summary>
    /// The leftovers of <paramref name="app"/> in <paramref name="places"/>: each entry a rule matches that no app in
    /// <paramref name="others"/> also matches, and that <paramref name="protectedPlaces"/> lets go. Not measured.
    /// </summary>
    public static IReadOnlyList<Leftover> Find(AppIdentity app, IReadOnlyList<AppIdentity> others, IReadOnlyList<LeftoverPlace> places, ProtectedPlaces protectedPlaces)
    {
        var found = new List<Leftover>();
        foreach (var place in places)
        {
            foreach (var (path, name, parent) in Entries(place, app))
            {
                var tier = Tier(name, parent, place.Kind, app);
                var claimed = tier != null && others.Any(o => Tier(name, parent, place.Kind, o) != null);
                if (tier is { } sure && !claimed && protectedPlaces.Allows(path, ProtectedUse.Found))
                    found.Add(new Leftover(path, sure, place.Kind, place.Shared, place.NeedsAdmin));
            }
        }
        return found.OrderBy(f => f.Tier).ThenBy(f => f.Path, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>
    /// The folder a Windows program was installed in, when its uninstaller left it behind: only a folder named for the
    /// program or its publisher, at least two levels down (never Program Files itself, nor a drive), that no other
    /// program is installed in or under, and that <paramref name="protectedPlaces"/> lets go.
    /// </summary>
    public static Leftover? InstallFolder(InstalledApp app, IReadOnlyList<InstalledApp> others, IReadOnlyList<string> roots, ProtectedPlaces protectedPlaces)
    {
        if (app.Path is not { } folder || !Directory.Exists(folder))
            return null;
        var full = Path.GetFullPath(folder).TrimEnd('\\', '/');
        var depth = full.Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries).Length;
        var isRoot = roots.Any(r => String.Equals(r.TrimEnd('\\', '/'), full, StringComparison.OrdinalIgnoreCase));
        var leaf = Normalize(Path.GetFileName(full));
        var named = Loose(leaf, Normalize(Stem(app.Name))) || (app.Publisher is { } publisher && leaf == Normalize(PublisherStem(publisher)));
        var shared = others.Any(o => o.Path is { } theirs && (Holds(full, theirs) || Holds(theirs, full)));
        return depth >= 3 && !isRoot && named && !shared && protectedPlaces.Allows(full, ProtectedUse.Found)
            ? new Leftover(full, LeftoverTier.Guaranteed, PlaceKind.WindowsData, Shared: true, NeedsAdmin: false)
            : null;
    }

    /// <summary>
    /// What apps already gone left behind on a Mac: only entries named by a bundle id (the <see cref="LeftoverTier.Guaranteed"/>
    /// kind), whose id, or one it's part of, is neither installed nor known anywhere to the system, not Apple's, untouched
    /// for <see cref="OrphanUntouched"/>; a launch agent or daemon only when the program it starts is gone too. Privileged
    /// helpers are never offered: they're the daemons' to name.
    /// </summary>
    public static IReadOnlyList<Leftover> Orphans(IReadOnlyList<LeftoverPlace> places, IEnumerable<string> installedIds, IReadOnlySet<string> knownIds, Func<string, bool> programMissing, DateTimeOffset now, ProtectedPlaces protectedPlaces)
    {
        var ids = installedIds.Concat(knownIds).Where(i => i.Length > 0).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var found = new List<Leftover>();
        foreach (var place in places.Where(p => p.Kind is not (PlaceKind.HelperTools or PlaceKind.WindowsData)))
        {
            foreach (var path in List(place.Folder))
            {
                var id = IdOf(Path.GetFileName(path), place.Kind);
                var launch = place.Kind is PlaceKind.LaunchAgents or PlaceKind.LaunchDaemons;
                var offered = id != null
                    && !id.StartsWith("com.apple.", StringComparison.OrdinalIgnoreCase)
                    && !Related(id, ids)
                    && now - Touched(path) >= OrphanUntouched
                    && (!launch || programMissing(path))
                    && protectedPlaces.Allows(path, ProtectedUse.Found);
                if (offered)
                    found.Add(new Leftover(path, LeftoverTier.Guaranteed, place.Kind, place.Shared, place.NeedsAdmin));
            }
        }
        return found.OrderBy(f => Path.GetFileName(f.Path), StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>
    /// The bundle id an entry is named by in a <paramref name="kind"/> folder, with what the folder adds taken off
    /// (<c>.plist</c>, <c>.savedState</c>, a team or <c>group.</c> before it); null when its name isn't a bundle id.
    /// </summary>
    public static string? IdOf(string name, PlaceKind kind)
    {
        var id = kind switch
        {
            PlaceKind.Preferences or PlaceKind.LaunchAgents or PlaceKind.LaunchDaemons => Without(name, ".plist"),
            PlaceKind.SavedState => Without(name, ".savedState"),
            PlaceKind.Cookies => Without(name, ".binarycookies"),
            PlaceKind.HttpStorages => name.EndsWith(".binarycookies", StringComparison.OrdinalIgnoreCase) ? Without(name, ".binarycookies") : name,
            PlaceKind.GroupContainers => GroupId(name),
            _ => name
        };
        return id != null && IsBundleId(id) ? id : null;
    }

    /// <summary>
    /// Whether <paramref name="id"/> looks like a bundle id: three to eight parts with dots between, of letters, digits,
    /// dashes and underscores, the first all letters (<c>com</c>, <c>org</c>, <c>io</c>).
    /// </summary>
    public static bool IsBundleId(string id)
    {
        var parts = id.Split('.');
        return parts.Length is >= 3 and <= 8
            && parts.All(p => p.Length > 0 && p.All(c => Char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))
            && parts[0].Length is >= 2 and <= 10 && parts[0].All(Char.IsAsciiLetter);
    }

    /// <summary>Letters and digits only, in lower case: "Visual Studio Code" and "visual-studio-code" are both "visualstudiocode".</summary>
    public static string Normalize(string text)
    {
        var builder = new StringBuilder(text.Length);
        foreach (var c in text.Where(Char.IsLetterOrDigit))
            builder.Append(Char.ToLowerInvariant(c));
        return builder.ToString();
    }

    /// <summary>A Windows program's name without its version or processor: "Notepad++ 8.6.4 (64-bit x64)" is "Notepad++".</summary>
    public static string Stem(string name)
    {
        var withoutBrackets = new StringBuilder();
        var depth = 0;
        foreach (var c in name)
        {
            depth += c == '(' ? 1 : c == ')' && depth > 0 ? -1 : 0;
            if (depth == 0 && c != ')')
                withoutBrackets.Append(c);
        }
        var words = withoutBrackets.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
        while (words.Count > 1 && (IsVersion(words[^1]) || Architectures.Contains(words[^1], StringComparer.OrdinalIgnoreCase) || words[^1] == "-"))
            words.RemoveAt(words.Count - 1);
        return String.Join(' ', words);
    }

    /// <summary>A publisher's name without the company's legal ending: "Mozilla Corporation" is "Mozilla".</summary>
    public static string PublisherStem(string publisher)
    {
        var words = publisher.Replace(",", " ").Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
        while (words.Count > 1 && CompanyWords.Contains(words[^1], StringComparer.OrdinalIgnoreCase))
            words.RemoveAt(words.Count - 1);
        return String.Join(' ', words);
    }

    static LeftoverTier? MacTier(string name, PlaceKind kind, AppIdentity app)
    {
        var id = app.BundleId is { Length: > 0 } bundle ? bundle : null;
        var apples = id?.StartsWith("com.apple.", StringComparison.OrdinalIgnoreCase) == true;
        // Apple's own things are only ever an Apple app's, and only by its exact id.
        if (name.StartsWith("com.apple.", StringComparison.OrdinalIgnoreCase) && !apples)
            return null;
        var byId = id == null ? null : ById(name, kind, id, app.TeamId);
        if (byId != null)
            return byId;
        var named = kind is PlaceKind.AppSupport or PlaceKind.Caches
            && Normalize(app.Name).Length >= 3
            && String.Equals(name, app.Name, StringComparison.OrdinalIgnoreCase);
        if (named)
            return LeftoverTier.VeryLikely;
        // Nothing loose for an app of Apple's, whose names are everyday words.
        if (apples)
            return null;
        if (kind is PlaceKind.AppSupport or PlaceKind.Caches or PlaceKind.Logs && Fuzzy(Normalize(StripExtension(name)), app))
            return LeftoverTier.Possible;
        return SameVendor(name, kind, id) ? LeftoverTier.Possible : null;
    }

    /// <summary>An entry named by the bundle id, exactly (as the system names it) or with more after it (a helper's, an extra file).</summary>
    static LeftoverTier? ById(string name, PlaceKind kind, string id, string? team)
    {
        bool Is(string exact) => String.Equals(name, exact, StringComparison.OrdinalIgnoreCase);
        bool Starts(string start) => name.StartsWith(start, StringComparison.OrdinalIgnoreCase);
        bool Ends(string end) => name.EndsWith(end, StringComparison.OrdinalIgnoreCase);
        return kind switch
        {
            PlaceKind.Preferences or PlaceKind.LaunchAgents or PlaceKind.LaunchDaemons
                => Is(id + ".plist") ? LeftoverTier.Guaranteed : Starts(id + ".") && Ends(".plist") ? LeftoverTier.VeryLikely : null,
            PlaceKind.SavedState => Is(id + ".savedState") ? LeftoverTier.Guaranteed : null,
            PlaceKind.Cookies => Is(id + ".binarycookies") ? LeftoverTier.Guaranteed : null,
            PlaceKind.HttpStorages
                => Is(id) || Is(id + ".binarycookies") ? LeftoverTier.Guaranteed : Starts(id + ".") ? LeftoverTier.VeryLikely : null,
            PlaceKind.GroupContainers
                => Is("group." + id) || (team != null && Is(team + "." + id))
                    ? LeftoverTier.Guaranteed
                    : Starts("group." + id + ".") || (team != null && Starts(team + "." + id + "."))
                        ? LeftoverTier.VeryLikely
                        : null,
            _ => Is(id) ? LeftoverTier.Guaranteed : Starts(id + ".") ? LeftoverTier.VeryLikely : null
        };
    }

    /// <summary>
    /// A launch item, privileged helper or group container from the app's vendor (the first two parts of its id, as
    /// <c>com.vendor.</c>): its updater, its helper. Loose, as a vendor makes more than one app.
    /// </summary>
    static bool SameVendor(string name, PlaceKind kind, string? id)
    {
        if (id == null || kind is not (PlaceKind.LaunchAgents or PlaceKind.LaunchDaemons or PlaceKind.HelperTools or PlaceKind.GroupContainers))
            return false;
        var parts = id.Split('.');
        if (parts.Length < 3)
            return false;
        var vendor = parts[0] + "." + parts[1] + ".";
        var named = kind == PlaceKind.GroupContainers ? GroupId(name) ?? "" : name;
        return named.StartsWith(vendor, StringComparison.OrdinalIgnoreCase) && named.Length > vendor.Length;
    }

    static LeftoverTier? WindowsTier(string name, string? parent, AppIdentity app)
    {
        var entry = Normalize(name);
        var stem = Normalize(Stem(app.Name));
        if (entry.Length < 3 || stem.Length < 3)
            return null;
        var exact = String.Equals(name, app.Name, StringComparison.OrdinalIgnoreCase) || entry == stem;
        if (parent == null)
            return exact ? LeftoverTier.VeryLikely : Loose(entry, stem) ? LeftoverTier.Possible : null;
        // Inside a folder: only the publisher's, where the program's name is the second match that makes it sure. Its name
        // may start with the publisher's, which the folder already says: Mozilla Firefox keeps Mozilla\Firefox.
        var publisher = app.Publisher is { } p ? Normalize(PublisherStem(p)) : "";
        if (publisher.Length < 2 || Normalize(parent) != publisher)
            return null;
        var rest = stem.StartsWith(publisher, StringComparison.Ordinal) && stem.Length - publisher.Length >= 3 ? stem[publisher.Length..] : stem;
        return exact || entry == rest ? LeftoverTier.Guaranteed : Loose(entry, stem) || Loose(entry, rest) ? LeftoverTier.Possible : null;
    }

    /// <summary>A loose match of an entry's name to the app's name or the last part of its id.</summary>
    static bool Fuzzy(string entry, AppIdentity app)
    {
        var last = app.BundleId?.Split('.').LastOrDefault() ?? "";
        return Loose(entry, Normalize(app.Name)) || Loose(entry, Normalize(last));
    }

    /// <summary>
    /// The same once spaces and punctuation are out, or starting with the whole of a name long enough to mean something
    /// (<see cref="LeastLooseName"/>), or holding a name longer still.
    /// </summary>
    static bool Loose(string entry, string name)
        => name.Length >= LeastLooseName && entry.Length >= 3
            && (entry == name || entry.StartsWith(name, StringComparison.Ordinal) || (name.Length >= 6 && entry.Contains(name, StringComparison.Ordinal)));

    /// <summary>The entries of a place, and on Windows those inside a folder named for the program's publisher.</summary>
    static IEnumerable<(string Path, string Name, string? Parent)> Entries(LeftoverPlace place, AppIdentity app)
    {
        foreach (var path in List(place.Folder))
            yield return (path, Path.GetFileName(path), null);
        if (place.Kind != PlaceKind.WindowsData || app.Publisher is not { } publisher)
            yield break;
        var stem = Normalize(PublisherStem(publisher));
        var folders = List(place.Folder).Where(p => stem.Length >= 2 && Normalize(Path.GetFileName(p)) == stem && IsRealFolder(p));
        foreach (var folder in folders)
        {
            foreach (var path in List(folder))
                yield return (path, Path.GetFileName(path), Path.GetFileName(folder));
        }
    }

    /// <summary>A folder's entries, links among them as themselves; none when it can't be read.</summary>
    static IReadOnlyList<string> List(string folder)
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

    static bool IsRealFolder(string path)
    {
        var info = new DirectoryInfo(path);
        return info.Exists && info.LinkTarget == null;
    }

    /// <summary>When an entry, or anything directly in it, last changed.</summary>
    static DateTimeOffset Touched(string path)
    {
        try
        {
            var own = File.GetLastWriteTimeUtc(path);
            var folder = new DirectoryInfo(path);
            // A link counts as itself: what it points at isn't looked into.
            IEnumerable<DateTime> inside = folder.Exists && folder.LinkTarget == null ? List(path).Select(File.GetLastWriteTimeUtc) : [];
            return new DateTimeOffset(DateTime.SpecifyKind(inside.Append(own).Max(), DateTimeKind.Utc), TimeSpan.Zero);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Can't tell how new it is: take it for new, so it isn't offered.
            return DateTimeOffset.MaxValue;
        }
    }

    /// <summary>Whether an id is installed or known, or is part of one that is, or holds one (<c>com.a.b</c> and <c>com.a.b.helper</c>).</summary>
    static bool Related(string id, IReadOnlySet<string> ids)
    {
        var parts = id.Split('.');
        var prefixes = Enumerable.Range(2, parts.Length - 1).Select(n => String.Join('.', parts.Take(n)));
        return prefixes.Any(ids.Contains) || ids.Any(known => known.StartsWith(id + ".", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>A group container's id: after <c>group.</c>, or after a ten-letter team id; null for anything else.</summary>
    static string? GroupId(string name)
    {
        if (name.StartsWith("group.", StringComparison.OrdinalIgnoreCase))
            return name["group.".Length..];
        var dot = name.IndexOf('.');
        var team = dot == 10 && name[..10].All(c => Char.IsAsciiDigit(c) || Char.IsAsciiLetterUpper(c));
        return team ? name[11..] : null;
    }

    static string? Without(string name, string ending)
        => name.EndsWith(ending, StringComparison.OrdinalIgnoreCase) && name.Length > ending.Length ? name[..^ending.Length] : null;

    static string StripExtension(string name)
    {
        var dot = name.LastIndexOf('.');
        return dot > 0 && name.Length - dot <= 6 ? name[..dot] : name;
    }

    static bool IsVersion(string word)
    {
        var w = word.TrimStart('v', 'V');
        return w.Length > 0 && Char.IsAsciiDigit(w[0]) && w.All(c => Char.IsAsciiDigit(c) || c is '.' or '-' or '_');
    }

    /// <summary>Whether <paramref name="folder"/> is <paramref name="path"/> or holds it.</summary>
    static bool Holds(string folder, string path)
    {
        var f = folder.TrimEnd('\\', '/');
        var p = path.TrimEnd('\\', '/');
        return String.Equals(f, p, StringComparison.OrdinalIgnoreCase)
            || p.StartsWith(f + "\\", StringComparison.OrdinalIgnoreCase)
            || p.StartsWith(f + "/", StringComparison.OrdinalIgnoreCase);
    }
}
