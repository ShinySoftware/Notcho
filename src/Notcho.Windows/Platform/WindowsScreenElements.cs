using System.Diagnostics;
using System.Runtime.InteropServices;
using Notcho.Platform;

namespace Notcho.Windows;

/// <summary>
/// The controls of the window in front on Windows, read through UI Automation, so the Assistant names what it points at
/// by what it is, and used through it (<see cref="Act"/>): each control's own patterns (Invoke, Toggle, Value,
/// SelectionItem, ExpandCollapse, Scroll, ScrollItem, RangeValue, and the legacy default action), never the mouse or
/// the keyboard. One cross-process request gathers every control the window shows (the control view, nothing offscreen)
/// with the few properties wanted, cached, so a busy app is asked once rather than once a property; it runs on a thread
/// of its own in the multithreaded apartment, and an app that doesn't answer within <see cref="Budget"/> gives none. A
/// password field gives only its role, and is never typed into. Windows asks no permission for this.
/// </summary>
/// <remarks>
/// UI Automation's interfaces are called through their tables of methods with function pointers (the slots are
/// UIAutomationClient.h's), so NativeAOT needs neither the runtime's COM nor a wrapper for interfaces of fifty methods
/// of which four are used. Rectangles come in physical pixels, read per-monitor DPI aware, and are turned into the
/// desktop's points as <see cref="WindowsScreenFeed"/> measures them. The last read's elements, its window's element and
/// the automation object are held (full elements, not only their cache, so their patterns can be asked for) until the next
/// read, so a step names one by its id; UI Automation's objects are free-threaded, so a step runs on a thread of its own.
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
    const int ElementModeFull = 1;

    // Control patterns (UIAutomationClient.h) and their interfaces.
    const int InvokePattern = 10000;
    const int ValuePattern = 10002;
    const int RangeValuePattern = 10003;
    const int ScrollPattern = 10004;
    const int ExpandCollapsePattern = 10005;
    const int SelectionItemPattern = 10010;
    const int TogglePattern = 10015;
    const int ScrollItemPattern = 10017;
    const int LegacyPattern = 10018;
    static readonly Guid InvokeInterface = new("fb377fbe-8ea6-46d5-9c73-6499642d3059");
    static readonly Guid ValueInterface = new("a94cd8b1-0844-4cd6-9d2d-640537ab39e9");
    static readonly Guid RangeValueInterface = new("59213f4f-7346-49e5-b120-80555987a148");
    static readonly Guid ScrollInterface = new("88f4d42a-e881-459d-a77c-73bbbb7e02dc");
    static readonly Guid ExpandCollapseInterface = new("619be086-1f4e-4ee4-bafa-210128738730");
    static readonly Guid SelectionItemInterface = new("a8efa66a-0fda-421a-9194-38021f3578ea");
    static readonly Guid ToggleInterface = new("94cf8058-9b8d-4ab9-8bfd-4cd0a33c8c70");
    static readonly Guid ScrollItemInterface = new("b488300f-d015-4f19-9c29-bb595e3645ef");
    static readonly Guid LegacyInterface = new("828055ad-355b-4435-86d5-3b51c14a9b1b");

    /// <summary>How long a step has: pressing may open a dialog before the app answers.</summary>
    static readonly TimeSpan ActBudget = TimeSpan.FromSeconds(3);

    readonly Lock gate = new();
    Held? held;

    /// <summary>A read's objects, held for the steps after it: its elements by id, its window's element and the automation object.</summary>
    sealed record Held(Dictionary<string, IntPtr> Elements, IntPtr Root, IntPtr Automation)
    {
        public void Release()
        {
            foreach (var element in this.Elements.Values.Where(e => e != IntPtr.Zero))
                Marshal.Release(element);
            if (this.Root != IntPtr.Zero)
                Marshal.Release(this.Root);
            if (this.Automation != IntPtr.Zero)
                Marshal.Release(this.Automation);
        }
    }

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
                var (read, kept) = ReadNow(processId, most);
                found = read;
                this.Keep(kept);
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

    /// <summary>Holds a read's objects for the steps after it, letting go of the last read's.</summary>
    void Keep(Held? kept)
    {
        Held? old;
        lock (this.gate)
        {
            old = this.held;
            this.held = kept;
        }
        old?.Release();
    }

    static (IReadOnlyList<ScreenElement> Found, Held? Kept) ReadNow(int processId, int most)
    {
        var window = WindowOf(processId);
        if (window == IntPtr.Zero)
            return ([], null);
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
            Check(CallInt(request, 11, ElementModeFull));
            condition = Visible(automation);
            Check(((delegate* unmanaged[Stdcall]<IntPtr, int, IntPtr, IntPtr, IntPtr*, int>)Slot(root, 8))(root, TreeScopeDescendants, condition, request, &array));
            var handles = new Dictionary<string, IntPtr>(StringComparer.OrdinalIgnoreCase);
            var found = Gather(array, most, monitors, handles);
            var kept = new Held(handles, root, automation);
            // Held now: not let go of below.
            root = IntPtr.Zero;
            automation = IntPtr.Zero;
            return (found, kept);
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

    static List<ScreenElement> Gather(IntPtr array, int most, List<WindowsScreenFeed.Monitor> monitors, Dictionary<string, IntPtr> handles)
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
                var kept = Keep(element, found.Count + 1, monitors);
                if (kept != null)
                {
                    // Held for the steps after this read.
                    found.Add(kept);
                    handles[kept.Id] = element;
                }
                else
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

    // ---------------------------------------------------------------------------------------------
    // Acting
    // ---------------------------------------------------------------------------------------------

    public bool CanAct => true;

    // ---------------------------------------------------------------------------------------------
    // The keyboard's focus, and what's under a point (for the Assistant's Drive)
    // ---------------------------------------------------------------------------------------------

    const int ProcessIdProperty = 30002;

    public bool CanTellFocus => true;

    /// <summary>
    /// The control with the keyboard, from UI Automation's focused element (IUIAutomation::GetFocusedElement, slot 8), its
    /// properties read current (IUIAutomationElement::GetCurrentPropertyValue, slot 10); a password field by its
    /// IsPassword. On a thread of its own in the multithreaded apartment, given <see cref="Budget"/>.
    /// </summary>
    public ScreenFocus? Focused()
    {
        ScreenFocus? found = null;
        var thread = new Thread(() =>
        {
            try
            {
                found = FocusedNow();
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Screen focus: {ex}");
            }
        })
        {
            IsBackground = true,
            Name = "Notcho screen focus"
        };
        thread.SetApartmentState(ApartmentState.MTA);
        thread.Start();
        return thread.Join(Budget) ? found : null;
    }

    static ScreenFocus? FocusedNow()
    {
        ComInterop.JoinMultithreadedApartment();
        var automation = IntPtr.Zero;
        var element = IntPtr.Zero;
        try
        {
            var classId = AutomationClass;
            var interfaceId = AutomationInterface;
            Marshal.ThrowExceptionForHR(CoCreateInstance(&classId, IntPtr.Zero, ComInterop.ClsCtxAll, &interfaceId, &automation));
            if (Call<IntPtr>(automation, 8, &element) < 0 || element == IntPtr.Zero)
                return null;
            if (Current(element, ProcessIdProperty) is not int pid)
                return null;
            var type = Current(element, ControlType) is int t ? t : 0;
            var secure = Current(element, IsPassword) is true;
            var role = secure ? "secure text field" : Usable.GetValueOrDefault(type) ?? Telling.GetValueOrDefault(type);
            var label = secure ? null : Text(Current(element, Name));
            return new ScreenFocus(WindowsScreenFeed.AppName(pid), pid, role, label, secure);
        }
        finally
        {
            if (element != IntPtr.Zero)
                Marshal.Release(element);
            if (automation != IntPtr.Zero)
                Marshal.Release(automation);
        }
    }

    /// <summary>
    /// The app of the top-level window at a point of the desktop: <c>WindowFromPoint</c> on the point in pixels (passing
    /// through Notcho's click-through overlays, as a click would), then its root window's process.
    /// </summary>
    public (string App, int ProcessId)? AppAt(DrawPoint at)
    {
        var previous = WindowsScreenFeed.SetThreadDpiAwarenessContext(WindowsScreenFeed.PerMonitorAwareV2);
        try
        {
            var monitor = WindowsScreenFeed.Monitors().FirstOrDefault(m => at.X >= m.Display.Frame.X && at.X < m.Display.Frame.Right && at.Y >= m.Display.Frame.Y && at.Y < m.Display.Frame.Bottom);
            var scale = monitor?.Display.Scale ?? 1;
            var window = WindowFromPoint(new PointInt((int)Math.Round(at.X * scale), (int)Math.Round(at.Y * scale)));
            if (window == IntPtr.Zero)
                return null;
            var root = GetAncestor(window, RootAncestor);
            WindowsScreenFeed.GetWindowThreadProcessId(root == IntPtr.Zero ? window : root, out var process);
            return process == 0 ? null : (WindowsScreenFeed.AppName((int)process), (int)process);
        }
        finally
        {
            WindowsScreenFeed.SetThreadDpiAwarenessContext(previous);
        }
    }

    const uint RootAncestor = 2;

    [LibraryImport("user32.dll")]
    private static partial IntPtr WindowFromPoint(PointInt point);

    /// <summary>A POINT, by value.</summary>
    [StructLayout(LayoutKind.Sequential)]
    readonly record struct PointInt(int X, int Y);

    [LibraryImport("user32.dll")]
    private static partial IntPtr GetAncestor(IntPtr window, uint flags);

    public string? Act(string? id, ScreenAction action)
    {
        string? problem = "The app didn't answer in time.";
        var thread = new Thread(() =>
        {
            try
            {
                ComInterop.JoinMultithreadedApartment();
                lock (this.gate)
                    problem = this.held is { } held ? ActNow(held, id, action) : "Look at the screen first.";
            }
            catch (Exception ex)
            {
                problem = $"it couldn't be done ({ex.GetType().Name}).";
            }
        })
        {
            IsBackground = true,
            Name = "Notcho screen step"
        };
        thread.SetApartmentState(ApartmentState.MTA);
        thread.Start();
        return thread.Join(ActBudget) ? problem : "The app didn't answer in time.";
    }

    static string? ActNow(Held held, string? id, ScreenAction action)
    {
        if (id == null)
            return action.Kind == ScreenActionKind.Scroll ? ScrollInside(held, action) : "Name a control by its id.";
        if (!held.Elements.TryGetValue(id, out var element))
            return $"there's no {id} in the latest look.";
        return action.Kind switch
        {
            ScreenActionKind.Press => Press(element, id),
            ScreenActionKind.Focus => Call(element, 3) >= 0 ? null : $"{id} can't take the focus.",
            ScreenActionKind.SetText => SetText(element, id, action.Text ?? ""),
            ScreenActionKind.Pick => Pick(held, element, id, action.Text ?? ""),
            ScreenActionKind.Scroll => ScrollFrom(held, element, action),
            ScreenActionKind.Reveal => WithPattern(element, ScrollItemPattern, ScrollItemInterface, p => Call(p, 3)) ? null : $"{id} can't be scrolled into view.",
            ScreenActionKind.Increase => Step(element, id, action.Amount),
            ScreenActionKind.Decrease => Step(element, id, -action.Amount),
            ScreenActionKind.ShowMenu => "Windows opens a control's menu only with the mouse or the keyboard, which the Assistant doesn't use.",
            _ => "That can't be done."
        };
    }

    /// <summary>What a click does: invoked, toggled, selected, expanded or collapsed, or its default action, whichever it has.</summary>
    static string? Press(IntPtr element, string id)
    {
        if (WithPattern(element, InvokePattern, InvokeInterface, p => Call(p, 3))
            || WithPattern(element, TogglePattern, ToggleInterface, p => Call(p, 3))
            || WithPattern(element, SelectionItemPattern, SelectionItemInterface, p => Call(p, 3))
            || WithPattern(element, ExpandCollapsePattern, ExpandCollapseInterface, p => Call(p, Expanded(p) ? 4 : 3))
            || WithPattern(element, LegacyPattern, LegacyInterface, p => Call(p, 4)))
            return null;
        return $"{id} can't be pressed.";
    }

    static string? SetText(IntPtr element, string id, string text)
    {
        if (Current(element, IsPassword) is true)
            return "it's a password field, which the Assistant never types into.";
        var bstr = Marshal.StringToBSTR(text);
        try
        {
            if (WithPattern(element, ValuePattern, ValueInterface, p => ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, int>)Slot(p, 3))(p, bstr)))
                return null;
        }
        finally
        {
            Marshal.FreeBSTR(bstr);
        }
        var wide = Marshal.StringToHGlobalUni(text);
        try
        {
            return WithPattern(element, LegacyPattern, LegacyInterface, p => ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, int>)Slot(p, 5))(p, wide)) ? null : $"{id}'s text can't be set.";
        }
        finally
        {
            Marshal.FreeHGlobal(wide);
        }
    }

    /// <summary>
    /// An option picked: the control opened where it opens (a combo box), its descendant with that name selected or
    /// pressed, and closed again; where there's none, closed and its options named.
    /// </summary>
    static string? Pick(Held held, IntPtr element, string id, string option)
    {
        var opened = WithPattern(element, ExpandCollapsePattern, ExpandCollapseInterface, p => Call(p, 3));
        if (opened)
            Thread.Sleep(200);
        var (match, names) = Find(held, element, option);
        try
        {
            if (match != IntPtr.Zero && (WithPattern(match, SelectionItemPattern, SelectionItemInterface, p => Call(p, 3)) || Press(match, id) == null))
            {
                if (opened)
                    WithPattern(element, ExpandCollapsePattern, ExpandCollapseInterface, p => Expanded(p) ? Call(p, 4) : 0);
                return null;
            }
            if (opened)
                WithPattern(element, ExpandCollapsePattern, ExpandCollapseInterface, p => Call(p, 4));
            return names.Count == 0 ? $"{id} has no option \"{option}\"." : $"{id} has no option \"{option}\". Its options: {String.Join(", ", names.Take(30))}.";
        }
        finally
        {
            if (match != IntPtr.Zero)
                Marshal.Release(match);
        }
    }

    /// <summary>The descendant named as asked (any case, else the first starting with it), held; and every name seen.</summary>
    static (IntPtr Match, List<string> Names) Find(Held held, IntPtr element, string wanted)
    {
        var names = new List<string>();
        var exact = IntPtr.Zero;
        var start = IntPtr.Zero;
        var condition = IntPtr.Zero;
        var array = IntPtr.Zero;
        try
        {
            Check(Call<IntPtr>(held.Automation, 21, &condition));
            if (((delegate* unmanaged[Stdcall]<IntPtr, int, IntPtr, IntPtr*, int>)Slot(element, 6))(element, TreeScopeDescendants, condition, &array) < 0 || array == IntPtr.Zero)
                return (IntPtr.Zero, names);
            var length = 0;
            Call<int>(array, 3, &length);
            foreach (var index in Enumerable.Range(0, Math.Min(length, 500)))
            {
                var child = IntPtr.Zero;
                if (((delegate* unmanaged[Stdcall]<IntPtr, int, IntPtr*, int>)Slot(array, 4))(array, index, &child) >= 0 && child != IntPtr.Zero)
                {
                    var name = Text(Current(child, Name));
                    if (name != null)
                        names.Add(name);
                    if (name != null && exact == IntPtr.Zero && String.Equals(name, wanted.Trim(), StringComparison.CurrentCultureIgnoreCase))
                        exact = child;
                    else if (name != null && start == IntPtr.Zero && name.StartsWith(wanted.Trim(), StringComparison.CurrentCultureIgnoreCase))
                        start = child;
                    else
                        Marshal.Release(child);
                }
            }
            if (exact != IntPtr.Zero && start != IntPtr.Zero)
            {
                Marshal.Release(start);
                start = IntPtr.Zero;
            }
            return (exact != IntPtr.Zero ? exact : start, names.Distinct().ToList());
        }
        finally
        {
            if (array != IntPtr.Zero)
                Marshal.Release(array);
            if (condition != IntPtr.Zero)
                Marshal.Release(condition);
        }
    }

    /// <summary>The scroll area the control is in (it, or the nearest of its parents that scrolls), moved by pages.</summary>
    static string? ScrollFrom(Held held, IntPtr element, ScreenAction action)
    {
        var walker = IntPtr.Zero;
        Check(Call<IntPtr>(held.Automation, 14, &walker));
        var current = element;
        Marshal.AddRef(current);
        try
        {
            for (var depth = 0; depth < 30 && current != IntPtr.Zero; depth++)
            {
                if (Scroll(current, action))
                    return null;
                var parent = IntPtr.Zero;
                ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr*, int>)Slot(walker, 3))(walker, current, &parent);
                Marshal.Release(current);
                current = parent;
            }
            return "there's nothing to scroll there.";
        }
        finally
        {
            if (current != IntPtr.Zero)
                Marshal.Release(current);
            Marshal.Release(walker);
        }
    }

    /// <summary>The window's own scroll area: the window, or the first of its controls that scrolls.</summary>
    static string? ScrollInside(Held held, ScreenAction action)
    {
        if (Scroll(held.Root, action))
            return null;
        return held.Elements.Values.Any(e => Scroll(e, action)) ? null : "there's nothing to scroll in the window.";
    }

    /// <summary>Scrolls by pages where the element scrolls that way; false where it doesn't.</summary>
    static bool Scroll(IntPtr element, ScreenAction action)
    {
        if (element == IntPtr.Zero)
            return false;
        const int largeDecrement = 0;
        const int noAmount = 2;
        const int largeIncrement = 3;
        var amount = action.Direction is ScrollDirection.Down or ScrollDirection.Right ? largeIncrement : largeDecrement;
        var vertical = action.Direction is ScrollDirection.Up or ScrollDirection.Down;
        return WithPattern(element, ScrollPattern, ScrollInterface, p =>
        {
            var result = 0;
            foreach (var _ in Enumerable.Range(0, Math.Max(1, action.Amount)))
                result = ((delegate* unmanaged[Stdcall]<IntPtr, int, int, int>)Slot(p, 3))(p, vertical ? noAmount : amount, vertical ? amount : noAmount);
            return result;
        });
    }

    /// <summary>A slider or a spinner moved by steps of its small change (a tenth of its range where it gives none).</summary>
    static string? Step(IntPtr element, string id, int steps)
    {
        var done = WithPattern(element, RangeValuePattern, RangeValueInterface, p =>
        {
            double value = 0, maximum = 0, minimum = 0, small = 0;
            ((delegate* unmanaged[Stdcall]<IntPtr, double*, int>)Slot(p, 4))(p, &value);
            ((delegate* unmanaged[Stdcall]<IntPtr, double*, int>)Slot(p, 6))(p, &maximum);
            ((delegate* unmanaged[Stdcall]<IntPtr, double*, int>)Slot(p, 7))(p, &minimum);
            ((delegate* unmanaged[Stdcall]<IntPtr, double*, int>)Slot(p, 9))(p, &small);
            if (small <= 0)
                small = (maximum - minimum) / 10;
            var next = Math.Clamp(value + steps * small, minimum, maximum);
            return ((delegate* unmanaged[Stdcall]<IntPtr, double, int>)Slot(p, 3))(p, next);
        });
        return done ? null : steps > 0 ? $"{id} can't be stepped up." : $"{id} can't be stepped down.";
    }

    /// <summary>Whether an ExpandCollapse pattern says it's open (expanded or partly).</summary>
    static bool Expanded(IntPtr pattern)
    {
        var state = 0;
        return Call<int>(pattern, 5, &state) >= 0 && state is 1 or 2;
    }

    /// <summary>
    /// Runs <paramref name="use"/> on the element's pattern where it has it, letting go of it after; true when it had it and
    /// the call succeeded.
    /// </summary>
    static bool WithPattern(IntPtr element, int pattern, Guid iid, Func<IntPtr, int> use)
    {
        var instance = IntPtr.Zero;
        var interfaceId = iid;
        if (((delegate* unmanaged[Stdcall]<IntPtr, int, Guid*, IntPtr*, int>)Slot(element, 14))(element, pattern, &interfaceId, &instance) < 0 || instance == IntPtr.Zero)
            return false;
        try
        {
            return use(instance) >= 0;
        }
        finally
        {
            Marshal.Release(instance);
        }
    }

    /// <summary>A property as it is now (not cached), as .NET sees it; null for anything else.</summary>
    static object? Current(IntPtr element, int property)
    {
        var value = default(ComInterop.Variant);
        if (((delegate* unmanaged[Stdcall]<IntPtr, int, ComInterop.Variant*, int>)Slot(element, 10))(element, property, &value) < 0)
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

    static int Call(IntPtr instance, int slot) => ((delegate* unmanaged[Stdcall]<IntPtr, int>)Slot(instance, slot))(instance);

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
