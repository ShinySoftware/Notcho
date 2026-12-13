using System.Globalization;
using Notcho.Chips;

namespace Notcho.Services;

/// <summary>Awake's settings, under the names they always had.</summary>
public sealed class AwakeSettings : ChipSettings
{
    /// <summary>Backed up but never synced: whether this computer is kept awake from the start, a desk's choice rather than the person's.</summary>
    static readonly HashSet<string> NotSynced = [nameof(AwakeOnLaunch)];

    public override IReadOnlySet<string> MachineKeys => NotSynced;

    /// <summary>While keeping awake, the screen stays on too, rather than only the computer.</summary>
    public bool AwakeKeepDisplayOn
    {
        get => this.Bool(nameof(this.AwakeKeepDisplayOn), true);
        set => this.Set(nameof(this.AwakeKeepDisplayOn), value);
    }

    /// <summary>Start keeping awake, until it's stopped, whenever the app opens.</summary>
    public bool AwakeOnLaunch
    {
        get => this.Bool(nameof(this.AwakeOnLaunch), false);
        set => this.Set(nameof(this.AwakeOnLaunch), value);
    }

    /// <summary>A cup on the closed notch while keeping awake.</summary>
    public bool AwakeShowInPeek
    {
        get => this.Bool(nameof(this.AwakeShowInPeek), true);
        set => this.Set(nameof(this.AwakeShowInPeek), value);
    }

    /// <summary>Presentation mode keeps the computer awake with the screen on.</summary>
    public bool PresentKeepAwake
    {
        get => this.Bool(nameof(this.PresentKeepAwake), true);
        set => this.Set(nameof(this.PresentKeepAwake), value);
    }

    /// <summary>
    /// Keeping awake for every presentation mode but the first, "mode|setting|value" (see
    /// <see cref="PresentationOptionStore"/>); the first mode's is <see cref="PresentKeepAwake"/>.
    /// </summary>
    public string[] AwakePresentProfiles
    {
        get => this.List(nameof(this.AwakePresentProfiles)) ?? [];
        set => this.Set(nameof(this.AwakePresentProfiles), value);
    }
}
