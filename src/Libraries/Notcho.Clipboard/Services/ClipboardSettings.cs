using System.Globalization;
using Notcho.Chips;

namespace Notcho.Services;

/// <summary>The clipboard's history and its filter, under the names they always had.</summary>
public sealed class ClipboardSettings : ChipSettings
{
    /// <summary>Never backed up: what names things on this computer, what you've made rather than chosen, and bookkeeping.</summary>
    static readonly HashSet<string> NotBackedUp = [nameof(ClipboardHistory), nameof(ClipboardFilter)];

    public override IReadOnlySet<string> LocalKeys => NotBackedUp;

    /// <summary>The clipboard history, as JSON (see <see cref="ClipboardService"/>).</summary>
    public string? ClipboardHistory
    {
        get => this.Text(nameof(this.ClipboardHistory));
        set => this.Set(nameof(this.ClipboardHistory), value ?? "", notify: false);
    }

    /// <summary>The Clipboard tab's chip: a <c>ClipboardFilter</c> name.</summary>
    public string ClipboardFilter
    {
        get => this.Text(nameof(this.ClipboardFilter)) ?? nameof(Services.ClipboardFilter.All);
        set => this.Set(nameof(this.ClipboardFilter), value, notify: false);
    }
}
