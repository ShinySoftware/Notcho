using Shiny;
using Shiny.ScreenRecorder;
using Tmds.DBus.Protocol;
using Notcho.Platform;
using CaptureTarget = Notcho.Platform.CaptureTarget;

namespace Notcho.Linux;

/// <summary>
/// Screenshots and recordings through the desktop portal, which asks what to capture itself: Notcho can't see the
/// screen or its windows on Wayland, so the desktop's own dialog picks the screen, the window or (for a screenshot)
/// the area. Recordings are Shiny.ScreenRecorder's (the portal's ScreenCast stream, encoded by GStreamer, or ffmpeg on
/// X11); screenshots are the portal's Screenshot call.
/// </summary>
/// <remarks>
/// The portal has no way to leave the notch out of a shot, so the panel folding away first is all there is: the
/// closed notch, at the top of the screen, can be in a screenshot of the whole screen.
/// </remarks>
[Singleton]
sealed class LinuxScreenCapture(IScreenRecorder recorder) : IScreenCapture
{
    const string Portal = "org.freedesktop.portal.Desktop";
    const string PortalPath = "/org/freedesktop/portal/desktop";

    // The note, and what's thrown from the static screenshot as well; the recording below shares it.
    internal static readonly LinuxScreenCaptureLocalized L = new(Strings.For<LinuxScreenCapture>());

    bool Records => recorder.Capabilities.HasFlag(ScreenRecorderCapabilities.Recording);

    /// <summary>
    /// A screenshot of anything (the portal's own dialog picks); a recording of a screen or a window (the portal's
    /// picker offers both), not an area, which the ScreenCast portal doesn't crop to. No text: there's no recogniser
    /// to count on here (tesseract is seldom installed), so the Text choice isn't offered.
    /// </summary>
    public bool Supports(CaptureMode mode, CaptureScope scope) => mode switch
    {
        CaptureMode.Screenshot => true,
        CaptureMode.Record => this.Records && scope != CaptureScope.Area,
        _ => false
    };

    public CaptureExtras Extras(CaptureMode mode)
    {
        if (mode == CaptureMode.Screenshot)
            return CaptureExtras.None;
        var capabilities = recorder.Capabilities;
        return (capabilities.HasFlag(ScreenRecorderCapabilities.CursorToggle) ? CaptureExtras.Cursor : CaptureExtras.None)
            | (capabilities.HasFlag(ScreenRecorderCapabilities.SystemAudio) ? CaptureExtras.SystemAudio : CaptureExtras.None)
            | (capabilities.HasFlag(ScreenRecorderCapabilities.Microphone) ? CaptureExtras.Microphone : CaptureExtras.None);
    }

    public string? Note => this.Records
        ? L.NoteRecords
        : L.NoteNoRecording;

    /// <summary>The portal's dialog picks the window: nothing to list or point at here.</summary>
    public bool ChoosesWindowsOnScreen => true;

    /// <summary>The portal asks every time, so there's nothing to know beforehand.</summary>
    public CapturePermission Permission => CapturePermission.NotDetermined;

    public Task<bool> RequestPermissionAsync() => Task.FromResult(true);

    public string? PermissionSettingsName => null;

    public bool OpenPermissionSettings() => false;

    /// <summary>None to choose from: the portal picks the screen.</summary>
    public IReadOnlyList<CaptureDisplay> Displays => [];

    /// <summary>Where GNOME and KDE save their own screenshots, when it's there.</summary>
    public string? SystemFolder
    {
        get
        {
            var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Screenshots");
            return Directory.Exists(folder) ? folder : null;
        }
    }

    public string MovieExtension => ".mp4";

    public Task<CaptureTarget?> ChooseAsync(CaptureScope scope, string? displayId, CancellationToken cancellationToken)
        => Task.FromResult<CaptureTarget?>(new CaptureTarget(scope));

    /// <summary>
    /// The portal's Screenshot: a whole screen at once, or the desktop's dialog for a window or an area. It saves the
    /// picture where it likes, and it's moved from there to <paramref name="path"/>.
    /// </summary>
    public async Task ScreenshotAsync(CaptureTarget target, CaptureSettings settings, string path, CancellationToken cancellationToken)
    {
        // A whole screen is taken as it is; a window or an area needs the desktop's dialog to pick it.
        var taken = await TakeAsync(target.Scope != CaptureScope.Screen, cancellationToken);
        File.Move(taken, path);
    }

    /// <summary>
    /// The portal's Screenshot, the desktop's dialog first when <paramref name="interactive"/>: the path of the picture,
    /// saved where the desktop likes, for the caller to move or delete. Throws <see cref="OperationCanceledException"/>
    /// when the person cancels, and an <see cref="IOException"/> that can be shown when the desktop won't take one.
    /// </summary>
    internal static async Task<string> TakeAsync(bool interactive, CancellationToken cancellationToken)
    {
        var connection = await InputPortal.ConnectAsync();
        var token = $"notcho{Guid.NewGuid():N}";
        var sender = (connection.UniqueName ?? "").TrimStart(':').Replace('.', '_');
        var request = $"{PortalPath}/request/{sender}/{token}";

        // Listening before asking, so a quick answer isn't missed.
        var answered = new TaskCompletionSource<(uint Code, string? Uri)>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var watch = await connection.WatchSignalAsync(
            Portal, request, "org.freedesktop.portal.Request", "Response",
            static (Message message, object? _) =>
            {
                var reader = message.GetBodyReader();
                var code = reader.ReadUInt32();
                var results = reader.ReadDictionaryOfStringToVariantValue();
                return (code, results.TryGetValue("uri", out var uri) ? uri.Unwrap().GetString() : null);
            },
            (Notification<(uint Code, string? Uri)> n) =>
            {
                if (n.HasValue)
                    answered.TrySetResult(n.Value);
            },
            ObserverFlags.None,
            emitOnCapturedContext: false
        );

        await connection.CallMethodAsync(DBus.Call(connection, Portal, PortalPath, "org.freedesktop.portal.Screenshot", "Screenshot", "sa{sv}", (ref w) =>
        {
            w.WriteString("");
            var options = w.WriteDictionaryStart();
            w.WriteDictionaryEntryStart();
            w.WriteString("handle_token");
            w.WriteVariantString(token);
            w.WriteDictionaryEntryStart();
            w.WriteString("modal");
            w.WriteVariantBool(true);
            w.WriteDictionaryEntryStart();
            w.WriteString("interactive");
            w.WriteVariantBool(interactive);
            w.WriteDictionaryEnd(options);
        }));

        using var giveUp = cancellationToken.Register(() => answered.TrySetCanceled(cancellationToken));
        var (code, uri) = await answered.Task;
        // 1 is the user cancelling the dialog; anything else is the portal failing.
        if (code == 1)
            throw new OperationCanceledException();
        if (code != 0 || uri == null || !Uri.TryCreate(uri, UriKind.Absolute, out var file) || !file.IsFile)
            throw new IOException(L.ScreenshotNotTaken);
        return file.LocalPath;
    }

    public async Task<ICaptureRecording> RecordAsync(CaptureTarget target, CaptureSettings settings, string path, CancellationToken cancellationToken)
    {
        var capabilities = recorder.Capabilities;
        var request = new ScreenRecordingRequest
        {
            OutputPath = path,
            ShowCursor = settings.ShowCursor || !capabilities.HasFlag(ScreenRecorderCapabilities.CursorToggle),
            IncludeSystemAudio = settings.SystemAudio && capabilities.HasFlag(ScreenRecorderCapabilities.SystemAudio),
            IncludeMicrophone = settings.Microphone && capabilities.HasFlag(ScreenRecorderCapabilities.Microphone),
            FrameRate = 30
        };
        // The portal's picker shows during Start, which returns once frames are being written.
        var session = await recorder.Start(request, cancellationToken);
        return new ShinyCaptureRecording(session);
    }
}

/// <summary>A Shiny.ScreenRecorder recording, as the Capture tab sees one.</summary>
sealed class ShinyCaptureRecording : ICaptureRecording
{
    readonly IScreenRecording session;
    Task? stopping;

    public ShinyCaptureRecording(IScreenRecording session)
    {
        this.session = session;
        session.Faulted += (_, e) => this.Ended?.Invoke(this, e.Reason switch
        {
            ScreenRecordingFaultReason.RevokedByUser => null,
            ScreenRecordingFaultReason.TargetLost => LinuxScreenCapture.L.TargetLost,
            ScreenRecordingFaultReason.InterruptedBySystem => LinuxScreenCapture.L.Interrupted,
            _ => e.Exception?.Message ?? LinuxScreenCapture.L.RecordingStopped
        });
    }

    public TimeSpan Elapsed => this.session.Elapsed;

    public event EventHandler<string?>? Ended;

    /// <summary>Stops once: after the recording faulted, Stop hands back what was saved rather than failing.</summary>
    public Task StopAsync() => this.stopping ??= this.session.Stop(CancellationToken.None);
}
