using System.Runtime.InteropServices;
using AppKit;
using CoreGraphics;
using Foundation;
using Shiny;
using Notcho.Deck;
using Notcho.Platform;

namespace Notcho.MacOS;

/// <summary>
/// The Mac's own pointer and keyboard, driven by posting CoreGraphics events to the HID tap: what the
/// trackpad and keyboard themselves would have sent. Needs the Accessibility permission, which is tied to
/// the app's code signature (an ad-hoc dev build has to be allowed again each time).
/// </summary>
[Singleton]
sealed class MacRemoteInput : IRemoteInput
{
    const string ApplicationServicesLib = "/System/Library/Frameworks/ApplicationServices.framework/ApplicationServices";
    const string CoreGraphicsLib = "/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics";
    const string AccessibilitySettings = "x-apple.systempreferences:com.apple.preference.security?Privacy_Accessibility";
    /// <summary>How much text one keyboard event can carry.</summary>
    const int TextChunk = 20;

    readonly MacRemoteInputLocalized l;

    public MacRemoteInput(Notcho.MacOS.MacRemoteInputLocalized l) => this.l = l;

    [DllImport(ApplicationServicesLib)]
    [return: MarshalAs(UnmanagedType.I1)]
    static extern bool AXIsProcessTrusted();

    [DllImport(ApplicationServicesLib)]
    [return: MarshalAs(UnmanagedType.I1)]
    static extern bool AXIsProcessTrustedWithOptions(IntPtr options);

    [DllImport(CoreGraphicsLib)]
    static extern int CGGetActiveDisplayList(uint maxDisplays, [Out] uint[] displays, out uint count);

    [DllImport(CoreGraphicsLib)]
    static extern CGRect CGDisplayBounds(uint display);

    readonly CGEventSource source = new(CGEventSourceStateID.HidSystem);
    readonly bool[] held = new bool[2];
    // Scrolls arrive in fractions of a pixel; what's left over is kept for the next one.
    double wheelX;
    double wheelY;

    public bool IsAvailable => true;

    public bool IsTrusted => AXIsProcessTrusted();

    public string? TrustLocation => this.l.TrustLocation;

    public void RequestTrust()
    {
        // The system's own prompt (once per app), then its settings at the list Notcho has to be ticked in.
        using var key = new NSString("AXTrustedCheckOptionPrompt");
        using var options = NSDictionary.FromObjectAndKey(NSNumber.FromBoolean(true), key);
        AXIsProcessTrustedWithOptions(options.Handle);
        NSApplication.SharedApplication.BeginInvokeOnMainThread(() =>
        {
            var url = NSUrl.FromString(AccessibilitySettings);
            if (url != null)
                NSWorkspace.SharedWorkspace.OpenUrl(url);
        });
    }

    public void Move(double dx, double dy)
    {
        var from = Pointer();
        var to = KeepOnScreen(from, new CGPoint(from.X + dx, from.Y + dy));
        // With a button down, a move is a drag: what lets a window be dragged by its title.
        var type = this.held[0] ? CGEventType.LeftMouseDragged : this.held[1] ? CGEventType.RightMouseDragged : CGEventType.MouseMoved;
        var button = !this.held[0] && this.held[1] ? CGMouseButton.Right : CGMouseButton.Left;
        using var move = new CGEvent(this.source, type, to, button);
        move.SetValueField(CGEventField.MouseEventDeltaX, (long)Math.Round(to.X - from.X));
        move.SetValueField(CGEventField.MouseEventDeltaY, (long)Math.Round(to.Y - from.Y));
        CGEvent.Post(move, CGEventTapLocation.HID);
    }

    public void Button(int which, bool down, int clicks)
    {
        var right = which == 1;
        var type = right
            ? down ? CGEventType.RightMouseDown : CGEventType.RightMouseUp
            : down ? CGEventType.LeftMouseDown : CGEventType.LeftMouseUp;
        using var click = new CGEvent(this.source, type, Pointer(), right ? CGMouseButton.Right : CGMouseButton.Left);
        // Without the count, a double-click arrives as two single clicks.
        click.SetValueField(CGEventField.MouseEventClickState, (long)Math.Max(1, clicks));
        CGEvent.Post(click, CGEventTapLocation.HID);
        this.held[right ? 1 : 0] = down;
    }

    public void Wheel(double dx, double dy)
    {
        // CoreGraphics counts up as positive (the content moves down); the phone sends the way the page moves.
        this.wheelX -= dx;
        this.wheelY -= dy;
        var x = (int)Math.Truncate(this.wheelX);
        var y = (int)Math.Truncate(this.wheelY);
        if (x == 0 && y == 0)
            return;
        this.wheelX -= x;
        this.wheelY -= y;
        using var scroll = new CGEvent(this.source, CGScrollEventUnit.Pixel, y, x);
        CGEvent.Post(scroll, CGEventTapLocation.HID);
    }

    public void Key(InputKey key, IReadOnlyList<string> modifiers)
    {
        // The modifier keys go down first and come up last, as fingers would, and every event carries the
        // flags held at that moment: some apps read one, some the other.
        var flags = (CGEventFlags)0;
        foreach (var modifier in modifiers)
        {
            flags |= Flag(modifier);
            this.PostKey(InputKeys.Modifier(modifier).Mac, true, flags);
        }
        this.PostKey(key.Mac, true, flags);
        this.PostKey(key.Mac, false, flags);
        foreach (var modifier in modifiers.Reverse())
        {
            flags &= ~Flag(modifier);
            this.PostKey(InputKeys.Modifier(modifier).Mac, false, flags);
        }
    }

    public void Text(string text)
    {
        // A line break is Return, which a Unicode string doesn't press in every app.
        var lines = text.Replace("\r\n", "\n").Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            if (i > 0)
                this.Key(InputKeys.Find("Enter")!, []);
            foreach (var chunk in Chunks(lines[i]))
            {
                using var down = new CGEvent(this.source, (ushort)0, true);
                down.SetUnicodeString(chunk);
                CGEvent.Post(down, CGEventTapLocation.HID);
                using var up = new CGEvent(this.source, (ushort)0, false);
                up.SetUnicodeString(chunk);
                CGEvent.Post(up, CGEventTapLocation.HID);
            }
        }
    }

    void PostKey(ushort code, bool down, CGEventFlags flags)
    {
        using var key = new CGEvent(this.source, code, down);
        key.Flags = flags;
        CGEvent.Post(key, CGEventTapLocation.HID);
    }

    static CGEventFlags Flag(string modifier) => modifier switch
    {
        InputModifiers.Shift => CGEventFlags.Shift,
        InputModifiers.Control => CGEventFlags.Control,
        InputModifiers.Alt => CGEventFlags.Alternate,
        _ => CGEventFlags.Command
    };

    /// <summary>Text in pieces a keyboard event can carry, never splitting a character made of two halves.</summary>
    static IEnumerable<string> Chunks(string text)
    {
        var start = 0;
        while (start < text.Length)
        {
            var length = Math.Min(TextChunk, text.Length - start);
            if (length < text.Length - start && Char.IsHighSurrogate(text[start + length - 1]))
                length--;
            yield return text.Substring(start, length);
            start += length;
        }
    }

    /// <summary>Where the pointer is, in global display points with the origin at the top left.</summary>
    static CGPoint Pointer()
    {
        using var now = new CGEvent((CGEventSource?)null);
        return now.Location;
    }

    /// <summary>
    /// The point, if it's on a display; otherwise kept inside the display the pointer is on, so a flick off
    /// the edge of the screen stops at the edge instead of losing the pointer in a gap between displays.
    /// </summary>
    static CGPoint KeepOnScreen(CGPoint from, CGPoint to)
    {
        var displays = Displays();
        if (displays.Count == 0 || displays.Any(d => d.Contains(to)))
            return to;
        var home = displays.FirstOrDefault(d => d.Contains(from), displays[0]);
        return new CGPoint(
            Math.Clamp(to.X, home.Left, home.Right - 1),
            Math.Clamp(to.Y, home.Top, home.Bottom - 1));
    }

    static List<CGRect> Displays()
    {
        var ids = new uint[16];
        if (CGGetActiveDisplayList((uint)ids.Length, ids, out var count) != 0)
            return [];
        return ids.Take((int)count).Select(CGDisplayBounds).ToList();
    }
}
