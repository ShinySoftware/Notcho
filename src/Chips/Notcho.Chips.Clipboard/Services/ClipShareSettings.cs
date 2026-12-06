using Notcho.Chips;

namespace Notcho.Services;

/// <summary>Clipboard sharing's settings.</summary>
public sealed class ClipShareSettings : ChipSettings
{
    /// <summary>Never backed up: whether this computer shares, what it's called, and who it's paired with are this computer's.</summary>
    static readonly HashSet<string> NotBackedUp = [nameof(ClipShareEnabled), nameof(ClipShareName), nameof(ClipSharePaired)];

    public override IReadOnlySet<string> LocalKeys => NotBackedUp;

    /// <summary>Copies go to paired Notchos and theirs come here. Off stops advertising and listening too.</summary>
    public bool ClipShareEnabled
    {
        get => this.Bool(nameof(this.ClipShareEnabled), false);
        set => this.Set(nameof(this.ClipShareEnabled), value);
    }

    /// <summary>The name other Notchos list this one by; empty for the computer's name.</summary>
    public string ClipShareName
    {
        get => this.Text(nameof(this.ClipShareName)) ?? "";
        set => this.Set(nameof(this.ClipShareName), value);
    }

    /// <summary>
    /// The Notchos paired with, as "fingerprint|id|name|paired (unix seconds)". Matched on the fingerprint of their
    /// certificate, never the name.
    /// </summary>
    public IReadOnlyList<string> ClipSharePaired
    {
        get => this.List(nameof(this.ClipSharePaired)) ?? [];
        set => this.Set(nameof(this.ClipSharePaired), value.ToArray());
    }
}
