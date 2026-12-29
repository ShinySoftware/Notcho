using Shiny;

namespace Notcho.Services;

/// <summary>
/// Notcho Drop between the person's paired computers, for other features (Keyboard and Mouse's files dragged over the
/// edge): a computer is found by its certificate, which is the same identity for Drop and Notcho pairing, so a paired
/// computer with Drop on takes the files without asking, into its tray. What arrives from a paired computer is said by its
/// pairing id.
/// </summary>
[Singleton]
sealed class DropComputerFiles : IComputerFiles
{
    readonly DropService drop;
    readonly INotchoPairing pairing;

    public DropComputerFiles(DropService drop, INotchoPairing pairing)
    {
        this.drop = drop;
        this.pairing = pairing;
        drop.Received += (_, transfer) => this.OnReceived(transfer);
    }

    public event EventHandler<ComputerFilesArrived>? Arrived;

    public bool CanSend(string computerId)
        => this.drop.IsSupported && this.Computer(computerId) != null && this.pairing.IsFeatureOn(computerId, DropFeature.FeatureId);

    public async Task<bool> SendAsync(string computerId, IReadOnlyList<string> paths, CancellationToken cancellationToken = default)
    {
        if (!this.CanSend(computerId) || this.Computer(computerId) is not { } computer)
            return false;
        return await this.drop.SendToAsync(computer.Fingerprint, paths, cancellationToken);
    }

    /// <summary>Files Drop took in: said by the computer they came from, when it's a paired one.</summary>
    void OnReceived(Notcho.Drop.DropTransfer transfer)
    {
        var from = this.pairing.Computers.FirstOrDefault(c => String.Equals(c.Fingerprint, transfer.PeerFingerprint, StringComparison.OrdinalIgnoreCase));
        if (from != null)
            this.Arrived?.Invoke(this, new ComputerFilesArrived(from.Id, transfer.Saved));
    }

    NotchoComputer? Computer(string id) => this.pairing.Computers.FirstOrDefault(c => c.Id == id);
}
