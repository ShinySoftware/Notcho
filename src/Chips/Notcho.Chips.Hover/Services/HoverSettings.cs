using Notcho.Chips;

namespace Notcho.Services;

/// <summary>What resting the pointer over the menu bar's icons and the Dock's apps shows. Both off to start with.</summary>
public sealed class HoverSettings : ChipSettings
{
    /// <summary>A line about the battery, the sound, the clock, the Wi-Fi or what's playing, over its menu bar icon.</summary>
    public bool HoverMenuBar
    {
        get => this.Bool(nameof(this.HoverMenuBar), false);
        set => this.Set(nameof(this.HoverMenuBar), value);
    }

    /// <summary>An app's windows, the minimised ones too, over its Dock icon.</summary>
    public bool HoverDock
    {
        get => this.Bool(nameof(this.HoverDock), false);
        set => this.Set(nameof(this.HoverDock), value);
    }

    /// <summary>How long the pointer rests on an icon first, in milliseconds.</summary>
    public double HoverRest
    {
        get => this.Double(nameof(this.HoverRest), 600);
        set => this.Set(nameof(this.HoverRest), value);
    }
}
