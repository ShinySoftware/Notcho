using System.Runtime.InteropServices;
using Shiny;
using Notcho.Platform;

namespace Notcho.Windows;

/// <summary>The time since the last input in this session, from GetLastInputInfo (what the screen saver goes by).</summary>
[Singleton]
sealed partial class WindowsIdleTime : IIdleTime
{
    [StructLayout(LayoutKind.Sequential)]
    struct LastInputInfo
    {
        public uint Size;
        public uint Time;
    }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetLastInputInfo(ref LastInputInfo info);

    public TimeSpan? SinceInput()
    {
        var info = new LastInputInfo { Size = (uint)Marshal.SizeOf<LastInputInfo>() };
        if (!GetLastInputInfo(ref info))
            return null;
        // Both are milliseconds since boot in 32 bits, so they wrap every 49.7 days: unsigned subtraction still gives the gap.
        var since = unchecked((uint)Environment.TickCount - info.Time);
        return TimeSpan.FromMilliseconds(since);
    }
}
