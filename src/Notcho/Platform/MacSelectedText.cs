using System.Runtime.InteropServices;
using Foundation;
using Notcho.Platform;
using ObjCRuntime;

namespace Notcho.MacOS;

/// <summary>
/// The text picked in the app in front: its focused control's <c>AXSelectedText</c>, read through Accessibility, never by
/// copying it. A secure text field is never read (its role says so), and nothing is read while Secure Keyboard Entry is on.
/// </summary>
[Singleton]
sealed class MacSelectedText : ISelectedText
{
    const string ApplicationServicesLib = "/System/Library/Frameworks/ApplicationServices.framework/ApplicationServices";
    const string CoreFoundationLib = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";

    static readonly NSString Focused = new("AXFocusedUIElement");
    static readonly NSString Selected = new("AXSelectedText");
    static readonly NSString Subrole = new("AXSubrole");

    public bool IsSupported => true;

    public bool IsTrusted => AXIsProcessTrusted();

    public Task<string?> ReadAsync(CancellationToken cancellationToken) => Task.FromResult(this.Read());

    string? Read()
    {
        if (!AXIsProcessTrusted() || IsSecureEventInputEnabled())
            return null;
        var system = AXUIElementCreateSystemWide();
        try
        {
            if (AXUIElementCopyAttributeValue(system, Focused.Handle, out var element) != 0 || element == IntPtr.Zero)
                return null;
            try
            {
                var secure = Text(element, Subrole) == "AXSecureTextField";
                var text = secure ? null : Text(element, Selected);
                return string.IsNullOrEmpty(text) ? null : text;
            }
            finally
            {
                CFRelease(element);
            }
        }
        finally
        {
            CFRelease(system);
        }
    }

    static string? Text(IntPtr element, NSString attribute)
    {
        if (AXUIElementCopyAttributeValue(element, attribute.Handle, out var value) != 0 || value == IntPtr.Zero)
            return null;
        using var text = Runtime.GetNSObject<NSObject>(value, owns: true);
        return (text as NSString)?.ToString();
    }

    [DllImport(ApplicationServicesLib)]
    [return: MarshalAs(UnmanagedType.I1)]
    static extern bool AXIsProcessTrusted();

    [DllImport(ApplicationServicesLib)]
    static extern IntPtr AXUIElementCreateSystemWide();

    [DllImport(ApplicationServicesLib)]
    static extern int AXUIElementCopyAttributeValue(IntPtr element, IntPtr attribute, out IntPtr value);

    [DllImport("/System/Library/Frameworks/Carbon.framework/Carbon")]
    [return: MarshalAs(UnmanagedType.I1)]
    static extern bool IsSecureEventInputEnabled();

    [DllImport(CoreFoundationLib)]
    static extern void CFRelease(IntPtr value);
}
