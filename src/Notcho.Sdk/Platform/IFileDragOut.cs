namespace Notcho.Platform;

/// <summary>
/// Files dragged out of one of Notcho's windows into another app, a folder or the desktop, as a file manager's drag is:
/// the side's Landed shelf's rows. Started while the button's held and the pointer has moved (a pan's running), from the
/// view it starts on; the system's drag takes it from there, copying or linking (never moving) what's dropped. One per head
/// that can start one: <c>MacFileDragOut</c> (an AppKit dragging session) and <c>WindowsFileDragOut</c> (the shell's data
/// object and its drag loop); Linux's is a Gap in AGENTS.md.
/// </summary>
public interface IFileDragOut
{
    /// <summary>Starts dragging <paramref name="paths"/> out from <paramref name="from"/>; false when it couldn't. On the main thread.</summary>
    bool Start(View from, IReadOnlyList<string> paths);
}
