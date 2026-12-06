using Notcho.Chips;

namespace Notcho.Services;

/// <summary>The tray's settings: paths on this computer, so never backed up.</summary>
public sealed class TraySettings : ChipSettings
{
    static readonly HashSet<string> NotBackedUp = [nameof(TrayFiles)];

    public override IReadOnlySet<string> LocalKeys => NotBackedUp;

    /// <summary>Paths in the file tray, in the order they were dropped.</summary>
    public IReadOnlyList<string> TrayFiles
    {
        get => this.List(nameof(this.TrayFiles)) ?? [];
        set => this.Set(nameof(this.TrayFiles), value.ToArray(), notify: false);
    }
}
