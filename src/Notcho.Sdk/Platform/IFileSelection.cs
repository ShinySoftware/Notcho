namespace Notcho.Platform;

/// <summary>
/// The files picked in the file manager in front: a Mac's Finder (through Apple events, which ask for Automation the first
/// time) and Windows' Explorer (through the shell's windows). Linux has none: no file manager there says what's picked in
/// it (a Reason in AGENTS.md).
/// </summary>
public interface IFileSelection
{
    /// <summary>What the file manager is called on this head, for "Pick a file in the Finder first".</summary>
    string FileManager { get; }

    /// <summary>
    /// The paths picked in the file manager's window in front, in its order; empty when it isn't in front, nothing is
    /// picked, or it won't say. Off the main thread.
    /// </summary>
    Task<IReadOnlyList<string>> PickedAsync(CancellationToken cancellationToken);
}
