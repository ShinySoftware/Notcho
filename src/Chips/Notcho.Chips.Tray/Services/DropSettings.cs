using System.Globalization;
using Notcho.Chips;

namespace Notcho.Services;

/// <summary>Drop's settings, under the names they always had.</summary>
public sealed class DropSettings : ChipSettings
{
    /// <summary>Never backed up: what names things on this computer, what you've made rather than chosen, and bookkeeping.</summary>
    static readonly HashSet<string> NotBackedUp = [nameof(DropName), nameof(DropFolder), nameof(DropTrusted)];

    public override IReadOnlySet<string> LocalKeys => NotBackedUp;

    /// <summary>Backed up but never synced: who may send files to this computer, which is its own door to open.</summary>
    static readonly HashSet<string> NotSynced = [nameof(DropReceiving)];

    public override IReadOnlySet<string> MachineKeys => NotSynced;

    /// <summary>Who may send files to this Notcho from another one nearby (Notcho Drop). Off stops advertising too.</summary>
    public DropReceiving DropReceiving
    {
        get => Enum.TryParse<DropReceiving>(this.Text(nameof(this.DropReceiving)), out var r) ? r : DropReceiving.Everyone;
        set => this.Set(nameof(this.DropReceiving), value.ToString());
    }

    /// <summary>The name other Notchos list this one by; empty for the computer's name. Not backed up.</summary>
    public string DropName
    {
        get => this.Text(nameof(this.DropName)) ?? "";
        set => this.Set(nameof(this.DropName), value);
    }

    /// <summary>Where received files are saved; empty for Downloads. Not backed up.</summary>
    public string DropFolder
    {
        get => this.Text(nameof(this.DropFolder)) ?? "";
        set => this.Set(nameof(this.DropFolder), value);
    }

    /// <summary>
    /// Machines whose files are accepted without asking, as "fingerprint|name|trusted (unix seconds)". Matched on
    /// the fingerprint of their Drop certificate, never the name. Not backed up: trust is this computer's.
    /// </summary>
    public IReadOnlyList<string> DropTrusted
    {
        get => this.List(nameof(this.DropTrusted)) ?? [];
        set => this.Set(nameof(this.DropTrusted), value.ToArray());
    }
}

/// <summary>Who may send files with Notcho Drop (Settings ▸ Drop).</summary>
public enum DropReceiving
{
    /// <summary>Anyone nearby can offer; the notch asks, unless the sender is trusted.</summary>
    Everyone,
    /// <summary>Only trusted machines; anyone else is turned away without asking.</summary>
    TrustedOnly,
    Off
}
