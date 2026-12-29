namespace Notcho.Chips;

/// <summary>Files from another of the person's computers that reached this one's File Tray: which computer, and where they are.</summary>
/// <param name="ComputerId">The computer's Notcho pairing id (<see cref="NotchoComputer.Id"/>).</param>
public sealed record ComputerFilesArrived(string ComputerId, IReadOnlyList<string> Paths);

/// <summary>
/// Files sent to the person's paired computers, and taken from them, the way Notcho Drop does it: what's sent lands in
/// the other computer's File Tray, taken without asking where Drop is on for this computer there (a paired computer is
/// trusted), asked about where it isn't. For a feature that moves files between the person's own computers without
/// knowing about Drop (Keyboard and Mouse, files dragged over the edge). Registered by the tray's chip, which runs Drop;
/// without it, a feature leaves the files where they are.
/// </summary>
public interface IComputerFiles
{
    /// <summary>Files can be sent to this computer now: Drop runs here and is on for it.</summary>
    bool CanSend(string computerId);

    /// <summary>
    /// Sends the files and folders to a paired computer, found on the network by its certificate, the transfer shown in
    /// this computer's tray as Drop's are. True once they've all arrived; false when it can't be found, it says no, or the
    /// transfer fails.
    /// </summary>
    Task<bool> SendAsync(string computerId, IReadOnlyList<string> paths, CancellationToken cancellationToken = default);

    /// <summary>Files from a paired computer reached this one's File Tray. On the main thread.</summary>
    event EventHandler<ComputerFilesArrived>? Arrived;
}
