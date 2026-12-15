using Microsoft.Extensions.Logging;
using Notcho.Platform;
using Shiny;

namespace Notcho.Services;

/// <summary>
/// The hosts file being edited: the file as it was read, the edits made to it since (a draft the tab and Settings both
/// change), what's wrong with them, and saving them through the head's <see cref="IHostsWriter"/>, which asks for
/// administrator rights. Reading needs none. The file is watched: a change made by another editor is read again at once
/// when nothing is waiting to be saved here, and otherwise stops a save until it's reloaded, so it's never written over.
/// Everything runs on the main thread; <see cref="Changed"/> is raised there.
/// </summary>
[Singleton]
public sealed class HostsService : IDisposable
{
    /// <summary>The tab's id, and Settings' page.</summary>
    public const string TabId = "Hosts";

    readonly HostsSettings settings;
    readonly IHostsWriter? writer;
    readonly IDispatcher dispatcher;
    readonly HostsServiceLocalized l;
    readonly ILogger logger;
    FileSystemWatcher? watcher;
    byte[]? read;

    public HostsService(HostsSettings settings, IEnumerable<IHostsWriter> writers, IDispatcher dispatcher, Notcho.Services.HostsServiceLocalized l, ILogger<HostsService> logger)
    {
        this.settings = settings;
        this.writer = writers.FirstOrDefault();
        this.dispatcher = dispatcher;
        this.l = l;
        this.logger = logger;
        this.HostsPath = this.writer?.HostsPath ?? DefaultPath;
        this.BackupPath = this.writer?.BackupPath ?? Path.Combine(Path.GetDirectoryName(this.HostsPath)!, HostsScripts.BackupName);
    }

    /// <summary>Raised on the main thread when the file is read again, an edit is made, or a save starts or ends.</summary>
    public event EventHandler? Changed;

    /// <summary>The system's hosts file, where there's no writer to say.</summary>
    public static string DefaultPath => OperatingSystem.IsWindows()
        ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "drivers", "etc", "hosts")
        : "/etc/hosts";

    public string HostsPath { get; }

    public string BackupPath { get; }

    /// <summary>The file can be saved from here: the head has a writer. Without one, the tab only shows it.</summary>
    public bool CanWrite => this.writer != null;

    /// <summary>The file with the edits made here: what a save would write.</summary>
    public HostsDocument Document { get; private set; } = HostsDocument.Parse([], NewLine);

    /// <summary>Everything wrong with the entries, and the warnings, worked out again with each edit.</summary>
    public IReadOnlyList<HostsProblem> Problems { get; private set; } = [];

    /// <summary>The file has been read at least once.</summary>
    public bool IsLoaded { get; private set; }

    /// <summary>Why the file couldn't be read, or null.</summary>
    public string? ReadError { get; private set; }

    /// <summary>There are edits waiting to be saved.</summary>
    public bool IsDirty => !this.Document.ToBytes().AsSpan().SequenceEqual(this.read ?? []);

    /// <summary>Nothing changed here is wrong, so the file may be written.</summary>
    public bool CanSave => this.CanWrite && this.IsDirty && !this.ChangedOnDisk && !this.Saving && HostsValidation.CanSave(this.Document, this.Problems);

    /// <summary>Another editor changed the file while there were edits here: they must be dropped (reloaded) to save.</summary>
    public bool ChangedOnDisk { get; private set; }

    /// <summary>A save is waiting on the password prompt or the write.</summary>
    public bool Saving { get; private set; }

    /// <summary>How the last save or restore went, or null before one (and after the next edit).</summary>
    public HostsWriteResult? LastWrite { get; private set; }

    /// <summary>The last write put the backup back.</summary>
    public bool LastWasRestore { get; private set; }

    /// <summary>When the backup was made, or null when there's none.</summary>
    public DateTime? BackupAt => File.Exists(this.BackupPath) ? File.GetLastWriteTime(this.BackupPath) : null;

    static string NewLine => OperatingSystem.IsWindows() ? "\r\n" : "\n";

    /// <summary>The tab or Settings opened: watch the file, and read it if it changed (the watcher may have missed it).</summary>
    public void Refresh()
    {
        this.Watch();
        if (this.IsLoaded)
            this.CheckDisk();
        else
            this.Reload();
    }

    /// <summary>Reads the file again, dropping any edits.</summary>
    public void Reload()
    {
        this.read = this.ReadFile(out var error);
        this.ReadError = error;
        this.IsLoaded = true;
        this.ChangedOnDisk = false;
        this.LastWrite = null;
        this.SetDocument(HostsDocument.Parse(this.read ?? [], NewLine));
    }

    /// <summary>Drops the edits, back to the file as it was read (or as it is now, when another editor changed it).</summary>
    public void Revert()
    {
        if (this.ChangedOnDisk)
        {
            this.Reload();
            return;
        }
        this.LastWrite = null;
        this.SetDocument(HostsDocument.Parse(this.read ?? [], NewLine));
    }

    public void Toggle(int id) => this.Edit(this.Document.Toggle(id));

    public void Replace(int id, HostsEntry entry) => this.Edit(this.Document.Replace(id, entry));

    public void Add(HostsEntry entry) => this.Edit(this.Document.Add(entry));

    public void Remove(int id) => this.Edit(this.Document.Remove(id));

    /// <summary>The problems on one line.</summary>
    public IReadOnlyList<HostsProblem> ProblemsOn(int id) => this.Problems.Where(p => p.LineId == id).ToList();

    /// <summary>
    /// Saves the edits: the file is read once more first, and if it's no longer what was read, nothing is written and
    /// <see cref="ChangedOnDisk"/> says so; the writer checks the same again with administrator rights, just before the
    /// copy. Nothing is written while anything changed here is wrong.
    /// </summary>
    public Task SaveAsync()
    {
        if (!this.CanSave)
            return Task.CompletedTask;
        return this.WriteAsync(this.Document.ToBytes(), restore: false);
    }

    /// <summary>
    /// Puts the backup back in place of the file, dropping any edits; the file it replaces becomes the backup, so a
    /// restore can itself be undone by another.
    /// </summary>
    public Task RestoreBackupAsync()
    {
        if (this.writer == null || this.Saving || !File.Exists(this.BackupPath))
            return Task.CompletedTask;
        byte[] backup;
        try
        {
            backup = File.ReadAllBytes(this.BackupPath);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            this.LastWrite = new HostsWriteResult(HostsWriteOutcome.Failed, e.Message);
            this.Raise();
            return Task.CompletedTask;
        }
        return this.WriteAsync(backup, restore: true);
    }

    async Task WriteAsync(byte[] contents, bool restore)
    {
        var now = this.ReadFile(out _);
        if (!Same(now, this.read))
        {
            this.Underneath(now);
            return;
        }

        var folder = Directory.CreateTempSubdirectory("notcho-hosts-");
        var newFile = Path.Combine(folder.FullName, "hosts.new");
        var readFile = Path.Combine(folder.FullName, "hosts.read");
        this.Saving = true;
        this.LastWasRestore = restore;
        this.Raise();
        HostsWriteResult result;
        try
        {
            await File.WriteAllBytesAsync(newFile, contents).ConfigureAwait(true);
            if (this.read != null)
                await File.WriteAllBytesAsync(readFile, this.read).ConfigureAwait(true);
            result = await this.writer!.WriteAsync(new HostsWriteRequest(newFile, readFile, this.settings.HostsFlushDns, this.l.Prompt)).ConfigureAwait(true);
        }
        catch (Exception e)
        {
            result = new HostsWriteResult(HostsWriteOutcome.Failed, e.Message);
        }
        finally
        {
            TryDelete(folder);
        }

        this.Saving = false;
        this.logger.LogInformation("Hosts: {What} {Outcome} {Detail}", restore ? "restore" : "save", result.Outcome, result.Detail);
        if (result.Outcome == HostsWriteOutcome.Written)
        {
            this.read = this.ReadFile(out var error) ?? contents;
            this.ReadError = error;
            this.LastWrite = result;
            this.SetDocument(HostsDocument.Parse(this.read, NewLine));
            return;
        }
        this.LastWrite = result;
        if (result.Outcome == HostsWriteOutcome.ChangedOnDisk)
            this.Underneath(this.ReadFile(out _));
        else
            this.Raise();
    }

    /// <summary>The file on disk isn't what was read: read it again when there's nothing to lose, else say so.</summary>
    void Underneath(byte[]? now)
    {
        if (this.IsDirty)
        {
            this.ChangedOnDisk = true;
            this.Raise();
            return;
        }
        this.read = now;
        this.ChangedOnDisk = false;
        this.SetDocument(HostsDocument.Parse(now ?? [], NewLine));
    }

    /// <summary>Compares the file with what was read, after the watcher saw it change or when the tab opens.</summary>
    void CheckDisk()
    {
        var now = this.ReadFile(out _);
        if (!Same(now, this.read))
            this.Underneath(now);
    }

    void Edit(HostsDocument document)
    {
        if (ReferenceEquals(document, this.Document))
            return;
        this.LastWrite = null;
        this.SetDocument(document);
    }

    void SetDocument(HostsDocument document)
    {
        this.Document = document;
        this.Problems = HostsValidation.Check(document);
        this.Raise();
    }

    void Raise() => this.Changed?.Invoke(this, EventArgs.Empty);

    /// <summary>The file's bytes; null when there's none, or it can't be read (and why).</summary>
    byte[]? ReadFile(out string? error)
    {
        error = null;
        try
        {
            return File.Exists(this.HostsPath) ? File.ReadAllBytes(this.HostsPath) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            error = e.Message;
            this.logger.LogWarning(e, "Hosts: the file couldn't be read");
            return this.read;
        }
    }

    /// <summary>Watches the file's folder (through <c>/etc</c>'s link to <c>/private/etc</c> on a Mac) for another editor's change.</summary>
    void Watch()
    {
        if (this.watcher != null)
            return;
        try
        {
            var folder = new DirectoryInfo(Path.GetDirectoryName(this.HostsPath)!);
            var real = folder.ResolveLinkTarget(true)?.FullName ?? folder.FullName;
            var watcher = new FileSystemWatcher(real, Path.GetFileName(this.HostsPath))
            {
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size | NotifyFilters.CreationTime
            };
            watcher.Changed += this.OnDiskChange;
            watcher.Created += this.OnDiskChange;
            watcher.Deleted += this.OnDiskChange;
            watcher.Renamed += this.OnDiskChange;
            watcher.EnableRaisingEvents = true;
            this.watcher = watcher;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or PlatformNotSupportedException)
        {
            // Then a change is only noticed when the tab or Settings opens, and before each save.
            this.logger.LogInformation(e, "Hosts: the file can't be watched");
        }
    }

    /// <summary>A moment after the change, on the main thread: an editor may write the file in more than one go.</summary>
    void OnDiskChange(object sender, FileSystemEventArgs e)
        => this.dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(300), () =>
        {
            if (!this.Saving)
                this.CheckDisk();
        });

    static bool Same(byte[]? a, byte[]? b) => a == null || b == null ? a == b : a.AsSpan().SequenceEqual(b);

    static void TryDelete(DirectoryInfo folder)
    {
        try
        {
            folder.Delete(true);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    public void Dispose() => this.watcher?.Dispose();
}
