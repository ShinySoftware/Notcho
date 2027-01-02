using System.Globalization;
using Microsoft.Maui.Controls.Shapes;
using Path = System.IO.Path;
using Shiny.Maui.Controls.Desktop.FileDrop;
using Notcho.Platform;
using Notcho.Views;

namespace Notcho.Services;

/// <summary>
/// Dropping into any folder: files dragged and held still over a Finder window (or the desktop) open that folder's folders
/// at the pointer: the folder itself, where this kind of file went last, the folders inside it and a new folder. Held still
/// on one of them while still dragging opens its folders in turn; let go on one and the files go there, moved on the same
/// disk and copied to another, never over a file that's there. The window goes once the drag ends.
/// </summary>
public sealed partial class HoverService
{
    const double FolderRowHeight = 28;
    const double Still = 4;
    static readonly TimeSpan GoneAfterDrop = TimeSpan.FromMilliseconds(600);

    Point? stillAt;
    DateTimeOffset stillSince;
    DateTimeOffset? droppedAt;

    /// <summary>
    /// Follows a drag for the folders window: opens it after a still rest over a folder's window, follows the pointer in it,
    /// and takes it away once the drag's over. True while it has the pointer, so nothing else is looked for.
    /// </summary>
    bool LookForFolders(IDesktopIcons head, Point pointer, IReadOnlyList<Rect> displays, DateTimeOffset now)
    {
        var carrying = this.windows!.IsButtonDown && this.watchingDrags && this.drag?.Dragged().Count > 0;
        var still = this.stillAt is { } at && Math.Abs(at.X - pointer.X) <= Still && Math.Abs(at.Y - pointer.Y) <= Still;
        if (!still)
        {
            this.stillAt = pointer;
            this.stillSince = now;
        }
        var rested = still && now - this.stillSince >= TimeSpan.FromMilliseconds(this.settings.HoverRest);
        if (this.folders is { } open && this.shown is { } up)
        {
            if (!carrying)
            {
                // The drop (on this window or anywhere) has been let go of: the window goes once its drop has arrived.
                this.droppedAt ??= now;
                if (now - this.droppedAt.Value >= GoneAfterDrop)
                    this.Hide();
                return true;
            }
            this.droppedAt = null;
            if (rested && up.Frame.Contains(pointer) && this.RowAt(open.Rows, new Point(pointer.X - up.Frame.X, pointer.Y - up.Frame.Y)) is { Kind: FolderRowKind.Inside or FolderRowKind.Last } row && Directory.Exists(row.Path))
            {
                this.stillSince = now + TimeSpan.FromDays(1);
                this.ShowFolders(row.Path, up.Frame.Location, displays);
            }
            return true;
        }
        if (!carrying || !rested || this.shown != null)
            return false;
        // Asked once per rest: it may ask the Finder.
        this.stillSince = now + TimeSpan.FromDays(1);
        if (head.FolderAt(pointer) is not { } folder || !Directory.Exists(folder))
            return false;
        this.ShowFolders(folder, new Point(pointer.X + 14, pointer.Y + 14), displays);
        Usage.Action("hover.folders");
        return true;
    }

    void ShowFolders(string folder, Point at, IReadOnlyList<Rect> displays)
    {
        var kind = this.drag?.Dragged() is { Count: > 0 } dragged ? FolderDrop.KindOf(dragged[0], Directory.Exists(dragged[0])) : "file";
        var last = FolderDrop.LastFor(this.settings.HoverFolderLast, kind);
        var rows = FolderDrop.Rows(folder, Inside(folder), last != null && Directory.Exists(last) ? last : null);
        var height = Padding * 2 + HeaderHeight + rows.Count * FolderRowHeight;
        var display = HoverRules.DisplayOf(displays, new Rect(at.X, at.Y, 1, 1));
        var frame = HoverRules.Inside(new Rect(at.X, at.Y, Width, height), display);
        var stack = new VerticalStackLayout { Spacing = 0 };
        stack.Add(Header("folder", this.l.DropIntoFormat(Path.GetFileName(folder.TrimEnd(Path.DirectorySeparatorChar)) is { Length: > 0 } name ? name : folder)));
        foreach (var row in rows)
            stack.Add(this.FolderRowView(row));
        this.folders = (folder, rows);
        this.droppedAt = null;
        this.Show(frame, frame, null, stack);
    }

    static IEnumerable<string> Inside(string folder)
    {
        try
        {
            return Directory.EnumerateDirectories(folder).Take(200).ToList();
        }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException)
        {
            return [];
        }
    }

    View FolderRowView(FolderRow row)
    {
        var (symbol, text) = row.Kind switch
        {
            FolderRowKind.Here => ("arrow.down.circle", this.l.Here),
            FolderRowKind.Last => ("clock.arrow.circlepath", this.l.LastFormat(Path.GetFileName(row.Path.TrimEnd(Path.DirectorySeparatorChar)))),
            FolderRowKind.NewFolder => ("folder.badge.plus", this.l.NewFolder),
            _ => ("folder", Path.GetFileName(row.Path.TrimEnd(Path.DirectorySeparatorChar)))
        };
        var image = Ui.Symbol(symbol, 12, row.Kind == FolderRowKind.Inside ? Ui.Blue : Ui.Secondary);
        image.VerticalOptions = LayoutOptions.Center;
        var label = Ui.Label(text, 12, color: Ui.Text);
        label.LineBreakMode = LineBreakMode.TailTruncation;
        label.VerticalOptions = LayoutOptions.Center;
        return new Border
        {
            StrokeThickness = 0,
            BackgroundColor = Colors.Transparent,
            StrokeShape = new RoundRectangle { CornerRadius = 6 },
            HeightRequest = FolderRowHeight,
            Padding = new Thickness(6, 0),
            Content = new Grid
            {
                ColumnSpacing = 8,
                ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star)],
                Children = { image.At(column: 0), label.At(column: 1) }
            }
        };
    }

    /// <summary>The row at a point in the window's own points; null over the header or past the rows.</summary>
    FolderRow? RowAt(IReadOnlyList<FolderRow> rows, Point inWindow)
    {
        var index = (int)Math.Floor((inWindow.Y - Padding - HeaderHeight) / FolderRowHeight);
        return index >= 0 && index < rows.Count ? rows[index] : null;
    }

    void DroppedOnFolders(FileDropEventArgs e)
    {
        if (this.folders is not { } open)
            return;
        var paths = e.Files.Select(f => f.FullPath).OfType<string>().ToList();
        var row = this.RowAt(open.Rows, e.Position) ?? open.Rows[0];
        this.Hide();
        if (paths.Count == 0)
            return;
        var untitled = this.l.UntitledFolder;
        _ = Task.Run(() => this.PutInto(row, paths, untitled));
    }

    /// <summary>Moves or copies the files into the row's folder (made first when it's a new one), and remembers where they went.</summary>
    void PutInto(FolderRow row, IReadOnlyList<string> paths, string untitled)
    {
        var moved = 0;
        var copied = 0;
        try
        {
            var folder = row.Path;
            if (row.Kind == FolderRowKind.NewFolder)
            {
                folder = FolderDrop.NewFolder(row.Path, untitled, p => File.Exists(p) || Directory.Exists(p));
                Directory.CreateDirectory(folder);
            }
            // Its kind is read before it moves.
            var kind = FolderDrop.KindOf(paths[0], Directory.Exists(paths[0]));
            var roots = DriveInfo.GetDrives().Where(d => d.IsReady).Select(d => d.RootDirectory.FullName).ToList();
            foreach (var path in paths.Where(p => !IsInside(folder, p)))
            {
                var isFolder = Directory.Exists(path);
                var target = FolderDrop.Target(folder, Path.GetFileName(path.TrimEnd(Path.DirectorySeparatorChar)), p => File.Exists(p) || Directory.Exists(p), isFolder);
                if (FolderDrop.Moves(path, folder, roots))
                {
                    if (isFolder)
                        Directory.Move(path, target);
                    else
                        File.Move(path, target);
                    moved++;
                }
                else
                {
                    Copy(path, target, isFolder);
                    copied++;
                }
            }
            this.dispatcher.Dispatch(() => this.settings.HoverFolderLast = FolderDrop.Remember(this.settings.HoverFolderLast, kind, folder));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Usage.Action("hover.folders.failed", ("error", e.GetType().Name));
        }
        Usage.Action("hover.folders.drop", ("moved", moved.ToString(CultureInfo.InvariantCulture)), ("copied", copied.ToString(CultureInfo.InvariantCulture)), ("row", row.Kind.ToString()));
    }

    /// <summary>The folder is the path itself or inside it: a folder is never put into itself.</summary>
    static bool IsInside(string folder, string path)
    {
        var full = Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var of = Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        return full.StartsWith(of, StringComparison.Ordinal);
    }

    static void Copy(string from, string to, bool isFolder)
    {
        if (!isFolder)
        {
            File.Copy(from, to, overwrite: false);
            return;
        }
        Directory.CreateDirectory(to);
        foreach (var file in Directory.EnumerateFiles(from))
            File.Copy(file, Path.Combine(to, Path.GetFileName(file)), overwrite: false);
        foreach (var inner in Directory.EnumerateDirectories(from).Where(d => !new DirectoryInfo(d).Attributes.HasFlag(FileAttributes.ReparsePoint)))
            Copy(inner, Path.Combine(to, Path.GetFileName(inner)), true);
    }
}
