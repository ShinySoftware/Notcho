using System.ComponentModel;
using System.Diagnostics;
using Microsoft.Extensions.Logging;
using Notcho.Platform;
using Shiny;

namespace Notcho.Services;

/// <summary>What In Use was asked about: files and folders dropped or chosen, or a disk.</summary>
/// <param name="Volume">The disk, when it's a disk; then <paramref name="Paths"/> is its mount.</param>
public sealed record InUseTarget(IReadOnlyList<string> Paths, VolumeReading? Volume);

/// <summary>How the last eject or quit went, for the line under the list.</summary>
public enum InUseOutcome { None, Ejected, EjectFailed, QuitFailed, LookFailed }

/// <summary>
/// In Use: which programs have a file, a folder or a disk open, and the way to quit them and eject the disk. Keeps the
/// disks that can be ejected, what was last asked about and what holds it, one look at a time off the main thread;
/// <see cref="Changed"/> is raised on the main one. A look that's overtaken by another is dropped.
/// </summary>
[Singleton]
public sealed class InUseService
{
    /// <summary>The tab's id.</summary>
    public const string TabId = "InUse";

    /// <summary>A program asked to quit gets this long before the list is looked at again.</summary>
    static readonly TimeSpan QuitSettle = TimeSpan.FromSeconds(1.5);
    /// <summary>A force quit waits this long for its second click.</summary>
    static readonly TimeSpan ConfirmFor = TimeSpan.FromSeconds(3);

    readonly IFileHolders? holders;
    readonly ISystemCounters? counters;
    readonly IDispatcher dispatcher;
    readonly ILogger logger;
    CancellationTokenSource? looking;
    int armedToken;

    public InUseService(IEnumerable<IFileHolders> holders, IEnumerable<ISystemCounters> counters, IDispatcher dispatcher, ILogger<InUseService> logger)
    {
        this.holders = holders.FirstOrDefault();
        this.counters = counters.FirstOrDefault();
        this.dispatcher = dispatcher;
        this.logger = logger;
    }

    /// <summary>Raised on the main thread whenever anything the tab shows changes.</summary>
    public event EventHandler? Changed;

    /// <summary>The head can tell what has files open: without it there's no tab and no drop target.</summary>
    public bool IsSupported => this.holders != null;

    /// <summary>Only this user's programs can be seen: the system's own can hold a disk too.</summary>
    public bool OwnProcessesOnly => this.holders?.OwnProcessesOnly ?? false;

    /// <summary>A folder is looked at through this many of its files at most; null when it's looked at whole.</summary>
    public int? FolderFileLimit => this.holders?.FolderFileLimit;

    /// <summary>The disks that can be ejected (plugged in, disk images, network shares), as last read.</summary>
    public IReadOnlyList<VolumeReading> Disks { get; private set; } = [];

    /// <summary>What's being looked at, or null on the list of disks.</summary>
    public InUseTarget? Target { get; private set; }

    /// <summary>What has the target open, or null while looking (or before a look).</summary>
    public IReadOnlyList<FileHolder>? Holders { get; private set; }

    public bool Looking { get; private set; }

    /// <summary>A disk is being ejected.</summary>
    public bool Ejecting { get; private set; }

    public InUseOutcome Outcome { get; private set; }

    /// <summary>The disk or program <see cref="Outcome"/> is about.</summary>
    public string OutcomeName { get; private set; } = "";

    /// <summary>The program waiting for force quit's second click, or 0.</summary>
    public int ArmedPid { get; private set; }

    public bool CanEject(VolumeReading disk) => this.holders?.CanEject(disk) ?? false;

    /// <summary>Reads the disks again, off the main thread: they come and go as they're plugged in.</summary>
    public void RefreshDisks()
    {
        if (this.counters is not { } source)
            return;
        _ = Task.Run(() =>
        {
            try
            {
                var disks = source.Volumes().Where(this.CanEject).ToList();
                this.Raise(() => this.Disks = disks);
            }
            catch (Exception ex)
            {
                this.logger.LogWarning(ex, "Reading the disks failed");
            }
        });
    }

    /// <summary>Looks at what has these files or folders open; a disk's own folder (its mount) is looked at as the disk.</summary>
    public void Look(IReadOnlyList<string> paths) => this.Start(new InUseTarget(paths, null), keepOutcome: false);

    public void Look(VolumeReading disk) => this.Start(new InUseTarget([disk.Mount], disk), keepOutcome: false);

    /// <summary>Looks at the same again.</summary>
    public void LookAgain()
    {
        if (this.Target is { } target)
            this.Start(target, keepOutcome: false);
    }

    /// <summary>Back to the list of disks.</summary>
    public void Back()
    {
        this.looking?.Cancel();
        this.Target = null;
        this.Holders = null;
        this.Looking = false;
        this.ArmedPid = 0;
        this.Outcome = InUseOutcome.None;
        this.RefreshDisks();
        this.Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <param name="keepOutcome">The line under the list stays: a failed eject's, over the look it starts.</param>
    void Start(InUseTarget target, bool keepOutcome)
    {
        if (this.holders is not { } source)
            return;

        this.looking?.Cancel();
        var cancel = new CancellationTokenSource();
        this.looking = cancel;
        this.Target = target;
        this.Holders = null;
        this.Looking = true;
        this.ArmedPid = 0;
        if (!keepOutcome)
            this.Outcome = InUseOutcome.None;
        this.Changed?.Invoke(this, EventArgs.Empty);

        _ = Task.Run(async () =>
        {
            IReadOnlyList<FileHolder>? found = null;
            var looked = target;
            try
            {
                looked = this.WithDisk(target);
                found = await source.FindAsync(looked.Paths, looked.Volume != null, cancel.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception ex)
            {
                this.logger.LogWarning(ex, "Looking for what has {Paths} open failed", target.Paths);
            }
            this.Raise(() =>
            {
                if (cancel != this.looking)
                    return;
                this.Target = looked;
                this.Looking = false;
                this.Holders = found ?? [];
                if (found == null)
                    this.SetOutcome(InUseOutcome.LookFailed, "");
            });
        });
    }

    /// <summary>
    /// Asks the program to quit, as its own Quit would, then looks again once it's had a moment. When it can't be asked,
    /// says so: force quit is the way then.
    /// </summary>
    public void Quit(FileHolder holder)
    {
        if (this.holders is not { } source)
            return;
        if (!source.Quit(holder.Pid))
        {
            this.SetOutcome(InUseOutcome.QuitFailed, holder.Name);
            this.Changed?.Invoke(this, EventArgs.Empty);
            return;
        }
        this.Outcome = InUseOutcome.None;
        this.dispatcher.DispatchDelayed(QuitSettle, this.LookAgain);
    }

    /// <summary>
    /// The first click arms force quit, which turns the row red and asks; a second within a few seconds kills the program
    /// outright, as Force Quit does, and looks again.
    /// </summary>
    public void ForceQuit(FileHolder holder)
    {
        if (holder.Pid == Environment.ProcessId)
            return;

        if (this.ArmedPid != holder.Pid)
        {
            this.ArmedPid = holder.Pid;
            var token = ++this.armedToken;
            this.Changed?.Invoke(this, EventArgs.Empty);
            this.dispatcher.DispatchDelayed(ConfirmFor, () =>
            {
                if (token != this.armedToken || this.ArmedPid == 0)
                    return;
                this.ArmedPid = 0;
                this.Changed?.Invoke(this, EventArgs.Empty);
            });
            return;
        }

        this.ArmedPid = 0;
        try
        {
            using var process = Process.GetProcessById(holder.Pid);
            process.Kill();
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or Win32Exception or NotSupportedException)
        {
            this.SetOutcome(InUseOutcome.QuitFailed, holder.Name);
        }
        this.dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(300), this.LookAgain);
        this.Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Ejects the disk. If it can't be, what has it open is looked at, so the reason is right there.</summary>
    public async Task EjectAsync(VolumeReading disk)
    {
        if (this.holders is not { } source || this.Ejecting)
            return;

        this.Ejecting = true;
        this.Changed?.Invoke(this, EventArgs.Empty);
        var ejected = false;
        try
        {
            ejected = await source.EjectAsync(disk);
        }
        catch (Exception ex)
        {
            this.logger.LogWarning(ex, "Ejecting {Mount} failed", disk.Mount);
        }
        this.Ejecting = false;

        if (ejected)
        {
            this.SetOutcome(InUseOutcome.Ejected, disk.Name);
            this.Disks = this.Disks.Where(d => d.Mount != disk.Mount).ToList();
            if (this.Target?.Volume?.Mount == disk.Mount)
            {
                this.looking?.Cancel();
                this.Target = null;
                this.Holders = null;
                this.Looking = false;
            }
            this.Changed?.Invoke(this, EventArgs.Empty);
            this.RefreshDisks();
            return;
        }

        this.SetOutcome(InUseOutcome.EjectFailed, disk.Name);
        this.Start(new InUseTarget([disk.Mount], disk), keepOutcome: true);
    }

    /// <summary>
    /// A folder dropped or chosen that is a disk's mount is the disk: looked at whole, and offered to eject. Read off the
    /// main thread, since reading the disks can be slow.
    /// </summary>
    InUseTarget WithDisk(InUseTarget target)
    {
        if (target.Volume != null || target.Paths.Count != 1 || this.counters is not { } source)
            return target;
        var disk = source.Volumes().FirstOrDefault(d => SamePath(d.Mount, target.Paths[0]));
        return disk == null ? target : target with { Volume = disk };
    }

    void SetOutcome(InUseOutcome outcome, string name)
    {
        this.Outcome = outcome;
        this.OutcomeName = name;
    }

    /// <summary>Runs <paramref name="change"/> on the main thread, then says so.</summary>
    void Raise(Action change) => this.dispatcher.Dispatch(() =>
    {
        change();
        this.Changed?.Invoke(this, EventArgs.Empty);
    });

    /// <summary>The same folder, written with or without its closing separator.</summary>
    internal static bool SamePath(string a, string b)
        => String.Equals(Trim(a), Trim(b), OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase);

    static string Trim(string path) => path.Length > 1 ? path.TrimEnd('/', '\\') : path;
}
