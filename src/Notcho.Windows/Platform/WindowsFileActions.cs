using System.Diagnostics;
using System.Runtime.InteropServices;
using Shiny;
using Notcho.Platform;
using global::Windows.ApplicationModel.DataTransfer;
using Clipboard = global::Windows.ApplicationModel.DataTransfer.Clipboard;
using DataPackage = global::Windows.ApplicationModel.DataTransfer.DataPackage;
using DataPackageOperation = global::Windows.ApplicationModel.DataTransfer.DataPackageOperation;
using global::Windows.Storage;
using Launcher = global::Windows.System.Launcher;

namespace Notcho.Windows;

/// <summary>The clipboard as storage items, File Explorer, the Recycle Bin, and the Windows share sheet.</summary>
[Singleton]
sealed class WindowsFileActions : IFileActions
{
    readonly WindowsFileActionsLocalized l;

    public WindowsFileActions(Notcho.Windows.WindowsFileActionsLocalized l) => this.l = l;

    /// <summary>Storage items on the clipboard, so Ctrl+V in File Explorer copies the files there.</summary>
    public async void Copy(IReadOnlyList<string> paths)
    {
        try
        {
            var items = await Items(paths);
            if (items.Count == 0)
                return;

            var package = new DataPackage { RequestedOperation = DataPackageOperation.Copy };
            package.SetStorageItems(items);
            Clipboard.SetContent(package);
            Clipboard.Flush();
        }
        catch (Exception)
        {
            // Another app holds the clipboard open for the moment: nothing is copied, and nothing falls over.
        }
    }

    /// <summary>
    /// One Explorer window per folder; /select only takes one file, so the first of each folder is the
    /// one selected.
    /// </summary>
    public void Reveal(IReadOnlyList<string> paths)
    {
        foreach (var path in paths.GroupBy(p => Path.GetDirectoryName(p) ?? p).Select(g => g.First()))
            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true });
    }

    public string FileManagerName => this.l.FileManagerName;

    public async void Open(string path)
    {
        try
        {
            if (Directory.Exists(path))
                await Launcher.LaunchFolderPathAsync(path);
            else
                await Launcher.LaunchFileAsync(await StorageFile.GetFileFromPathAsync(path));
        }
        catch (Exception)
        {
            // Gone or locked since it was dropped: the tray prunes it on its next showing.
        }
    }

    public bool CanTrash => true;

    /// <summary>
    /// Each path into the Recycle Bin, as Explorer's Delete does (so Restore works), one at a time off the main thread. Never
    /// deletes for good: a path on a drive without a Recycle Bin (a network share, a removable disk) isn't tried, and one the
    /// bin won't take is left where it is and listed (see <see cref="RecycleBin"/>).
    /// </summary>
    public Task<TrashResult> MoveToTrashAsync(IReadOnlyList<string> paths) => Task.Run(() =>
    {
        var left = new List<string>();
        var moved = 0;
        foreach (var path in paths)
        {
            var recycled = RecycleBin.HasOne(path) && RecycleBin.Recycle(path);
            if (recycled)
                moved++;
            else
                left.Add(path);
        }
        return new TrashResult(moved, left);
    });

    public string? ShareName => this.l.Share;

    public string ShareSymbol => "square.and.arrow.up";

    /// <summary>The share sheet with the files, by the notch (see <see cref="WindowsShareUi"/>).</summary>
    public void Share(IReadOnlyList<string> paths)
    {
        if (paths.Count == 0)
            return;

        var files = paths.ToList();
        WindowsShareUi.Show(async request =>
        {
            request.Data.Properties.Title = files.Count == 1 ? Path.GetFileName(files[0]) : this.l.FilesFormat(files.Count);
            request.Data.SetStorageItems(await Items(files));
        });
    }

    static async Task<List<IStorageItem>> Items(IReadOnlyList<string> paths)
    {
        var items = new List<IStorageItem>();
        foreach (var path in paths)
        {
            try
            {
                items.Add(Directory.Exists(path) ? await StorageFolder.GetFolderFromPathAsync(path) : await StorageFile.GetFileFromPathAsync(path));
            }
            catch (Exception ex) when (ex is FileNotFoundException or UnauthorizedAccessException)
            {
                // Gone since it was dropped: the tray prunes it on its next showing.
            }
        }
        return items;
    }
}

/// <summary>
/// The Recycle Bin through <c>SHFileOperationW</c> (a plain <c>LibraryImport</c>, so NativeAOT runs it): a delete with
/// <c>FOF_ALLOWUNDO</c>, which recycles rather than deletes, silent and without its own questions. A file too big for the
/// bin would be deleted for good instead, so <c>FOF_WANTNUKEWARNING</c> has Windows ask before that ever happens, and only
/// fixed drives (which have a bin) are tried at all.
/// </summary>
static partial class RecycleBin
{
    const uint FoDelete = 3;
    const ushort FofSilent = 0x0004;
    const ushort FofNoConfirmation = 0x0010;
    const ushort FofAllowUndo = 0x0040;
    const ushort FofNoErrorUi = 0x0400;
    const ushort FofWantNukeWarning = 0x4000;

    /// <summary>SHFILEOPSTRUCTW, its strings as pointers so it's blittable; laid out for 64-bit Windows, the only kind Notcho ships for.</summary>
    [StructLayout(LayoutKind.Sequential)]
    struct FileOperation
    {
        public nint Window;
        public uint Function;
        public nint From;
        public nint To;
        public ushort Flags;
        public int AnyAborted;
        public nint NameMappings;
        public nint ProgressTitle;
    }

    [LibraryImport("shell32.dll", EntryPoint = "SHFileOperationW")]
    private static partial int ShFileOperation(ref FileOperation operation);

    /// <summary>Whether the path is on a fixed drive with a letter: those have a Recycle Bin; a share or a removable disk may not.</summary>
    public static bool HasOne(string path)
    {
        try
        {
            var root = Path.GetPathRoot(Path.GetFullPath(path));
            if (root is not { Length: >= 2 } || root[1] != ':')
                return false;
            var drive = new DriveInfo(root);
            return drive.DriveType == DriveType.Fixed;
        }
        catch (Exception e) when (e is ArgumentException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>One file or folder into the bin: true once it's no longer where it was.</summary>
    public static bool Recycle(string path)
    {
        // A list of paths, each ended by a nul and the whole by another: one path, then two nuls.
        var from = Marshal.StringToHGlobalUni(Path.GetFullPath(path) + "\0");
        try
        {
            var operation = new FileOperation
            {
                Function = FoDelete,
                From = from,
                Flags = FofAllowUndo | FofNoConfirmation | FofNoErrorUi | FofSilent | FofWantNukeWarning
            };
            var result = ShFileOperation(ref operation);
            return result == 0 && operation.AnyAborted == 0 && !File.Exists(path) && !Directory.Exists(path);
        }
        finally
        {
            Marshal.FreeHGlobal(from);
        }
    }
}
