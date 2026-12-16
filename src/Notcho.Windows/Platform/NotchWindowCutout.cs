using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Microsoft.Maui.Handlers;
using Notcho.Views;
using FrameworkElement = Microsoft.UI.Xaml.FrameworkElement;
using WinUIWindow = Microsoft.UI.Xaml.Window;

namespace Notcho.Windows;

/// <summary>
/// Leaves what's beside the open panel's neck out of the notch's window, so the desktop shows there and takes the clicks,
/// as it does round the see-through window on macOS and Linux.
/// </summary>
/// <remarks>
/// A WinUI window has no per-pixel alpha, so Shiny's notch service cuts the window to a rounded rectangle round the whole
/// panel with a window region, again on every frame of a morph. Whatever the panel leaves unpainted inside it (either side
/// of the neck, above the panel's top corners) showed as grey blocks. Each time the window moves, resizes or is given a
/// region, and each time the panel's shape changes, the parts of the window outside the panel's
/// <see cref="PanelView.Outline"/> are taken out of the service's region. Region edges aren't antialiased, as the
/// service's own corners aren't.
/// </remarks>
static unsafe partial class NotchWindowCutout
{
    /// <summary>The title Shiny's notch service gives its window, which is all that tells it from Notcho's others.</summary>
    const string NotchTitle = "Notch";

    const uint WM_WINDOWPOSCHANGED = 0x0047;
    const uint WM_NCDESTROY = 0x0082;
    const int RGN_OR = 2;
    const int RGN_DIFF = 4;
    const int RGN_COPY = 5;
    const int ERROR = 0;
    /// <summary>Further than any window reaches, for the open sides of what's cut away.</summary>
    const int Far = 100_000;

    /// <summary>The notch windows hooked, by handle: their MAUI window, and whether a cut is already queued.</summary>
    static readonly Dictionary<IntPtr, Hooked> Hooks = [];

    /// <summary>
    /// A notch window: its MAUI window, whether a cut is already queued, the service's own region and the last cut (copies,
    /// ours to delete), and the panel whose layout is watched.
    /// </summary>
    sealed class Hooked(IntPtr hwnd, WinUIWindow native, IWindow window)
    {
        public readonly IntPtr Hwnd = hwnd;
        public readonly WinUIWindow Native = native;
        public readonly IWindow Window = window;
        public bool Queued;
        public IntPtr Base;
        public IntPtr Ours;
        public FrameworkElement? Watched;
    }

    public static MauiAppBuilder Register(MauiAppBuilder builder)
    {
        WindowHandler.Mapper.AppendToMapping(nameof(IWindow.Title), (handler, window) =>
        {
            if (window.Title == NotchTitle && handler.PlatformView is WinUIWindow native)
                Hook(native, window);
        });
        PanelView.Reshaped += panel =>
        {
            foreach (var (hwnd, hooked) in Hooks)
                if (ReferenceEquals(hooked.Window, panel.Window))
                    Queue(hwnd, hooked);
        };
        return builder;
    }

    static void Hook(WinUIWindow native, IWindow window)
    {
        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(native);
        if (hwnd == IntPtr.Zero || Hooks.ContainsKey(hwnd))
            return;
        Hooks[hwnd] = new Hooked(hwnd, native, window);
        SetWindowSubclass(hwnd, &OnMessage, 1, 0);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    static IntPtr OnMessage(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam, nuint id, nuint data)
    {
        // Moved, resized or given a region (SetWindowRgn sends it too): the service may have just cut the window again,
        // so the cut beside the neck follows once it has finished.
        if (message == WM_WINDOWPOSCHANGED && Hooks.TryGetValue(hwnd, out var hooked))
            Queue(hwnd, hooked);
        else if (message == WM_NCDESTROY && Hooks.Remove(hwnd, out var gone))
        {
            DeleteObject(gone.Base);
            DeleteObject(gone.Ours);
            RemoveWindowSubclass(hwnd, &OnMessage, 1);
        }
        return DefSubclassProc(hwnd, message, wParam, lParam);
    }

    static void Queue(IntPtr hwnd, Hooked hooked)
    {
        if (hooked.Queued)
            return;
        hooked.Queued = true;
        hooked.Native.DispatcherQueue.TryEnqueue(() =>
        {
            hooked.Queued = false;
            if (Hooks.ContainsKey(hwnd))
                Cut(hwnd, hooked);
        });
    }

    /// <summary>
    /// Takes what's outside the open panel's outline out of the service's region; with no panel showing, gives the
    /// service's region back. Always cut from the service's own region, never from the last cut: one made mid-morph, with
    /// the panel elsewhere in the window, would otherwise stay cut out for good.
    /// </summary>
    static void Cut(IntPtr hwnd, Hooked hooked)
    {
        // The region now: the last cut (so the service's is the one kept), or one the service has just set.
        var current = CreateRectRgn(0, 0, 0, 0);
        if (GetWindowRgn(hwnd, current) == ERROR)
        {
            DeleteObject(current);
            var size = hooked.Native.AppWindow.Size;
            current = CreateRectRgn(0, 0, size.Width, size.Height);
        }
        if (hooked.Ours == IntPtr.Zero || !EqualRgn(current, hooked.Ours))
            Keep(ref hooked.Base, current);

        var away = Away(hooked);
        var cut = CreateRectRgn(0, 0, 0, 0);
        if (away == IntPtr.Zero)
            CombineRgn(cut, hooked.Base, IntPtr.Zero, RGN_COPY);
        else
        {
            CombineRgn(cut, hooked.Base, away, RGN_DIFF);
            DeleteObject(away);
        }

        // Already so (this is the WM_WINDOWPOSCHANGED of the last cut, or nothing changed): leave it, or it never ends.
        var same = EqualRgn(cut, current);
        DeleteObject(current);
        if (same)
        {
            DeleteObject(cut);
            return;
        }
        Keep(ref hooked.Ours, cut);
        // On success the system owns the region.
        if (SetWindowRgn(hwnd, cut, true) == 0)
            DeleteObject(cut);
    }

    /// <summary>
    /// What's beside the open panel's neck and above its top corners, in the window's pixels; zero with no panel showing.
    /// The panel's own layout is watched too: it moves inside the window as it settles, without the window changing.
    /// </summary>
    static IntPtr Away(Hooked hooked)
    {
        if (hooked.Window is not Microsoft.Maui.Controls.Window { Page: IVisualTreeElement page })
            return IntPtr.Zero;
        var panel = page.GetVisualTreeDescendants().OfType<PanelView>().FirstOrDefault();
        if (panel?.Outline is not { } outline || panel.Handler?.PlatformView is not FrameworkElement element || element.XamlRoot is not { } root)
            return IntPtr.Zero;
        if (!ReferenceEquals(hooked.Watched, element))
        {
            hooked.Watched = element;
            element.LayoutUpdated += (_, _) =>
            {
                if (ReferenceEquals(hooked.Watched, element))
                    Queue(hooked.Hwnd, hooked);
            };
        }

        // The panel's top left in the window, and points to pixels.
        var origin = element.TransformToVisual(null).TransformPoint(new global::Windows.Foundation.Point(0, 0));
        var scale = root.RasterizationScale;
        int X(double x) => (int)Math.Round((origin.X + x) * scale);
        int Y(double y) => (int)Math.Round((origin.Y + y) * scale);

        var top = outline.SurfaceTop;
        var surface = outline.Surface;
        var away = CreateRectRgn(0, 0, 0, 0);

        // Either side of the neck's black, down to the surface, less the flares at its feet.
        Add(away, CreateRectRgn(-Far, -Far, X(outline.BlackLeft), Y(top)));
        Add(away, CreateRectRgn(X(outline.BlackRight), -Far, Far, Y(top)));
        if (outline.LeftFlare > 0)
            Take(away, Flare(X(outline.BlackLeft - outline.LeftFlare), Y(top - outline.LeftFlare), X(outline.BlackLeft), Y(top), onRight: false));
        if (outline.RightFlare > 0)
            Take(away, Flare(X(outline.BlackRight), Y(top - outline.RightFlare), X(outline.BlackRight + outline.RightFlare), Y(top), onRight: true));

        // Either side of the surface, where the neck is the wider.
        Add(away, CreateRectRgn(-Far, Y(top), X(surface.Left), Far));
        Add(away, CreateRectRgn(X(surface.Right), Y(top), Far, Far));

        // Outside the surface's rounded top corners.
        if (outline.TopRadius > 0)
        {
            var r = outline.TopRadius;
            Add(away, Corner(X(surface.Left), Y(top), X(surface.Left + r), Y(top + r), X(surface.Left), Y(top), X(surface.Left + 2 * r), Y(top + 2 * r)));
            Add(away, Corner(X(surface.Right - r), Y(top), X(surface.Right), Y(top + r), X(surface.Right - 2 * r), Y(top), X(surface.Right), Y(top + 2 * r)));
        }
        return away;
    }

    /// <summary>Keeps a copy of <paramref name="region"/> in <paramref name="kept"/>, letting go of what was there.</summary>
    static void Keep(ref IntPtr kept, IntPtr region)
    {
        if (kept == IntPtr.Zero)
            kept = CreateRectRgn(0, 0, 0, 0);
        CombineRgn(kept, region, IntPtr.Zero, RGN_COPY);
    }
    /// <summary>A flare's black: its box, less the quarter circle cut from its outer top corner.</summary>
    static IntPtr Flare(int left, int top, int right, int bottom, bool onRight)
    {
        var width = right - left;
        var height = bottom - top;
        var box = CreateRectRgn(left, top, right, bottom);
        var circle = onRight
            ? CreateEllipticRgn(left, top - height, right + width, bottom)
            : CreateEllipticRgn(left - width, top - height, right, bottom);
        Take(box, circle);
        return box;
    }

    /// <summary>What's outside a rounded corner: its square, less the circle it's rounded on.</summary>
    static IntPtr Corner(int left, int top, int right, int bottom, int circleLeft, int circleTop, int circleRight, int circleBottom)
    {
        var square = CreateRectRgn(left, top, right, bottom);
        Take(square, CreateEllipticRgn(circleLeft, circleTop, circleRight, circleBottom));
        return square;
    }

    /// <summary>Adds <paramref name="more"/> to <paramref name="into"/>, and deletes it.</summary>
    static void Add(IntPtr into, IntPtr more)
    {
        CombineRgn(into, into, more, RGN_OR);
        DeleteObject(more);
    }

    /// <summary>Takes <paramref name="less"/> out of <paramref name="from"/>, and deletes it.</summary>
    static void Take(IntPtr from, IntPtr less)
    {
        CombineRgn(from, from, less, RGN_DIFF);
        DeleteObject(less);
    }

    [LibraryImport("comctl32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetWindowSubclass(IntPtr hwnd, delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr, IntPtr, nuint, nuint, IntPtr> proc, nuint id, nuint data);

    [LibraryImport("comctl32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool RemoveWindowSubclass(IntPtr hwnd, delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr, IntPtr, nuint, nuint, IntPtr> proc, nuint id);

    [LibraryImport("comctl32.dll")]
    private static partial IntPtr DefSubclassProc(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam);

    [LibraryImport("gdi32.dll")]
    private static partial IntPtr CreateRectRgn(int left, int top, int right, int bottom);

    [LibraryImport("gdi32.dll")]
    private static partial IntPtr CreateEllipticRgn(int left, int top, int right, int bottom);

    [LibraryImport("gdi32.dll")]
    private static partial int CombineRgn(IntPtr destination, IntPtr source1, IntPtr source2, int mode);

    [LibraryImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool EqualRgn(IntPtr region1, IntPtr region2);

    [LibraryImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DeleteObject(IntPtr handle);

    [LibraryImport("user32.dll")]
    private static partial int GetWindowRgn(IntPtr hwnd, IntPtr region);

    [LibraryImport("user32.dll")]
    private static partial int SetWindowRgn(IntPtr hwnd, IntPtr region, [MarshalAs(UnmanagedType.Bool)] bool redraw);
}
