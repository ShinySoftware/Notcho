using System.Runtime.InteropServices;
using System.Text;

namespace Notcho.Drop;

/// <summary>
/// Marks received files as having come from another computer, as a download is: the quarantine flag on macOS
/// (Gatekeeper then checks an app before it first runs, as it does after AirDrop) and the Mark of the Web on
/// Windows. Nothing on Linux, which has neither. Best effort: a file that can't be marked is still kept.
/// </summary>
public static class DropMarks
{
    public static void MarkDownloaded(string path, string from)
    {
        try
        {
            var files = Directory.Exists(path)
                ? Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories).Prepend(path)
                : [path];
            foreach (var file in files)
                Mark(file, from);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    static void Mark(string path, string from)
    {
        if (OperatingSystem.IsMacOS())
        {
            // flags;seconds since 1970 (hex);agent;event id - the shape the system writes for a download.
            var value = $"0081;{DateTimeOffset.UtcNow.ToUnixTimeSeconds():x8};Notcho;{Guid.NewGuid().ToString().ToUpperInvariant()}";
            var bytes = Encoding.UTF8.GetBytes(value);
            _ = setxattr(path, "com.apple.quarantine", bytes, (nuint)bytes.Length, 0, 0);
        }
        else if (OperatingSystem.IsWindows() && File.Exists(path))
        {
            File.WriteAllText(path + ":Zone.Identifier", $"[ZoneTransfer]\r\nZoneId=3\r\nReferrerUrl=notcho://{from}\r\n");
        }
    }

    [DllImport("libc", SetLastError = true)]
    static extern int setxattr([MarshalAs(UnmanagedType.LPUTF8Str)] string path, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, byte[] value, nuint size, uint position, int options);
}
