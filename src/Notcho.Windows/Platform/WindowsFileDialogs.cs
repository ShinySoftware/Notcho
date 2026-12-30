using System.Runtime.InteropServices;
using Shiny;
using Notcho.Platform;

namespace Notcho.Windows;

/// <summary>
/// The common Save As and Open dialogs (comdlg32), limited to JSON files. Used over WinRT's pickers,
/// which need the owning window's handle wired in by hand and still misbehave in unpackaged apps.
/// </summary>
[Singleton]
sealed class WindowsFileDialogs : IFileDialogs
{
    const int MaxPath = 1024;
    const int OfnOverwritePrompt = 0x2;
    const int OfnPathMustExist = 0x800;
    const int OfnFileMustExist = 0x1000;
    const int OfnNoChangeDir = 0x8;

    public Task<string?> SaveAsync(string title, string suggestedName)
        => Task.FromResult(Show(title, suggestedName, save: true));

    public Task<string?> OpenAsync(string title)
        => Task.FromResult(Show(title, "", save: false));

    public Task<string?> PickAnyAsync(string title)
        => Task.FromResult(Show(title, "", save: false, AnyFilter, null));

    /// <summary>Only the kinds asked for (a slide deck's), then any file.</summary>
    public Task<string?> PickFileAsync(string title, IReadOnlyList<string> extensions)
    {
        var patterns = String.Join(";", extensions.Select(e => "*." + e.TrimStart('.')));
        var filter = $"{L.Presentations} ({patterns})\0{patterns}\0{L.AllFiles} (*.*)\0*.*\0\0";
        return Task.FromResult(Show(title, "", save: false, filter, null));
    }

    /// <summary>The shell's folder browser, the new style (resizable, with a "Make New Folder" button).</summary>
    public Task<string?> PickFolderAsync(string title)
    {
        var info = new BrowseInfo
        {
            Owner = Owner(),
            Title = title,
            Flags = BifReturnOnlyFileSystemDirectories | BifNewDialogStyle
        };
        var list = SHBrowseForFolder(ref info);
        if (list == IntPtr.Zero)
            return Task.FromResult<string?>(null);
        try
        {
            var buffer = new char[MaxPath];
            return Task.FromResult(SHGetPathFromIDListEx(list, buffer, MaxPath, 0) ? new string(buffer).TrimEnd('\0') : null);
        }
        finally
        {
            Marshal.FreeCoTaskMem(list);
        }
    }

    const int BifReturnOnlyFileSystemDirectories = 0x1;
    const int BifNewDialogStyle = 0x40;

    static readonly WindowsFileDialogsLocalized L = new(Strings.For<WindowsFileDialogs>());
    static readonly string JsonFilter = $"{L.JsonFiles} (*.json)\0*.json\0{L.AllFiles} (*.*)\0*.*\0\0";
    static readonly string AnyFilter = $"{L.ProgramsAndScripts} (*.exe;*.lnk;*.ps1;*.bat;*.cmd)\0*.exe;*.lnk;*.ps1;*.bat;*.cmd\0{L.AllFiles} (*.*)\0*.*\0\0";

    static string? Show(string title, string initialName, bool save, string? filter = null, string? defaultExtension = "json")
    {
        filter ??= JsonFilter;
        var buffer = Marshal.AllocHGlobal(MaxPath * 2);
        try
        {
            var initial = (initialName + '\0').ToCharArray();
            Marshal.Copy(initial, 0, buffer, Math.Min(initial.Length, MaxPath));
            var dialog = new OpenFileName
            {
                StructSize = Marshal.SizeOf<OpenFileName>(),
                Owner = Owner(),
                Filter = filter,
                File = buffer,
                MaxFile = MaxPath,
                Title = title,
                DefaultExtension = defaultExtension!,
                Flags = OfnNoChangeDir | OfnPathMustExist | (save ? OfnOverwritePrompt : OfnFileMustExist)
            };
            var chosen = save ? GetSaveFileName(ref dialog) : GetOpenFileName(ref dialog);
            return chosen ? Marshal.PtrToStringUni(buffer) : null;
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct OpenFileName
    {
        public int StructSize;
        public IntPtr Owner;
        public IntPtr Instance;
        public string Filter;
        public IntPtr CustomFilter;
        public int MaxCustomFilter;
        public int FilterIndex;
        public IntPtr File;
        public int MaxFile;
        public IntPtr FileTitle;
        public int MaxFileTitle;
        public string? InitialDirectory;
        public string Title;
        public int Flags;
        public short FileOffset;
        public short FileExtension;
        public string DefaultExtension;
        public IntPtr CustomData;
        public IntPtr Hook;
        public IntPtr TemplateName;
        public IntPtr Reserved;
        public int ReservedNumber;
        public int FlagsEx;
    }

    [DllImport("comdlg32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetSaveFileNameW")]
    static extern bool GetSaveFileName(ref OpenFileName dialog);

    [DllImport("comdlg32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetOpenFileNameW")]
    static extern bool GetOpenFileName(ref OpenFileName dialog);

    /// <summary>
    /// The window the dialog belongs to, which Windows keeps it over. The active window when it's one kept over others
    /// (the setup window), else the notch's: the panel is topmost and never activated (<c>WS_EX_NOACTIVATE</c>), so
    /// <c>GetActiveWindow</c> was usually nothing, or a desktop widget clicked earlier, and a dialog with that owner opened
    /// under the panel pinned open, waiting where it couldn't be seen while Notcho was held by its modal loop.
    /// </summary>
    static IntPtr Owner()
    {
        var active = GetActiveWindow();
        if (active != IntPtr.Zero && (GetWindowLongPtr(active, GwlExStyle) & WsExTopmost) != 0)
            return active;
        var notch = Microsoft.Maui.Controls.Application.Current?.Windows
            .Where(w => w.Title == "Notch")
            .Select(w => w.Handler?.PlatformView)
            .OfType<Microsoft.UI.Xaml.Window>()
            .FirstOrDefault();
        if (notch == null)
            return active;
        var handle = WinRT.Interop.WindowNative.GetWindowHandle(notch);
        return IsWindowVisible(handle) ? handle : active;
    }

    const int GwlExStyle = -20;
    const long WsExTopmost = 0x8;

    [DllImport("user32.dll")]
    static extern IntPtr GetActiveWindow();

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    static extern long GetWindowLongPtr(IntPtr window, int index);

    [DllImport("user32.dll")]
    static extern bool IsWindowVisible(IntPtr window);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct BrowseInfo
    {
        public IntPtr Owner;
        public IntPtr Root;
        public IntPtr DisplayName;
        public string Title;
        public int Flags;
        public IntPtr Callback;
        public IntPtr Parameter;
        public int Image;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "SHBrowseForFolderW")]
    static extern IntPtr SHBrowseForFolder(ref BrowseInfo info);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    static extern bool SHGetPathFromIDListEx(IntPtr list, [Out] char[] path, int length, int options);
}
