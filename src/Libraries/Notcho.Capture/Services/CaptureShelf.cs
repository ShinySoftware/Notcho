using Shiny;
using Notcho.Platform;

namespace Notcho.Services;

/// <summary>A capture in the latest captures.</summary>
public sealed record CaptureFile(string Path, CaptureKind Kind)
{
    public string Name => System.IO.Path.GetFileName(this.Path);
}

/// <summary>
/// Where screenshots and recordings are saved, and the latest of them, for every chip that saves one: the Capture tab's
/// own, and a mirrored device's from AirPlay. The Capture tab lists them and opens on each new one.
/// </summary>
[Singleton]
public sealed class CaptureShelf
{
    /// <summary>How many captures are kept track of.</summary>
    const int RecentKept = 12;

    readonly IScreenCapture? capture;
    readonly CaptureShelfSettings settings;
    readonly IDispatcher dispatcher;

    /// <summary>Tells Get started when the person has done one of its steps.</summary>
    readonly GuideMarks? guide;

    public CaptureShelf(IEnumerable<IScreenCapture> captures, CaptureShelfSettings settings, IDispatcher dispatcher, GuideMarks? guide = null)
    {
        this.guide = guide;
        this.capture = captures.FirstOrDefault();
        this.settings = settings;
        this.dispatcher = dispatcher;
    }

    /// <summary>A capture was saved. Raised on the main thread.</summary>
    public event EventHandler<CaptureFile>? Added;

    static string Home => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    /// <summary>The folder captures are saved to (see <see cref="CaptureFiles.Folder"/>).</summary>
    public string Folder => CaptureFiles.Folder(this.settings.CaptureFolder, this.capture?.SystemFolder, Home, Directory.Exists);

    /// <summary>The folder chosen in the Capture tab; empty for where the system saves its own screenshots.</summary>
    public string ChosenFolder
    {
        get => this.settings.CaptureFolder;
        set => this.settings.CaptureFolder = value;
    }

    /// <summary>The capture folder, made if it isn't there yet.</summary>
    public string ReadyFolder()
    {
        var folder = this.Folder;
        Directory.CreateDirectory(folder);
        return folder;
    }

    /// <summary>A new file's path in the capture folder, made if it isn't there yet: "name (2).ext" and on when the name's taken.</summary>
    public string NewPath(string name) => CaptureFiles.Unique(this.ReadyFolder(), name, File.Exists);

    /// <summary>The latest captures still on disk, newest first.</summary>
    public IReadOnlyList<CaptureFile> Recent => this.settings.CaptureRecent
        .Where(File.Exists)
        .Select(p => new CaptureFile(p, CaptureFiles.KindOf(p)))
        .ToList();

    /// <summary>A saved capture joins the latest, and <see cref="Added"/> announces it.</summary>
    public void Add(string path)
    {
        this.settings.CaptureRecent = this.settings.CaptureRecent.Where(p => p != path).Prepend(path).Take(RecentKept).ToList();
        var file = new CaptureFile(path, CaptureFiles.KindOf(path));
        if (file.Kind == CaptureKind.Screenshot)
            this.guide?.Mark(CaptureLibrary.ScreenshotTaken);
        if (this.dispatcher.IsDispatchRequired)
            this.dispatcher.Dispatch(() => this.Added?.Invoke(this, file));
        else
            this.Added?.Invoke(this, file);
    }

    /// <summary>Takes a capture off the list, leaving the file where it is.</summary>
    public void Forget(string path) => this.settings.CaptureRecent = this.settings.CaptureRecent.Where(p => p != path).ToList();
}
