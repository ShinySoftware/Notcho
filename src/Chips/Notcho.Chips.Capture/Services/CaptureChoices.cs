using System.Globalization;
using Notcho.Chips;

namespace Notcho.Services;

/// <summary>Capture's settings, under the names they always had. Where captures go is <see cref="CaptureShelfSettings"/>.</summary>
public sealed class CaptureChoices : ChipSettings
{
    /// <summary>Never backed up: what names things on this computer, what you've made rather than chosen, and bookkeeping.</summary>
    static readonly HashSet<string> NotBackedUp = [nameof(CaptureDisplay)];

    public override IReadOnlySet<string> LocalKeys => NotBackedUp;

    // The Capture tab's choices, as last left. Bookkeeping the tab writes itself: the tab hears of changes from
    // CaptureService, so none of them notify.

    /// <summary>Screenshot or Record (<see cref="Platform.CaptureMode"/>).</summary>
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
