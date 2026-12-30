using System.Diagnostics;
using Microsoft.Extensions.Logging;
using Notcho.Platform;
using Shiny;

namespace Notcho.Services;

/// <summary>
/// The disk map: measures the home folder, a disk or a folder picked, only when Scan is pressed, and keeps the map in
/// memory (never stored) for the tab to go down and back up through, biggest first, with a filter by kind. A row moves to
/// the Trash only after its confirmation, through <see cref="MapTrash"/>. The scan belongs to this service, not the tab,
/// so it carries on with the panel closed (held at full speed by <see cref="IBusyWork"/>) until it ends or Stop is pressed.
/// <see cref="Changed"/> is raised on the main thread when what the tab shows changes; the progress of a scan is read by
/// the tab as it ticks, never raised.
/// </summary>
[Singleton]
public sealed class DiskMapService
{
    /// <summary>The tab's id: stored in people's settings, never renamed.</summary>
    public const string TabId = "DiskMap";

    readonly IFileActions? files;
    readonly IFileDialogs? dialogs;
    readonly IBusyWork? busyWork;
    readonly IDispatcher dispatcher;
    readonly ILogger logger;
    readonly TimeProvider time;

    /// <summary>Stops the scan under way; null when none is.</summary>
    CancellationTokenSource? stop;

    public DiskMapService(IEnumerable<IFileActions> files, IEnumerable<IFileDialogs> dialogs, IEnumerable<IBusyWork> busyWork, IDispatcher dispatcher, ILogger<DiskMapService> logger, TimeProvider? time = null)
    {
        this.time = time ?? TimeProvider.System;
        this.files = files.FirstOrDefault();
        this.dialogs = dialogs.FirstOrDefault();
        this.busyWork = busyWork.FirstOrDefault();
        this.dispatcher = dispatcher;
        this.logger = logger;
        this.Trash = new MapTrash(ProtectedPlaces.Here, this.files);
        this.Disks = [];
    }

    /// <summary>The time now, from the clock the service was given, for what the tab says about how long ago.</summary>
    public DateTimeOffset Now => this.time.GetUtcNow();

    /// <summary>Raised on the main thread when a scan starts or ends, the folder shown or the filter changes, or a row is moved.</summary>
    public event EventHandler? Changed;

    /// <summary>What decides whether a row may go to the Trash, and moves it.</summary>
    public MapTrash Trash { get; }

    /// <summary>The file manager's name, for "Show in …"; null where there's no file manager to show things in.</summary>
    public string? FileManagerName => this.files?.FileManagerName;

    /// <summary>The place the next scan measures: the home folder until another is picked.</summary>
    public MapPlace Place { get; private set; } = MapPlaces.Home;

    /// <summary>The disks offered, read again each time the tab opens.</summary>
    public IReadOnlyList<MapPlace> Disks { get; private set; }

    /// <summary>The folder picked with Folder…, offered beside the disks until another is picked.</summary>
    public MapPlace? Picked { get; private set; }

    /// <summary>Whether a folder can be picked: the head has the system's dialog.</summary>
    public bool CanPick => this.dialogs != null;

    /// <summary>The map, or null before the first scan has finished.</summary>
    public MapNode? Root { get; private set; }

    /// <summary>The place the map is of.</summary>
    public MapPlace? Mapped { get; private set; }

    /// <summary>When the map was made.</summary>
    public DateTimeOffset? MappedAt { get; private set; }

    /// <summary>The folder the tab shows.</summary>
    public MapNode? Shown { get; private set; }

    /// <summary>The kind the rows are sized by, or null for everything.</summary>
    public MapKind? Filter { get; private set; }

    /// <summary>The scan under way, for its progress; null when none is.</summary>
    public MapScanner? Scanner { get; private set; }

    public bool Scanning => this.Scanner != null;

    /// <summary>Stop was pressed and the scan is winding down.</summary>
    public bool Stopping { get; private set; }

    /// <summary>The last scan was stopped before it finished, so there's no map of it.</summary>
    public bool Stopped { get; private set; }

    /// <summary>The places show instead of the map, to scan somewhere else; the map stays until the next scan ends.</summary>
    public bool ChoosingPlace { get; private set; }

    /// <summary>The row waiting for its Move to Trash to be confirmed, or null.</summary>
    public MapNode? Confirming { get; private set; }

    /// <summary>A Move to Trash is under way.</summary>
    public bool Trashing { get; private set; }

    /// <summary>What the last Move to Trash came to, with the row's name and size; null before one or once the folder shown changes.</summary>
    public (MapTrashOutcome Outcome, string Name, long Bytes)? LastTrash { get; private set; }

    /// <summary>The tab opened: the disks are read again, as one may have been plugged in or ejected.</summary>
    public void Opened()
    {
        this.Disks = MapPlaces.Disks();
        if (this.Place.Kind == MapPlaceKind.Disk && !this.Disks.Any(d => d.Path == this.Place.Path))
            this.Place = MapPlaces.Home;
    }

    /// <summary>Picks where the next scan measures.</summary>
    public void Choose(MapPlace place)
    {
        this.Place = place;
        this.Raise();
    }

    /// <summary>Asks for a folder with the system's dialog, and picks it to scan.</summary>
    public async Task PickFolderAsync(string title)
    {
        if (this.dialogs == null)
            return;
        var path = await this.dialogs.PickFolderAsync(title);
        if (String.IsNullOrEmpty(path))
            return;
        var name = Path.GetFileName(Path.TrimEndingDirectorySeparator(path));
        this.Picked = new MapPlace(MapPlaceKind.Folder, path, name.Length > 0 ? name : path);
        this.Choose(this.Picked);
    }

    /// <summary>Shows the places to scan somewhere else, or goes back to the map.</summary>
    public void ShowPlaces(bool show)
    {
        this.ChoosingPlace = show && this.Root != null;
        this.Raise();
    }

    /// <summary>Measures <see cref="Place"/>: the only way anything is measured. Does nothing while a scan is under way.</summary>
    public async Task ScanAsync()
    {
        if (this.Scanning)
            return;
        var place = this.Place;
        var scanner = new MapScanner();
        this.Scanner = scanner;
        this.Stopped = false;
        this.Stopping = false;
        this.Confirming = null;
        this.ChoosingPlace = false;
        this.stop = new CancellationTokenSource();
        var token = this.stop.Token;
        using var busy = this.busyWork?.Begin("Measuring a disk map");
        this.Raise();

        using var activity = Usage.Time("diskmap.scan");
        activity?.SetTag("place", place.Kind.ToString().ToLowerInvariant());
        MapNode? root = null;
        try
        {
            root = await Task.Run(() => scanner.Scan(place.Path, token), token);
        }
        catch (Exception ex) when (IsStop(ex))
        {
            this.Stopped = true;
            activity?.SetStatus(ActivityStatusCode.Error, nameof(OperationCanceledException));
        }
        catch (Exception ex)
        {
            this.logger.LogWarning(ex, "The disk map's scan failed");
            this.Stopped = true;
            activity?.SetStatus(ActivityStatusCode.Error, ex.GetType().Name);
        }
        activity?.SetTag("files", scanner.Files);
        activity?.SetTag("folders", scanner.Folders);
        activity?.SetTag("unreadable", scanner.Unreadable);

        if (root != null)
        {
            this.Root = root;
            this.Shown = root;
            this.Mapped = place;
            this.MappedAt = this.time.GetUtcNow();
            this.Filter = null;
            this.LastTrash = null;
        }
        this.Scanner = null;
        this.Stopping = false;
        this.stop.Dispose();
        this.stop = null;
        this.Raise();
    }

    /// <summary>Stops the scan under way; what it measured so far is let go.</summary>
    public void Stop()
    {
        if (this.stop == null || this.Stopping)
            return;
        this.Stopping = true;
        this.stop.Cancel();
        this.Raise();
    }

    /// <summary>Shows a folder of the map: one gone into from its row, or one up the breadcrumbs.</summary>
    public void Open(MapNode folder)
    {
        if (!folder.IsFolder || folder.IsRest || ReferenceEquals(folder, this.Shown))
            return;
        this.Shown = folder;
        this.LastTrash = null;
        this.Raise();
    }

    /// <summary>Sizes the rows by one kind, or by everything again.</summary>
    public void SetFilter(MapKind? kind)
    {
        if (this.Filter == kind)
            return;
        this.Filter = kind;
        this.Raise();
    }

    /// <summary>Shows a row in the file manager: a folder's smaller files show as their folder.</summary>
    public void Reveal(MapNode node) => this.files?.Reveal([MapPlaces.AsShown(node.Path)]);

    /// <summary>Asks to move a row to the Trash: the tab shows the confirmation, naming it and its size.</summary>
    public void AskToTrash(MapNode node)
    {
        if (!this.Trash.Offers(node))
            return;
        this.Confirming = node;
        this.Raise();
    }

    /// <summary>Puts the confirmation away without moving anything.</summary>
    public void CancelTrash()
    {
        this.Confirming = null;
        this.Raise();
    }

    /// <summary>Moves the row confirmed to the Trash, checked again first, and takes it off the map once it's there.</summary>
    public async Task ConfirmTrashAsync()
    {
        if (this.Confirming is not { } node || this.Trashing)
            return;
        this.Confirming = null;
        this.Trashing = true;
        this.Raise();
        var outcome = MapTrashOutcome.Left;
        try
        {
            outcome = await this.Trash.TrashAsync(node);
        }
        catch (Exception ex)
        {
            this.logger.LogWarning(ex, "Moving a disk map row to the Trash failed");
        }
        Usage.Action("diskmap.trash", ("result", outcome.ToString().ToLowerInvariant()), ("kind", node.IsFolder ? "folder" : "file"));
        this.LastTrash = (outcome, node.Name, node.Bytes);
        this.Trashing = false;
        this.Raise();
    }

    /// <summary>Whether an exception is the scan being stopped, as itself or from inside the folders measured side by side.</summary>
    static bool IsStop(Exception ex) => ex switch
    {
        OperationCanceledException => true,
        AggregateException aggregate => aggregate.Flatten().InnerExceptions.All(e => e is OperationCanceledException),
        _ => false
    };

    void Raise()
    {
        if (this.dispatcher.IsDispatchRequired)
            this.dispatcher.Dispatch(() => this.Changed?.Invoke(this, EventArgs.Empty));
        else
            this.Changed?.Invoke(this, EventArgs.Empty);
    }
}
