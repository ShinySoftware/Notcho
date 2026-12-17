using System.Globalization;
using Notcho.Chips;

namespace Notcho.Services;

/// <summary>Prompter's settings, under the names they always had.</summary>
public sealed class PrompterSettings : ChipSettings
{
    static readonly PrompterSettingsLocalized L = new(Strings.For<PrompterSettings>());

    public const double MinTeleprompterWidth = 640;
    public const double MaxTeleprompterWidth = 1000;
    public const double MinTeleprompterHeight = 80;
    public const double MaxTeleprompterHeight = 400;

    /// <summary>Backed up but never synced: the panel's size, which fits this computer's screen.</summary>
    static readonly HashSet<string> NotSynced =
    [
        nameof(TeleprompterWidth), nameof(TeleprompterHeight),
        nameof(TeleprompterScreenDisplay), nameof(TeleprompterScreenFlip), nameof(TeleprompterScreenFontSize)
    ];

    public const double MinScreenFontSize = 24;
    public const double MaxScreenFontSize = 160;

    public override IReadOnlySet<string> MachineKeys => NotSynced;

    public string TeleprompterScript
    {
        get => this.Text(nameof(this.TeleprompterScript)) ?? L.DefaultScript;
        set => this.Set(nameof(this.TeleprompterScript), value);
    }

    /// <summary>Points scrolled per second.</summary>
    public double TeleprompterSpeed
    {
        get => this.Double(nameof(this.TeleprompterSpeed), 28);
        set => this.Set(nameof(this.TeleprompterSpeed), Math.Clamp(value, 5, 200));
    }

    public double TeleprompterFontSize
    {
        get => this.Double(nameof(this.TeleprompterFontSize), 20);
        set => this.Set(nameof(this.TeleprompterFontSize), Math.Clamp(value, 12, 48));
    }

    /// <summary>
    /// The panel's width while the Teleprompter tab shows, in points. At the minimum it is every other
    /// tab's width; any wider and the panel grows sideways for the teleprompter only.
    /// </summary>
    public double TeleprompterWidth
    {
        get => this.Double(nameof(this.TeleprompterWidth), MinTeleprompterWidth);
        set => this.Set(nameof(this.TeleprompterWidth), Math.Clamp(Math.Round(value), MinTeleprompterWidth, MaxTeleprompterWidth));
    }

    /// <summary>How much of the script shows at once: the height of the scrolling text, in points.</summary>
    public double TeleprompterHeight
    {
        get => this.Double(nameof(this.TeleprompterHeight), 150);
        set => this.Set(nameof(this.TeleprompterHeight), Math.Clamp(Math.Round(value), MinTeleprompterHeight, MaxTeleprompterHeight));
    }

    /// <summary>
    /// Offer to follow the reader's voice with speech-to-text: a microphone button on the teleprompter that
    /// scrolls with the words as they're said and marks the one being read. Off unless asked for.
    /// </summary>
    public bool TeleprompterFollowVoice
    {
        get => this.Bool(nameof(this.TeleprompterFollowVoice), false);
        set => this.Set(nameof(this.TeleprompterFollowVoice), value);
    }

    /// <summary>
    /// How the script moves while it plays: on a timer, word by word with the voice, or on the timer while a voice is
    /// heard. Until it's picked, it's word by word for someone who had Follow my voice on, so nothing changes for them.
    /// </summary>
    public PrompterGuidance TeleprompterGuidance
    {
        get => Enum.TryParse<PrompterGuidance>(this.Text(nameof(this.TeleprompterGuidance)), out var guidance)
            ? guidance
            : this.TeleprompterFollowVoice ? PrompterGuidance.Words : PrompterGuidance.Scroll;
        set => this.Set(nameof(this.TeleprompterGuidance), value.ToString());
    }

    /// <summary>The script's typeface, on the notch and the screen.</summary>
    public PrompterFont TeleprompterFont
    {
        get => Enum.TryParse<PrompterFont>(this.Text(nameof(this.TeleprompterFont)), out var font) ? font : PrompterFont.Sans;
        set => this.Set(nameof(this.TeleprompterFont), value.ToString());
    }

    /// <summary>The colour the word being read is marked in.</summary>
    public PrompterHighlight TeleprompterHighlight
    {
        get => Enum.TryParse<PrompterHighlight>(this.Text(nameof(this.TeleprompterHighlight)), out var colour) ? colour : PrompterHighlight.Yellow;
        set => this.Set(nameof(this.TeleprompterHighlight), value.ToString());
    }

    /// <summary>
    /// Keep the teleprompter out of screen shares and recordings, where the system allows: the notch while the Prompter
    /// tab shows, and the teleprompter screen. On unless turned off: a script in a recording gives the game away.
    /// </summary>
    public bool TeleprompterHideFromShare
    {
        get => this.Bool(nameof(this.TeleprompterHideFromShare), true);
        set => this.Set(nameof(this.TeleprompterHideFromShare), value);
    }

    /// <summary>The display the teleprompter screen covers, by id; null for the first one that isn't built in.</summary>
    public string? TeleprompterScreenDisplay
    {
        get => this.Text(nameof(this.TeleprompterScreenDisplay));
        set => this.Set(nameof(this.TeleprompterScreenDisplay), value);
    }

    /// <summary>How the teleprompter screen is turned: mirrored for a teleprompter's glass, upside down, or both.</summary>
    public PrompterFlip TeleprompterScreenFlip
    {
        get => Enum.TryParse<PrompterFlip>(this.Text(nameof(this.TeleprompterScreenFlip)), out var flip) ? flip : PrompterFlip.None;
        set => this.Set(nameof(this.TeleprompterScreenFlip), value.ToString());
    }

    /// <summary>The text size on the teleprompter screen, which is read from further away than the notch.</summary>
    public double TeleprompterScreenFontSize
    {
        get => this.Double(nameof(this.TeleprompterScreenFontSize), 64);
        set => this.Set(nameof(this.TeleprompterScreenFontSize), Math.Clamp(Math.Round(value), MinScreenFontSize, MaxScreenFontSize));
    }
}
