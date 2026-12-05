using System.Globalization;
using Microsoft.Extensions.Logging;
using Shiny;
using Shiny.Speech.Parakeet;

namespace Notcho.Services;

/// <summary>Where a Parakeet model's download is.</summary>
public sealed record ParakeetDownload(ParakeetModelInfo Model, ModelDownloadState State, double Fraction, string? Problem = null)
{
    public bool IsInFlight => this.State == ModelDownloadState.Downloading;
}

/// <summary>
/// Parakeet's models for Settings ▸ Speech to Text: which one is in use, whether it's on this computer, and downloading
/// (with progress), cancelling and deleting them. Nothing downloads but from Settings, by a click. Downloads go through
/// Shiny.Speech.Parakeet's own store, which keeps the files it finished, so a cancelled download picks up from them.
/// </summary>
[Singleton]
public sealed class ParakeetDownloads
{
    /// <summary>Progress is passed on at most this often, so Settings isn't redrawn for every 256 KB.</summary>
    static readonly TimeSpan ProgressEvery = TimeSpan.FromMilliseconds(200);

    readonly IParakeetModelStore store;
    readonly ParakeetConfig config;
    readonly ParakeetRecognizerCache cache;
    readonly SpeechSettings settings;
    readonly IDispatcher dispatcher;
    readonly ILogger logger;
    readonly Dictionary<ParakeetModel, (CancellationTokenSource Cancel, double Fraction)> downloading = new();
    readonly Dictionary<ParakeetModel, string> failed = new();
    DateTimeOffset lastProgress;

    public ParakeetDownloads(IParakeetModelStore store, ParakeetConfig config, ParakeetRecognizerCache cache, SpeechSettings settings, IDispatcher dispatcher, ILogger<ParakeetDownloads> logger)
    {
        this.store = store;
        this.config = config;
        this.cache = cache;
        this.settings = settings;
        this.dispatcher = dispatcher;
        this.logger = logger;
        this.config.Model = this.Selected.Model;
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

    public bool IsSelectedReady => this.store.IsDownloaded(this.Selected);

    public bool IsDownloaded(ParakeetModelInfo model) => this.store.IsDownloaded(model);

    /// <summary>Uses a model from now on: the next transcription loads it.</summary>
    public void Select(ParakeetModelInfo model)
    {
        this.settings.ParakeetModel = model.Model.ToString();
        this.config.Model = model.Model;
        this.Changed?.Invoke(this, EventArgs.Empty);
    }

    public ParakeetDownload Status(ParakeetModelInfo model)
    {
        if (this.downloading.TryGetValue(model.Model, out var going))
            return new ParakeetDownload(model, ModelDownloadState.Downloading, going.Fraction);
        if (this.failed.TryGetValue(model.Model, out var problem))
            return new ParakeetDownload(model, ModelDownloadState.Failed, 0, problem);
        return this.store.IsDownloaded(model)
            ? new ParakeetDownload(model, ModelDownloadState.Downloaded, 1)
            : new ParakeetDownload(model, ModelDownloadState.NotDownloaded, 0);
    }

    /// <summary>The download under way, for the closed notch's badge; null when there's none.</summary>
    public ParakeetDownload? Current => this.downloading.Count == 0 ? null : this.Status(ParakeetModels.Get(this.downloading.Keys.First()));

    public async Task DownloadAsync(ParakeetModelInfo model)
    {
        if (this.downloading.ContainsKey(model.Model))
            return;
        var cancel = new CancellationTokenSource();
        this.failed.Remove(model.Model);
        this.downloading[model.Model] = (cancel, 0);
        this.Changed?.Invoke(this, EventArgs.Empty);
        try
        {
            var progress = new Progress<ParakeetDownloadProgress>(p => this.dispatcher.Dispatch(() =>
            {
                if (!this.downloading.ContainsKey(model.Model))
                    return;
                this.downloading[model.Model] = (cancel, p.Fraction);
                var now = DateTimeOffset.UtcNow;
                if (now - this.lastProgress < ProgressEvery && p.Fraction < 1)
                    return;
                this.lastProgress = now;
                this.ProgressChanged?.Invoke(this, EventArgs.Empty);
            }));
            await Task.Run(() => this.store.DownloadAsync(model, progress, cancel.Token), cancel.Token).ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            this.logger.LogInformation("Parakeet download of {Model} cancelled", model.DisplayName);
        }
        catch (Exception ex)
        {
            this.logger.LogWarning(ex, "Parakeet download of {Model} failed", model.DisplayName);
            this.failed[model.Model] = ex.Message;
        }
        finally
        {
            this.downloading.Remove(model.Model);
            cancel.Dispose();
            this.Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    public void Cancel(ParakeetModelInfo model)
    {
        if (this.downloading.TryGetValue(model.Model, out var going))
            going.Cancel.Cancel();
    }

    public void Dismiss(ParakeetModelInfo model)
    {
        if (this.failed.Remove(model.Model))
            this.Changed?.Invoke(this, EventArgs.Empty);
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

    /// <summary>Removes a model from this computer, letting it go first if it's the one loaded.</summary>
    public void Delete(ParakeetModelInfo model)
    {
        if (model == this.Selected)
            this.cache.Unload();
        this.store.Delete(model);
        this.Changed?.Invoke(this, EventArgs.Empty);
    }
}
