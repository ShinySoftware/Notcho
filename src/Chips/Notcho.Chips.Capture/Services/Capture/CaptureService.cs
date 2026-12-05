using Notcho.Services.Deck;
using Microsoft.Extensions.Logging;
using Shiny;
using Shiny.MovieConvert;
using Notcho.Platform;

namespace Notcho.Services;

/// <summary>What a recording is saved as.</summary>
public enum CaptureOutput
{
    Movie,
    /// <summary>An animated GIF: recorded as a movie, then made into a GIF once it stops (see <see cref="GifPlan"/>).</summary>
    Gif
}

/// <summary>Where a capture is up to.</summary>
public enum CaptureState
{
    Idle,
    /// <summary>The panel folding away, and the area or window being picked.</summary>
    Choosing,
    /// <summary>A recording picked, its controls on screen, waiting for Record.</summary>
    Ready,
    /// <summary>The delay before it's taken.</summary>
    CountingDown,
    /// <summary>A screenshot being taken and saved.</summary>
    Capturing,
    Recording,
    /// <summary>A recording stopped, its file being finished (and made into a GIF).</summary>
    Finishing
}

/// <summary>A capture in the tab's list.</summary>
public sealed record CaptureFile(string Path, CaptureKind Kind)
{
    public string Name => System.IO.Path.GetFileName(this.Path);
}

/// <summary>
/// The Capture tab's screenshots and screen recordings, taken through the head's <see cref="IScreenCapture"/>: picking
/// what to capture, the countdown, the recording and its stop, making a GIF of it, and the latest captures with what
/// can be done with them (copy, reveal, the File Tray, the Converter).
/// </summary>
/// <remarks>
/// One capture at a time. Everything here changes on the main thread; <see cref="Changed"/> is raised there too.
/// </remarks>
[Singleton]
public sealed class CaptureService
{
    /// <summary>How many captures the tab keeps track of.</summary>
    const int RecentKept = 12;
    /// <summary>Time for the panel to fold back to the peek, so it's out of the way before anything is picked.</summary>
    static readonly TimeSpan FoldDelay = TimeSpan.FromMilliseconds(250);

    readonly IScreenCapture? capture;
    readonly CaptureChoices settings;
    readonly IClipboardWatcher clipboard;
    readonly IFileDialogs dialogs;
    readonly FileTrayService tray;
    readonly ConverterService converter;
    readonly IDispatcher dispatcher;
    readonly TimeProvider time;
    readonly ILogger<CaptureService> logger;
    readonly CaptureServiceLocalized l;
    readonly IMovieConverter movies = new MovieConverter();
    readonly Dictionary<string, byte[]?> thumbnails = new();
    readonly HashSet<string> thumbnailing = [];
    readonly Lazy<bool> canMakeGif;

    CancellationTokenSource? cancel;
    ICaptureRecording? recording;
    /// <summary>The recording's controls on screen, from its pick until it's saved or called off.</summary>
    IRecordingControls? controls;
    /// <summary>The recording's movie, and where it ends up: the same file, or a GIF made from it.</summary>
    (string Movie, string Final, bool Gif)? pending;
    DateTimeOffset lastProgress;

    public CaptureService(
        IEnumerable<IScreenCapture> captures,
        CaptureChoices settings,
        IClipboardWatcher clipboard,
        IFileDialogs dialogs,
        FileTrayService tray,
        ConverterService converter,
        IDispatcher dispatcher,
        TimeProvider time,
        ILogger<CaptureService> logger,
        Notcho.Services.CaptureServiceLocalized l)
    {
        this.l = l;
        this.capture = captures.FirstOrDefault();
        this.settings = settings;
        this.clipboard = clipboard;
        this.dialogs = dialogs;
        this.tray = tray;
        this.converter = converter;
        this.dispatcher = dispatcher;
        this.time = time;
        this.logger = logger;
        this.canMakeGif = new(() => this.capture != null
            && VideoContainerExtensions.TryParseFromPath(this.capture.MovieExtension, out var container)
            && this.movies.CanConvert(container, VideoContainer.Gif));
    }

    /// <summary>The head can capture, so there's a Capture tab.</summary>
    public bool IsAvailable => this.capture != null;

    /// <summary>Something the tab shows changed. Raised on the main thread.</summary>
    public event EventHandler? Changed;

    /// <summary>A capture was saved: the panel opens on it for a moment.</summary>
    public event EventHandler<CaptureFile>? Captured;

    public CaptureState State { get; private set; }

    /// <summary>Not idle: picking, counting down, recording or finishing.</summary>
    public bool IsBusy => this.State != CaptureState.Idle;

    /// <summary>The seconds left before the capture, while counting down.</summary>
    public int CountdownLeft { get; private set; }

    /// <summary>0..1 while a GIF is being made of a recording.</summary>
    public double? Progress { get; private set; }

    /// <summary>What went wrong last, or why a recording ended on its own; cleared by the next capture.</summary>
    public string? Message { get; private set; }

    /// <summary>The recording's length so far.</summary>
    public TimeSpan Elapsed => this.recording?.Elapsed ?? TimeSpan.Zero;

    /// <summary>Whether the closed notch shows the capture: counting down, recording or finishing a recording.</summary>
    public bool ShowsInPeek => this.State is CaptureState.Ready or CaptureState.CountingDown or CaptureState.Recording or CaptureState.Finishing;

    /// <summary>The closed notch's text: the countdown, the recording's length, or how far the GIF is.</summary>
    public string PeekText => this.State switch
    {
        CaptureState.Ready => this.l.Ready,
        CaptureState.CountingDown => this.CountdownLeft.ToString(),
        CaptureState.Recording => Durations.Elapsed(this.Elapsed),
        CaptureState.Finishing => this.Progress is { } p ? $"{p * 100:0}%" : "…",
        _ => ""
    };

    // ---------------------------------------------------------------------------------------------
    // What the head can do
    // ---------------------------------------------------------------------------------------------

    public bool Supports(CaptureMode mode, CaptureScope scope) => this.capture?.Supports(mode, scope) == true;

    public CaptureExtras Extras(CaptureMode mode) => this.capture?.Extras(mode) ?? CaptureExtras.None;

    public string? Note => this.capture?.Note;

    public bool ChoosesWindowsOnScreen => this.capture?.ChoosesWindowsOnScreen ?? true;

    public Task<IReadOnlyList<CaptureWindow>> WindowsAsync() => this.capture?.WindowsAsync() ?? Task.FromResult<IReadOnlyList<CaptureWindow>>([]);

    public IReadOnlyList<CaptureDisplay> Displays => this.capture?.Displays ?? [];

    /// <summary>The windows to pick from, while the tab lists them (a head that doesn't pick them on screen); else null.</summary>
    public IReadOnlyList<CaptureWindow>? WindowList { get; private set; }

    /// <summary>Lists the windows in the tab, to pick one to capture.</summary>
    public async Task ListWindowsAsync()
    {
        if (this.capture == null)
            return;
        try
        {
            this.WindowList = await this.capture.WindowsAsync();
        }
        catch (Exception ex)
        {
            this.logger.LogWarning(ex, "Couldn't list the windows");
            this.Message = this.l.CouldntListWindowsFormat(ex.Message);
            this.WindowList = null;
        }
        this.OnChanged();
    }

    public void CloseWindowList()
    {
        this.WindowList = null;
        this.OnChanged();
    }

    /// <summary>A recording can be made into a GIF here: AVFoundation on macOS, ffmpeg elsewhere.</summary>
    public bool CanMakeGif => this.canMakeGif.Value;

    public CapturePermission Permission => this.capture?.Permission ?? CapturePermission.Denied;

    public string? PermissionSettingsName => this.capture?.PermissionSettingsName;

    /// <summary>Asks the system to let Notcho see the screen.</summary>
    public async Task RequestPermissionAsync()
    {
        if (this.capture != null)
            await this.capture.RequestPermissionAsync();
        this.OnChanged();
    }

    public void OpenPermissionSettings() => this.capture?.OpenPermissionSettings();

    // ---------------------------------------------------------------------------------------------
    // Choices, kept as last left
    // ---------------------------------------------------------------------------------------------

    public CaptureMode Mode
    {
        get => Enum.TryParse<CaptureMode>(this.settings.CaptureMode, out var mode) ? mode : CaptureMode.Screenshot;
        set => this.Choose(() => this.settings.CaptureMode = value.ToString());
    }

    /// <summary>What a recording is saved as. Always a movie where a GIF can't be made.</summary>
    public CaptureOutput Output
    {
        get => this.CanMakeGif && Enum.TryParse<CaptureOutput>(this.settings.CaptureOutput, out var output) ? output : CaptureOutput.Movie;
        set => this.Choose(() => this.settings.CaptureOutput = value.ToString());
    }

    /// <summary>The display a whole screen is captured from: the one chosen, while it's connected, else the primary.</summary>
    public CaptureDisplay? Display
    {
        get
        {
            var displays = this.Displays;
            return displays.FirstOrDefault(d => d.Id == this.settings.CaptureDisplay) ?? displays.FirstOrDefault(d => d.IsPrimary) ?? displays.FirstOrDefault();
        }
    }

    /// <summary>The next display along, round to the first after the last.</summary>
    public void NextDisplay()
    {
        var displays = this.Displays;
        if (displays.Count < 2)
            return;
        var at = displays.ToList().FindIndex(d => d.Id == this.Display?.Id);
        this.Choose(() => this.settings.CaptureDisplay = displays[(at + 1) % displays.Count].Id);
    }

    public bool ShowCursor
    {
        get => this.settings.CaptureCursor;
        set => this.Choose(() => this.settings.CaptureCursor = value);
    }

    public bool SystemAudio
    {
        get => this.settings.CaptureSystemAudio;
        set => this.Choose(() => this.settings.CaptureSystemAudio = value);
    }

    public bool Microphone
    {
        get => this.settings.CaptureMicrophone;
        set => this.Choose(() => this.settings.CaptureMicrophone = value);
    }

    /// <summary>The delays offered, in seconds.</summary>
    public static readonly IReadOnlyList<int> Delays = [0, 3, 5, 10];

    public int Delay => (int)this.settings.CaptureDelay;

    /// <summary>The next delay along, round to none after the longest.</summary>
    public void NextDelay()
    {
        var at = Delays.ToList().IndexOf(this.Delay);
        this.Choose(() => this.settings.CaptureDelay = Delays[(at + 1) % Delays.Count]);
    }

    void Choose(Action set)
    {
        set();
        this.OnChanged();
    }

    // ---------------------------------------------------------------------------------------------
    // Where captures go
    // ---------------------------------------------------------------------------------------------

    static string Home => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    /// <summary>The folder captures are saved to (see <see cref="CaptureFiles.Folder"/>).</summary>
    public string Folder => CaptureFiles.Folder(this.settings.CaptureFolder, this.capture?.SystemFolder, Home, Directory.Exists);

    /// <summary>A folder was chosen in the tab, rather than the system's screenshot folder.</summary>
    public bool HasChosenFolder => !String.IsNullOrEmpty(this.settings.CaptureFolder);

    /// <summary>Asks for a folder to save captures to.</summary>
    public async Task ChooseFolderAsync()
    {
        var chosen = await this.dialogs.PickFolderAsync(this.l.ChooseFolder);
        if (chosen != null)
            this.Choose(() => this.settings.CaptureFolder = chosen);
    }

    /// <summary>Back to saving where the system saves its own screenshots.</summary>
    public void UseSystemFolder() => this.Choose(() => this.settings.CaptureFolder = "");

    // ---------------------------------------------------------------------------------------------
    // Capturing
    // ---------------------------------------------------------------------------------------------

    /// <summary>
    /// Takes a capture in the chosen mode: folds the panel away, has the area or window picked (or takes the window
    /// given), counts down, then takes the screenshot or starts the recording.
    /// </summary>
    /// <param name="foldAway">Folds the panel back to the peek, so it isn't in the way or in the shot.</param>
    /// <param name="window">A window picked from the tab's list, on a head that doesn't pick them on screen.</param>
    public async Task StartAsync(CaptureScope scope, Action foldAway, CaptureWindow? window = null)
    {
        if (this.capture is not { } platform || this.IsBusy)
            return;

        this.Message = null;
        this.WindowList = null;
        // Busy from here, before the permission prompt can wait: a second click meanwhile doesn't start a second capture.
        this.Set(CaptureState.Choosing);
        var granted = false;
        try
        {
            granted = await this.EnsurePermissionAsync(platform);
        }
        finally
        {
            if (!granted)
                this.Set(CaptureState.Idle);
        }
        if (!granted)
            return;

        var mode = this.Mode;
        var cancel = this.cancel = new CancellationTokenSource();
        foldAway();
        try
        {
            await Task.Delay(FoldDelay, cancel.Token);
            var target = window != null
                ? new CaptureTarget(CaptureScope.Window, WindowId: window.Id, Name: window.Title)
                : await platform.ChooseAsync(scope, this.Display?.Id, cancel.Token);
            // A screenshot's pick stays lit until it's clicked to take it; clicked elsewhere, it's picked again.
            while (target != null && mode == CaptureMode.Screenshot && window == null)
            {
                var confirm = await platform.ConfirmAsync(target, cancel.Token);
                if (confirm == CaptureConfirm.Take)
                    break;
                target = confirm == CaptureConfirm.Again ? await platform.ChooseAsync(scope, this.Display?.Id, cancel.Token) : null;
            }
            if (target == null)
            {
                this.Set(CaptureState.Idle);
                return;
            }

            if (mode == CaptureMode.Screenshot)
            {
                await this.CountDownAsync(cancel.Token);
                await this.ScreenshotAsync(platform, target, cancel.Token);
            }
            else if (platform.ShowRecordingControls(target) is { } controls)
            {
                await this.ArmAsync(platform, target, controls, cancel.Token);
            }
            else
            {
                await this.CountDownAsync(cancel.Token);
                await this.RecordAsync(platform, target, cancel.Token);
            }
        }
        catch (OperationCanceledException)
        {
            this.Set(CaptureState.Idle);
        }
        catch (Exception ex)
        {
            this.logger.LogWarning(ex, "Capture failed");
            this.Message = ex.Message;
            this.Set(CaptureState.Idle);
        }
    }

    /// <summary>Stops the recording, or calls off a capture still being picked or counted down.</summary>
    public async Task StopAsync()
    {
        if (this.State is CaptureState.Choosing or CaptureState.Ready or CaptureState.CountingDown)
            this.cancel?.Cancel();
        else if (this.State == CaptureState.Recording)
            await this.FinishAsync(null);
    }

    /// <summary>
    /// Granted, or asked for now (the first time, the system's own prompt). Otherwise the tab shows why it can't
    /// capture, and the way to Settings.
    /// </summary>
    async Task<bool> EnsurePermissionAsync(IScreenCapture platform)
    {
        if (platform.Permission == CapturePermission.Granted)
            return true;
        var granted = await platform.RequestPermissionAsync();
        if (!granted)
            this.OnChanged();
        return granted;
    }

    /// <summary>
    /// A recording with controls on screen: they wait for Record, count down, and start it; Stop on them finishes
    /// it, as the tab's and the notch's do. Until Record, the rest of the screen is the user's.
    /// </summary>
    async Task ArmAsync(IScreenCapture platform, CaptureTarget target, IRecordingControls controls, CancellationToken cancellationToken)
    {
        this.controls = controls;
        var start = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        controls.StartPressed += (_, _) => start.TrySetResult(true);
        controls.CancelPressed += (_, _) =>
        {
            start.TrySetResult(false);
            this.dispatcher.Dispatch(() => _ = this.StopAsync());
        };
        controls.StopPressed += (_, _) => this.dispatcher.Dispatch(() => _ = this.StopAsync());
        controls.Show(RecordingControlsState.Ready);
        this.Set(CaptureState.Ready);

        using (cancellationToken.Register(() => start.TrySetCanceled()))
        {
            if (!await start.Task)
            {
                this.Set(CaptureState.Idle);
                return;
            }
        }
        await this.CountDownAsync(cancellationToken);
        await this.RecordAsync(platform, target, cancellationToken);
        controls.Show(RecordingControlsState.Recording);
    }

    /// <summary>Takes the on-screen controls away, if there are any.</summary>
    void CloseControls()
    {
        var controls = this.controls;
        this.controls = null;
        controls?.Close();
    }

    async Task CountDownAsync(CancellationToken cancellationToken)
    {
        for (var left = this.Delay; left > 0; left--)
        {
            this.CountdownLeft = left;
            this.controls?.Show(RecordingControlsState.CountingDown, left);
            this.Set(CaptureState.CountingDown);
            await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken);
        }
        this.CountdownLeft = 0;
    }

    CaptureSettings Settings(CaptureMode mode, bool sound)
    {
        var extras = this.Extras(mode);
        return new CaptureSettings(
            ShowCursor: !extras.HasFlag(CaptureExtras.Cursor) || this.ShowCursor,
            SystemAudio: sound && extras.HasFlag(CaptureExtras.SystemAudio) && this.SystemAudio,
            Microphone: sound && extras.HasFlag(CaptureExtras.Microphone) && this.Microphone
        );
    }

    async Task ScreenshotAsync(IScreenCapture platform, CaptureTarget target, CancellationToken cancellationToken)
    {
        this.Set(CaptureState.Capturing);
        var folder = this.ReadyFolder();
        var path = CaptureFiles.Unique(folder, CaptureFiles.ScreenshotName(this.time.GetLocalNow().DateTime), File.Exists);
        await platform.ScreenshotAsync(target, this.Settings(CaptureMode.Screenshot, sound: false), path, cancellationToken);
        this.Saved(path);
    }

    async Task RecordAsync(IScreenCapture platform, CaptureTarget target, CancellationToken cancellationToken)
    {
        var gif = this.Output == CaptureOutput.Gif;
        var now = this.time.GetLocalNow().DateTime;
        var folder = this.ReadyFolder();
        var final = CaptureFiles.Unique(folder, CaptureFiles.RecordingName(now, gif ? ".gif" : platform.MovieExtension), File.Exists);
        // A GIF is recorded as a movie first, out of sight, and made into the GIF once it stops.
        var movie = gif ? TempMovie(platform.MovieExtension) : final;

        // A GIF has no sound, so none is recorded for it.
        var recording = await platform.RecordAsync(target, this.Settings(CaptureMode.Record, sound: !gif), movie, cancellationToken);
        this.recording = recording;
        this.pending = (movie, final, gif);
        recording.Ended += (_, why) => this.dispatcher.Dispatch(() => _ = this.FinishAsync(why));
        this.Set(CaptureState.Recording);
    }

    static string TempMovie(string extension)
    {
        var folder = Path.Combine(Path.GetTempPath(), "Notcho");
        Directory.CreateDirectory(folder);
        return Path.Combine(folder, $"capture-{Guid.NewGuid():N}{extension}");
    }

    /// <summary>Stops the recording (if it hasn't stopped itself), finishes the file, and makes the GIF of it if that was asked for.</summary>
    async Task FinishAsync(string? why)
    {
        if (this.State != CaptureState.Recording || this.recording is not { } recording || this.pending is not { } pending)
            return;

        this.Progress = null;
        this.controls?.Show(RecordingControlsState.Finishing);
        this.Set(CaptureState.Finishing);
        try
        {
            await recording.StopAsync();
            if (pending.Gif)
                await this.MakeGifAsync(pending.Movie, pending.Final);
            this.Message = why;
            this.Saved(pending.Final);
        }
        catch (Exception ex)
        {
            this.logger.LogWarning(ex, "Finishing the recording failed");
            this.Message = this.l.RecordingNotSavedFormat(ex.Message);
            this.Set(CaptureState.Idle);
        }
        finally
        {
            this.recording = null;
            this.pending = null;
            this.Progress = null;
            if (pending.Gif)
                TryDelete(pending.Movie);
        }
    }

    /// <summary>A GIF of the recording, sized and timed by <see cref="GifPlan"/> for its length.</summary>
    async Task MakeGifAsync(string movie, string gif)
    {
        var info = await this.movies.GetInfoAsync(movie);
        var edge = GifPlan.Edge(info.Width, info.Height, info.Duration);
        var options = new MovieConvertOptions
        {
            Container = VideoContainer.Gif,
            FrameRate = GifPlan.FrameRate(info.Duration),
            // Every colour the palette can hold, where ffmpeg makes it.
            Quality = VideoQuality.High,
            Width = edge,
            Height = edge,
            RemoveAudio = true,
            PreserveMetadata = false
        };
        var progress = new Progress<double>(p =>
        {
            this.Progress = p;
            // A redraw a few times a second is plenty.
            var now = this.time.GetUtcNow();
            if (now - this.lastProgress < TimeSpan.FromMilliseconds(400))
                return;
            this.lastProgress = now;
            this.OnChanged();
        });
        await Task.Run(() => this.movies.ConvertAsync(movie, gif, options, progress));
    }

    /// <summary>The save folder, made if it isn't there yet (Pictures/Notcho, the last resort).</summary>
    /// <summary>
    /// A file made elsewhere (a mirrored device's screenshot or recording) joins the captures: it's listed with
    /// them and announced like one, without touching a capture in progress.
    /// </summary>
    public void Add(string path)
    {
        this.settings.CaptureRecent = this.settings.CaptureRecent.Where(p => p != path).Prepend(path).Take(RecentKept).ToList();
        var file = new CaptureFile(path, CaptureFiles.KindOf(path));
        this.dispatcher.Dispatch(() =>
        {
            this.OnChanged();
            this.Captured?.Invoke(this, file);
        });
    }

    /// <summary>The capture folder, made if it isn't there yet.</summary>
    public string ReadyFolder()
    {
        var folder = this.Folder;
        Directory.CreateDirectory(folder);
        return folder;
    }

    void Saved(string path)
    {
        this.settings.CaptureRecent = this.settings.CaptureRecent.Where(p => p != path).Prepend(path).Take(RecentKept).ToList();
        this.Selected = path;
        this.Set(CaptureState.Idle);
        // On the main thread, as Changed is: the notch opens on it.
        var file = new CaptureFile(path, CaptureFiles.KindOf(path));
        if (this.dispatcher.IsDispatchRequired)
            this.dispatcher.Dispatch(() => this.Captured?.Invoke(this, file));
        else
            this.Captured?.Invoke(this, file);
    }

    void Set(CaptureState state)
    {
        // Done, however it ended: the outline and the controls go.
        if (state == CaptureState.Idle)
            this.CloseControls();
        this.State = state;
        this.OnChanged();
    }

    void OnChanged()
    {
        if (this.dispatcher.IsDispatchRequired)
            this.dispatcher.Dispatch(() => this.Changed?.Invoke(this, EventArgs.Empty));
        else
            this.Changed?.Invoke(this, EventArgs.Empty);
    }

    static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception)
        {
            // A temporary file: the system clears its temporary folder in time.
        }
    }

    // ---------------------------------------------------------------------------------------------
    // The latest captures
    // ---------------------------------------------------------------------------------------------

    /// <summary>The latest captures still on disk, newest first.</summary>
    public IReadOnlyList<CaptureFile> Recent => this.settings.CaptureRecent
        .Where(File.Exists)
        .Select(p => new CaptureFile(p, CaptureFiles.KindOf(p)))
        .ToList();

    /// <summary>The capture the tab's actions act on: the latest unless another was clicked.</summary>
    public string? Selected { get; private set; }

    public CaptureFile? SelectedFile
    {
        get
        {
            var recent = this.Recent;
            return recent.FirstOrDefault(f => f.Path == this.Selected) ?? recent.FirstOrDefault();
        }
    }

    public void Select(CaptureFile file)
    {
        this.Selected = file.Path;
        this.OnChanged();
    }

    /// <summary>
    /// A small PNG of a capture, or null while it's made (the tab is told when it's ready) and when it can't be: the
    /// head's (a movie's first frame), else read here for a picture.
    /// </summary>
    public byte[]? Thumbnail(CaptureFile file)
    {
        if (this.thumbnails.TryGetValue(file.Path, out var png))
            return png;
        if (this.thumbnailing.Add(file.Path))
            _ = this.MakeThumbnailAsync(file);
        return null;
    }

    async Task MakeThumbnailAsync(CaptureFile file)
    {
        byte[]? png = null;
        try
        {
            png = this.capture != null ? await this.capture.ThumbnailAsync(file.Path) : null;
            if (png == null && file.Kind != CaptureKind.Movie)
                png = await Task.Run(() => ClipboardThumbnail.Create(File.ReadAllBytes(file.Path))?.Png);
        }
        catch (Exception ex)
        {
            this.logger.LogDebug(ex, "No thumbnail for {File}", file.Path);
        }
        this.dispatcher.Dispatch(() =>
        {
            this.thumbnails[file.Path] = png;
            this.thumbnailing.Remove(file.Path);
            this.OnChanged();
        });
    }

    /// <summary>A screenshot onto the clipboard as a picture, to paste anywhere; a movie or GIF as its file.</summary>
    public void Copy(CaptureFile file)
    {
        try
        {
            if (file.Kind == CaptureKind.Screenshot)
                this.clipboard.SetImage(File.ReadAllBytes(file.Path));
            else
                this.tray.Actions.Copy([file.Path]);
        }
        catch (Exception ex)
        {
            this.logger.LogWarning(ex, "Couldn't copy {File}", file.Path);
            this.Message = this.l.CouldntCopyFormat(ex.Message);
            this.OnChanged();
        }
    }

    public void Reveal(CaptureFile file) => this.tray.Actions.Reveal([file.Path]);

    public void Open(CaptureFile file) => this.tray.Actions.Open(file.Path);

    public string FileManagerName => this.tray.Actions.FileManagerName;

    public void AddToTray(CaptureFile file) => this.tray.Add([file.Path]);

    /// <summary>Hands the capture to the Converter, to be compressed, resized or turned into another format.</summary>
    public void Convert(CaptureFile file) => this.converter.Add([file.Path]);

    /// <summary>Takes a capture off the list, leaving the file where it is.</summary>
    public void Forget(CaptureFile file)
    {
        this.settings.CaptureRecent = this.settings.CaptureRecent.Where(p => p != file.Path).ToList();
        this.OnChanged();
    }
}
