using System.Globalization;
using Notcho.Chips;

namespace Notcho.Services;

/// <summary>Desktop's settings, under the names they always had.</summary>
public sealed class DesktopSettings : ChipSettings
{
    /// <summary>Never backed up: what names things on this computer, what you've made rather than chosen, and bookkeeping.</summary>
    static readonly HashSet<string> NotBackedUp = [nameof(PresentRestoreIcons), nameof(PresentRestoreDock), nameof(PresentRestoreAppearance), nameof(PresentRestoreFocus)];

    public override IReadOnlySet<string> LocalKeys => NotBackedUp;

    // ---------------------------------------------------------------------------------------------
    // Presentation mode
    // ---------------------------------------------------------------------------------------------

    /// <summary>Presentation mode hides the desktop's icons.</summary>
    public bool PresentHideIcons
    {
        get => this.Bool(nameof(this.PresentHideIcons), true);
        set => this.Set(nameof(this.PresentHideIcons), value);
    }

    /// <summary>Presentation mode hides the Dock (taskbar, panel).</summary>
    public bool PresentHideDock
    {
        get => this.Bool(nameof(this.PresentHideDock), true);
        set => this.Set(nameof(this.PresentHideDock), value);
    }

    /// <summary>Presentation mode turns on light or dark mode, or leaves the appearance as it is.</summary>
    public PresentAppearance PresentAppearance
    {
        get => Enum.TryParse<PresentAppearance>(this.Text(nameof(this.PresentAppearance)), out var appearance) && Enum.IsDefined(appearance) ? appearance : PresentAppearance.Leave;
        set => this.Set(nameof(this.PresentAppearance), value.ToString());
    }

    /// <summary>Presentation mode turns on Focus (Do Not Disturb), where the system lets Notcho.</summary>
    public bool PresentFocus
    {
        get => this.Bool(nameof(this.PresentFocus), false);
        set => this.Set(nameof(this.PresentFocus), value);
    }

    /// <summary>Presentation mode turned on Focus and hasn't turned it off again yet.</summary>
    public bool PresentRestoreFocus
    {
        get => this.Bool(nameof(this.PresentRestoreFocus), false);
        set => this.Set(nameof(this.PresentRestoreFocus), value, notify: false);
    }

    /// <summary>Notcho hid the desktop's icons and hasn't shown them again yet: put right at the next start if it quit first.</summary>
    public bool PresentRestoreIcons
    {
        get => this.Bool(nameof(this.PresentRestoreIcons), false);
        set => this.Set(nameof(this.PresentRestoreIcons), value, notify: false);
    }

    /// <summary>Notcho hid the Dock and hasn't brought it back yet.</summary>
    public bool PresentRestoreDock
    {
        get => this.Bool(nameof(this.PresentRestoreDock), false);
        set => this.Set(nameof(this.PresentRestoreDock), value, notify: false);
    }

    /// <summary>The appearance presentation mode changed from and hasn't put back yet; empty when there's none.</summary>
    public string PresentRestoreAppearance
    {
        get => this.Text(nameof(this.PresentRestoreAppearance)) ?? "";
        set => this.Set(nameof(this.PresentRestoreAppearance), value, notify: false);
    }
}
