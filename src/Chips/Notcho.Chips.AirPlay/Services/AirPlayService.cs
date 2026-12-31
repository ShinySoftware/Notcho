using Microsoft.Extensions.Logging;
using Shiny;
using Shiny.Net.Discovery;
using Notcho.Platform;
using Notcho.AirPlay;

namespace Notcho.Services;

/// <summary>
/// Phones, tablets and Macs mirroring their screen to Notcho: advertises the receiver while Settings has it on,
/// gives each device that mirrors a window of its own (see <see cref="IAirPlayDisplay"/>), and takes their
/// screenshots and recordings into the Capture folder. Everything it raises is on the main thread.
/// </summary>
/// <remarks>
/// Everything the receiver does is also written to <see cref="LogPath"/>: devices are particular about what they
/// get back, and the log is how a failed connection gets worked out.
/// </remarks>
[Singleton]
public sealed class AirPlayService
{
    readonly AirPlaySettings settings;
    readonly Secrets secrets;
    readonly IMdnsManager? mdns;
    readonly IAirPlayDisplay? display;
    readonly CaptureShelf captures;
    readonly IDispatcher dispatcher;
    readonly TimeProvider time;
    readonly ILogger logger;
    readonly FairPlayProcess fairPlay = new(Path.Combine(AppContext.BaseDirectory, OperatingSystem.IsWindows() ? "notcho-fairplay.exe" : "notcho-fairplay"));
    readonly List<AirPlayDevice> devices = [];
    readonly PairedDevices paired;
    /// <summary>Set on the thread pool, read on the main thread.</summary>
    volatile AirPlayReceiver? receiver;
    Task work = Task.CompletedTask;

    public AirPlayService(AirPlaySettings settings, Secrets secrets, IEnumerable<IMdnsManager> mdns, IEnumerable<IAirPlayDisplay> display, CaptureShelf captures, IDispatcher dispatcher, TimeProvider time, ILogger<AirPlayService> logger)
    {
        this.settings = settings;
        this.secrets = secrets;
        this.captures = captures;
        this.dispatcher = dispatcher;
        this.time = time;
        this.display = display.FirstOrDefault();
        this.mdns = this.display != null ? mdns.FirstOrDefault() : null;
        this.logger = new FileLogger(logger, LogPath);
        this.paired = new PairedDevices(settings.AirPlayPairedDevices);
        this.paired.Changed += (_, _) => this.settings.AirPlayPairedDevices = this.paired.Keys;
        settings.Changed += (_, key) =>
        {
            // Only turning it on or off starts or stops it: anything else is changed in place, and nobody's dropped.
            if (key is nameof(AirPlaySettings.AirPlayEnabled))
                this.Restart();
            else if (key is nameof(AirPlaySettings.AirPlayName) or nameof(AirPlaySettings.AirPlayResolution) or nameof(AirPlaySettings.AirPlayRequireCode))
                this.Change();
        };
    }

    /// <summary>Where the receiver's log goes.</summary>
    public static string LogPath { get; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Notcho", "AirPlay.log");

    /// <summary>This head can receive: it shows mirrored screens and advertises on the network.</summary>
    public bool IsAvailable => this.mdns != null && this.display != null;

    /// <summary>Advertised and taking connections.</summary>
    public bool IsRunning => this.receiver != null;

    /// <summary>The name devices see, once advertised.</summary>
    public string? AdvertisedName => this.receiver?.AdvertisedName;

    /// <summary>The control channel's port, once advertised.</summary>
    public int Port => this.receiver?.Port ?? 0;

    /// <summary>Why the receiver couldn't start, from the system; null when it did.</summary>
    public string? Error { get; private set; }

    /// <summary>The FairPlay helper isn't in the app (a build problem): devices can find the receiver but not mirror.</summary>
    public bool IsHelperMissing => !this.fairPlay.IsAvailable;

    /// <summary>A device can be recorded on this head.</summary>
    public bool CanRecord => this.display?.CanRecord == true;

    /// <summary>What this computer needs before a device can be shown, in a sentence; null when nothing.</summary>
    public string? Missing => this.display?.Missing;

    /// <summary>The code a device is being asked for (with Settings' code on), to show; null when none is.</summary>
    public string? Code { get; private set; }

    /// <summary>The devices mirroring (or connected to mirror), oldest first.</summary>
    public IReadOnlyList<AirPlayDevice> Devices => this.devices.ToList();

    /// <summary>Something to say in the peek: a code to type, or a device recording.</summary>
    public bool ShowsInPeek => this.Code != null || this.devices.Any(d => d.IsRecording);

    /// <summary>Started, stopped, failed, a device came, went or changed, or a code is to be shown.</summary>
    public event EventHandler? Changed;

    /// <summary>A device started mirroring: the notch may want to say so.</summary>
    public event EventHandler<AirPlayDevice>? DeviceAdded;

    /// <summary>Starts the receiver if Settings has it on: once, as the app starts.</summary>
    public void Start() => this.Restart();

    void Restart()
    {
        // Read here, on the main thread, where the devices and the settings change: the work runs on the thread pool.
        var devices = this.devices.ToList();
        var enabled = this.settings.AirPlayEnabled;
        var options = this.Options();
        // One change at a time: a stop has to finish (and say goodbye on the network) before the next start.
        this.work = this.work.ContinueWith(_ => this.RestartAsync(devices, enabled, options), TaskScheduler.Default).Unwrap();
    }

    void Change()
    {
        var options = this.Options();
        this.work = this.work.ContinueWith(_ => this.ChangeAsync(options), TaskScheduler.Default).Unwrap();
    }

    async Task ChangeAsync(AirPlayOptions options)
    {
        if (this.receiver is not { } receiver)
            return;
        try
        {
            await receiver.ChangeAsync(options);
        }
        catch (Exception ex)
        {
            this.logger.LogError(ex, "AirPlay couldn't advertise its new settings");
            this.Error = ex.Message;
        }
        this.Raise();
    }

    AirPlayOptions Options()
    {
        var (width, height) = Resolution(this.settings.AirPlayResolution);
        return new AirPlayOptions
        {
            Name = this.settings.AirPlayName,
            Width = width,
            Height = height,
            H265 = OffersH265(height, this.display),
            RequireCode = this.settings.AirPlayRequireCode
        };
    }

    async Task RestartAsync(IReadOnlyList<AirPlayDevice> devices, bool enabled, AirPlayOptions options)
    {
        await this.StopAsync(devices);
        if (!MayAdvertise(enabled, this.mdns != null, this.display) || this.mdns is not { } mdns)
        {
            this.Raise();
            return;
        }

        try
        {
            var receiver = new AirPlayReceiver(this.Identity(), mdns, this.fairPlay, options, this.logger, this.paired);
            receiver.Connected += (_, connection) => connection.Sink = new AirPlayDevice(connection, this);
            receiver.Disconnected += (_, connection) => this.dispatcher.Dispatch(() => this.Remove(connection));
            receiver.CodeShown += (_, code) => this.dispatcher.Dispatch(() =>
            {
                this.Code = code;
                this.Changed?.Invoke(this, EventArgs.Empty);
            });
            await receiver.StartAsync();
            this.receiver = receiver;
            this.Error = null;
        }
        catch (Exception ex)
        {
            this.logger.LogError(ex, "AirPlay couldn't start");
            this.Error = ex.Message;
        }
        this.Raise();
    }

    /// <summary>
    /// The receiver is advertised only when it's on, there's mDNS, and the head can show a device now: while it lacks
    /// something (<see cref="IAirPlayDisplay.Missing"/>) a device would mirror into a window that never opens.
    /// </summary>
    internal static bool MayAdvertise(bool enabled, bool hasMdns, IAirPlayDisplay? display) =>
        enabled && hasMdns && display != null && display.Missing == null;

    /// <summary>H.265 is offered above 1080p, and only where the head can decode it.</summary>
    internal static bool OffersH265(int height, IAirPlayDisplay? display) => height > 1080 && display?.CanShowH265 != false;

    /// <summary>The display offered for a Settings resolution: 16:9, the height named.</summary>
    internal static (int Width, int Height) Resolution(string setting) => setting switch
    {
        "720" => (1280, 720),
        "1440" => (2560, 1440),
        "2160" => (3840, 2160),
        _ => (1920, 1080)
    };

    /// <param name="devices">The devices connected as the stop was asked for, read on the main thread.</param>
    async Task StopAsync(IReadOnlyList<AirPlayDevice> devices)
    {
        this.dispatcher.Dispatch(() =>
        {
            foreach (var device in devices)
                this.Remove(device.Connection);
        });
        if (this.receiver is not { } receiver)
            return;
        this.receiver = null;
        try
        {
            await receiver.DisposeAsync();
        }
        catch (Exception ex)
        {
            this.logger.LogWarning(ex, "AirPlay didn't stop cleanly");
        }
    }

    /// <summary>The kept identity, or a new one kept from now on.</summary>
    AirPlayIdentity Identity()
    {
        if (AirPlayIdentity.Parse(this.secrets.AirPlayIdentity) is { } kept)
            return kept;

        var made = AirPlayIdentity.Create();
        this.secrets.AirPlayIdentity = made.Serialize();
        return made;
    }

    /// <summary>A device started a session (it said who it is): its window is made, on the main thread.</summary>
    internal void Begin(AirPlayDevice device)
    {
        this.dispatcher.Dispatch(() =>
        {
            if (this.display == null || this.devices.Contains(device))
                return;
            // The same device back (it slept, or lost the network, and reconnected): the old connection goes.
            var before = this.devices.Where(d => d.DeviceId != null && d.DeviceId == device.DeviceId).ToList();
            foreach (var old in before)
            {
                this.logger.LogInformation("AirPlay: {Name} connected again; its old connection goes", old.Name);
                old.Connection.Disconnect();
                this.Remove(old.Connection);
            }
            var window = this.display.Open(device.Name, this.logger);
            window.KeepOnTop = this.settings.AirPlayKeepOnTop;
            window.Closed += (_, _) => device.Connection.Disconnect();
            window.Changed += (_, _) => this.Raise();
            device.Attach(window);
            this.devices.Add(device);
            this.logger.LogInformation("AirPlay: {Name} ({Model}) is mirroring", device.Name, device.Model);
            this.Changed?.Invoke(this, EventArgs.Empty);
            this.DeviceAdded?.Invoke(this, device);
        });
    }

    void Remove(AirPlayConnection connection)
    {
        var device = this.devices.FirstOrDefault(d => d.Connection == connection);
        if (device != null)
        {
            this.devices.Remove(device);
            _ = this.CloseAsync(device);
        }
        this.Changed?.Invoke(this, EventArgs.Empty);
    }

    async Task CloseAsync(AirPlayDevice device)
    {
        if (device.Window is not { } window)
            return;
        try
        {
            if (window.IsRecording)
                this.Keep(await window.StopRecordingAsync());
            await window.DisposeAsync();
        }
        catch (Exception ex)
        {
            this.logger.LogWarning(ex, "AirPlay: closing {Name}'s window failed", device.Name);
        }
    }

    // ---------------------------------------------------------------------------------------------
    // What the AirPlay tab, the peek and the deck do with a device
    // ---------------------------------------------------------------------------------------------

    /// <summary>Saves the device's screen at its full resolution into the Capture folder; false when there's no picture yet.</summary>
    public async Task<bool> ScreenshotAsync(AirPlayDevice device)
    {
        if (device.Window is not { } window)
            return false;
        var path = this.captures.NewPath(CaptureFiles.ScreenshotName(this.time.GetLocalNow().DateTime));
        if (!await window.SaveScreenshotAsync(path))
            return false;
        this.captures.Add(path);
        return true;
    }

    /// <summary>Starts recording the device, or stops and keeps the recording.</summary>
    public async Task ToggleRecordingAsync(AirPlayDevice device)
    {
        if (!this.CanRecord)
            return;
        if (device.Window is not { } window)
            return;
        try
        {
            if (window.IsRecording)
            {
                this.Keep(await window.StopRecordingAsync());
            }
            else
            {
                var path = this.captures.NewPath(CaptureFiles.RecordingName(this.time.GetLocalNow().DateTime, ".mov"));
                window.StartRecording(path, this.RecordingOptions());
            }
        }
        catch (Exception ex)
        {
            this.logger.LogWarning(ex, "AirPlay: recording {Name} failed", device.Name);
            device.Problem = ex.Message;
        }
        this.Raise();
    }

    AirPlayRecordingOptions RecordingOptions()
    {
        var size = this.settings.AirPlayCanvas.Split('x');
        return new AirPlayRecordingOptions(
            this.settings.AirPlayRecordingMode == "Canvas" ? AirPlayRecordingMode.Canvas : AirPlayRecordingMode.Original,
            int.Parse(size[0]),
            int.Parse(size[1]),
            this.settings.AirPlayBackground
        );
    }

    void Keep(IReadOnlyList<string> files)
    {
        foreach (var file in files.Where(File.Exists))
            this.captures.Add(file);
    }

    /// <summary>Floats the device's window over everything, or doesn't; new windows do the same from now on.</summary>
    public void ToggleKeepOnTop(AirPlayDevice device)
    {
        if (device.Window is not { } window)
            return;
        window.KeepOnTop = !window.KeepOnTop;
        this.settings.AirPlayKeepOnTop = window.KeepOnTop;
        this.Raise();
    }

    public void Resize(AirPlayDevice device, AirPlayWindowSize size) => device.Window?.Resize(size);

    public void Disconnect(AirPlayDevice device) => device.Connection.Disconnect();

    /// <summary>The device the deck's keys act on: the latest to start mirroring.</summary>
    public AirPlayDevice? Latest => this.devices.LastOrDefault();

    void Raise() => this.dispatcher.Dispatch(() => this.Changed?.Invoke(this, EventArgs.Empty));

    /// <summary>The app's logger, plus a line per entry in <see cref="LogPath"/>.</summary>
    sealed class FileLogger(ILogger inner, string path) : ILogger
    {
        /// <summary>Past this the log is moved aside (AirPlay.old.log) and started again, so it never grows without end.</summary>
        const long MaxBytes = 5 * 1024 * 1024;

        readonly Lock gate = new();
        /// <summary>The log's size as far as is known; -1 until it's been looked at.</summary>
        long size = -1;

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => inner.BeginScope(state);

        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Information;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (!this.IsEnabled(logLevel))
                return;
            inner.Log(logLevel, eventId, state, exception, formatter);
            var line = $"{DateTimeOffset.Now:HH:mm:ss.fff} {logLevel,-11} {formatter(state, exception)}{(exception == null ? "" : " | " + exception)}{Environment.NewLine}";
            try
            {
                lock (this.gate)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                    if (this.size < 0)
                        this.size = File.Exists(path) ? new FileInfo(path).Length : 0;
                    if (this.size > MaxBytes)
                    {
                        File.Move(path, Path.ChangeExtension(path, ".old.log"), overwrite: true);
                        this.size = 0;
                    }
                    File.AppendAllText(path, line);
                    this.size += line.Length;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // The log is a help, not a must.
            }
        }
    }
}

/// <summary>
/// A device connected to the receiver. It's the connection's sink until its window exists, holding the latest
/// format and the pictures since it (so the window starts from a key frame), and then passes everything on.
/// </summary>
public sealed class AirPlayDevice : IMirrorSink
{
    readonly AirPlayService service;
    readonly Lock gate = new();
    readonly List<VideoFrame> held = [];
    VideoFormat? videoFormat;
    AudioFormat? audioFormat;
    bool begun;

    internal AirPlayDevice(AirPlayConnection connection, AirPlayService service)
    {
        this.Connection = connection;
        this.service = service;
        this.ConnectedAt = DateTimeOffset.Now;
    }

    public AirPlayConnection Connection { get; }

    public IAirPlayWindow? Window { get; private set; }

    /// <summary>"Allan's iPhone", or the device's address before it says.</summary>
    public string Name => this.Connection.DeviceName is { Length: > 0 } name ? name : this.Connection.Remote?.Address.ToString() ?? "?";

    /// <summary>The device's own id, the same each time it connects; null when it hasn't said.</summary>
    public string? DeviceId => this.Connection.DeviceId;

    /// <summary>"iPhone16,1" and the like; empty before the device says.</summary>
    public string Model => this.Connection.DeviceModel ?? "";

    public DateTimeOffset ConnectedAt { get; }

    public bool IsRecording => this.Window?.IsRecording == true;

    public TimeSpan RecordingElapsed => this.Window?.RecordingElapsed ?? TimeSpan.Zero;

    public bool KeepOnTop => this.Window?.KeepOnTop == true;

    /// <summary>What went wrong last (a recording that couldn't start), from the system.</summary>
    public string? Problem { get; internal set; }

    internal void Attach(IAirPlayWindow window)
    {
        lock (this.gate)
        {
            this.Window = window;
            if (this.audioFormat != null)
                window.AudioFormatChanged(this.audioFormat);
            if (this.videoFormat != null)
                window.VideoFormatChanged(this.videoFormat);
            foreach (var frame in this.held)
                window.VideoFrameReceived(frame);
            this.held.Clear();
        }
    }

    IMirrorSink? Target
    {
        get
        {
            lock (this.gate)
                return this.Window;
        }
    }

    public void Identified(string name, string model)
    {
        if (this.begun)
            return;
        this.begun = true;
        this.service.Begin(this);
    }

    public void VideoFormatChanged(VideoFormat format)
    {
        lock (this.gate)
        {
            this.videoFormat = format;
            this.held.Clear();
            if (this.Window == null)
                return;
        }
        this.Target?.VideoFormatChanged(format);
    }

    public void VideoFrameReceived(VideoFrame frame)
    {
        lock (this.gate)
        {
            if (this.Window == null)
            {
                // A few seconds' worth at most, from the last format (a key frame follows it).
                if (this.held.Count < 300)
                    this.held.Add(frame);
                return;
            }
        }
        this.Target?.VideoFrameReceived(frame);
    }

    public void AudioFormatChanged(AudioFormat format)
    {
        lock (this.gate)
            this.audioFormat = format;
        this.Target?.AudioFormatChanged(format);
    }

    public void AudioPacketReceived(AudioPacket packet) => this.Target?.AudioPacketReceived(packet);

    public void VolumeChanged(double decibels) => this.Target?.VolumeChanged(decibels);

    public void VideoStopped() => this.Target?.VideoStopped();

    public void AudioStopped() => this.Target?.AudioStopped();
}
