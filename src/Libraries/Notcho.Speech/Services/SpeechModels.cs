using System.Globalization;
using System.Net.Http;
using System.Security.Cryptography;
using Microsoft.Extensions.Logging;
using Shiny;
using Shiny.Net.Http;
using Shiny.Speech.Whisper;
using Whisper.net.Ggml;

namespace Notcho.Services;

/// <summary>What turns speech into text: the computer's own recognizer, or Whisper on this computer.</summary>
public enum SpeechEngine
{
    Platform,
    Whisper,
    Parakeet
}

/// <summary>Where a Whisper model is, from not on this computer to ready to use.</summary>
public enum ModelDownloadState
{
    NotDownloaded,
    /// <summary>Queued, and about to start.</summary>
    Queued,
    Downloading,
    /// <summary>The connection dropped; it carries on by itself when it's back.</summary>
    WaitingForNetwork,
    /// <summary>Wi-Fi only is on and this isn't Wi-Fi; it starts by itself on Wi-Fi.</summary>
    WaitingForWifi,
    Paused,
    /// <summary>Downloaded, and its size and checksum are being checked before it's used.</summary>
    Verifying,
    Downloaded,
    Failed
}

/// <summary>A model's download as every view shows it: the same numbers in Settings, the tabs and the closed notch.</summary>
/// <param name="Bytes">How much of it is on this computer so far.</param>
/// <param name="Total">The whole file: the catalog's exact size.</param>
/// <param name="BytesPerSecond">How fast it's coming, over the last few seconds; 0 when it isn't.</param>
/// <param name="Problem">Why it failed, in a sentence; null unless it did.</param>
public sealed record ModelDownload(WhisperModelInfo Model, ModelDownloadState State, long Bytes, long Total, double BytesPerSecond, string? Problem = null)
{
    /// <summary>0 to 1.</summary>
    public double Fraction => this.Total > 0 ? Math.Clamp((double)this.Bytes / this.Total, 0, 1) : 0;

    /// <summary>How long the rest will take at the speed it's going; null when it isn't moving.</summary>
    public TimeSpan? TimeLeft => this.State == ModelDownloadState.Downloading && this.BytesPerSecond > 0
        ? TimeSpan.FromSeconds(Math.Max(0, this.Total - this.Bytes) / this.BytesPerSecond)
        : null;

    /// <summary>Under way, paused or being checked: started, and not yet done or given up on.</summary>
    public bool IsInFlight => this.State is ModelDownloadState.Queued or ModelDownloadState.Downloading or ModelDownloadState.WaitingForNetwork
        or ModelDownloadState.WaitingForWifi or ModelDownloadState.Paused or ModelDownloadState.Verifying;

    /// <summary>Can be paused: queued, moving, or waiting for a connection.</summary>
    public bool CanPause => this.State is ModelDownloadState.Queued or ModelDownloadState.Downloading or ModelDownloadState.WaitingForNetwork or ModelDownloadState.WaitingForWifi;
}

/// <summary>The words and numbers for Whisper models and their downloads, kept apart from the service so they can be tested.</summary>
public static class SpeechModelText
{
    static readonly SpeechModelsLocalized L = new(Strings.For<SpeechModels>());

    /// <summary>What each download is called in Shiny.Net.Http: whisper-, then the model's file name.</summary>
    public const string IdentifierPrefix = "whisper-";

    public static string Identifier(WhisperModelInfo model) => IdentifierPrefix + model.FileName;

    /// <summary>The model a download is for, or null for a download that isn't a Whisper model's.</summary>
    public static WhisperModelInfo? FromIdentifier(string identifier)
        => identifier.StartsWith(IdentifierPrefix, StringComparison.Ordinal)
            ? WhisperModels.FindByFileName(identifier[IdentifierPrefix.Length..])
            : null;

    /// <summary>
    /// Where a download is written while it comes in: beside the model, under a name the model store never loads
    /// and removes with the model (its leftovers are <c>file.*.tmp</c>). It's moved into place once it checks out.
    /// </summary>
    public static string PartialPath(string modelPath) => modelPath + ".download.tmp";

    /// <summary>
    /// The models Settings offers on a desktop: every size from Tiny to Large v3 Turbo, without the files meant for
    /// a Raspberry Pi (the compact Tiny ones) or a workstation (full Medium, and Large v3 at 1 to 3 GB).
    /// </summary>
    public static bool SuitsDesktop(WhisperModelInfo model) => model.Type switch
    {
        GgmlType.Tiny or GgmlType.TinyEn => !model.IsQuantized,
        GgmlType.Medium or GgmlType.MediumEn => model.IsQuantized,
        GgmlType.LargeV1 or GgmlType.LargeV2 or GgmlType.LargeV3 => false,
        _ => true
    };

    /// <summary>The catalog, as Settings lists it.</summary>
    public static IReadOnlyList<WhisperModelInfo> Choices(IEnumerable<WhisperModelInfo> catalog) => catalog.Where(SuitsDesktop).ToList();

    /// <summary>The recommended model for this computer: English-only when its language is English, since that's more accurate.</summary>
    public static WhisperModelInfo Recommended(CultureInfo culture)
        => WhisperModels.GetRecommended(WhisperDeviceClass.Desktop, culture.TwoLetterISOLanguageName == "en");

    /// <summary>The model chosen in Settings while it's one of the choices; otherwise the recommended one.</summary>
    public static WhisperModelInfo Selected(string? fileName, IReadOnlyList<WhisperModelInfo> choices, WhisperModelInfo recommended)
        => choices.FirstOrDefault(m => String.Equals(m.FileName, fileName, StringComparison.OrdinalIgnoreCase)) ?? recommended;

    /// <summary>What a transfer's state means for the model it's downloading. Completed is checked before it's done.</summary>
    public static ModelDownloadState Map(HttpTransferState state) => state switch
    {
        HttpTransferState.Pending or HttpTransferState.Unknown => ModelDownloadState.Queued,
        HttpTransferState.InProgress => ModelDownloadState.Downloading,
        HttpTransferState.Paused => ModelDownloadState.Paused,
        HttpTransferState.PausedByNoNetwork => ModelDownloadState.WaitingForNetwork,
        HttpTransferState.PausedByCostedNetwork => ModelDownloadState.WaitingForWifi,
        HttpTransferState.Completed => ModelDownloadState.Verifying,
        HttpTransferState.Error => ModelDownloadState.Failed,
        _ => ModelDownloadState.NotDownloaded
    };

    /// <summary>A size in the catalog's own units (decimal): "62 MB", "1.5 GB".</summary>
    public static string Bytes(long bytes) => bytes >= 1_000_000_000
        ? String.Create(CultureInfo.InvariantCulture, $"{bytes / 1_000_000_000d:0.0} GB")
        : String.Create(CultureInfo.InvariantCulture, $"{Math.Round(bytes / 1_000_000d):0} MB");

    /// <summary>A speed: "4.2 MB/s", or "640 KB/s" below a megabyte.</summary>
    public static string Speed(double bytesPerSecond) => bytesPerSecond >= 1_000_000
        ? String.Create(CultureInfo.InvariantCulture, $"{bytesPerSecond / 1_000_000d:0.0} MB/s")
        : String.Create(CultureInfo.InvariantCulture, $"{Math.Max(1, Math.Round(bytesPerSecond / 1000d)):0} KB/s");

    /// <summary>Time left, rounded the way a person says it: "a few seconds left", "40 sec left", "3 min left", "1 hr 5 min left".</summary>
    public static string TimeLeft(TimeSpan left) => left.TotalSeconds switch
    {
        < 10 => L.FewSecondsLeft,
        < 60 => L.SecondsLeftFormat(Math.Ceiling(left.TotalSeconds / 10) * 10),
        < 3600 => L.MinutesLeftFormat(Math.Ceiling(left.TotalMinutes)),
        _ => left.Minutes == 0 ? L.HoursLeftFormat((int)left.TotalHours) : L.HoursMinutesLeftFormat((int)left.TotalHours, left.Minutes)
    };

    /// <summary>
    /// The download's state in a few words, with its numbers while it's moving:
    /// "62 MB of 148 MB · 4.2 MB/s · 1 min left", "Paused at 62 MB of 148 MB", "Verifying…".
    /// </summary>
    public static string Status(ModelDownload download)
    {
        var amount = L.AmountFormat(Bytes(download.Bytes), Bytes(download.Total));
        return download.State switch
        {
            ModelDownloadState.Queued => L.WaitingToStart,
            ModelDownloadState.Downloading => String.Join(" · ", new[]
            {
                amount,
                download.BytesPerSecond > 0 ? Speed(download.BytesPerSecond) : null,
                download.TimeLeft is { } left ? TimeLeft(left) : null
            }.OfType<string>()),
            ModelDownloadState.WaitingForNetwork => L.WaitingForNetworkFormat(amount),
            ModelDownloadState.WaitingForWifi => L.WaitingForWifiFormat(amount),
            ModelDownloadState.Paused => L.PausedAtFormat(amount),
            ModelDownloadState.Verifying => L.Verifying,
            ModelDownloadState.Downloaded => L.Downloaded,
            ModelDownloadState.Failed => download.Problem ?? L.DownloadFailed,
            _ => L.NotDownloaded
        };
    }

    /// <summary>
    /// The short line the tabs and the closed notch show while a model comes down:
    /// "Downloading Whisper Base · 42% · 1 min left".
    /// </summary>
    public static string Glance(ModelDownload download)
    {
        var name = $"Whisper {download.Model.DisplayName}";
        var percent = $"{download.Fraction * 100:0}%";
        return download.State switch
        {
            ModelDownloadState.Downloading when download.TimeLeft is { } left => L.DownloadingLeftFormat(name, percent, TimeLeft(left)),
            ModelDownloadState.Downloading => L.DownloadingFormat(name, percent),
            ModelDownloadState.Queued => L.DownloadingStartingFormat(name),
            ModelDownloadState.WaitingForNetwork => L.DownloadingNoNetworkFormat(name, percent),
            ModelDownloadState.WaitingForWifi => L.DownloadingNoWifiFormat(name, percent),
            ModelDownloadState.Paused => L.DownloadingPausedFormat(name, percent),
            ModelDownloadState.Verifying => L.VerifyingModelFormat(name),
            ModelDownloadState.Failed => L.CouldntDownloadFormat(name, download.Problem ?? L.ItFailed),
            _ => name
        };
    }

    internal static string CouldntPlaceModel => L.CouldntPlaceModel;

    internal static string CouldntCheck => L.CouldntCheck;

    internal static string Damaged => L.Damaged;

    /// <summary>Why a finished download can't be used, from what's on disk; null when it's a model of the right size.</summary>
    public static string? FileProblem(WhisperModelFileState state, long size, long expected) => state switch
    {
        WhisperModelFileState.Missing => L.DidntArrive,
        WhisperModelFileState.WrongSize => L.StoppedShortFormat(Bytes(size), Bytes(expected)),
        WhisperModelFileState.NotAModel => L.NotAModel,
        _ => null
    };

    /// <summary>Why a download failed, in a sentence: the server's answer when it gave one.</summary>
    public static string Explain(Exception? exception) => exception switch
    {
        HttpRequestException { StatusCode: { } code } => L.ServerAnsweredFormat((int)code, code),
        HttpRequestException => L.CouldntReachServer,
        null => L.DownloadFailed,
        _ => exception.Message
    };
}

/// <summary>
/// Whisper's models on this computer: which to use, which are downloaded, and downloading them when (and only
/// when) the user asks. One place that every view reads, so Settings, the tabs and the closed notch show the
/// same numbers.
/// </summary>
/// <remarks>
/// <para>
/// Downloads go through Shiny.Net.Http's managed transfers: resumable with HTTP ranges, retried when the
/// connection comes back, and kept across restarts (an unfinished one carries on when Notcho starts again, or
/// stays paused if it was paused). Each is written beside the model under a temporary name, then checked
/// against the catalog's exact size, the ggml header and its SHA-256, and only then moved into place. A file
/// that doesn't check out is deleted and the download reported as failed.
/// </para>
/// <para>
/// Shiny.Net.Http reports progress every couple of seconds; between those the partial file's length is read a
/// few times a second, so the bar moves smoothly and the speed is the last few seconds' average.
/// </para>
/// </remarks>
[Singleton]
public sealed class SpeechModels : IDisposable
{
    static readonly TimeSpan SampleEvery = TimeSpan.FromMilliseconds(250);
    /// <summary>The speed is averaged over this much of the download.</summary>
    static readonly TimeSpan SpeedWindow = TimeSpan.FromSeconds(3);
    /// <summary>
    /// How often the transfers' own record is read while one is in flight: waiting for the network or for Wi-Fi is
    /// written there without an update being raised.
    /// </summary>
    const int ReconcileEvery = 8;
    /// <summary>
    /// The loaded model is let go after this long unused, as Parakeet's is (its <c>UnloadAfter</c>): Whisper's cache
    /// keeps every model it loads until told otherwise, up to a few gigabytes each, and one reloads in a second or two.
    /// </summary>
    static readonly TimeSpan UnloadAfter = TimeSpan.FromMinutes(10);

    readonly SpeechSettings settings;
    readonly IWhisperModelStore store;
    readonly WhisperConfig config;
    readonly WhisperFactoryCache factories;
    readonly IHttpTransferManager transfers;
    readonly IDispatcher dispatcher;
    readonly TimeProvider time;
    readonly ILogger logger;
    readonly IDispatcherTimer sampler;
    readonly IDispatcherTimer idle;
    /// <summary>Guards <see cref="uses"/> against an unload: a transcription starts off the main thread.</summary>
    readonly object useGate = new();
    /// <summary>Transcriptions and live listening using the loaded model now: it's never unloaded under them.</summary>
    int uses;
    /// <summary>An unload was asked for (another model, another engine) while it was in use: it happens once it's free.</summary>
    bool unloadWhenFree;
    /// <summary>Every download started and not yet done, failed or cancelled, by model file name. Touched on the main thread only.</summary>
    readonly Dictionary<string, Tracked> tracked = new(StringComparer.OrdinalIgnoreCase);
    int samples;
    bool reconciling;

    public SpeechModels(SpeechSettings settings, IWhisperModelStore store, WhisperConfig config, WhisperFactoryCache factories, IHttpTransferManager transfers, IDispatcher dispatcher, TimeProvider time, ILogger<SpeechModels> logger)
    {
        this.settings = settings;
        this.store = store;
        this.config = config;
        this.factories = factories;
        this.transfers = transfers;
        this.dispatcher = dispatcher;
        this.time = time;
        this.logger = logger;

        this.Choices = SpeechModelText.Choices(WhisperModels.All);
        this.Recommended = SpeechModelText.Recommended(CultureInfo.CurrentUICulture);
        // Nothing downloads by itself: whatever Settings picked loads only once it's on this computer.
        this.config.AutoDownloadModel = false;
        this.ApplySelected();

        this.sampler = dispatcher.CreateTimer();
        this.sampler.Interval = SampleEvery;
        this.sampler.Tick += (_, _) => this.Sample();

        this.idle = dispatcher.CreateTimer();
        this.idle.Interval = UnloadAfter;
        this.idle.IsRepeating = false;
        this.idle.Tick += (_, _) => this.Unload(whenFree: false);

        this.transfers.UpdateReceived += this.OnUpdate;
        settings.Changed += (_, key) =>
        {
            if (key == nameof(SpeechSettings.WhisperModel))
                this.dispatcher.Dispatch(() =>
                {
                    this.ApplySelected();
                    // The cache keeps the model that was alongside the next one it loads: let it go.
                    this.Unload(whenFree: true);
                    this.Changed?.Invoke(this, EventArgs.Empty);
                });
        };
        _ = this.LoadAsync();
    }

    /// <summary>A model was picked, a download started, finished, failed, paused or was removed: what shows should be built again.</summary>
    public event EventHandler? Changed;

    /// <summary>A download's numbers moved: a few times a second at most, for drawing in place.</summary>
    public event EventHandler? ProgressChanged;

    /// <summary>The models Settings offers.</summary>
    public IReadOnlyList<WhisperModelInfo> Choices { get; }

    /// <summary>The one this computer is recommended.</summary>
    public WhisperModelInfo Recommended { get; }

    /// <summary>The model Whisper uses: the one picked in Settings, else the recommended one.</summary>
    public WhisperModelInfo Selected => SpeechModelText.Selected(this.settings.WhisperModel, this.Choices, this.Recommended);

    /// <summary>The folder models are kept in.</summary>
    public string ModelDirectory => this.store.ModelDirectory;

    /// <summary>The selected model is downloaded and checked: Whisper can listen.</summary>
    public bool IsSelectedReady => this.IsDownloaded(this.Selected);

    public bool IsDownloaded(WhisperModelInfo model)
        => !this.tracked.ContainsKey(model.FileName) && this.store.IsDownloaded(model);

    /// <summary>Uses a model from now on. One that isn't downloaded yet is used once it is.</summary>
    public void Select(WhisperModelInfo model) => this.settings.WhisperModel = model.FileName;

    /// <summary>Where a model's download is.</summary>
    public ModelDownload Status(WhisperModelInfo model)
    {
        if (this.tracked.TryGetValue(model.FileName, out var entry))
            return entry.Snapshot();
        return this.store.IsDownloaded(model)
            ? new ModelDownload(model, ModelDownloadState.Downloaded, model.SizeBytes, model.SizeBytes, 0)
            : new ModelDownload(model, ModelDownloadState.NotDownloaded, 0, model.SizeBytes, 0);
    }

    /// <summary>
    /// The download to show outside Settings (the tabs, the closed notch): the selected model's while it has one
    /// started or failed, else any other under way; null when nothing is.
    /// </summary>
    public ModelDownload? Current
    {
        get
        {
            var selected = this.Status(this.Selected);
            if (selected.IsInFlight || selected.State == ModelDownloadState.Failed)
                return selected;
            return this.tracked.Values.Select(t => t.Snapshot()).FirstOrDefault(d => d.IsInFlight);
        }
    }

    /// <summary>Starts downloading a model, or carries on with one that's paused. Never called but by the user.</summary>
    public async Task DownloadAsync(WhisperModelInfo model)
    {
        if (this.store.IsDownloaded(model) && !this.tracked.ContainsKey(model.FileName))
            return;

        var identifier = SpeechModelText.Identifier(model);
        try
        {
            var existing = (await this.transfers.GetTransfers().ConfigureAwait(true)).FirstOrDefault(t => t.Identifier == identifier);
            if (existing != null)
            {
                await this.ResumeAsync(model).ConfigureAwait(true);
                return;
            }

            Directory.CreateDirectory(this.store.ModelDirectory);
            var partial = SpeechModelText.PartialPath(this.store.GetModelPath(model));
            var request = new HttpTransferRequest(identifier, model.DownloadUri.ToString(), TransferType.Download, partial, UseMeteredConnection: !this.settings.WhisperWifiOnly);
            this.Track(model, ModelDownloadState.Queued, 0);
            await this.transfers.Queue(request).ConfigureAwait(true);
            this.logger.LogInformation("Downloading Whisper model {Model}", model.FileName);
        }
        catch (Exception ex)
        {
            this.logger.LogWarning(ex, "Couldn't start downloading {Model}", model.FileName);
            this.Fail(model, ex.Message);
        }
        this.Raise();
    }

    /// <summary>Stops a download where it is, to carry on later (and after a restart).</summary>
    public async Task PauseAsync(WhisperModelInfo model)
    {
        await this.transfers.Pause(SpeechModelText.Identifier(model)).ConfigureAwait(true);
        if (this.tracked.TryGetValue(model.FileName, out var entry))
        {
            entry.State = ModelDownloadState.Paused;
            entry.ResetSpeed();
        }
        this.Raise();
    }

    public async Task ResumeAsync(WhisperModelInfo model)
    {
        await this.transfers.Resume(SpeechModelText.Identifier(model)).ConfigureAwait(true);
        if (this.tracked.TryGetValue(model.FileName, out var entry))
            entry.State = ModelDownloadState.Queued;
        this.Raise();
    }

    /// <summary>Gives up on a download and removes what had come down.</summary>
    public async Task CancelAsync(WhisperModelInfo model)
    {
        await this.transfers.Cancel(SpeechModelText.Identifier(model)).ConfigureAwait(true);
        TryDelete(SpeechModelText.PartialPath(this.store.GetModelPath(model)));
        this.tracked.Remove(model.FileName);
        this.Raise();
    }

    /// <summary>Forgets a failed download, so the model shows as not downloaded again.</summary>
    public void Dismiss(WhisperModelInfo model)
    {
        if (this.tracked.TryGetValue(model.FileName, out var entry) && entry.State == ModelDownloadState.Failed)
        {
            this.tracked.Remove(model.FileName);
            this.Raise();
        }
    }

    /// <summary>Removes a downloaded model from this computer, to free the space. It can be downloaded again.</summary>
    /// <param name="inUse">Whisper is listening now: the loaded model stays in memory until it stops.</param>
    public void Delete(WhisperModelInfo model, bool inUse)
    {
        try
        {
            // The loaded model maps the file: let go of it first, unless it's being listened or transcribed with
            // (which the count knows better than inUse: Dictation's push to talk isn't listening), then once it's free.
            this.Unload(whenFree: true);
            this.store.Delete(model);
        }
        catch (Exception ex)
        {
            this.logger.LogWarning(ex, "Couldn't delete Whisper model {Model}", model.FileName);
        }
        this.tracked.Remove(model.FileName);
        this.Raise();
    }

    /// <summary>
    /// The download finished: called by Shiny.Net.Http (see <see cref="SpeechModelDownloads"/>) before it forgets
    /// the transfer, so a restart part way through checking it checks it again rather than losing it.
    /// </summary>
    internal async Task CompleteAsync(HttpTransferRequest request)
    {
        if (SpeechModelText.FromIdentifier(request.Identifier) is not { } model)
            return;

        await this.OnMainAsync(() =>
        {
            this.Track(model, ModelDownloadState.Verifying, model.SizeBytes);
            this.Raise();
        }).ConfigureAwait(false);

        var partial = request.LocalFilePath;
        string? problem;
        try
        {
            problem = await Task.Run(() => this.Verify(model, partial)).ConfigureAwait(false);
            if (problem == null)
            {
                File.Move(partial, this.store.GetModelPath(model), overwrite: true);
                if (!this.store.IsDownloaded(model))
                    problem = SpeechModelText.CouldntPlaceModel;
            }
        }
        catch (Exception ex)
        {
            this.logger.LogWarning(ex, "Couldn't check the Whisper model {Model}", model.FileName);
            problem = SpeechModelText.CouldntCheck;
        }

        if (problem != null)
        {
            TryDelete(partial);
            this.logger.LogWarning("Whisper model {Model} failed its check: {Problem}", model.FileName, problem);
        }
        else
        {
            this.logger.LogInformation("Whisper model {Model} downloaded and verified", model.FileName);
        }

        await this.OnMainAsync(() =>
        {
            if (problem == null)
                this.tracked.Remove(model.FileName);
            else
                this.Fail(model, problem);
            this.Raise();
        }).ConfigureAwait(false);
    }

    /// <summary>The finished file's size, header and SHA-256 against the catalog; null when it's the model, else why not.</summary>
    string? Verify(WhisperModelInfo model, string partial)
    {
        var state = WhisperModelStore.GetFileState(partial, model.SizeBytes);
        var size = File.Exists(partial) ? new FileInfo(partial).Length : 0;
        if (SpeechModelText.FileProblem(state, size, model.SizeBytes) is { } problem)
            return problem;

        using var stream = File.OpenRead(partial);
        var hash = Convert.ToHexStringLower(SHA256.HashData(stream));
        return String.Equals(hash, model.Sha256, StringComparison.OrdinalIgnoreCase)
            ? null
            : SpeechModelText.Damaged;
    }

    /// <summary>
    /// The downloads Shiny.Net.Http kept from before a restart: shown as they are, in flight or paused. One whose
    /// model is already in place (it was moved there just before the app quit) is let go.
    /// </summary>
    async Task LoadAsync()
    {
        try
        {
            var kept = await this.transfers.GetTransfers().ConfigureAwait(true);
            var mine = kept
                .Select(t => (Transfer: t, Model: SpeechModelText.FromIdentifier(t.Identifier)))
                .Where(x => x.Model != null)
                .ToList();
            foreach (var (transfer, model) in mine.Where(x => this.store.IsDownloaded(x.Model!)))
                await this.transfers.Cancel(transfer.Identifier).ConfigureAwait(true);
            foreach (var (transfer, model) in mine.Where(x => !this.store.IsDownloaded(x.Model!)))
                this.Track(model!, SpeechModelText.Map(transfer.Status), transfer.BytesTransferred);
            if (mine.Count > 0)
                this.Raise();
        }
        catch (Exception ex)
        {
            this.logger.LogWarning(ex, "Couldn't read the Whisper downloads kept from before");
        }
    }

    void OnUpdate(object? sender, HttpTransferResult result)
    {
        if (SpeechModelText.FromIdentifier(result.Request.Identifier) is not { } model)
            return;
        this.dispatcher.Dispatch(() => this.OnUpdate(model, result));
    }

    void OnUpdate(WhisperModelInfo model, HttpTransferResult result)
    {
        switch (result.Status)
        {
            // Checked by CompleteAsync, which says how it went.
            case HttpTransferState.Completed:
                return;
            case HttpTransferState.Canceled:
                if (this.tracked.Remove(model.FileName))
                    this.Raise();
                return;
            case HttpTransferState.Error:
                TryDelete(SpeechModelText.PartialPath(this.store.GetModelPath(model)));
                this.Fail(model, SpeechModelText.Explain(result.Exception));
                this.Raise();
                return;
        }

        var state = SpeechModelText.Map(result.Status);
        var entry = this.Track(model, state, result.Progress.BytesTransferred);
        if (entry.Changed)
        {
            entry.Changed = false;
            this.Raise();
        }
        else
        {
            this.ProgressChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    Tracked Track(WhisperModelInfo model, ModelDownloadState state, long bytes)
    {
        if (!this.tracked.TryGetValue(model.FileName, out var entry))
        {
            entry = new Tracked(model, SpeechModelText.PartialPath(this.store.GetModelPath(model)));
            this.tracked[model.FileName] = entry;
            entry.Changed = true;
        }
        if (entry.State != state)
        {
            entry.Changed = true;
            entry.Problem = null;
            if (state != ModelDownloadState.Downloading)
                entry.ResetSpeed();
        }
        entry.State = state;
        entry.Bytes = Math.Max(entry.Bytes, bytes);
        this.UpdateSampler();
        return entry;
    }

    void Fail(WhisperModelInfo model, string problem)
    {
        var entry = this.Track(model, ModelDownloadState.Failed, 0);
        entry.Problem = problem;
        entry.Bytes = 0;
    }

    /// <summary>
    /// Reads how much of each moving download is on disk, for the bar and the speed between Shiny's reports; and
    /// every couple of seconds, where each download is by Shiny's own record.
    /// </summary>
    void Sample()
    {
        var now = this.time.GetUtcNow();
        var moving = this.tracked.Values.Where(t => t.State == ModelDownloadState.Downloading).ToList();
        foreach (var entry in moving)
            entry.Sample(now, SpeedWindow);
        if (moving.Count > 0)
            this.ProgressChanged?.Invoke(this, EventArgs.Empty);
        if (++this.samples % ReconcileEvery == 0)
            _ = this.ReconcileAsync();
        this.UpdateSampler();
    }

    /// <summary>
    /// Takes each download's state from Shiny.Net.Http's record: a dropped connection, or a wait for Wi-Fi, is
    /// written there without an update. Done, failed and cancelled downloads arrive as updates, so they're left alone.
    /// </summary>
    async Task ReconcileAsync()
    {
        if (this.reconciling)
            return;
        this.reconciling = true;
        try
        {
            var kept = (await this.transfers.GetTransfers().ConfigureAwait(true)).ToDictionary(t => t.Identifier);
            var changed = false;
            var waiting = this.tracked.Values
                .Where(t => t.State is ModelDownloadState.Queued or ModelDownloadState.Downloading or ModelDownloadState.WaitingForNetwork or ModelDownloadState.WaitingForWifi)
                .Select(t => (Entry: t, Transfer: kept.GetValueOrDefault(SpeechModelText.Identifier(t.Model))))
                .Where(x => x.Transfer != null && SpeechModelText.Map(x.Transfer.Status) is not ModelDownloadState.Verifying and not ModelDownloadState.NotDownloaded and not ModelDownloadState.Failed)
                .ToList();
            foreach (var (entry, transfer) in waiting)
            {
                var updated = this.Track(entry.Model, SpeechModelText.Map(transfer!.Status), transfer.BytesTransferred);
                changed |= updated.Changed;
                updated.Changed = false;
            }
            if (changed)
                this.Raise();
        }
        catch (Exception ex)
        {
            this.logger.LogDebug(ex, "Couldn't read the transfers' states");
        }
        finally
        {
            this.reconciling = false;
        }
    }

    /// <summary>Samples while something is in flight: often while it moves, for its progress; else for its state.</summary>
    void UpdateSampler()
    {
        var moving = this.tracked.Values.Any(t => t.State is ModelDownloadState.Queued or ModelDownloadState.Downloading or ModelDownloadState.WaitingForNetwork or ModelDownloadState.WaitingForWifi);
        if (moving && !this.sampler.IsRunning)
            this.sampler.Start();
        else if (!moving && this.sampler.IsRunning)
            this.sampler.Stop();
    }

    /// <summary>A transcription or live listening starts with the loaded model: it isn't unloaded until it ends.</summary>
    internal void BeginUse()
    {
        lock (this.useGate)
            this.uses++;
    }

    /// <summary>A use ended (on any thread): an unload asked for meanwhile happens now, else the idle wait starts again.</summary>
    internal void EndUse()
    {
        lock (this.useGate)
            this.uses = Math.Max(0, this.uses - 1);
        this.dispatcher.Dispatch(() =>
        {
            if (this.unloadWhenFree)
            {
                this.Unload(whenFree: true);
            }
            else
            {
                this.idle.Stop();
                this.idle.Start();
            }
        });
    }

    /// <summary>
    /// Lets go of every loaded model, unless one is in use (unloading under a transcription would pull it out from
    /// under it). <paramref name="whenFree"/>: then do it as soon as it's free; else (the idle wait) the use's end
    /// starts the wait again.
    /// </summary>
    internal void Unload(bool whenFree)
    {
        lock (this.useGate)
        {
            if (this.uses > 0)
            {
                this.unloadWhenFree |= whenFree;
                return;
            }
            this.unloadWhenFree = false;
            this.idle.Stop();
            try
            {
                this.factories.Unload();
            }
            catch (Exception ex)
            {
                this.logger.LogDebug(ex, "Couldn't unload Whisper");
            }
        }
    }

    void ApplySelected()
    {
        var model = this.Selected;
        this.config.ModelType = model.Type;
        this.config.Quantization = model.Quantization;
    }

    void Raise()
    {
        this.UpdateSampler();
        this.Changed?.Invoke(this, EventArgs.Empty);
        this.ProgressChanged?.Invoke(this, EventArgs.Empty);
    }

    Task OnMainAsync(Action action)
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        this.dispatcher.Dispatch(() =>
        {
            try
            {
                action();
                done.SetResult();
            }
            catch (Exception ex)
            {
                done.SetException(ex);
            }
        });
        return done.Task;
    }

    static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch
        {
            // Left behind, it's removed with the model (the store clears its .tmp files).
        }
    }

    public void Dispose()
    {
        this.transfers.UpdateReceived -= this.OnUpdate;
        this.sampler.Stop();
        this.idle.Stop();
    }

    /// <summary>One download's state, with the samples its speed is worked out from.</summary>
    sealed class Tracked(WhisperModelInfo model, string partial)
    {
        readonly Queue<(DateTimeOffset At, long Bytes)> samples = new();

        public WhisperModelInfo Model { get; } = model;
        public ModelDownloadState State { get; set; } = ModelDownloadState.Queued;
        public long Bytes { get; set; }
        public double BytesPerSecond { get; private set; }
        public string? Problem { get; set; }
        /// <summary>The state changed since it was last shown: what shows is built again, not just redrawn.</summary>
        public bool Changed { get; set; }

        public void Sample(DateTimeOffset now, TimeSpan window)
        {
            var file = new FileInfo(partial);
            if (file.Exists)
                this.Bytes = Math.Min(file.Length, this.Model.SizeBytes);

            this.samples.Enqueue((now, this.Bytes));
            while (this.samples.Count > 2 && now - this.samples.Peek().At > window)
                this.samples.Dequeue();
            var (at, bytes) = this.samples.Peek();
            var seconds = (now - at).TotalSeconds;
            this.BytesPerSecond = seconds > 0.5 ? Math.Max(0, (this.Bytes - bytes) / seconds) : this.BytesPerSecond;
        }

        public void ResetSpeed()
        {
            this.samples.Clear();
            this.BytesPerSecond = 0;
        }

        public ModelDownload Snapshot() => new(this.Model, this.State, this.Bytes, this.Model.SizeBytes, this.BytesPerSecond, this.Problem);
    }
}

/// <summary>
/// Shiny.Net.Http's word that a transfer finished or failed, handed to <see cref="SpeechModels"/> (Whisper) or
/// <see cref="ParakeetDownloads"/> by its identifier. Registered by each head with its transfers
/// (<c>AddHttpClientTransfers</c> or <c>AddHttpTransfers</c>).
/// </summary>
public sealed class SpeechModelDownloads(IServiceProvider services, ILogger<SpeechModelDownloads> logger) : IHttpTransferDelegate
{
    public Task OnCompleted(HttpTransferRequest request)
        => request.Identifier.StartsWith(ParakeetDownloadText.IdentifierPrefix, StringComparison.Ordinal)
            ? services.GetRequiredService<ParakeetDownloads>().CompleteAsync(request)
            : services.GetRequiredService<SpeechModels>().CompleteAsync(request);

    public Task OnError(HttpTransferRequest request, int statusCode, Exception ex)
    {
        // The failure itself reaches SpeechModels as the transfer's Error update.
        logger.LogWarning(ex, "Download {Identifier} failed ({Status})", request.Identifier, statusCode);
        return Task.CompletedTask;
    }
}
