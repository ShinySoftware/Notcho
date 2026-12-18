using Notcho.Platform;

namespace Notcho.Services;

/// <summary>Where live captions listen: this computer's microphone, or a paired phone's (the Deck's Microphone page).</summary>
public enum CaptionsSource
{
    Computer,
    Phone
}

/// <summary>
/// Live captions' settings. Names are prefixed with the chip's and never renamed. Whether captions are showing is never a
/// setting: turned on, they open the microphone, which no other computer (through sync) and no restart should do unasked.
/// </summary>
public sealed class CaptionsSettings : ChipSettings
{
    /// <summary>The shortcuts Settings offers for turning captions on and off; none to start with.</summary>
    public static readonly IReadOnlyList<string> KeyChoices = ["Control+Option+Command+C", "Control+Option+Command+T"];

    /// <summary>The smallest and largest text size Settings offers, in points.</summary>
    public const double SmallestSize = 18;
    public const double LargestSize = 96;

    /// <summary>The most lines Settings offers.</summary>
    public const int MostLines = 4;

    /// <summary>
    /// Backed up but never synced: what fits this computer's displays and microphone (which display, where on it and how
    /// far in, and whether this computer listens or a phone does), not the person's taste in how captions look.
    /// </summary>
    static readonly HashSet<string> ThisComputer = [nameof(CaptionsDisplay), nameof(CaptionsPosition), nameof(CaptionsMargin), nameof(CaptionsSource)];

    public override IReadOnlySet<string> MachineKeys => ThisComputer;

    /// <summary>Where captions listen.</summary>
    public CaptionsSource CaptionsSource
    {
        get => Enum.TryParse<CaptionsSource>(this.Text(nameof(this.CaptionsSource)), out var source) ? source : CaptionsSource.Computer;
        set => this.Set(nameof(this.CaptionsSource), value.ToString());
    }

    /// <summary>The text's size in points.</summary>
    public double CaptionsSize
    {
        get => Math.Clamp(this.Double(nameof(this.CaptionsSize), 40), SmallestSize, LargestSize);
        set => this.Set(nameof(this.CaptionsSize), Math.Clamp(Math.Round(value), SmallestSize, LargestSize));
    }

    /// <summary>The font, by <see cref="CaptionFont"/> name.</summary>
    public CaptionFont CaptionsFont
    {
        get => Enum.TryParse<CaptionFont>(this.Text(nameof(this.CaptionsFont)), out var font) ? font : CaptionFont.System;
        set => this.Set(nameof(this.CaptionsFont), value.ToString());
    }

    /// <summary>The words in bold.</summary>
    public bool CaptionsBold
    {
        get => this.Bool(nameof(this.CaptionsBold), false);
        set => this.Set(nameof(this.CaptionsBold), value);
    }

    /// <summary>The text's colour, as <c>#AARRGGBB</c>.</summary>
    public string CaptionsTextColour
    {
        get => this.Text(nameof(this.CaptionsTextColour)) is { Length: > 0 } colour ? colour : "#FFFFFFFF";
        set => this.Set(nameof(this.CaptionsTextColour), value);
    }

    /// <summary>A background is drawn behind the words; off, they're drawn with a shadow instead.</summary>
    public bool CaptionsBackgroundOn
    {
        get => this.Bool(nameof(this.CaptionsBackgroundOn), true);
        set => this.Set(nameof(this.CaptionsBackgroundOn), value);
    }

    /// <summary>The background's colour, as <c>#AARRGGBB</c> (its alpha is <see cref="CaptionsBackgroundOpacity"/>'s).</summary>
    public string CaptionsBackground
    {
        get => this.Text(nameof(this.CaptionsBackground)) is { Length: > 0 } colour ? colour : "#FF000000";
        set => this.Set(nameof(this.CaptionsBackground), value);
    }

    /// <summary>How solid the background is, 10 to 100 percent.</summary>
    public double CaptionsBackgroundOpacity
    {
        get => Math.Clamp(this.Double(nameof(this.CaptionsBackgroundOpacity), 75), 10, 100);
        set => this.Set(nameof(this.CaptionsBackgroundOpacity), Math.Clamp(Math.Round(value), 10, 100));
    }

    /// <summary>Where on the display captions sit, by <see cref="CaptionPosition"/> name: bottom centre to start with.</summary>
    public CaptionPosition CaptionsPosition
    {
        get => Enum.TryParse<CaptionPosition>(this.Text(nameof(this.CaptionsPosition)), out var position) ? position : CaptionPosition.BottomCenter;
        set => this.Set(nameof(this.CaptionsPosition), value.ToString());
    }

    /// <summary>How far in from the display's edges they sit, in points.</summary>
    public double CaptionsMargin
    {
        get => Math.Clamp(this.Double(nameof(this.CaptionsMargin), 48), 0, 240);
        set => this.Set(nameof(this.CaptionsMargin), Math.Clamp(Math.Round(value), 0, 240));
    }

    /// <summary>The most lines shown at once; older ones move up and off.</summary>
    public int CaptionsLines
    {
        get => (int)Math.Clamp(this.Double(nameof(this.CaptionsLines), 2), 1, MostLines);
        set => this.Set(nameof(this.CaptionsLines), (double)Math.Clamp(value, 1, MostLines));
    }

    /// <summary>The display captions go on when no slide show runs, by its id; empty for the main display.</summary>
    public string CaptionsDisplay
    {
        get => this.Text(nameof(this.CaptionsDisplay)) ?? "";
        set => this.Set(nameof(this.CaptionsDisplay), value);
    }

    /// <summary>Captions come on as a slide show starts and go as it ends (unless they were on before it).</summary>
    public bool CaptionsWithShow
    {
        get => this.Bool(nameof(this.CaptionsWithShow), false);
        set => this.Set(nameof(this.CaptionsWithShow), value);
    }

    /// <summary>The shortcut that turns captions on and off (<see cref="KeyShortcuts"/>), or empty for none.</summary>
    public string CaptionsKey
    {
        get => this.Text(nameof(this.CaptionsKey)) ?? "";
        set => this.Set(nameof(this.CaptionsKey), value);
    }

    /// <summary>Everything the overlay draws with, from these settings.</summary>
    public CaptionStyle Style => new(
        this.CaptionsFont,
        this.CaptionsBold,
        this.CaptionsSize,
        Argb(this.CaptionsTextColour, 0xFFFFFFFF),
        this.CaptionsBackgroundOn ? WithOpacity(Argb(this.CaptionsBackground, 0xFF000000), this.CaptionsBackgroundOpacity) : 0,
        this.CaptionsPosition,
        this.CaptionsMargin,
        this.CaptionsLines);

    /// <summary>A colour as <c>#AARRGGBB</c> or <c>#RRGGBB</c>, as ARGB; <paramref name="fallback"/> when it can't be read.</summary>
    public static uint Argb(string hex, uint fallback)
    {
        var digits = hex.Trim().TrimStart('#');
        if (!UInt32.TryParse(digits, System.Globalization.NumberStyles.HexNumber, null, out var value))
            return fallback;
        return digits.Length switch
        {
            6 => 0xFF000000 | value,
            8 => value,
            _ => fallback
        };
    }

    /// <summary>A colour with its alpha set to a percentage.</summary>
    public static uint WithOpacity(uint argb, double percent)
        => (uint)Math.Round(Math.Clamp(percent, 0, 100) * 255 / 100, MidpointRounding.AwayFromZero) << 24 | (argb & 0x00FFFFFF);
}
