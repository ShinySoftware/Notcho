using System.Runtime.InteropServices;
using CoreFoundation;
using CoreGraphics;
using Foundation;
using ObjCRuntime;

namespace Notcho.MacOS;

/// <summary>
/// Reading other apps' menu bars through Accessibility: the calls and the attribute names Menu Bar's hiding
/// (<see cref="MacMenuBar"/>) and its look (<see cref="MacMenuBarLook"/>) share. Every element copied is let go of by
/// whoever copied it; children are read while the array holding them is alive (<see cref="WithChildren{T}"/>).
/// </summary>
static class MacAx
{
    const string ApplicationServicesLib = "/System/Library/Frameworks/ApplicationServices.framework/ApplicationServices";
    const string CoreFoundationLib = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
    const int AXValueCGPointType = 1;
    const int AXValueCGSizeType = 2;
    /// <summary>How long an app gets to answer: one that's stuck is skipped rather than waited for.</summary>
    internal const float MessagingTimeout = 0.25f;
    /// <summary>The app that owns the system's status items, and macOS's overflow chevron among them.</summary>
    internal const string SystemItemsOwner = "com.apple.MenuBarAgent";

    [DllImport(ApplicationServicesLib)]
    [return: MarshalAs(UnmanagedType.I1)]
    internal static extern bool AXIsProcessTrusted();

    [DllImport(ApplicationServicesLib)]
    [return: MarshalAs(UnmanagedType.I1)]
    internal static extern bool AXIsProcessTrustedWithOptions(IntPtr options);

    [DllImport(ApplicationServicesLib)]
    internal static extern IntPtr AXUIElementCreateApplication(int pid);

    [DllImport(ApplicationServicesLib)]
    internal static extern int AXUIElementSetMessagingTimeout(IntPtr element, float seconds);

    [DllImport(ApplicationServicesLib)]
    internal static extern int AXUIElementCopyAttributeValue(IntPtr element, IntPtr attribute, out IntPtr value);

    [DllImport(ApplicationServicesLib)]
    internal static extern int AXUIElementCopyActionNames(IntPtr element, out IntPtr names);

    [DllImport(ApplicationServicesLib)]
    internal static extern int AXUIElementPerformAction(IntPtr element, IntPtr action);

    [DllImport(ApplicationServicesLib)]
    [return: MarshalAs(UnmanagedType.I1)]
    internal static extern bool AXValueGetValue(IntPtr value, int type, IntPtr result);

    [DllImport(ApplicationServicesLib)]
    internal static extern int AXUIElementSetAttributeValue(IntPtr element, IntPtr attribute, IntPtr value);

    [DllImport(ApplicationServicesLib)]
    internal static extern IntPtr AXValueCreate(int type, IntPtr value);

    [DllImport(CoreFoundationLib)]
    internal static extern void CFRelease(IntPtr value);

    [DllImport(CoreFoundationLib)]
    internal static extern nint CFArrayGetCount(IntPtr array);

    [DllImport(CoreFoundationLib)]
    internal static extern IntPtr CFArrayGetValueAtIndex(IntPtr array, nint index);

    [DllImport(CoreFoundationLib)]
    internal static extern nuint CFGetTypeID(IntPtr value);

    [DllImport(CoreFoundationLib)]
    internal static extern nuint CFStringGetTypeID();

    internal static readonly NSString ExtrasMenuBar = new("AXExtrasMenuBar");
    internal static readonly NSString MenuBarAttribute = new("AXMenuBar");
    internal static readonly NSString Children = new("AXChildren");
    internal static readonly NSString Position = new("AXPosition");
    internal static readonly NSString Size = new("AXSize");
    internal static readonly NSString Title = new("AXTitle");
    internal static readonly NSString Description = new("AXDescription");
    internal static readonly NSString Help = new("AXHelp");
    internal static readonly NSString Press = new("AXPress");

    /// <summary>Reads an app's element, given a moment to answer, and lets it go after.</summary>
    internal static T WithApp<T>(int pid, T fallback, Func<IntPtr, T> read)
    {
        var app = AXUIElementCreateApplication(pid);
        if (app == IntPtr.Zero)
            return fallback;
        try
        {
            AXUIElementSetMessagingTimeout(app, MessagingTimeout);
            return read(app);
        }
        finally
        {
            CFRelease(app);
        }
    }

    /// <summary>
    /// The frames of an app's menu bar's children (its menus, or with <paramref name="extras"/> its status items). With
    /// <paramref name="skipLabelled"/>, children that describe themselves are left out: among the system's items
    /// (<c>com.apple.MenuBarAgent</c>) that's only macOS's own "Show Hidden Menu Bar Items" chevron.
    /// </summary>
    internal static IReadOnlyList<CGRect> MenuBarFrames(int pid, bool extras, bool skipLabelled = false) => WithApp<IReadOnlyList<CGRect>>(pid, [], app =>
    {
        var bar = Copy(app, extras ? ExtrasMenuBar : MenuBarAttribute);
        if (bar == IntPtr.Zero)
            return [];
        try
        {
            return WithChildren(bar, children => children
                .Where(c => !skipLabelled || Text(c, Description) == null)
                .Select(FrameOf)
                .Where(f => f.Width > 0)
                .ToList());
        }
        finally
        {
            CFRelease(bar);
        }
    });

    internal static IntPtr Copy(IntPtr element, NSString attribute)
        => AXUIElementCopyAttributeValue(element, attribute.Handle, out var value) == 0 ? value : IntPtr.Zero;

    /// <summary>Reads an element's children while the array that holds them is still alive.</summary>
    internal static T WithChildren<T>(IntPtr element, Func<IReadOnlyList<IntPtr>, T> read)
    {
        var array = Copy(element, Children);
        if (array == IntPtr.Zero)
            return read([]);
        try
        {
            var count = CFArrayGetCount(array);
            return read(Enumerable.Range(0, (int)count).Select(i => CFArrayGetValueAtIndex(array, i)).ToList());
        }
        finally
        {
            CFRelease(array);
        }
    }

    internal static unsafe CGRect FrameOf(IntPtr element)
    {
        var point = CGPoint.Empty;
        var size = CGSize.Empty;
        var position = Copy(element, Position);
        if (position != IntPtr.Zero)
        {
            AXValueGetValue(position, AXValueCGPointType, (IntPtr)(&point));
            CFRelease(position);
        }
        var extent = Copy(element, Size);
        if (extent != IntPtr.Zero)
        {
            AXValueGetValue(extent, AXValueCGSizeType, (IntPtr)(&size));
            CFRelease(extent);
        }
        return new CGRect(point, size);
    }

    /// <summary>Moves an element (a window) to a point in Accessibility's coordinates: from the main display's top left, y down.</summary>
    internal static unsafe bool MoveTo(IntPtr element, CGPoint point)
    {
        var value = AXValueCreate(AXValueCGPointType, (IntPtr)(&point));
        if (value == IntPtr.Zero)
            return false;
        try
        {
            return AXUIElementSetAttributeValue(element, Position.Handle, value) == 0;
        }
        finally
        {
            CFRelease(value);
        }
    }

    /// <summary>Gives an element (a window) a size.</summary>
    internal static unsafe bool Resize(IntPtr element, CGSize size)
    {
        var value = AXValueCreate(AXValueCGSizeType, (IntPtr)(&size));
        if (value == IntPtr.Zero)
            return false;
        try
        {
            return AXUIElementSetAttributeValue(element, Size.Handle, value) == 0;
        }
        finally
        {
            CFRelease(value);
        }
    }

    internal static string? Text(IntPtr element, NSString attribute)
    {
        var value = Copy(element, attribute);
        if (value == IntPtr.Zero)
            return null;
        if (CFGetTypeID(value) != CFStringGetTypeID())
        {
            CFRelease(value);
            return null;
        }
        // Copied out rather than wrapped and disposed, as it may be one of the names above (see CanPress).
        var s = CFString.FromHandle(value);
        CFRelease(value);
        return String.IsNullOrWhiteSpace(s) ? null : s;
    }

    internal static bool CanPress(IntPtr element)
    {
        if (AXUIElementCopyActionNames(element, out var names) != 0 || names == IntPtr.Zero)
            return false;
        using var array = Runtime.GetNSObject<NSArray>(names, true);
        if (array == null)
            return false;
        for (nuint i = 0; i < array.Count; i++)
        {
            // Never disposed: macOS keeps one object for a short string, so this is Press itself, which would be empty from then on.
            var name = array.GetItem<NSString>(i);
            if (name?.ToString() == Press.ToString())
                return true;
        }
        return false;
    }

}
