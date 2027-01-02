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
    /// <summary>The text in what was picked being read.</summary>
    Reading,
    /// <summary>The colour picker on screen.</summary>
    PickingColour,
    Recording,
    /// <summary>A recording stopped, its file being finished (and made into a GIF).</summary>
    Finishing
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
    /// <summary>Time for the panel to fold back to the peek, so it's out of the way before anything is picked.</summary>
    static readonly TimeSpan FoldDelay = TimeSpan.FromMilliseconds(250);

    readonly IScreenCapture? capture;
    readonly CaptureChoices settings;
    readonly CaptureShelf shelf;
    readonly IClipboardWatcher clipboard;
    readonly IFileDialogs dialogs;
    readonly FileTrayService tray;
    readonly ConverterService converter;
    readonly IDispatcher dispatcher;
    readonly TimeProvider time;
    readonly ILogger<CaptureService> logger;
    /// <summary>For Translation (<see cref="ITextTranslation"/>), looked up when it's wanted: it's another chip's, and may not be running.</summary>
    readonly IServiceProvider services;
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
        CaptureShelf shelf,
        IClipboardWatcher clipboard,
        IFileDialogs dialogs,
        FileTrayService tray,
        ConverterService converter,
        IDispatcher dispatcher,
        TimeProvider time,
        ILogger<CaptureService> logger,
        IServiceProvider services,
        Notcho.Services.CaptureServiceLocalized l)
    {
        this.l = l;
        this.services = services;
        this.capture = captures.FirstOrDefault();
        this.settings = settings;
        this.shelf = shelf;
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
        // Every capture saved, here or by another chip (a mirrored device's), is listed and announced.
        shelf.Added += (_, file) =>
        {
            this.PruneThumbnails();
            this.OnChanged();
            this.Captured?.Invoke(this, file);
        };
    }

    /// <summary>The head can capture, so there's a Capture tab.</summary>
    public bool IsAvailable => this.capture != null;

    /// <summary>Something the tab shows changed. Raised on the main thread.</summary>
    public event EventHandler? Changed;

    /// <summary>A capture was saved: the panel opens on it for a moment.</summary>
    public event EventHandler<CaptureFile>? Captured;

    /// <summary>
    /// Text was read off the screen, or a colour picked, and copied: the panel opens on it for a moment, as the
    /// confirmation of what's on the clipboard.
    /// </summary>
    public event EventHandler? Copied;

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

    /// <summary>Text can be read off the screen here: the Text choice is offered.</summary>
    public bool CanReadText => Enum.GetValues<CaptureScope>().Any(s => this.Supports(CaptureMode.Text, s));

    /// <summary>The head has a colour picker: the Colour choice is offered.</summary>
    public bool CanPickColour => this.capture?.CanPickColour == true;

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

    /// <summary>The tab's choice as stored for the colour picker, which isn't a <see cref="CaptureMode"/>: nothing is captured.</summary>
    const string ColourChoice = "Colour";

    /// <summary>Screenshot, Record or Text, as last chosen; a screenshot where the choice can't be made here (Text on Linux).</summary>
    public CaptureMode Mode
    {
        get => Enum.TryParse<CaptureMode>(this.settings.CaptureMode, out var mode) && (mode != CaptureMode.Text || this.CanReadText) ? mode : CaptureMode.Screenshot;
        set => this.Choose(() => this.settings.CaptureMode = value.ToString());
    }

    /// <summary>The colour picker is the tab's choice, rather than a <see cref="Mode"/>.</summary>
    public bool ColourChosen => this.CanPickColour && this.settings.CaptureMode == ColourChoice;

    /// <summary>Chooses the colour picker on the tab: its swatches, and Pick.</summary>
    public void ChooseColour() => this.Choose(() => this.settings.CaptureMode = ColourChoice);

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

    /// <summary>The folder captures are saved to (see <see cref="CaptureFiles.Folder"/>).</summary>
    public string Folder => this.shelf.Folder;

    /// <summary>A folder was chosen in the tab, rather than the system's screenshot folder.</summary>
    public bool HasChosenFolder => !String.IsNullOrEmpty(this.shelf.ChosenFolder);

    /// <summary>Asks for a folder to save captures to.</summary>
    public async Task ChooseFolderAsync()
    {
        var chosen = await this.dialogs.PickFolderAsync(this.l.ChooseFolder);
        if (chosen != null)
            this.Choose(() => this.shelf.ChosenFolder = chosen);
    }

    /// <summary>Back to saving where the system saves its own screenshots.</summary>
    public void UseSystemFolder() => this.Choose(() => this.shelf.ChosenFolder = "");

    // ---------------------------------------------------------------------------------------------
    // Capturing
    // ---------------------------------------------------------------------------------------------

    /// <summary>
    /// Takes a capture in the chosen mode: folds the panel away, has the area or window picked (or takes the window
    /// given), counts down, then takes the screenshot or starts the recording.
    /// </summary>
    /// <param name="foldAway">Folds the panel back to the peek, so it isn't in the way or in the shot.</param>
    /// <param name="window">A window picked from the tab's list, on a head that doesn't pick them on screen.</param>
    /// <param name="mode">Screenshot or record whatever the tab's choice is (Capture's key); the tab's choice when null.</param>
    /// <returns>
    /// The screenshot's path once it's saved, for a caller that waits for it (the Assistant's); null when nothing was
    /// saved (called off, failed, busy, not allowed, the text read or a recording started, which is saved when it stops).
    /// </returns>
    public async Task<string?> StartAsync(CaptureScope scope, Action foldAway, CaptureWindow? window = null, CaptureMode? mode = null)
    {
        if (this.capture is not { } platform || this.IsBusy)
            return null;

        if (!await this.BeginAsync(platform, CaptureState.Choosing))
            return null;

        var taking = mode ?? this.Mode;
        var cancel = this.cancel = new CancellationTokenSource();
        foldAway();
        try
        {
            await Task.Delay(FoldDelay, cancel.Token);
            // Held still from here until it's taken, the panel already folded away; let go however this ends.
            using var frozen = window == null ? await this.FreezeAsync(platform, scope, taking, cancel.Token) : null;
            var target = window != null
                ? new CaptureTarget(CaptureScope.Window, WindowId: window.Id, Name: window.Title)
                : await platform.ChooseAsync(scope, this.Display?.Id, cancel.Token);
            // A screenshot's pick stays lit until it's clicked to take it; clicked elsewhere, it's picked again.
            while (target != null && taking == CaptureMode.Screenshot && window == null)
            {
                var confirm = await platform.ConfirmAsync(target, cancel.Token);
                if (confirm == CaptureConfirm.Take)
                    break;
                target = confirm == CaptureConfirm.Again ? await platform.ChooseAsync(scope, this.Display?.Id, cancel.Token) : null;
            }
            if (target == null)
            {
                this.Set(CaptureState.Idle);
                return null;
            }

            if (taking == CaptureMode.Screenshot)
            {
                await this.CountDownAsync(cancel.Token);
                return await this.ScreenshotAsync(platform, target, cancel.Token);
            }
            else if (taking == CaptureMode.Text)
            {
                // Read as soon as it's let go: nothing is saved, so there's no pick to hold up and click to confirm.
                await this.CountDownAsync(cancel.Token);
                await this.ReadTextAsync(platform, target, cancel.Token);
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
        return null;
    }

    /// <summary>
    /// The window in front now, another app's, to take without pointing at it (the Assistant's screenshot of "the
    /// window"); null where there's none or the head can't say.
    /// </summary>
    public Task<CaptureWindow?> FrontWindowAsync() => this.capture?.FrontWindowAsync() ?? Task.FromResult<CaptureWindow?>(null);

    /// <summary>The head can hold the screen still while an area is picked: the setting for it is offered.</summary>
    public bool CanFreeze => this.capture?.CanFreeze == true;

    /// <summary>Whether an area screenshot is picked on the screen held still (Settings ▸ Capture), where the head can.</summary>
    public bool Freeze
    {
        get => this.settings.CaptureFreeze;
        set => this.Choose(() => this.settings.CaptureFreeze = value);
    }

    /// <summary>
    /// The screen held still for an area screenshot or its text taken at once, where the head can and it's wanted
    /// (<see cref="FrozenScreenGeometry.Freezes"/>); null otherwise, and when it fails, which leaves the live screen to
    /// pick on rather than no capture at all.
    /// </summary>
    async Task<IFrozenScreen?> FreezeAsync(IScreenCapture platform, CaptureScope scope, CaptureMode mode, CancellationToken cancellationToken)
    {
        if (!platform.CanFreeze || !this.Freeze || !FrozenScreenGeometry.Freezes(scope, mode, this.Delay))
            return null;
        // Text is read without the pointer, as it always is; a screenshot has it as the tab says.
        var settings = mode == CaptureMode.Text ? new CaptureSettings(false, false, false) : this.Settings(CaptureMode.Screenshot, sound: false);
        try
        {
            return await platform.FreezeAsync(settings, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            this.logger.LogWarning(ex, "Couldn't freeze the screen; picking on the live screen");
            return null;
        }
    }

    /// <summary>Stops the recording, or calls off a capture (or a colour) still being picked or counted down.</summary>
    public async Task StopAsync()
    {
        if (this.State is CaptureState.Choosing or CaptureState.Ready or CaptureState.CountingDown or CaptureState.PickingColour)
            this.cancel?.Cancel();
        else if (this.State == CaptureState.Recording)
            await this.FinishAsync(null);
    }

    /// <summary>
    /// Busy from here, before the permission prompt can wait, so a second click meanwhile doesn't start a second capture;
    /// then the permission, granted or asked for. False, and idle again, when it isn't.
    /// </summary>
    async Task<bool> BeginAsync(IScreenCapture platform, CaptureState state)
    {
        this.Message = null;
        this.WindowList = null;
        this.Set(state);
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
        return granted;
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

    async Task<string> ScreenshotAsync(IScreenCapture platform, CaptureTarget target, CancellationToken cancellationToken)
    {
        this.Set(CaptureState.Capturing);
        var path = this.shelf.NewPath(CaptureFiles.ScreenshotName(this.time.GetLocalNow().DateTime));
        await platform.ScreenshotAsync(target, this.Settings(CaptureMode.Screenshot, sound: false), path, cancellationToken);
        this.Saved(path);
        return path;
    }

    /// <summary>
    /// The text in the target, read in memory and put on the clipboard; the tab is left on Text, where it shows what was
    /// read, and the panel opens on it for a moment. Nothing found says so instead, and the clipboard is left alone.
    /// </summary>
    async Task ReadTextAsync(IScreenCapture platform, CaptureTarget target, CancellationToken cancellationToken)
    {
        this.Set(CaptureState.Reading);
        var text = (await platform.RecogniseTextAsync(target, cancellationToken)).Trim();
        if (text.Length == 0)
        {
            this.Message = this.l.NoTextFound;
            this.Set(CaptureState.Idle);
            return;
        }
        this.clipboard.SetText(text);
        this.LastText = text;
        this.settings.CaptureMode = nameof(CaptureMode.Text);
        this.Set(CaptureState.Idle);
        this.RaiseCopied();
    }

    async Task RecordAsync(IScreenCapture platform, CaptureTarget target, CancellationToken cancellationToken)
    {
        var gif = this.Output == CaptureOutput.Gif;
        var now = this.time.GetLocalNow().DateTime;
        var final = this.shelf.NewPath(CaptureFiles.RecordingName(now, gif ? ".gif" : platform.MovieExtension));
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
            // A redraw a second is plenty: each one builds the tab again, thumbnails and all.
            var now = this.time.GetUtcNow();
            if (now - this.lastProgress < TimeSpan.FromSeconds(1))
                return;
            this.lastProgress = now;
            this.OnChanged();
        });
        await Task.Run(() => this.movies.ConvertAsync(movie, gif, options, progress));
    }

    void Saved(string path)
    {
        this.Selected = path;
        this.Set(CaptureState.Idle);
        // Listed, and announced on the main thread (the notch opens on it), through the shelf's Added.
        this.shelf.Add(path);
    }

    void Set(CaptureState state)
    {
        // Done, however it ended: the outline and the controls go.
        if (state == CaptureState.Idle)
            this.CloseControls();
        this.State = state;
        this.OnChanged();
    }

    void RaiseCopied()
    {
        if (this.dispatcher.IsDispatchRequired)
            this.dispatcher.Dispatch(() => this.Copied?.Invoke(this, EventArgs.Empty));
        else
            this.Copied?.Invoke(this, EventArgs.Empty);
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
    // Text and colours
    // ---------------------------------------------------------------------------------------------

    /// <summary>The text last read off the screen, until it's put away; only for this run, never stored.</summary>
    public string? LastText { get; private set; }

    /// <summary>Puts the text read away from the tab (it stays on the clipboard).</summary>
    public void ForgetText()
    {
        this.LastText = null;
        this.OnChanged();
    }

    /// <summary>Copies text again: the text read, once something else has been copied since.</summary>
    public void CopyText(string text) => this.clipboard.SetText(text);

    /// <summary>
    /// Translation, when its chip runs here. Looked up each time, so Capture never depends on it, and a Translation
    /// that failed to start just means no Translate button.
    /// </summary>
    ITextTranslation? Translation
    {
        get
        {
            try
            {
                return this.services.GetService<ITextTranslation>();
            }
            catch (Exception)
            {
                return null;
            }
        }
    }

    /// <summary>Text read off the screen can be handed to Translation.</summary>
    public bool CanTranslate => this.Translation != null;

    /// <summary>Hands the text to Translation, which translates it at once; the tab to open for it, or null where there's no Translation.</summary>
    public string? Translate(string text)
    {
        if (this.Translation is not { } translation)
            return null;
        translation.Translate(text);
        return translation.TabId;
    }

    /// <summary>
    /// Picks a colour off the screen: folds the panel away, shows the head's picker over every display, and copies the
    /// colour clicked in the chosen format, keeping it among the swatches. The tab is left on Colour, and the panel opens
    /// on it for a moment. Needs the same permission as a screenshot: the picker reads the screen.
    /// </summary>
    public async Task PickColourAsync(Action foldAway)
    {
        if (this.capture is not { CanPickColour: true } platform || this.IsBusy)
            return;
        if (!await this.BeginAsync(platform, CaptureState.PickingColour))
            return;

        var cancel = this.cancel = new CancellationTokenSource();
        foldAway();
        try
        {
            await Task.Delay(FoldDelay, cancel.Token);
            var picked = await platform.PickColourAsync(cancel.Token);
            this.Set(CaptureState.Idle);
            if (picked is not { } colour)
                return;
            this.settings.CaptureMode = ColourChoice;
            this.CopyColour(colour);
            this.RaiseCopied();
        }
        catch (OperationCanceledException)
        {
            this.Set(CaptureState.Idle);
        }
        catch (Exception ex)
        {
            this.logger.LogWarning(ex, "Picking a colour failed");
            this.Message = ex.Message;
            this.Set(CaptureState.Idle);
        }
    }

    /// <summary>The colour last picked, or copied again from its swatch; null until one is, this run.</summary>
    public ScreenColour? LastColour { get; private set; }

    /// <summary>The colours picked lately, newest first: the tab's swatches.</summary>
    public IReadOnlyList<ScreenColour> Colours => ColourFormats.ReadSwatches(this.settings.CaptureColours);

    /// <summary>How a colour is written when it's copied, from Settings ▸ Capture.</summary>
    public ColourFormat ColourFormat => ColourFormats.Parse(this.settings.CaptureColourFormat);

    /// <summary>A colour as it's copied, in the chosen format.</summary>
    public string Format(ScreenColour colour) => ColourFormats.Format(colour, this.ColourFormat);

    /// <summary>Puts a colour on the clipboard in the chosen format, and at the front of the swatches.</summary>
    public void CopyColour(ScreenColour colour)
    {
        this.clipboard.SetText(this.Format(colour));
        this.settings.CaptureColours = ColourFormats.Remember(this.settings.CaptureColours, colour);
        this.LastColour = colour;
        this.OnChanged();
    }

    /// <summary>Clears the swatches.</summary>
    public void ForgetColours()
    {
        this.settings.CaptureColours = "";
        this.LastColour = null;
        this.OnChanged();
    }

    // ---------------------------------------------------------------------------------------------
    // The latest captures
    // ---------------------------------------------------------------------------------------------

    /// <summary>The latest captures still on disk, newest first.</summary>
    public IReadOnlyList<CaptureFile> Recent => this.shelf.Recent;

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
        var png = await this.ThumbnailOfAsync(file);
        this.dispatcher.Dispatch(() =>
        {
            this.thumbnails[file.Path] = png;
            this.thumbnailing.Remove(file.Path);
            this.PruneThumbnails();
            this.OnChanged();
        });
    }

    /// <summary>
    /// A small PNG of any capture, made now and kept nowhere (the side's Landed shelf keeps its own): the head's (a movie's
    /// first frame), else read here for a picture. Null when it can't be made.
    /// </summary>
    public async Task<byte[]?> ThumbnailOfAsync(CaptureFile file)
    {
        try
        {
            var png = this.capture != null ? await this.capture.ThumbnailAsync(file.Path) : null;
            if (png == null && file.Kind != CaptureKind.Movie)
                png = await Task.Run(() => ClipboardThumbnail.Create(File.ReadAllBytes(file.Path))?.Png);
            return png;
        }
        catch (Exception ex)
        {
            this.logger.LogDebug(ex, "No thumbnail for {File}", file.Path);
            return null;
        }
    }

    /// <summary>Only the listed captures' thumbnails are kept: one forgotten, or rolled off the end, lets its go.</summary>
    void PruneThumbnails()
    {
        var listed = this.Recent.Select(f => f.Path).ToHashSet();
        foreach (var path in this.thumbnails.Keys.Where(p => !listed.Contains(p)).ToList())
            this.thumbnails.Remove(path);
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
        this.shelf.Forget(file.Path);
        this.thumbnails.Remove(file.Path);
        this.OnChanged();
    }
}
