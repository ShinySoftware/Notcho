using Notcho.Chips;

namespace Notcho.Services;

/// <summary>
/// What resting the pointer over the menu bar's icons, the Dock's apps and a folder's window while dragging shows. All off to
/// start with. Where each kind of file went last is this computer's (its folders), so backed up and never synced.
/// </summary>
public sealed class HoverSettings : ChipSettings
{
    static readonly HashSet<string> ThisMachine = [nameof(HoverFolderLast)];

    public override IReadOnlySet<string> MachineKeys => ThisMachine;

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

    /// <summary>Files dragged and held still over a folder's window open its folders there, to drop into any of them.</summary>
    public bool HoverFolders
    {
        get => this.Bool(nameof(this.HoverFolders), false);
        set => this.Set(nameof(this.HoverFolders), value);
    }

    /// <summary>Where each kind of file was last dropped, a <c>kind|path</c> line each (<see cref="FolderDrop.Remember"/>).</summary>
    public IReadOnlyList<string> HoverFolderLast
    {
        get => this.List(nameof(this.HoverFolderLast)) ?? [];
        set => this.Set(nameof(this.HoverFolderLast), value.ToArray());
    }
}
