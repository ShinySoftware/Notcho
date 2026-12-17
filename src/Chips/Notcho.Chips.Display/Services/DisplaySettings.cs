using System.Globalization;
using Notcho.Chips;

namespace Notcho.Services;

/// <summary>Display's settings, under the names they always had.</summary>
public sealed class DisplaySettings : ChipSettings
{
    /// <summary>Never backed up: what names things on this computer, what you've made rather than chosen, and bookkeeping.</summary>
    static readonly HashSet<string> NotBackedUp = [nameof(PresentRestoreDisplays), nameof(PresentDisplayModes), nameof(VirtualDisplayRestore)];

    public override IReadOnlySet<string> LocalKeys => NotBackedUp;

    /// <summary>Backed up but never synced: this computer's virtual displays, and the switch for its monitors' resolutions.</summary>
    static readonly HashSet<string> NotSynced = [nameof(VirtualDisplays), nameof(PresentDisplays), nameof(DisplayPresentProfiles)];

    public override IReadOnlySet<string> MachineKeys => NotSynced;

    /// <summary>The virtual displays there when Notcho last changed them, one line each (see <see cref="VirtualDisplayPlan"/>), made again at start.</summary>
    public IReadOnlyList<string> VirtualDisplays
    {
        get => this.List(nameof(this.VirtualDisplays)) ?? [];
        set => this.Set(nameof(this.VirtualDisplays), value.ToArray(), notify: false);
    }

    /// <summary>
    /// The virtual displays alive now where they outlive Notcho (Windows), one line each as
    /// <see cref="VirtualDisplays"/>: emptied when they're taken away at quit, so what's left at the next start is what
    /// a crash left behind, and is taken away then.
    /// </summary>
    public IReadOnlyList<string> VirtualDisplayRestore
    {
        get => this.List(nameof(this.VirtualDisplayRestore)) ?? [];
        set => this.Set(nameof(this.VirtualDisplayRestore), value.ToArray(), notify: false);
    }

    /// <summary>The virtual displays are made again when Notcho starts.</summary>
    public bool VirtualDisplaysBringBack
    {
        get => this.Bool(nameof(this.VirtualDisplaysBringBack), true);
        set => this.Set(nameof(this.VirtualDisplaysBringBack), value);
    }

    /// <summary>A virtual display's window floats over everything.</summary>
    public bool VirtualDisplayKeepOnTop
    {
        get => this.Bool(nameof(this.VirtualDisplayKeepOnTop), false);
        set => this.Set(nameof(this.VirtualDisplayKeepOnTop), value, notify: false);
    }

    /// <summary>Presentation mode sets the monitors' resolutions in <see cref="PresentDisplayModes"/>.</summary>
    public bool PresentDisplays
    {
        get => this.Bool(nameof(this.PresentDisplays), false);
        set => this.Set(nameof(this.PresentDisplays), value);
    }

    /// <summary>
    /// Whether each presentation mode but the first sets the resolutions, "mode|setting|value" (see
    /// <see cref="PresentationOptionStore"/>). Never synced, as <see cref="PresentDisplays"/> isn't: the monitors are this
    /// computer's. The resolutions themselves are the same in every mode.
    /// </summary>
    public string[] DisplayPresentProfiles
    {
        get => this.List(nameof(this.DisplayPresentProfiles)) ?? [];
        set => this.Set(nameof(this.DisplayPresentProfiles), value);
    }

    /// <summary>The resolution presentation mode sets on each monitor that has one, by monitor id (see <see cref="SavedDisplayMode"/>).</summary>
    public IReadOnlyList<SavedDisplayMode> PresentDisplayModes
    {
        get => SavedDisplayMode.ParseAll(this.List(nameof(this.PresentDisplayModes)) ?? []);
        set => this.Set(nameof(this.PresentDisplayModes), value.Select(m => m.Serialize()).ToArray());
    }

    /// <summary>
    /// The resolutions monitors go back to, where presentation mode changed them and a mode outlives the app
    /// (Windows, Linux). On a Mac, macOS puts them back itself.
    /// </summary>
    public string[] PresentRestoreDisplays
    {
        get => this.List(nameof(this.PresentRestoreDisplays)) ?? [];
        set => this.Set(nameof(this.PresentRestoreDisplays), value, notify: false);
    }
}
