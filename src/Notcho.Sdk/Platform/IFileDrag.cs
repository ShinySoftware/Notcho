namespace Notcho.Platform;

/// <summary>
/// Files being dragged on this computer, for Keyboard and Mouse: a drag that reaches the edge onto another computer
/// sends its files there instead (through <see cref="Chips.IComputerFiles"/>), and is called off here. One per head that
/// can see another app's drag (macOS: the drag pasteboard); without one, files dragged to the edge stay here.
/// </summary>
public interface IFileDrag
{
    /// <summary>
    /// Starts or stops noting when each drag could begin (a mouse button going down), so a drag going on now is told from
    /// what the last one left behind. While the edges are watched. On the main thread. Counted: each feature that starts
    /// stops once, and the noting stops with the last.
    /// </summary>
    void Watch(bool on);

    /// <summary>
    /// The files being dragged now, with a mouse button held; empty when nothing is, or what's dragged isn't files (text,
    /// a window). On the main thread.
    /// </summary>
    IReadOnlyList<string> Dragged();

    /// <summary>
    /// Calls the drag off here, its files back where they came from, as they're going to another computer instead. On
    /// the main thread, before the capture starts, so nothing of this computer's keeps the drag going.
    /// </summary>
    void Cancel();
}
