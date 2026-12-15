using System.Net;
using System.Text;

namespace Notcho.Services;

/// <summary>
/// One entry of a hosts file: an address and the names that go to it, with the comment after them, on or off. An entry
/// that's off is the line commented out, as people turn one off by hand.
/// </summary>
/// <param name="Comment">The text after <c>#</c> on the line, trimmed; null when there's none.</param>
public sealed record HostsEntry(string Address, IReadOnlyList<string> Names, string? Comment = null, bool Enabled = true)
{
    /// <summary>
    /// The system's own entries (localhost, broadcasthost, the IPv6 loopback and multicast names, and the computer's own
    /// name on <c>127.0.1.1</c> as Debian and Ubuntu write it): shown, but never changed or removed, as the system needs
    /// them.
    /// </summary>
    public bool IsSystem => this.Address == "127.0.1.1" || this.Names.Any(n => SystemNames.Contains(n));

    /// <summary>The names as they're typed and shown: separated by spaces.</summary>
    public string NamesText => String.Join(' ', this.Names);

    static readonly HashSet<string> SystemNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "localhost", "localhost.localdomain", "broadcasthost", "ip6-localhost", "ip6-loopback", "ip6-localnet",
        "ip6-mcastprefix", "ip6-allnodes", "ip6-allrouters", "ip6-allhosts"
    };
}

/// <summary>
/// A line of a hosts file exactly as it was, with its own line ending (<c>"\n"</c>, <c>"\r\n"</c>, or none for a last line
/// without one), and the entry read from it: null for a blank line, a comment, or a commented-out line that isn't a
/// valid entry. An active line is always read as an entry, valid or not, so a mistake in it can be shown and fixed.
/// </summary>
/// <param name="Id">The line's own number for this session: what an edit names it by. Never reused for another line.</param>
/// <param name="Edited">Changed or added here: only such lines are written anew, and only their problems stop a save.</param>
public sealed record HostsLine(int Id, string Text, string Ending, HostsEntry? Entry, bool Edited = false);

/// <summary>
/// A hosts file, read without losing anything: every line is kept as it was, byte for byte (its line ending, the file's
/// encoding and byte order mark), and only the lines changed here are written anew. Comments, blank lines, the system's
/// own entries and anything it doesn't understand go back exactly as they came. Immutable: each change gives a new one.
/// </summary>
public sealed class HostsDocument
{
    static readonly UTF8Encoding StrictUtf8 = new(false, true);

    readonly Encoding encoding;
    readonly byte[] preamble;

    HostsDocument(IReadOnlyList<HostsLine> lines, Encoding encoding, byte[] preamble, string newLine, int nextId)
    {
        this.Lines = lines;
        this.encoding = encoding;
        this.preamble = preamble;
        this.NewLine = newLine;
        this.NextId = nextId;
    }

    /// <summary>Every line, in order.</summary>
    public IReadOnlyList<HostsLine> Lines { get; }

    /// <summary>The lines that are entries, on or off.</summary>
    public IEnumerable<HostsLine> Entries => this.Lines.Where(l => l.Entry != null);

    /// <summary>The line ending new lines get: the file's own (its first line's), or the system's for a new file.</summary>
    public string NewLine { get; }

    /// <summary>The id the next added line gets.</summary>
    public int NextId { get; }

    /// <summary>The line with this id, or null once it's removed.</summary>
    public HostsLine? Line(int id) => this.Lines.FirstOrDefault(l => l.Id == id);

    /// <summary>
    /// Reads a hosts file's bytes: UTF-8 (with or without its byte order mark), UTF-16 with its mark, or, when the bytes
    /// aren't valid UTF-8, Latin-1, which maps every byte to a character and back, so even an odd file goes back as it was.
    /// </summary>
    /// <param name="newLine">The line ending for a file that has none yet.</param>
    public static HostsDocument Parse(byte[] bytes, string newLine = "\n")
    {
        if (bytes is [0xEF, 0xBB, 0xBF, ..])
            return Parse(StrictUtf8.GetString(bytes, 3, bytes.Length - 3), StrictUtf8, bytes[..3], newLine);
        if (bytes is [0xFF, 0xFE, ..])
            return Parse(Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2), Encoding.Unicode, bytes[..2], newLine);
        string text;
        try
        {
            text = StrictUtf8.GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            return Parse(Encoding.Latin1.GetString(bytes), Encoding.Latin1, [], newLine);
        }
        return Parse(text, StrictUtf8, [], newLine);
    }

    /// <summary>Reads a hosts file's text, written back as UTF-8.</summary>
    public static HostsDocument Parse(string text, string newLine = "\n") => Parse(text, StrictUtf8, [], newLine);

    static HostsDocument Parse(string text, Encoding encoding, byte[] preamble, string newLine)
    {
        var lines = new List<HostsLine>();
        var start = 0;
        while (start < text.Length)
        {
            var end = text.IndexOf('\n', start);
            var line = end < 0 ? text[start..] : text[start..end];
            var ending = end < 0 ? "" : "\n";
            if (end >= 0 && line.EndsWith('\r'))
                (line, ending) = (line[..^1], "\r\n");
            lines.Add(new HostsLine(lines.Count, line, ending, Read(line)));
            start = end < 0 ? text.Length : end + 1;
        }
        var fileNewLine = lines.Select(l => l.Ending).FirstOrDefault(e => e.Length > 0) ?? newLine;
        return new HostsDocument(lines, encoding, preamble, fileNewLine, lines.Count);
    }

    /// <summary>
    /// The entry on a line: an active line's address, names and comment, whatever they are; a commented-out line's only
    /// when it reads as a valid entry, so a comment that merely starts with a number stays a comment (mostly: "# 1.2.3.4
    /// is the gateway" reads as an entry that's off, as every hosts editor would read it).
    /// </summary>
    public static HostsEntry? Read(string line)
    {
        var trimmed = line.TrimStart();
        if (trimmed.Length == 0)
            return null;
        if (trimmed[0] != '#')
            return Active(trimmed);
        var entry = Active(trimmed[1..].TrimStart());
        var valid = entry != null && entry.Names.Count > 0 && HostsValidation.Check(entry, 0).Count == 0;
        return valid ? entry! with { Enabled = false } : null;
    }

    static HostsEntry? Active(string text)
    {
        var hash = text.IndexOf('#');
        var content = hash < 0 ? text : text[..hash];
        var comment = hash < 0 ? "" : text[(hash + 1)..].Trim();
        var tokens = content.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        return tokens.Length == 0 ? null : new HostsEntry(tokens[0], tokens[1..], comment.Length > 0 ? comment : null);
    }

    /// <summary>
    /// The line for an entry written anew: the address, a tab, the names separated by spaces, then the comment; commented
    /// out with <c>"# "</c> when it's off.
    /// </summary>
    public static string Format(HostsEntry entry)
    {
        var text = $"{entry.Address}\t{entry.NamesText}";
        if (entry.Comment is { Length: > 0 } comment)
            text += $" # {comment}";
        return entry.Enabled ? text : "# " + text;
    }

    /// <summary>The file's text, every line with its own ending.</summary>
    public string ToText() => String.Concat(this.Lines.Select(l => l.Text + l.Ending));

    /// <summary>The file's bytes, in the encoding it was read in, with its byte order mark if it had one.</summary>
    public byte[] ToBytes() => [.. this.preamble, .. this.encoding.GetBytes(this.ToText())];

    /// <summary>
    /// Turns an entry on or off by commenting the line out (<c>"# "</c> after any indent, the rest as it was) or taking the
    /// <c>#</c> and the spaces after it off again, so turning one off and on gives back the very line it was. The
    /// system's entries, and an active line that isn't a valid entry (it would be lost as a comment), stay as they are.
    /// </summary>
    public HostsDocument Toggle(int id)
    {
        if (this.Line(id) is not { Entry: { IsSystem: false } entry } line)
            return this;
        if (entry.Enabled)
        {
            if (HostsValidation.Check(entry, id).Count > 0)
                return this;
            var indent = line.Text.Length - line.Text.TrimStart().Length;
            var off = line.Text[..indent] + "# " + line.Text[indent..];
            return this.With(line with { Text = off, Entry = entry with { Enabled = false }, Edited = true });
        }
        var at = line.Text.IndexOf('#');
        var text = line.Text[..at] + line.Text[(at + 1)..].TrimStart(' ', '\t');
        return this.With(line with { Text = text, Entry = entry with { Enabled = true }, Edited = true });
    }

    /// <summary>Writes an entry's line anew; a system entry stays as it is.</summary>
    public HostsDocument Replace(int id, HostsEntry entry)
    {
        if (this.Line(id) is not { Entry: { IsSystem: false } } line || entry.IsSystem)
            return this;
        return this.With(line with { Text = Format(entry), Entry = entry, Edited = true });
    }

    /// <summary>
    /// Adds an entry as a new last line, with the file's line ending; a last line that had none is given one first. A
    /// system entry isn't added: the system has its own.
    /// </summary>
    public HostsDocument Add(HostsEntry entry)
    {
        if (entry.IsSystem)
            return this;
        var lines = this.Lines.ToList();
        if (lines is [.., { Ending: "" } last])
            lines[^1] = last with { Ending = this.NewLine };
        lines.Add(new HostsLine(this.NextId, Format(entry), this.NewLine, entry, true));
        return new HostsDocument(lines, this.encoding, this.preamble, this.NewLine, this.NextId + 1);
    }

    /// <summary>Removes an entry's line; a system entry, or a line that isn't an entry, stays.</summary>
    public HostsDocument Remove(int id)
    {
        if (this.Line(id) is not { Entry: { IsSystem: false } })
            return this;
        var lines = this.Lines.Where(l => l.Id != id).ToList();
        return new HostsDocument(lines, this.encoding, this.preamble, this.NewLine, this.NextId);
    }

    HostsDocument With(HostsLine changed)
    {
        var lines = this.Lines.Select(l => l.Id == changed.Id ? changed : l).ToList();
        return new HostsDocument(lines, this.encoding, this.preamble, this.NewLine, this.NextId);
    }
}

/// <summary>What's wrong with an entry, or worth a warning.</summary>
public enum HostsProblemKind
{
    /// <summary>The address isn't an IPv4 address in four parts, or an IPv6 address.</summary>
    Address,
    /// <summary>There's no name after the address.</summary>
    NoNames,
    /// <summary>A name is longer than 253 characters.</summary>
    NameTooLong,
    /// <summary>A part of a name between dots is empty or longer than 63 characters.</summary>
    LabelLength,
    /// <summary>A name has something besides letters, digits, hyphens and dots.</summary>
    NameCharacters,
    /// <summary>A part of a name starts or ends with a hyphen.</summary>
    NameHyphen,
    /// <summary>The comment runs onto another line.</summary>
    Comment,
    /// <summary>A warning: the name also goes to another address of the same kind in an entry that's on.</summary>
    Duplicate
}

/// <summary>A problem with the entry on a line; <see cref="Detail"/> is the address or name at fault.</summary>
public sealed record HostsProblem(int LineId, HostsProblemKind Kind, string Detail = "")
{
    /// <summary>Only a warning: the file can still be saved with it.</summary>
    public bool IsWarning => this.Kind == HostsProblemKind.Duplicate;
}

/// <summary>
/// Checks entries before anything is written: addresses as hosts files take them (stricter than
/// <see cref="IPAddress.TryParse(string?, out IPAddress?)"/>, which takes <c>127.1</c>, <c>0x7f.0.0.1</c> and a lone
/// number as IPv4), names by RFC 1123, and the same name going to two addresses.
/// </summary>
public static class HostsValidation
{
    public const int MaxName = 253;
    public const int MaxLabel = 63;

    /// <summary>An IPv4 address in its usual four parts, or an IPv6 address.</summary>
    public static bool IsAddress(string text) => IsIPv4(text) || IsIPv6(text);

    /// <summary>Four decimal numbers 0 to 255 joined by dots, none with a leading zero (which some read as octal).</summary>
    public static bool IsIPv4(string text)
    {
        var parts = text.Split('.');
        return parts.Length == 4 && parts.All(p =>
            p.Length is > 0 and <= 3
            && p.All(Char.IsAsciiDigit)
            && (p.Length == 1 || p[0] != '0')
            && Int32.Parse(p) <= 255);
    }

    /// <summary>
    /// An IPv6 address, written plainly (no brackets or port), with an IPv4 tail if wanted, and a zone after <c>%</c>
    /// (<c>fe80::1%lo0</c>, as macOS's own file has) made of letters, digits, dots, dashes and underscores.
    /// </summary>
    public static bool IsIPv6(string text)
    {
        var percent = text.IndexOf('%');
        var address = percent < 0 ? text : text[..percent];
        var zone = percent < 0 ? null : text[(percent + 1)..];
        if (zone != null && (zone.Length == 0 || !zone.All(c => Char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_')))
            return false;
        if (!address.Contains(':') || !address.All(c => Char.IsAsciiHexDigit(c) || c is ':' or '.'))
            return false;
        return IPAddress.TryParse(address, out var parsed) && parsed.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6;
    }

    /// <summary>What's wrong with a host name by RFC 1123, or null when nothing is.</summary>
    public static HostsProblemKind? CheckName(string name)
    {
        if (name.Length > MaxName)
            return HostsProblemKind.NameTooLong;
        var labels = name.Split('.');
        if (labels.Any(l => l.Length is 0 or > MaxLabel))
            return HostsProblemKind.LabelLength;
        if (!labels.All(l => l.All(c => Char.IsAsciiLetterOrDigit(c) || c == '-')))
            return HostsProblemKind.NameCharacters;
        if (labels.Any(l => l[0] == '-' || l[^1] == '-'))
            return HostsProblemKind.NameHyphen;
        return null;
    }

    /// <summary>Names as typed: separated by spaces, tabs or commas.</summary>
    public static IReadOnlyList<string> SplitNames(string text)
        => text.Split([' ', '\t', ',', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries);

    /// <summary>Everything wrong with one entry, on its own (duplicates need the whole file: see <see cref="Check(HostsDocument)"/>).</summary>
    public static IReadOnlyList<HostsProblem> Check(HostsEntry entry, int lineId)
    {
        var problems = new List<HostsProblem>();
        if (!IsAddress(entry.Address))
            problems.Add(new(lineId, HostsProblemKind.Address, entry.Address));
        if (entry.Names.Count == 0)
            problems.Add(new(lineId, HostsProblemKind.NoNames));
        var badNames = entry.Names.Select(n => (Name: n, Kind: CheckName(n))).Where(n => n.Kind != null);
        problems.AddRange(badNames.Select(n => new HostsProblem(lineId, n.Kind!.Value, n.Name)));
        if (entry.Comment is { } comment && comment.Any(c => c is '\r' or '\n'))
            problems.Add(new(lineId, HostsProblemKind.Comment));
        return problems;
    }

    /// <summary>
    /// Every entry's problems, and a warning on each entry that's on where a name also goes to a different address of the
    /// same kind (IPv4 or IPv6) in another that's on: only the first is used. <c>localhost</c> on <c>127.0.0.1</c> and
    /// <c>::1</c> is as it should be.
    /// </summary>
    public static IReadOnlyList<HostsProblem> Check(HostsDocument document)
    {
        var problems = document.Entries.SelectMany(l => Check(l.Entry!, l.Id)).ToList();
        var uses = document.Entries
            .Where(l => l.Entry!.Enabled && IsAddress(l.Entry.Address))
            .SelectMany(l => l.Entry!.Names.Select(n => (Line: l.Id, Name: n.ToLowerInvariant(), V6: l.Entry.Address.Contains(':'), Address: Normal(l.Entry.Address))));
        var clashes = uses
            .GroupBy(u => (u.Name, u.V6))
            .Where(g => g.Select(u => u.Address).Distinct().Count() > 1)
            .SelectMany(g => g.Select(u => new HostsProblem(u.Line, HostsProblemKind.Duplicate, u.Name)))
            .DistinctBy(p => (p.LineId, p.Detail));
        problems.AddRange(clashes);
        return problems;
    }

    /// <summary>
    /// The file can be written: no problem other than a warning on a line changed or added here. A line that was already
    /// wrong in the file and isn't touched goes back as it was, so it doesn't stop a save.
    /// </summary>
    public static bool CanSave(HostsDocument document, IReadOnlyList<HostsProblem> problems)
    {
        var edited = document.Lines.Where(l => l.Edited).Select(l => l.Id).ToHashSet();
        return !problems.Any(p => !p.IsWarning && edited.Contains(p.LineId));
    }

    /// <summary>An address as the system reads it, so <c>::0001</c> and <c>::1</c> count as one.</summary>
    static string Normal(string address)
    {
        var percent = address.IndexOf('%');
        var plain = percent < 0 ? address : address[..percent];
        return IPAddress.TryParse(plain, out var parsed) ? parsed.ToString() + (percent < 0 ? "" : address[percent..]) : address;
    }
}
