using System.Runtime.InteropServices;
using Shiny;
using Notcho.Platform;
using WinUIWindow = Microsoft.UI.Xaml.Window;

namespace Notcho.Windows;

/// <summary>
/// The shell's own drag of files, as Explorer's is: the files made into shell items, their data object asked of them
/// (<c>BHID_DataObject</c>, the formats every app reads, CF_HDROP among them) and handed to <c>SHDoDragDrop</c> with the
/// shell's own drop source, which runs the drag's loop until it's let go of (Escape calls it off). Copied or linked where
/// it's dropped, never moved. On the UI thread, an OLE apartment.
/// </summary>
[Singleton]
sealed unsafe partial class WindowsFileDragOut : IFileDragOut
{
    const uint DropEffectCopy = 1;
    const uint DropEffectLink = 4;
    static readonly Guid DataObjectHandler = new("B8C0BD9F-ED24-455C-83E6-D5390C4FE8C4");
    static readonly Guid DataObjectId = new("0000010E-0000-0000-C000-000000000046");

    public bool Start(View from, IReadOnlyList<string> paths)
    {
        if (from.Window?.Handler?.PlatformView is not WinUIWindow native)
            return false;
        var existing = paths.Where(p => File.Exists(p) || Directory.Exists(p)).ToList();
        if (existing.Count == 0)
            return false;
        OleInitialize(IntPtr.Zero);
        var lists = existing.Select(p => ILCreateFromPathW(p)).Where(l => l != IntPtr.Zero).ToArray();
        try
        {
            if (lists.Length == 0)
                return false;
            IntPtr array;
            fixed (IntPtr* each = lists)
            {
                if (SHCreateShellItemArrayFromIDLists((uint)lists.Length, each, out array) != 0)
                    return false;
            }
            var items = ComInterop.Take<WindowsFileSelection.IShellItemArray>(array);
            if (items == null)
                return false;
            try
            {
                if (items.BindToHandler(IntPtr.Zero, in DataObjectHandler, in DataObjectId, out var data) != 0 || data == IntPtr.Zero)
                    return false;
                try
                {
                    // Blocks in the drag's own loop until the files are let go of, as Explorer's drag does.
                    var done = SHDoDragDrop(WinRT.Interop.WindowNative.GetWindowHandle(native), data, IntPtr.Zero, DropEffectCopy | DropEffectLink, out _);
                    return done >= 0;
                }
                finally
                {
                    Marshal.Release(data);
                }
            }
            finally
            {
                ComInterop.Release(items);
            }
        }
        finally
        {
            foreach (var list in lists)
                ILFree(list);
        }
    }

    [LibraryImport("ole32.dll")]
    private static partial int OleInitialize(IntPtr reserved);

    [LibraryImport("shell32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial IntPtr ILCreateFromPathW(string path);

    [LibraryImport("shell32.dll")]
    private static partial void ILFree(IntPtr list);

    [LibraryImport("shell32.dll")]
    private static partial int SHCreateShellItemArrayFromIDLists(uint count, IntPtr* lists, out IntPtr items);

    [LibraryImport("shell32.dll")]
    private static partial int SHDoDragDrop(IntPtr hwnd, IntPtr data, IntPtr source, uint effects, out uint effect);
}
