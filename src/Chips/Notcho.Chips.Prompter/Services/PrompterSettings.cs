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
    static readonly HashSet<string> NotSynced = [nameof(TeleprompterWidth), nameof(TeleprompterHeight)];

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
}
