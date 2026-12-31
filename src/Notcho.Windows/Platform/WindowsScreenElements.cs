using System.Diagnostics;
using System.Runtime.InteropServices;
using Notcho.Platform;

namespace Notcho.Windows;

/// <summary>
/// The controls of the window in front on Windows, read through UI Automation, so the Assistant names what it points at
/// by what it is. One cross-process request gathers every control the window shows (the control view, nothing
/// offscreen) with the few properties wanted, cached, so a busy app is asked once rather than once a property; it runs
/// on a thread of its own in the multithreaded apartment, and an app that doesn't answer within <see cref="Budget"/> gives
/// none. A password field gives only its role. Windows asks no permission for this.
/// </summary>
/// <remarks>
/// UI Automation's interfaces are called through their tables of methods with function pointers (the slots are
/// UIAutomationClient.h's), so NativeAOT needs neither the runtime's COM nor a wrapper for interfaces of fifty methods
/// of which four are used. Rectangles come in physical pixels, read per-monitor DPI aware, and are turned into the
/// desktop's points as <see cref="WindowsScreenFeed"/> measures them.
/// </remarks>
[Singleton]
sealed unsafe partial class WindowsScreenElements : IScreenElements
{
    /// <summary>How long an app has to answer before it's given up on.</summary>
    static readonly TimeSpan Budget = TimeSpan.FromSeconds(1.5);

    static readonly Guid AutomationClass = new("ff48dba4-60ef-4201-aa87-54103eef594e");
    static readonly Guid AutomationInterface = new("30cbe57d-d9d0-452a-ab13-7ac5ac4825ee");

    // Property ids (UIAutomationClient.h).
    const int BoundingRectangle = 30001;
    const int ControlType = 30003;
    const int Name = 30005;
    const int IsEnabled = 30010;
    const int HelpText = 30013;
    const int IsPassword = 30019;
    const int IsOffscreen = 30022;
    const int ValueValue = 30045;
    const int ToggleState = 30086;

    const int CheckBox = 50002;
    const int TreeScopeDescendants = 4;
    const int ElementModeNone = 0;

    /// <summary>Controls someone uses, by their control type, in the words the Mac's roles are put in.</summary>
    static readonly Dictionary<int, string> Usable = new()
    {
        [50000] = "button", [50002] = "checkbox", [50003] = "combo box", [50004] = "text field", [50005] = "link",
        [50007] = "list item", [50011] = "menu item", [50013] = "radio button", [50015] = "slider",
        [50016] = "incrementor", [50019] = "tab", [50024] = "tree item", [50031] = "menu button",
        [50010] = "menu bar", [50029] = "row"
    };

    /// <summary>What says something without being used: text, a picture, a heading.</summary>
    static readonly Dictionary<int, string> Telling = new()
    {
        [50020] = "static text", [50006] = "image", [50034] = "heading", [50035] = "cell", [50030] = "document"
    };

    public bool IsTrusted => true;

    public void RequestTrust()
    {
    }

    public IReadOnlyList<ScreenElement> Read(int processId, int most)
    {
        if (most <= 0)
            return [];
        IReadOnlyList<ScreenElement> found = [];
        var thread = new Thread(() =>
        {
            try
            {
                found = ReadNow(processId, most);
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Screen elements: {ex}");
            }
        })
        {
            IsBackground = true,
            Name = "Notcho screen elements"
        };
        thread.SetApartmentState(ApartmentState.MTA);
        thread.Start();
        // An app that hangs keeps the thread until it answers; the Assistant goes by the picture meanwhile.
        return thread.Join(Budget) ? found : [];
    }

    static IReadOnlyList<ScreenElement> ReadNow(int processId, int most)
    {
        var window = WindowOf(processId);
        if (window == IntPtr.Zero)
            return [];
        ComInterop.JoinMultithreadedApartment();
        var previous = WindowsScreenFeed.SetThreadDpiAwarenessContext(WindowsScreenFeed.PerMonitorAwareV2);
        var monitors = WindowsScreenFeed.Monitors();
        var automation = IntPtr.Zero;
        var root = IntPtr.Zero;
        var request = IntPtr.Zero;
        var condition = IntPtr.Zero;
        var array = IntPtr.Zero;
        try
        {
            var classId = AutomationClass;
            var interfaceId = AutomationInterface;
            Marshal.ThrowExceptionForHR(CoCreateInstance(&classId, IntPtr.Zero, ComInterop.ClsCtxAll, &interfaceId, &automation));
            Check(Call<IntPtr, IntPtr>(automation, 6, window, &root));
            Check(Call<IntPtr>(automation, 20, &request));
            foreach (var property in new[] { BoundingRectangle, ControlType, Name, IsEnabled, HelpText, IsPassword, ValueValue, ToggleState })
                Check(CallInt(request, 3, property));
            Check(CallInt(request, 11, ElementModeNone));
            condition = Visible(automation);
            Check(((delegate* unmanaged[Stdcall]<IntPtr, int, IntPtr, IntPtr, IntPtr*, int>)Slot(root, 8))(root, TreeScopeDescendants, condition, request, &array));
            return Gather(array, most, monitors);
        }
        finally
        {
            foreach (var held in new[] { array, condition, request, root, automation }.Where(h => h != IntPtr.Zero))
                Marshal.Release(held);
            WindowsScreenFeed.SetThreadDpiAwarenessContext(previous);
        }
    }

    /// <summary>The control view's condition, and nothing offscreen: what a person can see of the window.</summary>
    static IntPtr Visible(IntPtr automation)
    {
        var control = IntPtr.Zero;
        var onscreen = IntPtr.Zero;
        var both = IntPtr.Zero;
        try
        {
            Check(Call<IntPtr>(automation, 18, &control));
            var no = new ComInterop.Variant { Type = 11, Bool = 0 };
            Check(((delegate* unmanaged[Stdcall]<IntPtr, int, ComInterop.Variant, IntPtr*, int>)Slot(automation, 23))(automation, IsOffscreen, no, &onscreen));
            Check(((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr, IntPtr*, int>)Slot(automation, 25))(automation, control, onscreen, &both));
            return both;
        }
        finally
        {
            if (control != IntPtr.Zero)
                Marshal.Release(control);
            if (onscreen != IntPtr.Zero)
                Marshal.Release(onscreen);
        }
    }

    static List<ScreenElement> Gather(IntPtr array, int most, List<WindowsScreenFeed.Monitor> monitors)
    {
        var found = new List<ScreenElement>();
        var length = 0;
        if (array == IntPtr.Zero || Call<int>(array, 3, &length) < 0)
            return found;
        var index = 0;
        while (index < length && found.Count < most)
        {
            var element = IntPtr.Zero;
            if (((delegate* unmanaged[Stdcall]<IntPtr, int, IntPtr*, int>)Slot(array, 4))(array, index, &element) >= 0 && element != IntPtr.Zero)
            {
                try
                {
                    var kept = Keep(element, found.Count + 1, monitors);
                    if (kept != null)
                        found.Add(kept);
                }
                finally
                {
                    Marshal.Release(element);
                }
            }
            index++;
        }
        return found;
    }

    /// <summary>One control, or null when it's neither used nor says anything, or too small to point at.</summary>
    static ScreenElement? Keep(IntPtr element, int number, List<WindowsScreenFeed.Monitor> monitors)
    {
        var type = Cached(element, ControlType) is int t ? t : 0;
        var secure = Cached(element, IsPassword) is true;
        var usable = Usable.TryGetValue(type, out var role);
        if (!usable && !Telling.TryGetValue(type, out role))
            return null;
        var frame = Frame(element, monitors);
        if (frame is not { Width: >= 2, Height: >= 2 } box)
            return null;
        var label = Text(Cached(element, Name)) ?? Text(Cached(element, HelpText));
        // A control without a toggle is cached as an indeterminate one, so only a checkbox's state is read.
        var value = secure ? null : Text(Cached(element, ValueValue)) ?? (type == CheckBox ? Toggle(Cached(element, ToggleState)) : null);
        if (!usable && label == null)
            return null;
        return new ScreenElement(
            $"e{number}",
            secure ? "secure text field" : role!,
            secure ? null : label,
            value,
            box,
            secure,
            Cached(element, IsEnabled) is not false);
    }

    /// <summary>Its cached bounding rectangle, in the desktop's points; null when it has none.</summary>
    static CaptureRect? Frame(IntPtr element, List<WindowsScreenFeed.Monitor> monitors)
    {
        WindowsScreenFeed.Rect rect;
        if (((delegate* unmanaged[Stdcall]<IntPtr, WindowsScreenFeed.Rect*, int>)Slot(element, CachedBoundingRectangle))(element, &rect) < 0)
            return null;
        if (rect.Right <= rect.Left || rect.Bottom <= rect.Top)
            return null;
        var from = WindowsScreenFeed.ToDesktop(monitors, rect.Left, rect.Top);
        var to = WindowsScreenFeed.ToDesktop(monitors, rect.Right - 1, rect.Bottom - 1);
        return new CaptureRect(from.X, from.Y, to.X - from.X, to.Y - from.Y);
    }

    /// <summary>
    /// IUIAutomationElement's get_CachedBoundingRectangle: after IUnknown's three, seventeen methods, the 32 current
    /// properties and 23 of the cached ones.
    /// </summary>
    const int CachedBoundingRectangle = 3 + 17 + 32 + 23;

    /// <summary>A cached property as .NET sees it: a string, a number or a bool; null for anything else.</summary>
    static object? Cached(IntPtr element, int property)
    {
        var value = default(ComInterop.Variant);
        if (((delegate* unmanaged[Stdcall]<IntPtr, int, ComInterop.Variant*, int>)Slot(element, 12))(element, property, &value) < 0)
            return null;
        try
        {
            return value.Value;
        }
        finally
        {
            ComInterop.VariantClear(ref value);
        }
    }

    static string? Text(object? value) => value is string text && !String.IsNullOrWhiteSpace(text) ? text.Trim() : null;

    /// <summary>A toggle's state in words, as a checkbox's value; null when it isn't one.</summary>
    static string? Toggle(object? value) => value switch
    {
        0 => "off",
        1 => "on",
        2 => "mixed",
        _ => null
    };

    /// <summary>The process's frontmost ordinary window, down the z-order.</summary>
    static IntPtr WindowOf(int processId)
    {
        var next = WindowsScreenFeed.GetTopWindow(IntPtr.Zero);
        while (next != IntPtr.Zero)
        {
            WindowsScreenFeed.GetWindowThreadProcessId(next, out var process);
            if (process == (uint)processId && WindowsScreenFeed.IsOrdinary(next))
                return next;
            next = WindowsScreenFeed.GetWindow(next, WindowsScreenFeed.NextWindow);
        }
        return IntPtr.Zero;
    }

    // ---------------------------------------------------------------------------------------------
    // Calling through a COM object's table
    // ---------------------------------------------------------------------------------------------

    static IntPtr Slot(IntPtr instance, int slot) => (*(IntPtr**)instance)[slot];

    static int Call<T>(IntPtr instance, int slot, T* result) where T : unmanaged
        => ((delegate* unmanaged[Stdcall]<IntPtr, T*, int>)Slot(instance, slot))(instance, result);

    static int Call<TArgument, T>(IntPtr instance, int slot, TArgument argument, T* result) where TArgument : unmanaged where T : unmanaged
        => ((delegate* unmanaged[Stdcall]<IntPtr, TArgument, T*, int>)Slot(instance, slot))(instance, argument, result);

    static int CallInt(IntPtr instance, int slot, int argument)
        => ((delegate* unmanaged[Stdcall]<IntPtr, int, int>)Slot(instance, slot))(instance, argument);

    static void Check(int result) => Marshal.ThrowExceptionForHR(result);

    [LibraryImport("ole32.dll")]
    private static partial int CoCreateInstance(Guid* classId, IntPtr outer, int context, Guid* interfaceId, IntPtr* instance);
}
