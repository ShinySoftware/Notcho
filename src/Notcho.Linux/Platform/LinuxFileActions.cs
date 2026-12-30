using System.Text;
using Shiny;
using Notcho.Platform;
using Tmds.DBus.Protocol;

namespace Notcho.Linux;

/// <summary>The GDK clipboard, the freedesktop file manager interface, the desktop's trash, and xdg-open.</summary>
[Singleton]
sealed class LinuxFileActions : IFileActions
{
    readonly LinuxFileActionsLocalized l;

    public LinuxFileActions(Notcho.Linux.LinuxFileActionsLocalized l) => this.l = l;

    /// <summary>A text/uri-list on the clipboard: what file managers read when pasting files.</summary>
    public void Copy(IReadOnlyList<string> paths)
    {
        if (paths.Count == 0 || Gdk.Display.GetDefault() is not { } display)
            return;

        var list = String.Concat(paths.Select(p => new Uri(p).AbsoluteUri + "\r\n"));
        var bytes = GLib.Bytes.New(Encoding.UTF8.GetBytes(list));
        display.GetClipboard().SetContent(Gdk.ContentProvider.NewForBytes("text/uri-list", bytes));
    }

    /// <summary>
    /// org.freedesktop.FileManager1, which Files, Dolphin, Nemo and Caja all answer, selects the files in a
    /// window. Without it, the folder of the first is opened instead.
    /// </summary>
    public void Reveal(IReadOnlyList<string> paths)
    {
        if (paths.Count == 0)
            return;

        _ = this.RevealAsync(paths);
    }

    async Task RevealAsync(IReadOnlyList<string> paths)
    {
        try
        {
            var connection = DBusConnection.Session;
            var message = DBus.Call(
                connection,
                "org.freedesktop.FileManager1",
                "/org/freedesktop/FileManager1",
                "org.freedesktop.FileManager1",
                "ShowItems",
                "ass",
                (ref w) =>
                {
                    w.WriteArray(paths.Select(p => new Uri(p).AbsoluteUri).ToArray());
                    w.WriteString("");
                }
            );
            await connection.CallMethodAsync(message).ConfigureAwait(false);
        }
        catch
        {
            if (Path.GetDirectoryName(paths[0]) is { } folder)
                Command.Start("xdg-open", folder);
        }
    }

    public string FileManagerName => this.l.FileManagerName;

    public void Open(string path) => Command.Start("xdg-open", path);

    public bool CanTrash => true;

    /// <summary>
    /// Each path into the desktop's trash, one at a time off the main thread: through <c>gio trash</c> where GLib's tool is
    /// there (it knows every desktop's rules), else by the freedesktop Trash spec itself (<see cref="FreedesktopTrash"/>).
    /// Never deletes: what neither can put in a trash is left where it is and listed.
    /// </summary>
    public Task<TrashResult> MoveToTrashAsync(IReadOnlyList<string> paths) => Task.Run(() =>
    {
        var gio = new[] { "/usr/bin/gio", "/bin/gio", "/usr/local/bin/gio" }.FirstOrDefault(File.Exists);
        var left = new List<string>();
        var moved = 0;
        foreach (var path in paths)
        {
            var trashed = FreedesktopTrash.Exists(path) && (GioTrash(gio, path) || FreedesktopTrash.Put(path));
            if (trashed)
                moved++;
            else
                left.Add(path);
        }
        return new TrashResult(moved, left);
    });

    /// <summary><c>gio trash</c> on one path: true once it's no longer where it was.</summary>
    static bool GioTrash(string? gio, string path)
    {
        if (gio == null)
            return false;
        Command.Read(TimeSpan.FromMinutes(2), gio, "trash", "--", path);
        return !FreedesktopTrash.Exists(path);
    }

    // No AirDrop counterpart every desktop has; the share button stays out of the tray.
    public string? ShareName => null;

    public string ShareSymbol => "square.and.arrow.up";

    public void Share(IReadOnlyList<string> paths)
    {
    }
}

/// <summary>
/// The freedesktop.org Trash spec, for a desktop without GLib's <c>gio</c>: a file on the home folder's file system goes to
/// <c>$XDG_DATA_HOME/Trash</c>, one on another drive to that drive's own <c>.Trash-&lt;uid&gt;</c> at its top, never copied
/// across. Its <c>.trashinfo</c> (where it was, and when) is written first, by a name nobody else has, so a file manager can
/// put it back; if the move then fails, the info goes and the file stays.
/// </summary>
static class FreedesktopTrash
{
    /// <summary>Whether anything is at the path, a link that points nowhere included.</summary>
    public static bool Exists(string path)
    {
        var entry = new FileInfo(path);
        return entry.Exists || Directory.Exists(path) || entry.LinkTarget != null;
    }

    /// <summary>One file or folder into the trash of its file system: true once it's there.</summary>
    public static bool Put(string path)
    {
        try
        {
            var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var data = Environment.GetEnvironmentVariable("XDG_DATA_HOME") is { Length: > 0 } xdg ? xdg : Path.Combine(home, ".local", "share");
            Directory.CreateDirectory(data);
            var mount = MountOf(full);
            if (mount == MountOf(data))
                return Into(Path.Combine(data, "Trash"), full, full, false);
            var uid = UserId();
            return uid != null && Into(Path.Combine(mount, $".Trash-{uid}"), full, Path.GetRelativePath(mount, full), true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return false;
        }
    }

    /// <summary>Into one trash folder: its info file reserved first under a free name, then the move.</summary>
    /// <param name="recorded">Where it was, as the info file says it: the full path in the home trash, from the drive's top in a drive's.</param>
    static bool Into(string trash, string full, string recorded, bool ownOnly)
    {
        var files = Path.Combine(trash, "files");
        var info = Path.Combine(trash, "info");
        const UnixFileMode Private = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
        if (ownOnly)
            Directory.CreateDirectory(trash, Private);
        Directory.CreateDirectory(files, Private);
        Directory.CreateDirectory(info, Private);

        var text = $"[Trash Info]\nPath={Escape(recorded)}\nDeletionDate={DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss", System.Globalization.CultureInfo.InvariantCulture)}\n";
        var name = Path.GetFileName(full);
        var free = Enumerable.Range(1, 999).Select(n => Candidate(name, n)).FirstOrDefault(c => Reserve(Path.Combine(info, c + ".trashinfo"), text));
        if (free == null)
            return false;
        var target = Path.Combine(files, free);
        var folder = new DirectoryInfo(full);
        var isFolder = folder.Exists && folder.LinkTarget == null;
        try
        {
            if (isFolder)
                Directory.Move(full, target);
            else
                File.Move(full, target);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            File.Delete(Path.Combine(info, free + ".trashinfo"));
            return false;
        }
    }

    /// <summary>The name in the trash: its own, then "name.2.ext" and on while that's taken.</summary>
    static string Candidate(string name, int n)
    {
        if (n == 1)
            return name;
        var extension = Path.GetExtension(name);
        return $"{Path.GetFileNameWithoutExtension(name)}.{n}{extension}";
    }

    /// <summary>Writes the info file only if nobody has that name yet: what the spec has the name taken by.</summary>
    static bool Reserve(string path, string text)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
            using var writer = new StreamWriter(stream);
            writer.Write(text);
            return true;
        }
        catch (IOException)
        {
            return false;
        }
    }

    /// <summary>A path as the info file keeps it: each part URL-escaped, the separators kept.</summary>
    static string Escape(string path)
    {
        var parts = path.Split('/').Select(Uri.EscapeDataString);
        return String.Join('/', parts);
    }

    /// <summary>The mount point a path is on: the longest of <c>/proc/self/mountinfo</c>'s that holds it.</summary>
    static string MountOf(string path)
    {
        var mounts = File.ReadLines("/proc/self/mountinfo")
            .Select(line => line.Split(' '))
            .Where(fields => fields.Length > 4)
            .Select(fields => Unescape(fields[4]));
        return mounts
            .Where(m => m == "/" || path == m || path.StartsWith(m + "/", StringComparison.Ordinal))
            .OrderByDescending(m => m.Length)
            .FirstOrDefault() ?? "/";
    }

    /// <summary>mountinfo's octal escapes (<c>\040</c> for a space) back as characters.</summary>
    static string Unescape(string field)
    {
        var builder = new StringBuilder();
        for (var i = 0; i < field.Length; i++)
        {
            var octal = field[i] == '\\' && i + 3 < field.Length && field.Substring(i + 1, 3).All(c => c is >= '0' and <= '7');
            if (octal)
            {
                builder.Append((char)Convert.ToInt32(field.Substring(i + 1, 3), 8));
                i += 3;
            }
            else
            {
                builder.Append(field[i]);
            }
        }
        return builder.ToString();
    }

    /// <summary>This user's numeric id, from <c>/proc/self/status</c>; null when it can't be read.</summary>
    static string? UserId() => File.ReadLines("/proc/self/status")
        .Where(line => line.StartsWith("Uid:", StringComparison.Ordinal))
        .Select(line => line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).ElementAtOrDefault(1))
        .FirstOrDefault();
}
