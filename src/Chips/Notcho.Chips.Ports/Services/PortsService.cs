using System.ComponentModel;
using System.Diagnostics;
using Shiny;
using Notcho.Platform;

namespace Notcho.Services;

/// <summary>What stopping a port's process came to, for the line under the list.</summary>
enum PortStop
{
    Stopped,
    /// <summary>The system wouldn't let Notcho end it (another user's, or the system's).</summary>
    Refused
}

/// <summary>
/// The Ports tab's list: what's listening on this computer, read through the head's <see cref="IListeningPorts"/> only
/// when asked (the tab asks every few seconds while it shows, never in the background), with each process's project
/// folder found once per folder. Stopping asks the process to finish up, then ends it if it's still there a few seconds
/// later. Kept here rather than on the tab, which is built again whenever the list changes.
/// </summary>
[Singleton]
sealed class PortsService
{
    /// <summary>How long a process asked to stop has before it's ended outright.</summary>
    static readonly TimeSpan GraceFor = TimeSpan.FromSeconds(3);
    static readonly TimeSpan PollEvery = TimeSpan.FromMilliseconds(200);
    /// <summary>How long a Stop waits for its second click.</summary>
    static readonly TimeSpan ConfirmFor = TimeSpan.FromSeconds(4);

    readonly IListeningPorts? ports;
    readonly IFileActions? files;
    readonly IPortWatches? watches;
    readonly IDispatcher dispatcher;
    readonly ILauncher launcher;
    /// <summary>Each folder's project, found once: a server's folder seldom becomes a project while Notcho runs.</summary>
    readonly Dictionary<string, string?> projects = new(StringComparer.Ordinal);
    /// <summary>The folders being looked at for a project now, each once however often the list is read meanwhile.</summary>
    readonly HashSet<string> looking = new(StringComparer.Ordinal);
    readonly string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    bool reading;
    int armedToken;

    public PortsService(IEnumerable<IListeningPorts> ports, IEnumerable<IFileActions> files, IEnumerable<IPortWatches> watches, IDispatcher dispatcher, ILauncher launcher)
    {
        this.launcher = launcher;
        this.ports = ports.FirstOrDefault();
        this.files = files.FirstOrDefault();
        this.watches = watches.FirstOrDefault();
        this.dispatcher = dispatcher;
    }

    /// <summary>The list changed, a stop was asked for or answered, or the fold opened: the tab is built again. On the UI thread.</summary>
    public event EventHandler? Changed;

    /// <summary>Whether this head can list listeners at all; the tab isn't offered without.</summary>
    public bool IsSupported => this.ports != null;

    /// <summary>Whether a folder can be shown in the file manager.</summary>
    public bool CanReveal => this.files != null;

    /// <summary>Whether a port can be watched (Uptime runs, through <see cref="IPortWatches"/>); the rows offer Watch only then.</summary>
    public bool CanWatch => this.watches != null;

    /// <summary>Whether the row's port is watched already.</summary>
    public bool IsWatched(PortRow row) => this.watches?.IsWatched(row.Port) == true;

    /// <summary>
    /// Watches the row's port from now on, called by its project's folder (or its process, without one), and draws the
    /// list again so the row shows it. The usage action never says the port, the process or the folder.
    /// </summary>
    public void Watch(PortRow row)
    {
        if (this.watches is not { } watches || watches.IsWatched(row.Port))
            return;
        var name = row.Project is { } project && Path.GetFileName(Path.TrimEndingDirectorySeparator(project)) is { Length: > 0 } folder ? folder : row.ProcessName ?? "";
        var watched = watches.Watch(row.Port, name);
        Usage.Action("ports.watch", ("result", watched ? "watched" : "refused"));
        this.RaiseChanged();
    }

    /// <summary>The last reading, or null until the first is in.</summary>
    public IReadOnlyList<PortRow>? Rows { get; private set; }

    /// <summary>Whether the ports under the fold (the system's, helpers', Notcho's own) are shown. Kept while Notcho runs.</summary>
    public bool ShowOthers { get; private set; }

    /// <summary>The process whose Stop waits for its second click, or 0. The list holds still meanwhile.</summary>
    public int ArmedPid { get; private set; }

    /// <summary>The process being stopped, or 0.</summary>
    public int StoppingPid { get; private set; }

    /// <summary>What the last stop came to, and whose it was, until another is asked for.</summary>
    public (PortStop Result, string Name)? LastStop { get; private set; }

    /// <summary>Reads the list again off the UI thread; the tab is rebuilt only when what it shows has changed.</summary>
    public async Task RefreshAsync()
    {
        if (this.ports is not { } source || this.reading || this.ArmedPid != 0)
            return;
        this.reading = true;
        try
        {
            var rows = await Task.Run(() => PortList.Arrange(source.Read(), this.Project, Environment.ProcessId));
            if (this.Rows is null || !rows.SequenceEqual(this.Rows))
            {
                this.Rows = rows;
                this.RaiseChanged();
            }
        }
        finally
        {
            this.reading = false;
        }
    }

    /// <summary>
    /// Reads the list once now, off the UI thread, with every process's project found before it answers: what the
    /// Assistant's <c>ports_list</c> and <c>ports_stop</c> go by. Neither keeps the reading nor raises <see cref="Changed"/>,
    /// so asking never starts the tab's reading; null on a head that can't list listeners.
    /// </summary>
    public async Task<IReadOnlyList<PortRow>?> ReadNowAsync()
    {
        if (this.ports is not { } source)
            return null;
        return await Task.Run(() => PortList.Arrange(source.Read(), this.ProjectNow, Environment.ProcessId)).ConfigureAwait(false);
    }

    /// <summary>A folder's project, looked for now when it isn't known yet (on a thread that can wait for the disk), and kept.</summary>
    string? ProjectNow(string? folder)
    {
        if (folder is null)
            return null;
        lock (this.projects)
        {
            if (this.projects.TryGetValue(folder, out var known))
                return known;
        }
        var found = ProjectFolder.Find(folder, this.home, ProjectFolder.OnDisk);
        lock (this.projects)
            this.projects[folder] = found;
        return found;
    }

    /// <summary>Opened again: folders are looked at afresh, as one may have become a project since.</summary>
    public void Opened()
    {
        lock (this.projects)
            this.projects.Clear();
        _ = this.RefreshAsync();
    }

    public void ToggleOthers()
    {
        this.ShowOthers = !this.ShowOthers;
        this.RaiseChanged();
    }

    /// <summary>Opens the port in the browser, as <c>http://localhost:port</c>.</summary>
    public void Open(PortRow row)
    {
        Usage.Action("ports.open");
        _ = this.launcher.OpenAsync(new Uri($"http://localhost:{row.Port}/"));
    }

    /// <summary>Shows the project folder (or the process's own, without one) in the file manager.</summary>
    public void Reveal(PortRow row)
    {
        if (this.files is null || (row.Project ?? row.Folder) is not { } folder)
            return;
        Usage.Action("ports.reveal");
        this.files.Reveal([folder]);
    }

    /// <summary>
    /// A Stop clicked: the first click asks (the row says whose process it is and waits a few seconds for a second), the
    /// second stops it. Never Notcho's own process.
    /// </summary>
    public void StopTapped(PortRow row)
    {
        if (row.Pid <= 0 || row.IsNotcho || this.StoppingPid != 0)
            return;
        if (this.ArmedPid == row.Pid)
        {
            this.ArmedPid = 0;
            _ = this.StopAsync(row);
            return;
        }

        this.ArmedPid = row.Pid;
        this.LastStop = null;
        var token = ++this.armedToken;
        this.RaiseChanged();
        this.dispatcher.DispatchDelayed(ConfirmFor, () =>
        {
            if (token != this.armedToken || this.ArmedPid == 0)
                return;
            this.ArmedPid = 0;
            this.RaiseChanged();
        });
    }

    /// <summary>
    /// Stops the row's process as the tab's second click does: asked to finish up, ended a few seconds later if it's still
    /// there, the line under the list saying how it went. Never Notcho's own process, nor one while another is stopping.
    /// The Assistant's <c>ports_stop</c> comes here too.
    /// </summary>
    public async Task<PortStop> StopAsync(PortRow row)
    {
        if (row.Pid <= 0 || row.IsNotcho || row.Pid == Environment.ProcessId || this.StoppingPid != 0)
            return PortStop.Refused;
        this.StoppingPid = row.Pid;
        this.RaiseChanged();
        var result = await Task.Run(() => this.Stop(row.Pid));
        Usage.Action("ports.stop", ("result", result.ToString()));
        this.StoppingPid = 0;
        this.LastStop = (result, row.ProcessName ?? row.Pid.ToString());
        this.RaiseChanged();
        await this.RefreshAsync();
        return result;
    }

    /// <summary>Asks the process to finish up, waits a little, then ends it outright if it's still there.</summary>
    PortStop Stop(int pid)
    {
        if (pid == Environment.ProcessId)
            return PortStop.Refused;
        var asked = this.ports!.AskToStop(pid);
        if (asked == StopRequest.Gone)
            return PortStop.Stopped;
        if (asked == StopRequest.Refused)
            return PortStop.Refused;
        if (asked == StopRequest.Sent && WaitForExit(pid))
            return PortStop.Stopped;
        return Kill(pid);
    }

    /// <summary>Whether the process went within <see cref="GraceFor"/>.</summary>
    static bool WaitForExit(int pid)
    {
        var until = DateTime.UtcNow + GraceFor;
        while (DateTime.UtcNow < until)
        {
            if (!IsRunning(pid))
                return true;
            Thread.Sleep(PollEvery);
        }
        return !IsRunning(pid);
    }

    static bool IsRunning(int pid)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            return !process.HasExited;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            return false;
        }
        catch (Win32Exception)
        {
            // There, but not ours to look at.
            return true;
        }
    }

    static PortStop Kill(int pid)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            process.Kill();
            return PortStop.Stopped;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            // Gone already.
            return PortStop.Stopped;
        }
        catch (Exception ex) when (ex is Win32Exception or NotSupportedException)
        {
            return PortStop.Refused;
        }
    }

    /// <summary>
    /// A folder's project as far as it's known now, never waiting on the disk: an unknown folder is looked at in the
    /// background (<see cref="LookFor"/>), and the list shows without its project until then. Reading a folder can wait on
    /// the system (one in Desktop or Documents asks the person first), and the list mustn't wait with it.
    /// </summary>
    string? Project(string? folder)
    {
        if (folder is null)
            return null;
        lock (this.projects)
        {
            if (this.projects.TryGetValue(folder, out var known))
                return known;
            if (this.looking.Add(folder))
                _ = Task.Run(() => this.LookFor(folder));
        }
        return null;
    }

    /// <summary>Finds a folder's project off the UI thread, and reads the list again once it's known, so its row gets it.</summary>
    void LookFor(string folder)
    {
        var found = ProjectFolder.Find(folder, this.home, ProjectFolder.OnDisk);
        lock (this.projects)
        {
            this.projects[folder] = found;
            this.looking.Remove(folder);
        }
        if (found != null)
            this.dispatcher.Dispatch(() => _ = this.RefreshAsync());
    }

    void RaiseChanged() => this.dispatcher.Dispatch(() => this.Changed?.Invoke(this, EventArgs.Empty));
}
