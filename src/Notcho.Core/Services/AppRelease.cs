namespace Notcho.Services;

/// <summary>A published release on GitHub, with the download this head installs.</summary>
/// <param name="Version">The tag without its "v": 1.2.0, or 1.2.0-beta2.</param>
/// <param name="Notes">The release notes, as GitHub's markdown.</param>
/// <param name="Checksums">
/// The release's SHA256SUMS.txt, or null when it has none. The Windows and Linux updaters check their download against
/// it, as neither the installer nor the packages are signed; the Mac's checks the bundle's signature instead.
/// </param>
public sealed record AppRelease(
    string Version,
    string Name,
    string Notes,
    DateTimeOffset PublishedAt,
    bool IsPrerelease,
    Uri Page,
    Uri Download,
    Uri? Checksums = null
)
{
    static readonly AppReleaseLocalized L = new(Strings.For<AppRelease>());

    /// <summary>"0.2.0", "0.2.0-beta2", or "0.2.0 (beta)" for a prerelease whose tag doesn't say so.</summary>
    public string DisplayVersion => this.IsPrerelease && !this.Version.Contains('-') ? L.BetaFormat(this.Version) : this.Version;

    /// <summary>
    /// The release's own title, from its name: "The works" from "Notcho 4.0.0: The works". Empty when the name
    /// is only the version (releases before 4.0).
    /// </summary>
    public string Headline => Headlines.From(this.Name, this.Version);

    /// <summary>
    /// The notes of every release newer than the running one, up to and including this one, newest first: what
    /// someone a few versions behind missed. Prereleases other than this one are left out.
    /// </summary>
    public IReadOnlyList<ReleaseNotes> Missed { get; init; } = [];
}

/// <summary>One release's notes, for the update window.</summary>
/// <param name="Headline">Its title ("The works"), or empty.</param>
/// <param name="Notes">GitHub markdown.</param>
public sealed record ReleaseNotes(string Version, string Headline, string Notes, DateTimeOffset PublishedAt);

static class Headlines
{
    /// <summary>"The works" from "Notcho 4.0.0: The works"; the whole name when it isn't "Notcho version"; empty for "Notcho 4.0.0".</summary>
    public static string From(string name, string version)
    {
        var plain = $"Notcho {version}";
        if (!name.StartsWith(plain, StringComparison.OrdinalIgnoreCase))
            return name.Trim();
        return name[plain.Length..].TrimStart(':', ' ', '-').Trim();
    }
}


/// <summary>
/// Orders versions the way semantic versioning does: by the numbers, then a release above any of its
/// prereleases (1.2.0 &gt; 1.2.0-beta2), then prerelease labels part by part. Build metadata (+abc) is ignored.
/// </summary>
public static class ReleaseVersion
{
    /// <summary>Negative when <paramref name="a"/> is older, positive when newer; null when either doesn't parse.</summary>
    public static int? Compare(string a, string b)
    {
        if (Parse(a) is not { } x || Parse(b) is not { } y)
            return null;

        for (var i = 0; i < 3; i++)
        {
            if (x.Numbers[i] != y.Numbers[i])
                return x.Numbers[i].CompareTo(y.Numbers[i]);
        }

        // The one without a label is the release, and newer than its prereleases.
        if (x.Label.Length == 0 || y.Label.Length == 0)
            return (x.Label.Length == 0).CompareTo(y.Label.Length == 0);

        for (var i = 0; i < Math.Min(x.Label.Length, y.Label.Length); i++)
        {
            var c = ComparePart(x.Label[i], y.Label[i]);
            if (c != 0)
                return c;
        }
        return x.Label.Length.CompareTo(y.Label.Length);
    }

    static int ComparePart(string a, string b)
    {
        var aNumber = Int64.TryParse(a, out var na);
        var bNumber = Int64.TryParse(b, out var nb);
        if (aNumber && bNumber)
            return na.CompareTo(nb);
        if (aNumber != bNumber)
            return aNumber ? -1 : 1; // numbers sort before words

        // Our tags put a prerelease's number straight after its word (4.1.0-beta2, not beta.2), so the word is compared,
        // then the number as a number: beta10 is after beta9, where comparing the text alone put it before beta2.
        var (aWord, aCount) = Split(a);
        var (bWord, bCount) = Split(b);
        var words = String.CompareOrdinal(aWord, bWord);
        if (words != 0 || aCount == bCount)
            return words;
        return (aCount ?? -1).CompareTo(bCount ?? -1);
    }

    /// <summary>A label part as its word and the number it ends with, if any: "beta10" is ("beta", 10), "rc" is ("rc", null).</summary>
    static (string Word, long? Count) Split(string part)
    {
        var digits = part.Length;
        while (digits > 0 && Char.IsAsciiDigit(part[digits - 1]))
            digits--;
        if (digits == part.Length || !Int64.TryParse(part[digits..], out var count))
            return (part, null);
        return (part[..digits], count);
    }

    static (long[] Numbers, string[] Label)? Parse(string version)
    {
        var v = version.Trim().TrimStart('v', 'V');
        var plus = v.IndexOf('+');
        if (plus >= 0)
            v = v[..plus];

        var dash = v.IndexOf('-');
        var core = dash >= 0 ? v[..dash] : v;
        var label = dash >= 0 ? v[(dash + 1)..].Split('.', StringSplitOptions.RemoveEmptyEntries) : [];

        var parts = core.Split('.');
        if (parts.Length is 0 or > 3)
            return null;

        var numbers = new long[3];
        for (var i = 0; i < parts.Length; i++)
        {
            if (!Int64.TryParse(parts[i], out numbers[i]) || numbers[i] < 0)
                return null;
        }
        return (numbers, label);
    }
}
