using System.Globalization;
using Notcho.Chips;

namespace Notcho.Services;

/// <summary>Mirror's settings, under the names they always had.</summary>
public sealed class MirrorSettings : ChipSettings
{
    /// <summary>Never backed up: what names things on this computer, what you've made rather than chosen, and bookkeeping.</summary>
    static readonly HashSet<string> NotBackedUp = [nameof(MirrorCamera)];

    public override IReadOnlySet<string> LocalKeys => NotBackedUp;

    /// <summary>The camera the mirror shows, by its id; null is the default camera.</summary>
    public string? MirrorCamera
    {
        get => this.Text(nameof(this.MirrorCamera)) is { Length: > 0 } id ? id : null;
        set => this.Set(nameof(this.MirrorCamera), value ?? "", notify: false);
    }

    /// <summary>The mirror's look, a <c>CameraFilter</c> name.</summary>
    public string MirrorFilter
    {
        get => this.Text(nameof(this.MirrorFilter)) ?? "None";
        set => this.Set(nameof(this.MirrorFilter), value, notify: false);
    }
}
