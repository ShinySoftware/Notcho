using Notcho.Platform;
using Notcho.Services;
using SkiaSharp;

namespace Notcho.Screen;

/// <summary>A look's picture made into <see cref="FrameDiff"/>'s thumbnail: behind an interface so tests hand over their own.</summary>
interface IScreenThumbnails
{
    /// <summary>The picture's thumbnail, or null when it can't be read.</summary>
    byte[]? Of(byte[] jpeg);
}

/// <summary>
/// A look's JPEG decoded as small as the format lets it (an eighth of its size, at most), then averaged into the
/// thumbnail. SkiaSharp is shipped by every head, so this is the same everywhere.
/// </summary>
sealed class ScreenThumbnails : IScreenThumbnails
{
    public byte[]? Of(byte[] jpeg)
    {
        using var data = SKData.CreateCopy(jpeg);
        using var codec = SKCodec.Create(data);
        if (codec == null)
            return null;
        var size = codec.GetScaledDimensions(0.125f);
        var info = new SKImageInfo(size.Width, size.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var bitmap = new SKBitmap(info);
        var result = codec.GetPixels(info, bitmap.GetPixels());
        if (result is not (SKCodecResult.Success or SKCodecResult.IncompleteInput))
            return null;
        return FrameDiff.Thumbnail(bitmap.GetPixelSpan(), info.Width, info.Height, info.RowBytes);
    }
}

/// <summary>
/// The screen watched while a screen turn runs (from its first look until it ends): a picture at most every
/// <see cref="Every"/> through the same feed and hidden apps as a look, kept only when it changed
/// (<see cref="FrameDiff"/>), so the Assistant knows when what its steps did has settled (<see cref="SettleAsync"/>) and
/// whether the screen moved since the picture the model last had (<see cref="ChangedSinceSeen"/>). Nothing is kept past
/// the turn, and nothing is stored. A look of the tools' own goes through <see cref="LookAsync"/>, so the two never
/// capture at once.
/// </summary>
sealed class ScreenLive : IDisposable
{
    /// <summary>The feed's pace: at most two pictures a second.</summary>
    public static readonly TimeSpan Every = TimeSpan.FromMilliseconds(500);

    /// <summary>The longest a batch waits for the screen to settle before it looks anyway.</summary>
    public static readonly TimeSpan LongestSettle = TimeSpan.FromSeconds(2);

    readonly IScreenFeed? feed;
    readonly ScreenTask task;
    readonly IScreenThumbnails thumbnails;
    readonly AssistantSettings? settings;
    readonly TimeProvider time;
    readonly SemaphoreSlim capturing = new(1, 1);
    readonly Lock gate = new();
    CancellationTokenSource? watching;
    byte[]? latest;
    byte[]? seen;
    DateTimeOffset changedAt = DateTimeOffset.MinValue;
    DateTimeOffset lookedAt = DateTimeOffset.MinValue;

    public ScreenLive(IEnumerable<IScreenFeed> feeds, ScreenTask task, IScreenThumbnails thumbnails, AssistantSettings? settings = null, TimeProvider? time = null)
    {
        this.feed = feeds.FirstOrDefault();
        this.task = task;
        this.thumbnails = thumbnails;
        this.settings = settings;
        this.time = time ?? TimeProvider.System;
        task.WorkingChanged += this.OnWorkingChanged;
        task.Stopped += this.OnStopped;
    }

    void OnStopped(object? sender, EventArgs e) => this.StopWatching();

    /// <summary>It's watching the screen now: a turn's screen work is under way.</summary>
    public bool IsWatching => this.watching != null;

    /// <summary>How many pictures the feed took and found changed, for tests and the bench.</summary>
    public int Changes { get; private set; }

    /// <summary>
    /// A look through the feed, one capture at a time with the watching: what the model is given, so it's also what it
    /// has seen.
    /// </summary>
    public async Task<ScreenFrame> LookAsync(IReadOnlyList<string> hidden, CancellationToken ct)
    {
        if (this.feed is not { } feed)
            throw new InvalidOperationException("There's no screen feed.");
        await this.capturing.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var frame = await feed.LookAsync(hidden, ct).ConfigureAwait(false);
            var thumbnail = this.thumbnails.Of(frame.Jpeg);
            lock (this.gate)
            {
                if (FrameDiff.Changed(this.latest, thumbnail))
                    this.changedAt = this.time.GetUtcNow();
                this.latest = thumbnail;
                this.seen = thumbnail;
                this.lookedAt = this.time.GetUtcNow();
            }
            return frame;
        }
        finally
        {
            this.capturing.Release();
        }
    }

    /// <summary>The screen changed since the last picture the model was given (a look, a screenshot).</summary>
    public bool ChangedSinceSeen
    {
        get
        {
            lock (this.gate)
                return this.seen != null && FrameDiff.Changed(this.seen, this.latest);
        }
    }

    /// <summary>
    /// Waits for what a batch did to show: at least <paramref name="least"/>, then until a picture of the feed has
    /// found nothing new since the last change, at most <see cref="LongestSettle"/> in all. Without the feed watching,
    /// only <paramref name="least"/>.
    /// </summary>
    public async Task SettleAsync(TimeSpan least, CancellationToken ct)
    {
        var started = this.time.GetUtcNow();
        await Task.Delay(least, this.time, ct).ConfigureAwait(false);
        while (this.IsWatching && this.time.GetUtcNow() - started < LongestSettle)
        {
            await this.TakeAsync(force: true, ct).ConfigureAwait(false);
            DateTimeOffset changed;
            lock (this.gate)
                changed = this.changedAt;
            if (this.time.GetUtcNow() - changed >= Every)
                return;
            await Task.Delay(Every, this.time, ct).ConfigureAwait(false);
        }
    }

    void OnWorkingChanged(object? sender, EventArgs e)
    {
        if (this.task.IsWorking && this.feed != null)
            this.Start();
        else
            this.StopWatching();
    }

    void Start()
    {
        CancellationTokenSource token;
        lock (this.gate)
        {
            if (this.watching != null)
                return;
            token = this.watching = new CancellationTokenSource();
        }
        _ = Task.Run(() => this.WatchAsync(token.Token));
    }

    void StopWatching()
    {
        CancellationTokenSource? token;
        lock (this.gate)
        {
            token = this.watching;
            this.watching = null;
            this.latest = null;
            this.seen = null;
        }
        token?.Cancel();
        token?.Dispose();
    }

    async Task WatchAsync(CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                await Task.Delay(Every, this.time, ct).ConfigureAwait(false);
                await this.TakeAsync(force: false, ct).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            // The turn ended.
        }
    }

    /// <summary>
    /// One picture of the feed, when no look is being taken and the last was long enough ago (or, <paramref name="force"/>d
    /// while settling, as soon as the look under way is done): its thumbnail kept as the latest, and when it changed, when.
    /// </summary>
    async Task TakeAsync(bool force, CancellationToken ct)
    {
        if (this.feed is not { } feed || feed.Permission != CapturePermission.Granted)
            return;
        if (force)
            await this.capturing.WaitAsync(ct).ConfigureAwait(false);
        else if (!await this.capturing.WaitAsync(0, ct).ConfigureAwait(false))
            return;
        try
        {
            lock (this.gate)
            {
                if (!force && this.time.GetUtcNow() - this.lookedAt < Every / 2)
                    return;
            }
            var frame = await feed.LookAsync(this.settings?.AssistantScreenHiddenApps ?? [], ct).ConfigureAwait(false);
            var thumbnail = this.thumbnails.Of(frame.Jpeg);
            lock (this.gate)
            {
                this.lookedAt = this.time.GetUtcNow();
                if (thumbnail == null || !FrameDiff.Changed(this.latest, thumbnail))
                    return;
                this.latest = thumbnail;
                this.changedAt = this.time.GetUtcNow();
                this.Changes++;
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // A picture that couldn't be taken this time: the next one tries again.
        }
        finally
        {
            this.capturing.Release();
        }
    }

    public void Dispose()
    {
        this.task.WorkingChanged -= this.OnWorkingChanged;
        this.task.Stopped -= this.OnStopped;
        this.StopWatching();
    }
}
