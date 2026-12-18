using Microsoft.Extensions.Logging;
using Notcho.Deck;
using Notcho.Platform;

namespace Notcho.Services;

/// <summary>
/// Where a phone's scans go on the computer. Each is kept in Pictures/Notcho as "Scan" and the time (the Mirror's photos
/// are there too), then handed to the photo another feature asked for (<see cref="PhotoRequests"/>), sent to a feature
/// that takes one unasked (<see cref="IPhotoTarget"/>), or put in the File Tray, which holds references, so the scan has
/// to stay somewhere of the person's own. Going to the tray, its text is read by the head's recogniser (Vision on a Mac,
/// Windows' OCR) and kept beside it as a .txt of the same name, in the tray too, to copy or drag out; never put on the
/// clipboard, which holds what the person copied. Everything that touches the other features is done on the main thread.
/// </summary>
[Singleton(AsSelf = true)]
public sealed class ScanService : IScanDesk
{
    /// <summary>The File Tray's tab, opened for a moment when a scan lands in it.</summary>
    const string TrayTabId = "Tray";

    readonly PhotoRequests photos;
    readonly Lazy<IReadOnlyList<IPhotoTarget>> targets;
    readonly FileTrayService tray;
    readonly IScreenCapture? capture;
    readonly IDispatcher dispatcher;
    readonly ILogger logger;
    readonly GuideMarks? guide;

    public ScanService(PhotoRequests photos, IServiceProvider services, FileTrayService tray, IEnumerable<IScreenCapture> captures, IDispatcher dispatcher, ILogger<ScanService> logger, GuideMarks? guide = null)
    {
        this.photos = photos;
        // Asked for only when a phone first needs them: the Assistant behind its target needn't start with the Deck's server.
        this.targets = new(() => services.GetServices<IPhotoTarget>().ToList());
        this.tray = tray;
        this.capture = captures.FirstOrDefault();
        this.dispatcher = dispatcher;
        this.logger = logger;
        this.guide = guide;
        photos.Changed += (_, _) => this.Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Where scans are kept.</summary>
    public static string Folder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Notcho");

    public bool ReadsText => this.capture?.ReadsFileText == true;

    public string? PhotoFor => this.photos.Pending?.For;

    public IReadOnlyList<ScanPlace> Places => this.targets.Value.Where(t => t.IsReady).Select(t => new ScanPlace(t.Id, t.Name)).ToList();

    public event EventHandler? Changed;

    /// <summary>A scan reached a feature, with the tab it shows on: the notch opens there for a moment. Raised on the main thread.</summary>
    public event EventHandler<string>? Arrived;

    public Task<string> KeepAsync(string uploaded, string extension) => Task.Run(() =>
    {
        var folder = Folder;
        Directory.CreateDirectory(folder);
        var path = ScanFiles.PathFor(folder, DateTime.Now, extension);
        File.Move(uploaded, path);
        return path;
    });

    public Task<string?> DeliverAsync(string path) => this.dispatcher.DispatchAsync(() =>
    {
        if (this.photos.Deliver(path) is not { } request)
            return null;
        this.Landed(request.ReturnTab);
        return request.For;
    });

    public async Task<bool> OfferAsync(string placeId, string path)
    {
        var target = this.targets.Value.FirstOrDefault(t => t.Id == placeId && t.IsReady);
        if (target == null)
            return false;
        await this.dispatcher.DispatchAsync(async () =>
        {
            await target.TakeAsync([path]);
            this.Landed(target.TabId);
        });
        return true;
    }

    public async Task<bool> TrayAsync(string path)
    {
        var text = await this.ReadAsync(path).ConfigureAwait(false);
        var files = new List<string> { path };
        if (text.Length > 0)
        {
            var beside = Path.ChangeExtension(path, ".txt");
            await File.WriteAllTextAsync(beside, text + "\n").ConfigureAwait(false);
            files.Add(beside);
        }
        await this.dispatcher.DispatchAsync(() =>
        {
            this.tray.Add(files);
            this.Landed(TrayTabId);
        });
        return text.Length > 0;
    }

    public void Decline() => this.dispatcher.Dispatch(this.photos.Cancel);

    /// <summary>The text in a scan, or nothing where the head can't read it or it fails (the scan goes to the tray anyway).</summary>
    async Task<string> ReadAsync(string path)
    {
        if (this.capture is not { ReadsFileText: true } reader)
            return "";
        try
        {
            using var timing = Usage.Time("scan.read");
            return (await reader.RecogniseFileTextAsync(path, CancellationToken.None).ConfigureAwait(false)).Trim();
        }
        catch (Exception ex)
        {
            this.logger.LogInformation(ex, "Couldn't read the text in a scan");
            return "";
        }
    }

    /// <summary>A scan reached somewhere: Get started hears it, and the notch opens on its tab.</summary>
    void Landed(string? tab)
    {
        this.guide?.Mark(ScanGuide.Scanned);
        Usage.Action("scan.landed");
        if (tab != null)
            this.Arrived?.Invoke(this, tab);
    }
}

/// <summary>The Scan chip's Get started step.</summary>
public static class ScanGuide
{
    /// <summary>A page was scanned on a phone and reached the computer.</summary>
    public const string Scanned = "scan.page";
}
