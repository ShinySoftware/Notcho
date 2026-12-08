using System.Globalization;
using System.Security.Cryptography;
using Microsoft.Extensions.Logging;
using Shiny;
using Shiny.Net.Http;
using Shiny.Speech.Parakeet;

namespace Notcho.Services;

/// <summary>Where a Parakeet model's download is.</summary>
public sealed record ParakeetDownload(ParakeetModelInfo Model, ModelDownloadState State, double Fraction, string? Problem = null)
{
    /// <summary>Started, and not yet done or given up on: queued, moving, waiting for a connection or being checked.</summary>
    public bool IsInFlight => this.State is ModelDownloadState.Queued or ModelDownloadState.Downloading or ModelDownloadState.WaitingForNetwork
        or ModelDownloadState.WaitingForWifi or ModelDownloadState.Paused or ModelDownloadState.Verifying;
}

/// <summary>Names and paths for Parakeet's downloads, kept apart so they can be tested without transfers.</summary>
public static class ParakeetDownloadText
{
    /// <summary>Every Parakeet transfer's identifier starts with this; Whisper's start with <see cref="SpeechModelText.IdentifierPrefix"/>.</summary>
    public const string IdentifierPrefix = "parakeet-";

    /// <summary>"parakeet-TdtV2English/encoder.int8.onnx": one transfer per file of a model.</summary>
    public static string Identifier(ParakeetModelInfo model, ParakeetModelFile file) => $"{IdentifierPrefix}{model.Model}/{file.Name}";

    /// <summary>The model and file a transfer is for; null for anything that isn't one of Parakeet's.</summary>
    public static (ParakeetModelInfo Model, ParakeetModelFile File)? FromIdentifier(string identifier)
    {
        if (!identifier.StartsWith(IdentifierPrefix, StringComparison.Ordinal))
            return null;
        var parts = identifier[IdentifierPrefix.Length..].Split('/', 2);
        if (parts.Length != 2 || !Enum.TryParse<ParakeetModel>(parts[0], out var which))
            return null;
        var model = ParakeetModels.All.FirstOrDefault(m => m.Model == which);
        var file = model?.Files.FirstOrDefault(f => f.Name == parts[1]);
        return model != null && file != null ? (model, file) : null;
    }

    /// <summary>Where a file comes down to before it's checked; the store's Delete removes it with the model's folder.</summary>
    public static string PartialPath(string modelDirectory, ParakeetModelFile file) => Path.Combine(modelDirectory, file.Name + ".download.tmp");

    /// <summary>
    /// One state for a model from its files' transfers: moving beats queued beats waiting beats paused beats being
    /// checked, so the model shows what its busiest file is doing.
    /// </summary>
    public static ModelDownloadState Combine(IEnumerable<ModelDownloadState> files)
    {
        var states = files.ToList();
        ModelDownloadState[] order =
        [
            ModelDownloadState.Downloading,
            ModelDownloadState.Queued,
            ModelDownloadState.WaitingForNetwork,
            ModelDownloadState.WaitingForWifi,
            ModelDownloadState.Paused,
            ModelDownloadState.Verifying
        ];
        return order.Where(states.Contains).DefaultIfEmpty(ModelDownloadState.Queued).First();
    }
}

/// <summary>
/// Parakeet's models for Settings ▸ Speech to Text: which one is in use, whether it's on this computer, and downloading
/// (with progress), cancelling and deleting them. Nothing downloads but from Settings, by a click. Each of a model's
/// files is a Shiny.Net.Http transfer of its own, checked by size and SHA-256 before it's moved into the store's
/// folder, so a cancelled or failed download keeps the files it finished and picks up from them.
/// </summary>
[Singleton]
public sealed class ParakeetDownloads : IDisposable
{
    /// <summary>How often the bar is redrawn from the files on disk while something downloads.</summary>
    static readonly TimeSpan SampleEvery = TimeSpan.FromMilliseconds(250);

    readonly IParakeetModelStore store;
    readonly ParakeetConfig config;
    readonly ParakeetRecognizerCache cache;
    readonly SpeechSettings settings;
    readonly IHttpTransferManager transfers;
    readonly IDispatcher dispatcher;
    readonly ILogger logger;
    readonly IDispatcherTimer sampler;
    /// <summary>Every download started and not yet done or dismissed, by model. Touched on the main thread only.</summary>
    readonly Dictionary<ParakeetModel, Tracked> tracked = new();

    public ParakeetDownloads(IParakeetModelStore store, ParakeetConfig config, ParakeetRecognizerCache cache, SpeechSettings settings, IHttpTransferManager transfers, IDispatcher dispatcher, ILogger<ParakeetDownloads> logger)
    {
        this.store = store;
        this.config = config;
        this.cache = cache;
        this.settings = settings;
        this.transfers = transfers;
        this.dispatcher = dispatcher;
        this.logger = logger;
        this.config.Model = this.Selected.Model;

        this.sampler = dispatcher.CreateTimer();
        this.sampler.Interval = SampleEvery;
        this.sampler.Tick += (_, _) => this.ProgressChanged?.Invoke(this, EventArgs.Empty);

        this.transfers.UpdateReceived += this.OnUpdate;
        _ = this.LoadAsync();
    }

    /// <summary>A model was picked, or a download started, finished, failed or was deleted.</summary>
    public event EventHandler? Changed;

    /// <summary>A download moved on.</summary>
    public event EventHandler? ProgressChanged;

    public IReadOnlyList<ParakeetModelInfo> Choices => ParakeetModels.All;

    /// <summary>English only for a computer in English (it's a little better at it), else the 25-language model.</summary>
    public ParakeetModelInfo Recommended => ParakeetModels.GetRecommended(CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "en");

    public ParakeetModelInfo Selected => Enum.TryParse<ParakeetModel>(this.settings.ParakeetModel, out var model) ? ParakeetModels.Get(model) : this.Recommended;

    public string ModelDirectory => this.store.ModelDirectory;

    public bool IsSelectedReady => this.IsDownloaded(this.Selected);

    public bool IsDownloaded(ParakeetModelInfo model) => !this.tracked.ContainsKey(model.Model) && this.store.IsDownloaded(model);

    /// <summary>Uses a model from now on: the next transcription loads it.</summary>
    public void Select(ParakeetModelInfo model)
    {
        this.settings.ParakeetModel = model.Model.ToString();
        this.config.Model = model.Model;
        this.Changed?.Invoke(this, EventArgs.Empty);
    }

    public ParakeetDownload Status(ParakeetModelInfo model)
    {
        if (this.tracked.TryGetValue(model.Model, out var entry))
        {
            return entry.Problem != null
                ? new ParakeetDownload(model, ModelDownloadState.Failed, 0, entry.Problem)
                : new ParakeetDownload(model, ParakeetDownloadText.Combine(entry.Files.Values), this.Fraction(model));
        }
        return this.store.IsDownloaded(model)
            ? new ParakeetDownload(model, ModelDownloadState.Downloaded, 1)
            : new ParakeetDownload(model, ModelDownloadState.NotDownloaded, 0);
    }

    /// <summary>The download under way, for the closed notch's badge; null when there's none.</summary>
    public ParakeetDownload? Current => this.tracked.Values
        .Where(t => t.Problem == null)
        .Select(t => this.Status(t.Model))
        .FirstOrDefault();

    /// <summary>Queues a transfer for each of the model's files that isn't on this computer yet. Never called but by the user.</summary>
    public async Task DownloadAsync(ParakeetModelInfo model)
    {
        if (this.tracked.ContainsKey(model.Model))
            return;

        var directory = this.store.GetModelDirectory(model);
        var missing = model.Files.Where(f => !IsComplete(directory, f)).ToList();
        if (missing.Count == 0)
        {
            this.Raise();
            return;
        }

        var entry = new Tracked(model);
        foreach (var file in missing)
            entry.Files[file.Name] = ModelDownloadState.Queued;
        this.tracked[model.Model] = entry;
        this.Raise();

        try
        {
            Directory.CreateDirectory(directory);
            var kept = (await this.transfers.GetTransfers().ConfigureAwait(true)).Select(t => t.Identifier).ToHashSet(StringComparer.Ordinal);
            foreach (var file in missing)
            {
                var identifier = ParakeetDownloadText.Identifier(model, file);
                if (kept.Contains(identifier))
                {
                    await this.transfers.Resume(identifier).ConfigureAwait(true);
                }
                else
                {
                    var partial = ParakeetDownloadText.PartialPath(directory, file);
                    await this.transfers.Queue(new HttpTransferRequest(identifier, model.GetDownloadUri(file).ToString(), TransferType.Download, partial)).ConfigureAwait(true);
                }
            }
            this.logger.LogInformation("Downloading Parakeet model {Model} ({Files} files)", model.DisplayName, missing.Count);
        }
        catch (Exception ex)
        {
            this.logger.LogWarning(ex, "Couldn't start downloading Parakeet model {Model}", model.DisplayName);
            await this.FailAsync(model, ex.Message).ConfigureAwait(true);
        }
    }

    /// <summary>Gives up on a download. Files it already finished stay, so downloading again carries on from them.</summary>
    public async Task CancelAsync(ParakeetModelInfo model)
    {
        if (!this.tracked.Remove(model.Model))
            return;
        await this.CancelTransfersAsync(model).ConfigureAwait(true);
        this.logger.LogInformation("Parakeet download of {Model} cancelled", model.DisplayName);
        this.Raise();
    }

    public void Dismiss(ParakeetModelInfo model)
    {
        if (this.tracked.TryGetValue(model.Model, out var entry) && entry.Problem != null)
        {
            this.tracked.Remove(model.Model);
            this.Raise();
        }
    }

    /// <summary>Loads the model in use now, when it's downloaded, so the next transcription doesn't wait for it.</summary>
    public async Task PrepareAsync()
    {
        if (!this.IsSelectedReady)
            return;
        try
        {
            await this.cache.PrepareAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            this.logger.LogWarning(ex, "Couldn't load Parakeet");
        }
    }

    /// <summary>Removes a model from this computer, letting go of the loaded one first.</summary>
    public void Delete(ParakeetModelInfo model)
    {
        try
        {
            // Always, not only for the selected model: the one picked before stays loaded (and its files mapped, so
            // Windows can't delete them) until it's been idle a while, and the cache can't say which model it holds.
            // Unload waits for a decode under way, and the next use loads the selected model again.
            this.cache.Unload();
            this.store.Delete(model);
        }
        catch (Exception ex)
        {
            this.logger.LogWarning(ex, "Couldn't delete Parakeet model {Model}", model.DisplayName);
        }
        this.tracked.Remove(model.Model);
        this.Raise();
    }

    /// <summary>
    /// A file finished: called by Shiny.Net.Http (through <see cref="SpeechModelDownloads"/>) before it forgets the
    /// transfer. Checked off the main thread, then moved into the model's folder.
    /// </summary>
    internal async Task CompleteAsync(HttpTransferRequest request)
    {
        if (ParakeetDownloadText.FromIdentifier(request.Identifier) is not { } target)
            return;
        var (model, file) = target;

        await this.OnMainAsync(() => this.SetFileState(model, file, ModelDownloadState.Verifying)).ConfigureAwait(false);

        var partial = request.LocalFilePath;
        string? problem;
        try
        {
            problem = await Task.Run(() => Verify(file, partial)).ConfigureAwait(false);
            if (problem == null)
                File.Move(partial, Path.Combine(this.store.GetModelDirectory(model), file.Name), overwrite: true);
        }
        catch (Exception ex)
        {
            this.logger.LogWarning(ex, "Couldn't check Parakeet file {File}", file.Name);
            problem = SpeechModelText.CouldntCheck;
        }

        if (problem != null)
        {
            TryDelete(partial);
            this.logger.LogWarning("Parakeet file {File} failed its check: {Problem}", file.Name, problem);
            await this.OnMainAsync(() => _ = this.FailAsync(model, problem)).ConfigureAwait(false);
            return;
        }

        await this.OnMainAsync(() =>
        {
            // a download that failed (or was cancelled) keeps the file it finished, and its failure shows until dismissed
            if (!this.tracked.TryGetValue(model.Model, out var entry) || entry.Problem != null)
                return;
            entry.Files.Remove(file.Name);
            if (entry.Files.Count > 0)
                return;
            this.tracked.Remove(model.Model);
            this.logger.LogInformation("Parakeet model {Model} downloaded and verified", model.DisplayName);
            this.Raise();
        }).ConfigureAwait(false);
    }

    /// <summary>Bytes of the whole model on disk: finished files whole, the rest as far as they've come down.</summary>
    double Fraction(ParakeetModelInfo model)
    {
        var directory = this.store.GetModelDirectory(model);
        var bytes = model.Files.Sum(f => Math.Min(f.SizeBytes, OnDisk(directory, f)));
        return model.SizeBytes > 0 ? Math.Clamp((double)bytes / model.SizeBytes, 0, 1) : 0;
    }

    static long OnDisk(string directory, ParakeetModelFile file)
    {
        var done = new FileInfo(Path.Combine(directory, file.Name));
        if (done.Exists && done.Length == file.SizeBytes)
            return done.Length;
        var partial = new FileInfo(ParakeetDownloadText.PartialPath(directory, file));
        return partial.Exists ? partial.Length : 0;
    }

    static bool IsComplete(string directory, ParakeetModelFile file)
    {
        var info = new FileInfo(Path.Combine(directory, file.Name));
        return info.Exists && info.Length == file.SizeBytes;
    }

    /// <summary>The finished file's size and SHA-256 against the catalog; null when it's right, else why not.</summary>
    static string? Verify(ParakeetModelFile file, string partial)
    {
        var info = new FileInfo(partial);
        if (!info.Exists || info.Length != file.SizeBytes)
            return SpeechModelText.Damaged;
        using var stream = File.OpenRead(partial);
        var hash = Convert.ToHexStringLower(SHA256.HashData(stream));
        return String.Equals(hash, file.Sha256, StringComparison.OrdinalIgnoreCase) ? null : SpeechModelText.Damaged;
    }

    /// <summary>
    /// The transfers Shiny.Net.Http kept from before a restart: shown as under way again. One whose file is already in
    /// place (moved there just before the app quit) is let go.
    /// </summary>
    async Task LoadAsync()
    {
        try
        {
            var mine = (await this.transfers.GetTransfers().ConfigureAwait(true))
                .Select(t => (Transfer: t, Target: ParakeetDownloadText.FromIdentifier(t.Identifier)))
                .Where(x => x.Target != null)
                .Select(x => (x.Transfer, Model: x.Target!.Value.Model, File: x.Target.Value.File))
                .ToList();
            foreach (var (transfer, model, file) in mine.Where(x => IsComplete(this.store.GetModelDirectory(x.Model), x.File)))
                await this.transfers.Cancel(transfer.Identifier).ConfigureAwait(true);
            foreach (var (transfer, model, file) in mine.Where(x => !IsComplete(this.store.GetModelDirectory(x.Model), x.File)))
                this.SetFileState(model, file, SpeechModelText.Map(transfer.Status));
            if (mine.Count > 0)
                this.Raise();
        }
        catch (Exception ex)
        {
            this.logger.LogWarning(ex, "Couldn't read the Parakeet downloads kept from before");
        }
    }

    void OnUpdate(object? sender, HttpTransferResult result)
    {
        if (ParakeetDownloadText.FromIdentifier(result.Request.Identifier) is { } target)
            this.dispatcher.Dispatch(() => this.OnUpdate(target.Model, target.File, result));
    }

    void OnUpdate(ParakeetModelInfo model, ParakeetModelFile file, HttpTransferResult result)
    {
        // Not one this app is following (cancelled, or failed already): its updates are left alone.
        if (!this.tracked.TryGetValue(model.Model, out var entry) || entry.Problem != null)
            return;

        switch (result.Status)
        {
            // Checked by CompleteAsync, which says how it went.
            case HttpTransferState.Completed:
                return;
            case HttpTransferState.Canceled:
                // Cancelled from somewhere other than CancelAsync, which stops following first.
                this.tracked.Remove(model.Model);
                _ = this.CancelTransfersAsync(model);
                this.Raise();
                return;
            case HttpTransferState.Error:
                TryDelete(ParakeetDownloadText.PartialPath(this.store.GetModelDirectory(model), file));
                _ = this.FailAsync(model, SpeechModelText.Explain(result.Exception));
                return;
            default:
                this.SetFileState(model, file, SpeechModelText.Map(result.Status));
                return;
        }
    }

    void SetFileState(ParakeetModelInfo model, ParakeetModelFile file, ModelDownloadState state)
    {
        if (!this.tracked.TryGetValue(model.Model, out var entry))
        {
            entry = new Tracked(model);
            this.tracked[model.Model] = entry;
        }
        var before = ParakeetDownloadText.Combine(entry.Files.Values);
        entry.Files[file.Name] = state;
        if (ParakeetDownloadText.Combine(entry.Files.Values) != before)
            this.Raise();
        else
            this.UpdateSampler();
    }

    /// <summary>Shows why it failed and stops the model's other files: one bad file means downloading it again.</summary>
    async Task FailAsync(ParakeetModelInfo model, string problem)
    {
        if (!this.tracked.TryGetValue(model.Model, out var entry))
        {
            entry = new Tracked(model);
            this.tracked[model.Model] = entry;
        }
        entry.Problem ??= problem;
        this.Raise();
        await this.CancelTransfersAsync(model).ConfigureAwait(true);
    }

    async Task CancelTransfersAsync(ParakeetModelInfo model)
    {
        var directory = this.store.GetModelDirectory(model);
        foreach (var file in model.Files)
        {
            try
            {
                await this.transfers.Cancel(ParakeetDownloadText.Identifier(model, file)).ConfigureAwait(true);
            }
            catch (Exception ex)
            {
                this.logger.LogDebug(ex, "Couldn't cancel the transfer for {File}", file.Name);
            }
            TryDelete(ParakeetDownloadText.PartialPath(directory, file));
        }
    }

    /// <summary>Redraws a few times a second while a file is coming down, from what's on disk.</summary>
    void UpdateSampler()
    {
        var moving = this.tracked.Values.Any(t => t.Problem == null && t.Files.Count > 0);
        if (moving && !this.sampler.IsRunning)
            this.sampler.Start();
        else if (!moving && this.sampler.IsRunning)
            this.sampler.Stop();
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
            // Left behind, it goes with the model's folder when the model is deleted.
        }
    }

    public void Dispose()
    {
        this.transfers.UpdateReceived -= this.OnUpdate;
        this.sampler.Stop();
    }

    /// <summary>A model's download: each of its files still to come, by name, with where its transfer is.</summary>
    sealed class Tracked(ParakeetModelInfo model)
    {
        public ParakeetModelInfo Model { get; } = model;
        public Dictionary<string, ModelDownloadState> Files { get; } = new(StringComparer.Ordinal);
        public string? Problem { get; set; }
    }
}
