using System.Globalization;

namespace Notcho.Chips;

/// <summary>
/// A presentation mode's options, as a step keeps them: the first mode ("default", named Presentation) reads and writes the
/// settings presentation mode always had, under their own names, so nothing changes for anyone who never adds a mode; every
/// other mode's values are kept in one list setting of the step's chip (see <see cref="PresentationOptionStore"/>), each
/// under the default's setting name. A step builds one option per choice it offers and reads it by the mode's id.
/// </summary>
public interface IPresentationOption
{
    /// <summary>The default mode's setting name, which the other modes' values are kept under: never renamed.</summary>
    string Name { get; }

    /// <summary>A mode's value as text (invariant), or null when it has none of its own and is at the option's fallback.</summary>
    string? Read(string profileId);

    /// <summary>Sets a mode's value from text as <see cref="Read"/> gives it; null puts it back to the fallback.</summary>
    void Write(string profileId, string? text);

    /// <summary>Forgets a mode's value: the mode is gone. Never the default mode's, which is the chip's own setting.</summary>
    void Remove(string profileId);
}

/// <summary>The modes there always are, and what an id may be.</summary>
public static class PresentationProfiles
{
    /// <summary>The first mode, which every step's own settings serve: never renamed.</summary>
    public const string Default = "default";

    /// <summary>
    /// An id a mode can have: lower case letters, digits and dashes, so it never holds the separator a store keeps its
    /// values with.
    /// </summary>
    public static bool IsValidId(string? id) => !String.IsNullOrEmpty(id) && id.All(c => c is (>= 'a' and <= 'z') or (>= '0' and <= '9') or '-');
}

/// <summary>
/// Where one chip keeps the presentation options of every mode but the default: one list setting, a line per value,
/// "mode|name|value". The default mode's are the chip's own settings, read through each option. A step that has options
/// in more than one class of setting (one never synced, one never backed up) keeps a store for each, on a list setting in
/// the same class.
/// </summary>
public sealed class PresentationOptionStore
{
    const char Separator = '|';

    readonly Func<IReadOnlyList<string>> read;
    readonly Action<string[]> write;

    /// <param name="read">The list setting as it is now.</param>
    /// <param name="write">Saves the list setting.</param>
    public PresentationOptionStore(Func<IReadOnlyList<string>> read, Action<string[]> write)
    {
        this.read = read;
        this.write = write;
    }

    /// <summary>A mode's stored value for an option, or null when it has none.</summary>
    public string? Get(string profileId, string name)
    {
        var prefix = Prefix(profileId, name);
        return this.read().FirstOrDefault(line => line.StartsWith(prefix, StringComparison.Ordinal))?[prefix.Length..];
    }

    /// <summary>Keeps a mode's value for an option, or forgets it for null. The list is written only when it changes.</summary>
    public void Set(string profileId, string name, string? value)
    {
        if (!PresentationProfiles.IsValidId(profileId) || profileId == PresentationProfiles.Default)
            throw new ArgumentException($"'{profileId}' isn't a mode whose options are stored.", nameof(profileId));
        var prefix = Prefix(profileId, name);
        var now = this.read();
        var lines = now.Where(line => !line.StartsWith(prefix, StringComparison.Ordinal)).ToList();
        if (value != null)
            lines.Add(prefix + value);
        if (!lines.SequenceEqual(now))
            this.write(lines.ToArray());
    }

    /// <summary>Forgets every value of a mode that's gone.</summary>
    public void RemoveProfile(string profileId)
    {
        var prefix = profileId + Separator;
        var now = this.read();
        var kept = now.Where(line => !line.StartsWith(prefix, StringComparison.Ordinal)).ToArray();
        if (kept.Length != now.Count)
            this.write(kept);
    }

    /// <summary>An on-or-off choice. A mode without its own value is <paramref name="fallback"/>: off, unless said.</summary>
    public PresentationOption<bool> Flag(string name, Func<bool> defaultProfile, Action<bool> setDefault, bool fallback = false)
        => new(this, name, defaultProfile, setDefault, fallback,
            text => Boolean.TryParse(text, out var b) ? b : null,
            value => value ? "true" : "false");

    /// <summary>A choice kept as text (an enum's name, a light's key).</summary>
    public PresentationOption<string> Text(string name, Func<string> defaultProfile, Action<string> setDefault, string fallback)
        => new(this, name, defaultProfile, setDefault, fallback, text => text, value => value);

    /// <summary>A number (a brightness, a white in kelvin), kept invariant.</summary>
    public PresentationOption<double> Number(string name, Func<double> defaultProfile, Action<double> setDefault, double fallback)
        => new(this, name, defaultProfile, setDefault, fallback,
            text => Double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : null,
            value => value.ToString("R", CultureInfo.InvariantCulture));

    static string Prefix(string profileId, string name) => $"{profileId}{Separator}{name}{Separator}";
}

/// <summary>
/// One presentation option across every mode: the default mode's is a setting of the step's chip, the others' are in a
/// <see cref="PresentationOptionStore"/>. Made by the store's <see cref="PresentationOptionStore.Flag"/>,
/// <see cref="PresentationOptionStore.Text"/> and <see cref="PresentationOptionStore.Number"/>.
/// </summary>
public sealed class PresentationOption<T> : IPresentationOption where T : notnull
{
    readonly PresentationOptionStore store;
    readonly Func<T> defaultProfile;
    readonly Action<T> setDefault;
    readonly T fallback;
    readonly Func<string, object?> parse;
    readonly Func<T, string> format;

    internal PresentationOption(PresentationOptionStore store, string name, Func<T> defaultProfile, Action<T> setDefault, T fallback, Func<string, object?> parse, Func<T, string> format)
    {
        this.store = store;
        this.Name = name;
        this.defaultProfile = defaultProfile;
        this.setDefault = setDefault;
        this.fallback = fallback;
        this.parse = parse;
        this.format = format;
    }

    public string Name { get; }

    /// <summary>A mode's value: the chip's own setting for the default mode, the stored one (or the fallback) for another.</summary>
    public T this[string profileId] => profileId == PresentationProfiles.Default
        ? this.defaultProfile()
        : this.store.Get(profileId, this.Name) is { } text && this.parse(text) is T value ? value : this.fallback;

    /// <summary>Sets a mode's value.</summary>
    public void Set(string profileId, T value)
    {
        if (profileId == PresentationProfiles.Default)
            this.setDefault(value);
        else
            this.store.Set(profileId, this.Name, this.format(value));
    }

    public string? Read(string profileId) => profileId == PresentationProfiles.Default
        ? this.format(this.defaultProfile())
        : this.store.Get(profileId, this.Name);

    public void Write(string profileId, string? text)
    {
        var value = text == null ? this.fallback : this.parse(text) is T parsed ? parsed : this.fallback;
        if (profileId == PresentationProfiles.Default)
            this.setDefault(value);
        else if (text == null)
            this.store.Set(profileId, this.Name, null);
        else
            this.store.Set(profileId, this.Name, this.format(value));
    }

    public void Remove(string profileId)
    {
        if (profileId != PresentationProfiles.Default)
            this.store.Set(profileId, this.Name, null);
    }
}
