using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using AppKit;
using Foundation;
using Shiny;
using Notcho.Platform;

namespace Notcho.MacOS;

/// <summary>
/// lsof, which every Mac has, for what's open: asked about the paths themselves, it's a fraction of a second (a disk's
/// mount covers everything on it; a folder that isn't one is walked with <c>+D</c>). Without root it sees only this
/// user's processes. Apps are named as the Dock names them, asked to quit as their Quit menu would, and disks are
/// ejected as Finder ejects them.
/// </summary>
[Singleton]
sealed class MacFileHolders : IFileHolders
{
    const string Lsof = "/usr/sbin/lsof";
    const int SigTerm = 15;
    static readonly TimeSpan Timeout = TimeSpan.FromSeconds(20);

    public bool OwnProcessesOnly => true;

    public int? FolderFileLimit => null;

    public Task<IReadOnlyList<FileHolder>> FindAsync(IReadOnlyList<string> paths, bool volume, CancellationToken cancel)
        => Task.Run(() => Find(paths, volume, cancel), cancel);

    static IReadOnlyList<FileHolder> Find(IReadOnlyList<string> paths, bool volume, CancellationToken cancel)
    {
        // -w: no warnings about what it can't read; +c 0: whole command names, not their first nine letters.
        var args = new List<string> { "-F", "pcfn", "+c", "0", "-w" };
        foreach (var path in paths)
        {
            // A folder's own path finds only what has the folder itself open; +D walks what's in it. A mount
            // needs neither: lsof takes it as the whole disk.
            if (!volume && Directory.Exists(path))
                args.Add("+D");
            args.Add(path);
        }

        var output = Run(args, cancel);
        var files = FileHolding.ParseLsof(output).Select(f => f with { Name = AppName(f.Pid) ?? f.Name });
        return FileHolding.Gather(files);
    }

    /// <summary>lsof's output; it exits with 1 when it finds nothing, which is an answer, not a failure.</summary>
    static string Run(IReadOnlyList<string> args, CancellationToken cancel)
    {
        var info = new ProcessStartInfo(Lsof)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        foreach (var arg in args)
            info.ArgumentList.Add(arg);

        using var lsof = Process.Start(info) ?? throw new InvalidOperationException("lsof didn't start");
        // Read alongside the wait, so a full pipe doesn't stall it.
        var output = lsof.StandardOutput.ReadToEndAsync(cancel);
        _ = lsof.StandardError.ReadToEndAsync(cancel);
        using var stop = cancel.Register(() => Kill(lsof));
        if (!lsof.WaitForExit(Timeout))
        {
            Kill(lsof);
            throw new TimeoutException("lsof took too long");
        }
        cancel.ThrowIfCancellationRequested();
        return output.Result;
    }

    static void Kill(Process process)
    {
        try
        {
            process.Kill();
        }
        catch (InvalidOperationException)
        {
            // It had finished.
        }
    }

    /// <summary>The app's name as the Dock shows it; null for a process that isn't an app (a shell, a daemon).</summary>
    static string? AppName(int pid)
        => NSRunningApplication.GetRunningApplication(pid)?.LocalizedName is { Length: > 0 } name ? name : null;

    /// <summary>An app is asked to quit as its Quit menu would (it can ask to save); anything else is sent SIGTERM.</summary>
    public bool Quit(int pid)
    {
        if (pid == Environment.ProcessId)
            return false;
        var app = NSRunningApplication.GetRunningApplication(pid);
        if (app != null)
            return app.Terminate();
        return kill(pid, SigTerm) == 0;
    }

    public bool CanEject(VolumeReading volume) => volume.Kind is VolumeKind.External or VolumeKind.Network;

    /// <summary>As Finder ejects it: unmounted, and the disk let go of when it's the last volume on it.</summary>
    public Task<bool> EjectAsync(VolumeReading volume) => Task.Run(() =>
    {
        var url = NSUrl.CreateFileUrl(volume.Mount, true, null);
        return NSWorkspace.SharedWorkspace.UnmountAndEjectDevice(url, out _);
    });

    [DllImport("libc", SetLastError = true)]
    static extern int kill(int pid, int sig);
}
