using System.Diagnostics;
using Shiny;
using Notcho.Platform;
using global::Windows.ApplicationModel.DataTransfer;
using Clipboard = global::Windows.ApplicationModel.DataTransfer.Clipboard;
using DataPackage = global::Windows.ApplicationModel.DataTransfer.DataPackage;
using DataPackageOperation = global::Windows.ApplicationModel.DataTransfer.DataPackageOperation;
using global::Windows.Storage;
using Launcher = global::Windows.System.Launcher;

namespace Notcho.Windows;

/// <summary>The clipboard as storage items, File Explorer, and the Windows share sheet.</summary>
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
