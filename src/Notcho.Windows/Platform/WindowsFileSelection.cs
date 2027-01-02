using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using Shiny;
using Notcho.Platform;

namespace Notcho.Windows;

/// <summary>
/// What's picked in Explorer: among the shell's windows (<c>ShellWindows</c>), the one in front (its browser's window the
/// foreground window, or the desktop when that's in front), its view's selection as shell items, and each item's path on
/// disk. Through source-generated COM (<see cref="ComInterop"/>), as NativeAOT has no other, on a thread of the pool (the
/// multithreaded apartment: the shell's windows are Explorer's, in another process). With Windows 11's tabs, the first
/// tab of the window in front that has something picked.
/// </summary>
[Singleton]
sealed partial class WindowsFileSelection : IFileSelection
{
    static readonly Guid ShellWindowsClass = new("9BA05972-F6A8-11CF-A442-00A0C90A8F39");
    static readonly Guid ShellWindowsId = new("85CB6900-4D95-11CF-960C-0080C7F4EE85");
    static readonly Guid ServiceProviderId = new("6D5140C1-7436-11CE-8034-00AA006009FA");
    static readonly Guid TopLevelBrowser = new("4C96BE40-915C-11CF-99D3-00AA004AE837");
    static readonly Guid ShellBrowserId = new("000214E2-0000-0000-C000-000000000046");
    static readonly Guid FolderViewId = new("CDE725B0-CCC9-4519-917E-325D72FAB4CE");
    static readonly Guid ShellItemArrayId = new("B63EA76D-1F85-456F-A19C-48159EFA858B");
    static readonly Guid ShellItemId = new("43826D1E-E718-42EE-BC55-A1E261C37BFE");
    static readonly Guid DataObjectId = new("0000010E-0000-0000-C000-000000000046");
    const uint SelectedItems = 1;
    const uint FileSystemPath = 0x80058000;
    const int DesktopClass = 8;
    const int NeedDispatch = 1;
    const uint RootAncestor = 2;

    public string FileManager => "File Explorer";

    public Task<IReadOnlyList<string>> PickedAsync(CancellationToken cancellationToken) => Task.Run<IReadOnlyList<string>>(() =>
    {
        ComInterop.JoinMultithreadedApartment();
        try
        {
            return Picked();
        }
        catch (COMException)
        {
            return [];
        }
        catch (InvalidCastException)
        {
            return [];
        }
    }, cancellationToken);

    static IReadOnlyList<string> Picked()
    {
        var front = GetAncestor(GetForegroundWindow(), RootAncestor);
        var windows = ComInterop.Create<IShellWindows>(ShellWindowsClass, ShellWindowsId);
        try
        {
            // The desktop's own view, when the desktop is what's in front.
            var none = default(ComInterop.Variant);
            var desktop = windows.FindWindowSW(in none, in none, DesktopClass, out var desktopWindow, NeedDispatch, out var desktopView) == 0 && desktopView != IntPtr.Zero;
            if (desktop && GetAncestor(desktopWindow, RootAncestor) == front)
                return SelectionOf(desktopView, IntPtr.Zero);
            if (desktop)
                Marshal.Release(desktopView);
            if (windows.GetCount(out var count) != 0)
                return [];
            for (var i = 0; i < count; i++)
            {
                var index = ComInterop.Variant.FromInt32(i);
                if (windows.Item(index, out var dispatch) != 0 || dispatch == IntPtr.Zero)
                    return [];
                var picked = SelectionOf(dispatch, front);
                if (picked.Count > 0)
                    return picked;
            }
            return [];
        }
        finally
        {
            ComInterop.Release(windows);
        }
    }

    /// <summary>
    /// A shell window's picked paths, when its browser is <paramref name="front"/> (any, for zero); lets go of
    /// <paramref name="dispatch"/>.
    /// </summary>
    static IReadOnlyList<string> SelectionOf(IntPtr dispatch, IntPtr front)
    {
        try
        {
            if (ComInterop.Take<IComServiceProvider>(AddRef(dispatch)) is not { } provider)
                return [];
            try
            {
                if (provider.QueryService(in TopLevelBrowser, in ShellBrowserId, out var browserPointer) != 0 || ComInterop.Take<IShellBrowser>(browserPointer) is not { } browser)
                    return [];
                try
                {
                    if (front != IntPtr.Zero && (browser.GetWindow(out var hwnd) != 0 || GetAncestor(hwnd, RootAncestor) != front))
                        return [];
                    if (browser.QueryActiveShellView(out var view) != 0 || view == IntPtr.Zero)
                        return [];
                    var hasView = Marshal.QueryInterface(view, in FolderViewId, out var folderViewPointer);
                    Marshal.Release(view);
                    if (hasView != 0 || ComInterop.Take<IFolderView>(folderViewPointer) is not { } folderView)
                        return [];
                    try
                    {
                        return ItemsOf(folderView);
                    }
                    finally
                    {
                        ComInterop.Release(folderView);
                    }
                }
                finally
                {
                    ComInterop.Release(browser);
                }
            }
            finally
            {
                ComInterop.Release(provider);
            }
        }
        finally
        {
            Marshal.Release(dispatch);
        }
    }

    /// <summary>
    /// The folder the Explorer window <paramref name="root"/> shows (its tab that's showing, with Windows 11's tabs), or the
    /// Desktop's over the desktop itself; null over anything else. On a thread of the multithreaded apartment.
    /// </summary>
    internal static string? FolderOf(IntPtr root)
    {
        var windows = ComInterop.Create<IShellWindows>(ShellWindowsClass, ShellWindowsId);
        try
        {
            var none = default(ComInterop.Variant);
            if (windows.FindWindowSW(in none, in none, DesktopClass, out var desktopWindow, NeedDispatch, out var desktopView) == 0 && desktopView != IntPtr.Zero)
            {
                Marshal.Release(desktopView);
                if (GetAncestor(desktopWindow, RootAncestor) == root)
                    return Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            }
            if (windows.GetCount(out var count) != 0)
                return null;
            var found = Enumerable.Range(0, count)
                .Select(i => windows.Item(ComInterop.Variant.FromInt32(i), out var dispatch) == 0 ? dispatch : IntPtr.Zero)
                .Where(d => d != IntPtr.Zero)
                .ToList();
            // Every window is asked, so each one's reference is let go of.
            var shown = found.Select(d => ShownFolderOf(d, root)).ToList();
            return shown.FirstOrDefault(f => f != null);
        }
        finally
        {
            ComInterop.Release(windows);
        }
    }

    /// <summary>The folder a shell window shows, when its browser is showing in <paramref name="root"/>; lets go of <paramref name="dispatch"/>.</summary>
    static string? ShownFolderOf(IntPtr dispatch, IntPtr root)
    {
        try
        {
            if (ComInterop.Take<IComServiceProvider>(AddRef(dispatch)) is not { } provider)
                return null;
            try
            {
                if (provider.QueryService(in TopLevelBrowser, in ShellBrowserId, out var browserPointer) != 0 || ComInterop.Take<IShellBrowser>(browserPointer) is not { } browser)
                    return null;
                try
                {
                    // A window's tabs share its root; only the one showing is visible.
                    if (browser.GetWindow(out var hwnd) != 0 || GetAncestor(hwnd, RootAncestor) != root || !IsWindowVisible(hwnd))
                        return null;
                    if (browser.QueryActiveShellView(out var view) != 0 || view == IntPtr.Zero)
                        return null;
                    var hasView = Marshal.QueryInterface(view, in FolderViewId, out var folderViewPointer);
                    Marshal.Release(view);
                    if (hasView != 0 || ComInterop.Take<IFolderView>(folderViewPointer) is not { } folderView)
                        return null;
                    try
                    {
                        if (folderView.GetFolder(in ShellItemId, out var itemPointer) != 0 || ComInterop.Take<IShellItem>(itemPointer) is not { } item)
                            return null;
                        try
                        {
                            if (item.GetDisplayName(FileSystemPath, out var name) != 0 || name == IntPtr.Zero)
                                return null;
                            var path = Marshal.PtrToStringUni(name);
                            Marshal.FreeCoTaskMem(name);
                            return String.IsNullOrEmpty(path) ? null : path;
                        }
                        finally
                        {
                            ComInterop.Release(item);
                        }
                    }
                    finally
                    {
                        ComInterop.Release(folderView);
                    }
                }
                finally
                {
                    ComInterop.Release(browser);
                }
            }
            finally
            {
                ComInterop.Release(provider);
            }
        }
        finally
        {
            Marshal.Release(dispatch);
        }
    }

    static IntPtr AddRef(IntPtr pointer)
    {
        Marshal.AddRef(pointer);
        return pointer;
    }

    /// <summary>The view's picked items as paths: asked as shell items, else as a data object made into them.</summary>
    static IReadOnlyList<string> ItemsOf(IFolderView view)
    {
        var array = IntPtr.Zero;
        if (view.Items(SelectedItems, in ShellItemArrayId, out var direct) == 0)
            array = direct;
        else if (view.Items(SelectedItems, in DataObjectId, out var data) == 0 && data != IntPtr.Zero)
        {
            SHCreateShellItemArrayFromDataObject(data, in ShellItemArrayId, out array);
            Marshal.Release(data);
        }
        if (ComInterop.Take<IShellItemArray>(array) is not { } items)
            return [];
        try
        {
            if (items.GetCount(out var count) != 0)
                return [];
            var paths = new List<string>();
            for (uint i = 0; i < count; i++)
            {
                if (items.GetItemAt(i, out var itemPointer) == 0 && ComInterop.Take<IShellItem>(itemPointer) is { } item)
                {
                    if (item.GetDisplayName(FileSystemPath, out var name) == 0 && name != IntPtr.Zero)
                    {
                        // Something with no place on disk (a phone, a library's root) has no path, and isn't offered.
                        paths.Add(Marshal.PtrToStringUni(name) ?? "");
                        Marshal.FreeCoTaskMem(name);
                    }
                    ComInterop.Release(item);
                }
            }
            return paths.Where(p => p.Length > 0).ToList();
        }
        finally
        {
            ComInterop.Release(items);
        }
    }

    [LibraryImport("user32.dll")]
    private static partial IntPtr GetForegroundWindow();

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsWindowVisible(IntPtr hwnd);

    [LibraryImport("user32.dll")]
    private static partial IntPtr GetAncestor(IntPtr hwnd, uint flags);

    [LibraryImport("shell32.dll")]
    private static partial int SHCreateShellItemArrayFromDataObject(IntPtr data, in Guid riid, out IntPtr items);

    /// <summary>The shell's windows: IDispatch's four methods hold their places, and only what's read is declared past them.</summary>
    [GeneratedComInterface]
    [Guid("85CB6900-4D95-11CF-960C-0080C7F4EE85")]
    internal partial interface IShellWindows
    {
        [PreserveSig] int GetTypeInfoCount(out uint count);
        [PreserveSig] int GetTypeInfo(uint index, uint locale, out IntPtr info);
        [PreserveSig] int GetIDsOfNames(in Guid riid, IntPtr names, uint count, uint locale, IntPtr ids);
        [PreserveSig] int Invoke(int id, in Guid riid, uint locale, ushort flags, IntPtr parameters, IntPtr result, IntPtr exception, IntPtr argument);
        [PreserveSig] int GetCount(out int count);
        [PreserveSig] int Item(ComInterop.Variant index, out IntPtr folder);
        [PreserveSig] int NewEnum(out IntPtr enumerator);
        [PreserveSig] int Register(IntPtr dispatch, int hwnd, int windowClass, out int cookie);
        [PreserveSig] int RegisterPending(int thread, in ComInterop.Variant location, in ComInterop.Variant root, int windowClass, out int cookie);
        [PreserveSig] int Revoke(int cookie);
        [PreserveSig] int OnNavigate(int cookie, in ComInterop.Variant location);
        [PreserveSig] int OnActivated(int cookie, short active);
        [PreserveSig] int FindWindowSW(in ComInterop.Variant location, in ComInterop.Variant root, int windowClass, out IntPtr hwnd, int options, out IntPtr dispatch);
    }

    [GeneratedComInterface]
    [Guid("6D5140C1-7436-11CE-8034-00AA006009FA")]
    internal partial interface IComServiceProvider
    {
        [PreserveSig] int QueryService(in Guid service, in Guid riid, out IntPtr value);
    }

    /// <summary>A shell browser: IOleWindow's two, then its own up to the one view that's read.</summary>
    [GeneratedComInterface]
    [Guid("000214E2-0000-0000-C000-000000000046")]
    internal partial interface IShellBrowser
    {
        [PreserveSig] int GetWindow(out IntPtr hwnd);
        [PreserveSig] int ContextSensitiveHelp(int enter);
        [PreserveSig] int InsertMenusSB(IntPtr menu, IntPtr widths);
        [PreserveSig] int SetMenuSB(IntPtr menu, IntPtr shared, IntPtr active);
        [PreserveSig] int RemoveMenusSB(IntPtr menu);
        [PreserveSig] int SetStatusTextSB(IntPtr text);
        [PreserveSig] int EnableModelessSB(int enable);
        [PreserveSig] int TranslateAcceleratorSB(IntPtr message, ushort id);
        [PreserveSig] int BrowseObject(IntPtr item, uint flags);
        [PreserveSig] int GetViewStateStream(uint mode, out IntPtr stream);
        [PreserveSig] int GetControlWindow(uint id, out IntPtr hwnd);
        [PreserveSig] int SendControlMsg(uint id, uint message, IntPtr wParam, IntPtr lParam, out IntPtr result);
        [PreserveSig] int QueryActiveShellView(out IntPtr view);
    }

    [GeneratedComInterface]
    [Guid("CDE725B0-CCC9-4519-917E-325D72FAB4CE")]
    internal partial interface IFolderView
    {
        [PreserveSig] int GetCurrentViewMode(out uint mode);
        [PreserveSig] int SetCurrentViewMode(uint mode);
        [PreserveSig] int GetFolder(in Guid riid, out IntPtr folder);
        [PreserveSig] int Item(int index, out IntPtr child);
        [PreserveSig] int ItemCount(uint flags, out int count);
        [PreserveSig] int Items(uint flags, in Guid riid, out IntPtr items);
    }

    [GeneratedComInterface]
    [Guid("B63EA76D-1F85-456F-A19C-48159EFA858B")]
    internal partial interface IShellItemArray
    {
        [PreserveSig] int BindToHandler(IntPtr context, in Guid handler, in Guid riid, out IntPtr value);
        [PreserveSig] int GetPropertyStore(int flags, in Guid riid, out IntPtr store);
        [PreserveSig] int GetPropertyDescriptionList(IntPtr key, in Guid riid, out IntPtr list);
        [PreserveSig] int GetAttributes(int flags, uint mask, out uint attributes);
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int GetItemAt(uint index, out IntPtr item);
    }

    [GeneratedComInterface]
    [Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE")]
    internal partial interface IShellItem
    {
        [PreserveSig] int BindToHandler(IntPtr context, in Guid handler, in Guid riid, out IntPtr value);
        [PreserveSig] int GetParent(out IntPtr parent);
        [PreserveSig] int GetDisplayName(uint form, out IntPtr name);
    }
}
