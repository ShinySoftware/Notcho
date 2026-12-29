using Notcho.Chips;

namespace Notcho.Services;

/// <summary>The tray's settings: paths on this computer, so never backed up.</summary>
public sealed class TraySettings : ChipSettings
{
    static readonly HashSet<string> NotBackedUp = [nameof(TrayFiles), nameof(TrayAdded)];

    public override IReadOnlySet<string> LocalKeys => NotBackedUp;

    /// <summary>Paths in the file tray, in the order they were dropped.</summary>
    public IReadOnlyList<string> TrayFiles
    {
        get => this.List(nameof(this.TrayFiles)) ?? [];
        set => this.Set(nameof(this.TrayFiles), value.ToArray(), notify: false);
    }

    /// <summary>
    /// When each file in the tray was put there, as "unix seconds|path" lines, so what's in it can be told by when it came.
    /// A file put there before these were kept has none.
    /// </summary>
    public IReadOnlyList<string> TrayAdded
    {
        get => this.List(nameof(this.TrayAdded)) ?? [];
        set => this.Set(nameof(this.TrayAdded), value.ToArray(), notify: false);
    }
}
