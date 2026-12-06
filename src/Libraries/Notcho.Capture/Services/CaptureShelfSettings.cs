using Notcho.Chips;

namespace Notcho.Services;

/// <summary>Where captures go and the latest of them, under the names they always had.</summary>
public sealed class CaptureShelfSettings : ChipSettings
{
    /// <summary>Never backed up: a folder on this computer, and the files made on it.</summary>
    static readonly HashSet<string> NotBackedUp = [nameof(CaptureFolder), nameof(CaptureRecent)];

    public override IReadOnlySet<string> LocalKeys => NotBackedUp;

    /// <summary>The folder captures are saved to; empty for where the system saves its own screenshots (see <see cref="CaptureFiles.Folder"/>).</summary>
    public string CaptureFolder
    {
        get => this.Text(nameof(this.CaptureFolder)) ?? "";
        set => this.Set(nameof(this.CaptureFolder), value, notify: false);
    }

    /// <summary>The latest captures' paths, newest first.</summary>
    public IReadOnlyList<string> CaptureRecent
    {
        get => this.List(nameof(this.CaptureRecent)) ?? [];
        set => this.Set(nameof(this.CaptureRecent), value.ToArray(), notify: false);
    }
}
