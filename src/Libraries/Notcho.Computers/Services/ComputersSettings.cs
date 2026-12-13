using Notcho.Chips;

namespace Notcho.Services;

/// <summary>
/// Notcho pairing's settings: whether this computer is on the network for the others, the name they see, the computers
/// paired and each one's switches. None is backed up or synced: they're this computer's pairings, made with its own
/// identity, which another computer restoring them couldn't use.
/// </summary>
public sealed class ComputersSettings : ChipSettings
{
    /// <summary>Never backed up: every setting here belongs to this computer and the computers it paired with.</summary>
    static readonly HashSet<string> NotBackedUp = [nameof(ComputersEnabled), nameof(ComputersName), nameof(ComputersPaired), nameof(ComputersFeatures)];

    public override IReadOnlySet<string> LocalKeys => NotBackedUp;

    /// <summary>This computer is advertised and takes pairings and messages. Off, none of the features reaches the others.</summary>
    public bool ComputersEnabled
    {
        get => this.Bool(nameof(this.ComputersEnabled), true);
        set => this.Set(nameof(this.ComputersEnabled), value);
    }

    /// <summary>The name the other computers list this one by; empty for the computer's name.</summary>
    public string ComputersName
    {
        get => this.Text(nameof(this.ComputersName)) ?? "";
        set => this.Set(nameof(this.ComputersName), value);
    }

    /// <summary>
    /// The computers paired, as "fingerprint|id|name|paired (unix seconds)". Matched on the fingerprint of their
    /// certificate, never the name.
    /// </summary>
    public IReadOnlyList<string> ComputersPaired
    {
        get => this.List(nameof(this.ComputersPaired)) ?? [];
        set => this.Set(nameof(this.ComputersPaired), value.ToArray());
    }

    /// <summary>
    /// The features switched for a computer, as "computer id|feature id|1 or 0". Only what was set is kept, so a feature a
    /// computer was never asked about starts as <see cref="INotchoFeature.OnAtFirst"/> says.
    /// </summary>
    public IReadOnlyList<string> ComputersFeatures
    {
        get => this.List(nameof(this.ComputersFeatures)) ?? [];
        set => this.Set(nameof(this.ComputersFeatures), value.ToArray());
    }
}
