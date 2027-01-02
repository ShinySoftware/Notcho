using System.Globalization;
using Notcho.Chips;

namespace Notcho.Services;

/// <summary>Capture's settings, under the names they always had. Where captures go is <see cref="CaptureShelfSettings"/>.</summary>
public sealed class CaptureChoices : ChipSettings
{
    /// <summary>Never backed up: what names things on this computer, what you've made rather than chosen, and bookkeeping.</summary>
    static readonly HashSet<string> NotBackedUp = [nameof(CaptureDisplay), nameof(CaptureColours), nameof(CaptureLandedKept)];

    public override IReadOnlySet<string> LocalKeys => NotBackedUp;

    // The Capture tab's choices, as last left. Bookkeeping the tab writes itself: the tab hears of changes from
    // CaptureService, so none of them notify.

    /// <summary>
    /// The captures kept at the top of the side's Landed shelf, by path: files on this computer, so never backed up or
    /// synced. One moved or deleted drops off by itself.
    /// </summary>
    public IReadOnlyList<string> CaptureLandedKept
    {
        get => this.List(nameof(this.CaptureLandedKept)) ?? [];
        set => this.Set(nameof(this.CaptureLandedKept), value.Distinct().ToArray(), notify: false);
    }

    /// <summary>The side holding the Landed shelf peeks out for a moment as a capture (or a download, with those brought in) lands.</summary>
    public bool CaptureLandedPeek
    {
        get => this.Bool(nameof(this.CaptureLandedPeek), false);
        set => this.Set(nameof(this.CaptureLandedPeek), value);
    }

    /// <summary>What landed in Downloads in the last week is on the Landed shelf too, beside the captures.</summary>
    public bool CaptureLandedDownloads
    {
        get => this.Bool(nameof(this.CaptureLandedDownloads), false);
        set => this.Set(nameof(this.CaptureLandedDownloads), value);
    }

    /// <summary>Screenshot, Record or Text (<see cref="Platform.CaptureMode"/>), or Colour for the colour picker.</summary>
    public string CaptureMode
    {
        get => this.Text(nameof(this.CaptureMode)) ?? "Screenshot";
        set => this.Set(nameof(this.CaptureMode), value, notify: false);
    }

    /// <summary>What a recording becomes: Movie or Gif.</summary>
    public string CaptureOutput
    {
        get => this.Text(nameof(this.CaptureOutput)) ?? "Movie";
        set => this.Set(nameof(this.CaptureOutput), value, notify: false);
    }

    /// <summary>The display a whole screen is captured from, by id; empty for the primary.</summary>
    public string CaptureDisplay
    {
        get => this.Text(nameof(this.CaptureDisplay)) ?? "";
        set => this.Set(nameof(this.CaptureDisplay), value, notify: false);
    }

    public bool CaptureCursor
    {
        get => this.Bool(nameof(this.CaptureCursor), true);
        set => this.Set(nameof(this.CaptureCursor), value, notify: false);
    }

    public bool CaptureSystemAudio
    {
        get => this.Bool(nameof(this.CaptureSystemAudio), false);
        set => this.Set(nameof(this.CaptureSystemAudio), value, notify: false);
    }

    public bool CaptureMicrophone
    {
        get => this.Bool(nameof(this.CaptureMicrophone), false);
        set => this.Set(nameof(this.CaptureMicrophone), value, notify: false);
    }

    /// <summary>Seconds counted down before a capture, once the area or window is picked: 0, 3, 5 or 10.</summary>
    public double CaptureDelay
    {
        get => this.Double(nameof(this.CaptureDelay), 0);
        set => this.Set(nameof(this.CaptureDelay), Math.Clamp(value, 0, 10), notify: false);
    }

    /// <summary>The colours picked lately, newest first, as hex and comma separated (<see cref="Platform.ColourFormats.Remember"/>).</summary>
    public string CaptureColours
    {
        get => this.Text(nameof(this.CaptureColours)) ?? "";
        set => this.Set(nameof(this.CaptureColours), value, notify: false);
    }

    /// <summary>How a picked colour is written when it's copied: a <see cref="Platform.ColourFormat"/> name, hex unless changed in Settings.</summary>
    public string CaptureColourFormat
    {
        get => this.Text(nameof(this.CaptureColourFormat)) ?? nameof(Platform.ColourFormat.Hex);
        set => this.Set(nameof(this.CaptureColourFormat), value);
    }

    /// <summary>
    /// An area screenshot (or the text of one) is picked on a picture of the screen taken as it starts, so nothing moves
    /// or goes away meanwhile; off, it's picked on the live screen and taken once it's clicked. On unless changed in
    /// Settings, where the head can freeze it.
    /// </summary>
    public bool CaptureFreeze
    {
        get => this.Bool(nameof(this.CaptureFreeze), true);
        set => this.Set(nameof(this.CaptureFreeze), value);
    }

    // Capture's key, from its page in Settings: these notify, so the key is watched again at once.

    /// <summary>The key that takes a screenshot from any app, by <c>KeyBinding</c> name; empty for none (the default).</summary>
    public string ScreenshotKey
    {
        get => this.Text(nameof(this.ScreenshotKey)) ?? "";
        set => this.Set(nameof(this.ScreenshotKey), value);
    }

    /// <summary>What the key takes: a <see cref="CaptureKeyAction"/> name. An area screenshot unless changed.</summary>
    public string ScreenshotKeyAction
    {
        get => this.Text(nameof(this.ScreenshotKeyAction)) ?? nameof(CaptureKeyAction.Area);
        set => this.Set(nameof(this.ScreenshotKeyAction), value);
    }
}
