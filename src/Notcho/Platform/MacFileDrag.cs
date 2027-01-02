using AppKit;
using CoreGraphics;
using Foundation;
using Notcho.Platform;

namespace Notcho.MacOS;

/// <summary>
/// Files being dragged on a Mac, for Keyboard and Mouse: whatever app a drag starts in, its files are on the drag
/// pasteboard (<c>NSPasteboardNameDrag</c>) while the button is held. The pasteboard keeps the last drag's after it's
/// over, so its change count is noted at each left mouse down (a monitor for Notcho's own windows and one for every other
/// app's, which needs nothing allowed) and a drag counts only once the pasteboard has changed since. Calling the drag
/// off is Escape, as the person would press it, which every drag on a Mac takes as "put it back".
/// </summary>
/// <remarks>
/// On the main thread throughout, as AppKit's pasteboards and monitors are. The monitors are there only while the edges
/// are watched. Escape carries Notcho's mark (<see cref="MacRemoteInput.PostedMark"/>), so neither the capture that starts
/// next nor the watch for the person's own hands takes it for theirs. Untried with every app's drags: Finder's are the
/// ones it's written for.
/// </remarks>
[Singleton]
sealed class MacFileDrag : IFileDrag
{
    const ushort EscapeKey = 0x35;
    const string FileUrlType = "public.file-url";

    NSObject? global;
    NSObject? local;
    /// <summary>The drag pasteboard's change count at the last left mouse down: a drag since has changed it.</summary>
    nint atDown = -1;

    static NSPasteboard DragBoard => NSPasteboard.FromName(NSPasteboardName.Drag.GetConstant()!);

    /// <summary>How many features are watching (Keyboard and Mouse, the sides): the monitors go once the last stops.</summary>
    int watchers;

    public void Watch(bool on)
    {
        this.watchers = Math.Max(0, this.watchers + (on ? 1 : -1));
        on = this.watchers > 0;
        if (on && this.global == null)
        {
            this.atDown = DragBoard.ChangeCount;
            this.global = NSEvent.AddGlobalMonitorForEventsMatchingMask(NSEventMask.LeftMouseDown, _ => this.Noted());
            this.local = NSEvent.AddLocalMonitorForEventsMatchingMask(NSEventMask.LeftMouseDown, e =>
            {
                this.Noted();
                return e;
            });
            return;
        }
        if (on)
            return;
        if (this.global != null)
            NSEvent.RemoveMonitor(this.global);
        if (this.local != null)
            NSEvent.RemoveMonitor(this.local);
        this.global = null;
        this.local = null;
    }

    void Noted() => this.atDown = DragBoard.ChangeCount;

    public IReadOnlyList<string> Dragged()
    {
        if (this.global == null || (NSEvent.CurrentPressedMouseButtons & 1) == 0)
            return [];
        var board = DragBoard;
        if (board.ChangeCount == this.atDown)
            return [];
        var items = board.PasteboardItems ?? [];
        return items
            .Select(i => i.GetStringForType(FileUrlType))
            .Where(u => !String.IsNullOrEmpty(u))
            .Select(u => NSUrl.FromString(u!))
            .Where(u => u is { IsFileUrl: true } && !String.IsNullOrEmpty(u.Path))
            .Select(u => u!.Path!)
            .Distinct()
            .ToList();
    }

    public void Cancel()
    {
        foreach (var down in new[] { true, false })
        {
            using var press = new CGEvent((CGEventSource?)null, EscapeKey, down);
            press.SetValueField(CGEventField.EventSourceUserData, MacRemoteInput.PostedMark);
            CGEvent.Post(press, CGEventTapLocation.HID);
        }
    }
}
