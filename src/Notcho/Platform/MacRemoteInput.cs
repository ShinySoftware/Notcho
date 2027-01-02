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

    [DllImport(CoreGraphicsLib)]
    static extern void CGEventSetType(IntPtr @event, CGEventType type);

    /// <summary>What's in every event Notcho posts (<c>kCGEventSourceUserData</c>), so its own taps can tell them from a person's.</summary>
    public const long PostedMark = 0x4E6F7463686F; // "Notcho"

    readonly CGEventSource source = new(CGEventSourceStateID.HidSystem);
    /// <summary>The buttons held: left, right, middle, back, forward.</summary>
    readonly bool[] held = new bool[5];
    /// <summary>The modifier keys held down on their own (<see cref="Press"/>), whose flags go on every event after.</summary>
    readonly HashSet<string> heldModifiers = [];
    /// <summary>The keys down, so a second down is the key repeating.</summary>
    readonly HashSet<ushort> heldKeys = [];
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

    /// <summary>Where the pointer is now, in the desktop's points: what <see cref="MoveTo"/> takes.</summary>
    public Point? PointerAt
    {
        get
        {
            var at = Pointer();
            return new Point(at.X, at.Y);
        }
    }

    public void Move(double dx, double dy)
    {
        var from = Pointer();
        this.PostMove(from, KeepOnScreen(from, new CGPoint(from.X + dx, from.Y + dy)));
    }

    public void MoveTo(double x, double y)
    {
        var from = Pointer();
        this.PostMove(from, KeepOnScreen(from, new CGPoint(x, y)));
    }

    void PostMove(CGPoint from, CGPoint to)
    {
        // With a button down, a move is a drag: what lets a window be dragged by its title.
        var which = Array.IndexOf(this.held, true);
        var type = which switch
        {
            0 => CGEventType.LeftMouseDragged,
            1 => CGEventType.RightMouseDragged,
            > 1 => CGEventType.OtherMouseDragged,
            _ => CGEventType.MouseMoved
        };
        using var move = new CGEvent(this.source, type, to, ButtonOf(Math.Max(0, which)));
        if (which > 1)
            move.SetValueField(CGEventField.MouseEventButtonNumber, which);
        move.SetValueField(CGEventField.MouseEventDeltaX, (long)Math.Round(to.X - from.X));
        move.SetValueField(CGEventField.MouseEventDeltaY, (long)Math.Round(to.Y - from.Y));
        this.Post(move);
    }

    public void Button(int which, bool down, int clicks)
    {
        if (which is < 0 or > 4)
            return;
        var type = which switch
        {
            0 => down ? CGEventType.LeftMouseDown : CGEventType.LeftMouseUp,
            1 => down ? CGEventType.RightMouseDown : CGEventType.RightMouseUp,
            _ => down ? CGEventType.OtherMouseDown : CGEventType.OtherMouseUp
        };
        using var click = new CGEvent(this.source, type, Pointer(), ButtonOf(which));
        // The middle, back and forward buttons are "other" buttons 2, 3 and 4.
        if (which > 1)
            click.SetValueField(CGEventField.MouseEventButtonNumber, which);
        // Without the count, a double-click arrives as two single clicks.
        click.SetValueField(CGEventField.MouseEventClickState, (long)Math.Max(1, clicks));
        this.Post(click);
        this.held[which] = down;
    }

    static CGMouseButton ButtonOf(int which) => which switch
    {
        0 => CGMouseButton.Left,
        1 => CGMouseButton.Right,
        _ => CGMouseButton.Center
    };

    public void Press(InputKey key, bool down)
    {
        if (!key.OnMac)
            return;
        var modifier = InputKeys.ModifierOf(key.Code);
        if (modifier != null)
        {
            // A modifier's own event says it changed the flags, with the flags as they are after it.
            if (down)
                this.heldModifiers.Add(key.Code);
            else
                this.heldModifiers.Remove(key.Code);
            using var change = new CGEvent(this.source, key.Mac, down);
            CGEventSetType(change.Handle, CGEventType.FlagsChanged);
            this.Post(change);
            return;
        }

        using var press = new CGEvent(this.source, key.Mac, down);
        if (down && !this.heldKeys.Add(key.Mac))
            press.SetValueField(CGEventField.KeyboardEventAutorepeat, 1);
        if (!down)
            this.heldKeys.Remove(key.Mac);
        this.Post(press);
    }

    public void Scroll(double dx, double dy, bool lines)
    {
        if (!lines)
        {
            this.Wheel(dx, dy);
            return;
        }
        // A mouse wheel's notches as lines, which apps scroll by their own amount, as they would for the wheel itself.
        using var scroll = new CGEvent(this.source, CGScrollEventUnit.Line, -(int)Math.Round(dy), -(int)Math.Round(dx));
        this.Post(scroll);
    }

    /// <summary>
    /// Posts an event with the modifiers held on their own in its flags, and Notcho's mark, so its own taps (the KVM's
    /// watch for the person's own hands) pass it over.
    /// </summary>
    void Post(CGEvent posted)
    {
        if (this.heldModifiers.Count > 0)
            posted.Flags |= this.HeldFlags();
        posted.SetValueField(CGEventField.EventSourceUserData, PostedMark);
        CGEvent.Post(posted, CGEventTapLocation.HID);
    }

    CGEventFlags HeldFlags()
    {
        var flags = (CGEventFlags)0;
        foreach (var code in this.heldModifiers)
            flags |= Flag(InputKeys.ModifierOf(code)!);
        return flags;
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
        this.Post(scroll);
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
