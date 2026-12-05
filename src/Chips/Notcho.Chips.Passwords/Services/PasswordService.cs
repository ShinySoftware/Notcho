using System.Security.Cryptography;
using Shiny;
using Notcho.Platform;

namespace Notcho.Services;

/// <summary>The kinds of character a password can be made of.</summary>
public enum PasswordClass
{
    Uppercase,
    Lowercase,
    Digits,
    Symbols
}

/// <summary>
/// How a <see cref="PasswordClass"/> is set: left in or out, and how many it must have - at least
/// <paramref name="Count"/>, or exactly that many when <paramref name="Exact"/>.
/// </summary>
public sealed record PasswordRule(PasswordClass Class, bool Included, int Count, bool Exact);

/// <summary>
/// The Passwords tab: a random password from the operating system's secure generator, as long as asked,
/// with at least (or exactly) so many of each kind of character, and any characters you pick left out.
/// The options are kept between launches; the passwords never are - one is made fresh each time Notcho
/// starts, and copying marks it concealed so clipboard histories (Notcho's own included) leave it out.
/// </summary>
/// <remarks>
/// <para>
/// Each kind's count is met first, from its own characters. The rest of the length is filled from the
/// kinds set to "at least"; a kind set to "exactly" adds no more than its count. With every kind on set
/// to "exactly" there's nothing to fill with, so the length is just their counts added up.
/// </para>
/// <para>
/// Stepping a number or regenerating changes the password only, so the tab redraws in place;
/// <see cref="Changed"/> is for what changes the tab's controls - a kind turned on or off, a count
/// switched between "at least" and "exactly", the character picker opened, closed or clicked.
/// </para>
/// </remarks>
[Singleton]
public sealed class PasswordService
{
    public const int MinLength = 4;
    public const int MaxLength = 128;
    public const int MaxCount = 64;

    const string Upper = "ABCDEFGHIJKLMNOPQRSTUVWXYZ";
    const string Lower = "abcdefghijklmnopqrstuvwxyz";
    const string Digit = "0123456789";
    // No quotes, backslash, backtick or space: these paste into shells, JSON and config files unharmed.
    const string Symbol = "!@#$%^&*()-_=+[]{};:,.<>/?~";
    /// <summary>Characters easily mistaken for one another when read off a screen or typed in by hand.</summary>
    const string LookAlikes = "IlO01o|";

    readonly PasswordSettings settings;
    readonly IClipboardWatcher clipboard;
    readonly PasswordServiceLocalized l;

    public PasswordService(PasswordSettings settings, IClipboardWatcher clipboard, Notcho.Services.PasswordServiceLocalized l)
    {
        this.settings = settings;
        this.clipboard = clipboard;
        this.l = l;
        this.Password = this.Generate();
    }

    /// <summary>The tab's controls change: it's built again.</summary>
    public event EventHandler? Changed;

    public string Password { get; private set; }

    /// <summary>The tab shows the character picker instead of the options. Not kept: it opens on the options.</summary>
    public bool Picking { get; private set; }

    /// <summary>The length the password is made at: as set, within what the counts allow.</summary>
    public int Length => Math.Clamp(this.settings.PasswordLength, this.ShortestAllowed, this.LongestAllowed);

    /// <summary>
    /// The length follows from the counts alone: every kind on is set to "exactly", so there's nothing
    /// to fill the rest with, and the length can't be set.
    /// </summary>
    public bool LengthFixed => !this.FillerClasses.Any();

    public bool AvoidLookAlikes => this.settings.PasswordAvoidLookAlikes;

    /// <summary>The characters picked to leave out, each once.</summary>
    public string Excluded => this.settings.PasswordExcluded;

    public IReadOnlyList<PasswordRule> Rules => Enum.GetValues<PasswordClass>()
        .Select(c => new PasswordRule(c, this.IsIncluded(c), this.CountOf(c), this.IsExact(c)))
        .ToList();

    /// <summary>Every character a kind can have, before any are left out: what the picker shows.</summary>
    public static string CharactersIn(PasswordClass kind) => kind switch
    {
        PasswordClass.Uppercase => Upper,
        PasswordClass.Lowercase => Lower,
        PasswordClass.Digits => Digit,
        _ => Symbol
    };

    /// <summary>Left out by "avoid look-alikes", whatever's picked.</summary>
    public bool IsLookAlikeAvoided(char c) => this.AvoidLookAlikes && LookAlikes.Contains(c);

    public bool IsExcluded(char c) => this.Excluded.Contains(c);

    /// <summary>
    /// A kind that's turned on but has nothing left to give, every one of its characters left out: its
    /// count can't be met, so it's passed over.
    /// </summary>
    public bool IsExhausted(PasswordClass kind) => this.IsIncluded(kind) && this.CharactersOf(kind).Length == 0;

    /// <summary>The characters the counts ask for, from the kinds that can give them.</summary>
    int Required => this.Active.Sum(r => r.Count);

    /// <summary>The fewest characters allowed: every count met, and never under <see cref="MinLength"/> while the length can be set.</summary>
    public int ShortestAllowed => this.LengthFixed ? this.Required : Math.Max(MinLength, this.Required);

    int LongestAllowed => this.LengthFixed ? this.Required : Math.Max(MaxLength, this.Required);

    /// <summary>
    /// How hard the password is to guess, in bits: each kind set to "exactly" carries its count times the
    /// bits of one of its characters; the rest of the length carries the bits of one character drawn
    /// from all the "at least" kinds together.
    /// </summary>
    public double Entropy
    {
        get
        {
            var exact = this.Active.Where(r => r.Exact).ToList();
            var bits = exact.Sum(r => r.Count * Math.Log2(Math.Max(1, this.CharactersOf(r.Class).Length)));
            var filler = this.FillerPool().Length;
            var rest = this.Length - exact.Sum(r => r.Count);
            return bits + (filler < 2 ? 0 : rest * Math.Log2(filler));
        }
    }

    /// <summary>The strength in words, and how full its bar is.</summary>
    public (string Name, double Level) Strength => this.Entropy switch
    {
        < 45 => (this.l.Weak, 0.2),
        < 64 => (this.l.Fair, 0.45),
        < 90 => (this.l.Strong, 0.75),
        _ => (this.l.VeryStrong, 1)
    };

    public void Regenerate() => this.Password = this.Generate();

    public void SetLength(int length)
    {
        if (this.LengthFixed)
            return;
        var clamped = Math.Clamp(length, this.ShortestAllowed, this.LongestAllowed);
        if (clamped == this.Length)
            return;
        this.settings.PasswordLength = clamped;
        this.Regenerate();
    }

    /// <summary>How many of a kind; the length grows to fit, if it must.</summary>
    public void SetCount(PasswordClass kind, int count)
    {
        var clamped = Math.Clamp(count, 0, MaxCount);
        if (clamped == this.CountOf(kind))
            return;
        this.SetCountOf(kind, clamped);
        this.Settle();
    }

    /// <summary>Switches a kind's count between "at least" and "exactly".</summary>
    public void ToggleExact(PasswordClass kind)
    {
        this.SetExact(kind, !this.IsExact(kind));
        this.Settle();
        this.Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Turns a kind of character on or off. The last one left on stays on: a password needs something to be made of.</summary>
    public void Toggle(PasswordClass kind)
    {
        var included = this.IsIncluded(kind);
        var othersOn = Enum.GetValues<PasswordClass>().Any(c => c != kind && this.IsIncluded(c));
        if (included && !othersOn)
            return;
        this.SetIncluded(kind, !included);
        this.Settle();
        this.Changed?.Invoke(this, EventArgs.Empty);
    }

    public void ToggleLookAlikes()
    {
        this.settings.PasswordAvoidLookAlikes = !this.AvoidLookAlikes;
        this.Settle();
        this.Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Opens or closes the character picker.</summary>
    public void SetPicking(bool picking)
    {
        if (picking == this.Picking)
            return;
        this.Picking = picking;
        this.Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Leaves a character out, or puts it back.</summary>
    public void ToggleExcluded(char c)
    {
        var excluded = this.Excluded;
        this.settings.PasswordExcluded = excluded.Contains(c) ? excluded.Replace(c.ToString(), "") : excluded + c;
        this.Settle();
        this.Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Characters to leave out, all at once; spaces are dropped and each kept once. Empty puts them all back.</summary>
    public void SetExcluded(string? characters)
    {
        var cleaned = new string((characters ?? "").Where(c => !Char.IsWhiteSpace(c)).Distinct().ToArray());
        if (cleaned == this.Excluded)
            return;
        this.settings.PasswordExcluded = cleaned;
        this.Settle();
        this.Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Puts the password on the clipboard, marked concealed so histories leave it out.</summary>
    public void Copy()
    {
        if (this.Password.Length > 0)
            this.clipboard.SetText(this.Password, concealed: true);
    }

    // ---------------------------------------------------------------------------------------------

    /// <summary>The kinds that give characters: on, and with some left.</summary>
    IEnumerable<PasswordRule> Active => this.Rules.Where(r => r.Included && !this.IsExhausted(r.Class));

    /// <summary>The kinds the rest of the length is filled from: those set to "at least".</summary>
    IEnumerable<PasswordClass> FillerClasses => this.Active.Where(r => !r.Exact).Select(r => r.Class);

    /// <summary>After an option changes: the stored length kept within what's allowed, and a new password.</summary>
    void Settle()
    {
        if (!this.LengthFixed && this.settings.PasswordLength != this.Length)
            this.settings.PasswordLength = this.Length;
        this.Regenerate();
    }

    string Generate()
    {
        var length = this.Length;
        var chars = new List<char>(length);

        // Each count first, from its own kind; then the rest from the "at least" kinds.
        foreach (var rule in this.Active.Where(r => r.Count > 0))
        {
            var source = this.CharactersOf(rule.Class);
            for (var i = 0; i < rule.Count; i++)
                chars.Add(source[RandomNumberGenerator.GetInt32(source.Length)]);
        }

        var pool = this.FillerPool();
        while (pool.Length > 0 && chars.Count < length)
            chars.Add(pool[RandomNumberGenerator.GetInt32(pool.Length)]);

        // Shuffled, so each kind's characters aren't bunched together at the front.
        var span = chars.ToArray();
        RandomNumberGenerator.Shuffle(span.AsSpan());
        return new string(span);
    }

    string FillerPool() => String.Concat(this.FillerClasses.Select(this.CharactersOf));

    string CharactersOf(PasswordClass kind)
    {
        var excluded = this.Excluded;
        return new string(CharactersIn(kind).Where(c => !excluded.Contains(c) && !this.IsLookAlikeAvoided(c)).ToArray());
    }

    bool IsIncluded(PasswordClass kind) => kind switch
    {
        PasswordClass.Uppercase => this.settings.PasswordUppercase,
        PasswordClass.Lowercase => this.settings.PasswordLowercase,
        PasswordClass.Digits => this.settings.PasswordDigits,
        _ => this.settings.PasswordSymbols
    };

    void SetIncluded(PasswordClass kind, bool value)
    {
        switch (kind)
        {
            case PasswordClass.Uppercase: this.settings.PasswordUppercase = value; break;
            case PasswordClass.Lowercase: this.settings.PasswordLowercase = value; break;
            case PasswordClass.Digits: this.settings.PasswordDigits = value; break;
            default: this.settings.PasswordSymbols = value; break;
        }
    }

    int CountOf(PasswordClass kind) => kind switch
    {
        PasswordClass.Uppercase => this.settings.PasswordUppercaseMin,
        PasswordClass.Lowercase => this.settings.PasswordLowercaseMin,
        PasswordClass.Digits => this.settings.PasswordDigitsMin,
        _ => this.settings.PasswordSymbolsMin
    };

    void SetCountOf(PasswordClass kind, int value)
    {
        switch (kind)
        {
            case PasswordClass.Uppercase: this.settings.PasswordUppercaseMin = value; break;
            case PasswordClass.Lowercase: this.settings.PasswordLowercaseMin = value; break;
            case PasswordClass.Digits: this.settings.PasswordDigitsMin = value; break;
            default: this.settings.PasswordSymbolsMin = value; break;
        }
    }

    bool IsExact(PasswordClass kind) => kind switch
    {
        PasswordClass.Uppercase => this.settings.PasswordUppercaseExact,
        PasswordClass.Lowercase => this.settings.PasswordLowercaseExact,
        PasswordClass.Digits => this.settings.PasswordDigitsExact,
        _ => this.settings.PasswordSymbolsExact
    };

    void SetExact(PasswordClass kind, bool value)
    {
        switch (kind)
        {
            case PasswordClass.Uppercase: this.settings.PasswordUppercaseExact = value; break;
            case PasswordClass.Lowercase: this.settings.PasswordLowercaseExact = value; break;
            case PasswordClass.Digits: this.settings.PasswordDigitsExact = value; break;
            default: this.settings.PasswordSymbolsExact = value; break;
        }
    }
}
