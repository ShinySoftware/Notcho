using AppKit;
using CoreGraphics;
using Foundation;
using Notcho.Platform;

namespace Notcho.MacOS;

/// <summary>
/// An AppKit dragging session from the view's own NSView, on the mouse event the pan is running on: each file's URL on the
/// pasteboard (so any app takes it as it takes a file from the Finder) and its icon under the pointer. Copied or linked
/// where it's dropped, never moved: the file stays where it is.
/// </summary>
[Singleton]
sealed class MacFileDragOut : IFileDragOut
{
    const double IconSize = 48;
    readonly Source source = new();

    public bool Start(View from, IReadOnlyList<string> paths)
    {
        if (from.Handler?.PlatformView is not NSView native || native.Window == null || paths.Count == 0)
            return false;
        var e = NSApplication.SharedApplication.CurrentEvent;
        if (e == null || e.Type is not (NSEventType.LeftMouseDragged or NSEventType.LeftMouseDown))
            return false;
        var at = native.ConvertPointFromView(e.LocationInWindow, null);
        var items = paths
            .Where(p => File.Exists(p) || Directory.Exists(p))
            .Select((p, i) =>
            {
                var item = new NSDraggingItem(NSUrl.FromFilename(p));
                var icon = NSWorkspace.SharedWorkspace.IconForFile(p);
                icon.Size = new CGSize(IconSize, IconSize);
                // Fanned a little, so several files show as several.
                item.SetDraggingFrame(new CGRect(at.X - IconSize / 2 + i * 6, at.Y - IconSize / 2 - i * 6, IconSize, IconSize), icon);
                return item;
            })
            .ToArray();
        if (items.Length == 0)
            return false;
        native.BeginDraggingSession(items, e, this.source);
        return true;
    }

    /// <summary>What a drop may do with the files: copy or link them elsewhere, and nothing inside Notcho's own windows.</summary>
    sealed class Source : NSObject, INSDraggingSource
    {
        [Export("draggingSession:sourceOperationMaskForDraggingContext:")]
        public NSDragOperation SourceOperationMaskForDraggingContext(NSDraggingSession session, NSDraggingContext context)
            => context == NSDraggingContext.OutsideApplication ? NSDragOperation.Copy | NSDragOperation.Link | NSDragOperation.Generic : NSDragOperation.None;
    }
}
