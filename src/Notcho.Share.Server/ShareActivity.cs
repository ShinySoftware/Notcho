using System.Net;

namespace Notcho.Share.Server;

/// <summary>What a request did, in the words the notch shows it with.</summary>
public enum ShareRequestKind
{
    /// <summary>The page itself was opened.</summary>
    Opened,
    /// <summary>A folder was listed.</summary>
    Browsed,
    /// <summary>A file download began (or resumed).</summary>
    Downloaded,
    /// <summary>An upload began.</summary>
    UploadStarted,
    /// <summary>An upload finished and the file is in the folder.</summary>
    Uploaded,
    /// <summary>A folder was made.</summary>
    FolderCreated,
    /// <summary>Something was deleted.</summary>
    Deleted,
    /// <summary>The right access code was entered.</summary>
    Entered,
    /// <summary>A wrong access code was entered.</summary>
    WrongCode,
    /// <summary>Turned away: no session, too many tries, writing to a read-only share, a path outside the folder.</summary>
    Refused
}

/// <summary>
/// The share at a glance, for the closed notch: how many people are on it, and how fast files are moving
/// each way. Downloads go from this computer to them; uploads come in.
/// </summary>
public readonly record struct ShareGlance(int People, double DownloadBytesPerSecond, double UploadBytesPerSecond)
{
    public double BytesPerSecond => this.DownloadBytesPerSecond + this.UploadBytesPerSecond;

    public bool IsMoving => this.BytesPerSecond > 0;
}

/// <summary>One request, as the notch lists it.</summary>
/// <param name="Client">Who asked: their address, or for one that came through the tunnel, "Public link " and the address it saw (see <see cref="ShareActivity.AddressOf"/>).</param>
/// <param name="Detail">The file or folder concerned, relative to the shared folder; why, for a refusal.</param>
public sealed record ShareRequest(DateTimeOffset Time, string Client, ShareRequestKind Kind, string Detail, int Status);

public enum ShareTransferDirection
{
    Download,
    Upload
}

public enum ShareTransferState
{
    /// <summary>Bytes are moving.</summary>
    Active,
    /// <summary>Nothing has moved for a while: the other end paused or lost its connection. It can carry on from where it stopped.</summary>
    Stalled,
    /// <summary>Every byte arrived.</summary>
    Done,
    /// <summary>The connection ended part way. A download can be resumed by the browser, an upload by the page.</summary>
    Interrupted,
    /// <summary>The upload was cancelled, or couldn't be put in the folder.</summary>
    Failed
}

/// <summary>
/// A file going one way or the other: how far it's got, how fast, and how long it has left. Bytes are
/// counted as they pass through; speed is worked out once a second by <see cref="Sample"/>.
/// </summary>
public sealed class ShareTransfer
{
    const double Smoothing = 0.35;
    static readonly TimeSpan StallAfter = TimeSpan.FromSeconds(15);
    /// <summary>Stalled this long, it's given up on: a tus upload the page never came back to would stay "stalled" for ever.</summary>
    static readonly TimeSpan AbandonAfter = TimeSpan.FromMinutes(10);

    long transferred;
    long lastSampleBytes;
    DateTimeOffset lastSampleTime;
    DateTimeOffset lastMoved;

    internal ShareTransfer(string id, ShareTransferDirection direction, string name, string client, long total, long startOffset, DateTimeOffset now)
    {
        this.Id = id;
        this.Direction = direction;
        this.Name = name;
        this.Client = client;
        this.Total = total;
        this.StartOffset = startOffset;
        this.StartedAt = now;
        this.lastSampleTime = now;
        this.lastMoved = now;
        this.transferred = startOffset;
        this.lastSampleBytes = startOffset;
    }

    /// <summary>A download's own id, or a tus upload's, which stays the same as the upload resumes.</summary>
    public string Id { get; }

    public ShareTransferDirection Direction { get; }

    /// <summary>The file, relative to the shared folder (an upload: where it's going).</summary>
    public string Name { get; }

    public string Client { get; }

    /// <summary>The whole file, in bytes.</summary>
    public long Total { get; }

    /// <summary>Where this transfer took up: more than nothing when a download or upload resumed.</summary>
    public long StartOffset { get; }

    public DateTimeOffset StartedAt { get; }

    /// <summary>Bytes of the file that are across, counting what came before a resume.</summary>
    public long Transferred => Interlocked.Read(ref this.transferred);

    public double Progress => this.Total <= 0 ? (this.State == ShareTransferState.Done ? 1 : 0) : Math.Clamp((double)this.Transferred / this.Total, 0, 1);

    /// <summary>Bytes a second, smoothed over the last few seconds. Nothing once it's stopped moving.</summary>
    public double BytesPerSecond { get; private set; }

    /// <summary>How long it has left at the current speed, while there's a speed to go by.</summary>
    public TimeSpan? Remaining => this.State == ShareTransferState.Active && this.BytesPerSecond > 1 && this.Total > 0
        ? TimeSpan.FromSeconds(Math.Max(0, this.Total - this.Transferred) / this.BytesPerSecond)
        : null;

    public ShareTransferState State { get; internal set; } = ShareTransferState.Active;

    public bool IsFinished => this.State is ShareTransferState.Done or ShareTransferState.Interrupted or ShareTransferState.Failed;

    public DateTimeOffset? FinishedAt { get; private set; }

    internal void Add(long bytes, DateTimeOffset now)
    {
        Interlocked.Add(ref this.transferred, bytes);
        this.lastMoved = now;
        if (this.State == ShareTransferState.Stalled)
            this.State = ShareTransferState.Active;
    }

    /// <summary>An upload resumed at <paramref name="offset"/>: what's across is what the server already had.</summary>
    internal void ResumeAt(long offset, DateTimeOffset now)
    {
        Interlocked.Exchange(ref this.transferred, offset);
        this.lastSampleBytes = offset;
        this.lastSampleTime = now;
        this.lastMoved = now;
        this.State = ShareTransferState.Active;
    }

    internal void Finish(ShareTransferState state, DateTimeOffset now)
    {
        this.State = state;
        this.FinishedAt = now;
        this.BytesPerSecond = 0;
    }

    /// <summary>Stalled for so long that whoever was at the other end isn't coming back.</summary>
    internal bool IsAbandoned(DateTimeOffset now) => this.State == ShareTransferState.Stalled && now - this.lastMoved > AbandonAfter;

    /// <summary>Works out the speed from what moved since the last sample, and notices a transfer that's gone quiet.</summary>
    internal void Sample(DateTimeOffset now)
    {
        if (this.IsFinished)
            return;
        var seconds = (now - this.lastSampleTime).TotalSeconds;
        if (seconds <= 0)
            return;
        var bytes = this.Transferred;
        var instant = (bytes - this.lastSampleBytes) / seconds;
        this.BytesPerSecond = this.BytesPerSecond <= 0 ? instant : this.BytesPerSecond + Smoothing * (instant - this.BytesPerSecond);
        this.lastSampleBytes = bytes;
        this.lastSampleTime = now;
        if (this.State == ShareTransferState.Active && now - this.lastMoved > StallAfter)
        {
            this.State = ShareTransferState.Stalled;
            this.BytesPerSecond = 0;
        }
    }
}

/// <summary>
/// Everything that's happened while the share has been up: the requests, newest first, and the transfers.
/// Read from the UI thread while requests write to it, so every read is a copy.
/// </summary>
public sealed class ShareActivity
{
    /// <summary>The most requests kept: the tab shows them in a list that only draws the rows in view.</summary>
    const int MaxRequests = 10_000;
    /// <summary>Trimmed in a batch once this many past the most, rather than one at a time on every request.</summary>
    const int TrimSlack = 500;
    const int MaxFinishedTransfers = 30;

    /// <summary>How a visitor through the public link is named: this, then the address the tunnel saw.</summary>
    const string PublicLinkPrefix = "Public link ";

    readonly Lock gate = new();
    /// <summary>Oldest first, so a new one is added at the end; read newest first.</summary>
    readonly List<ShareRequest> requests = [];
    readonly List<ShareTransfer> transfers = [];
    readonly TimeProvider time;

    public ShareActivity(TimeProvider time) => this.time = time;

    /// <summary>Something new happened. Raised on whichever thread the request is on.</summary>
    public event EventHandler? Changed;

    /// <summary>Every request kept, newest first: a copy, so prefer <see cref="RequestsAt"/> for a part of a long list.</summary>
    public IReadOnlyList<ShareRequest> Requests
    {
        get
        {
            lock (this.gate)
                return this.requests.AsEnumerable().Reverse().ToList();
        }
    }

    public int RequestCount
    {
        get
        {
            lock (this.gate)
                return this.requests.Count;
        }
    }

    /// <summary>Goes up whenever the requests or transfers change, so a reader can tell it has nothing new to draw.</summary>
    public long Version
    {
        get
        {
            lock (this.gate)
                return this.version;
        }
    }

    long version;

    /// <summary>Up to <paramref name="count"/> requests from the <paramref name="first"/>th newest on, newest first.</summary>
    public IReadOnlyList<ShareRequest> RequestsAt(int first, int count)
    {
        lock (this.gate)
        {
            var total = this.requests.Count;
            var from = Math.Max(0, first);
            var take = Math.Clamp(count, 0, Math.Max(0, total - from));
            var slice = new List<ShareRequest>(take);
            for (var i = 0; i < take; i++)
                slice.Add(this.requests[total - 1 - from - i]);
            return slice;
        }
    }

    /// <summary>Whether a request's <see cref="ShareRequest.Client"/> came through the public link.</summary>
    public static bool IsPublicLink(string client) => client.StartsWith(PublicLinkPrefix, StringComparison.Ordinal);

    /// <summary>The address in a request's <see cref="ShareRequest.Client"/>: through the public link, the one the tunnel saw.</summary>
    public static string AddressOf(string client) => IsPublicLink(client) ? client[PublicLinkPrefix.Length..] : client;

    /// <summary>Those still going first, then the finished ones, newest first.</summary>
    public IReadOnlyList<ShareTransfer> Transfers
    {
        get
        {
            lock (this.gate)
                return this.transfers.OrderBy(t => t.IsFinished).ThenByDescending(t => t.FinishedAt ?? t.StartedAt).ToList();
        }
    }

    public int ActiveTransfers
    {
        get
        {
            lock (this.gate)
                return this.transfers.Count(t => !t.IsFinished);
        }
    }

    /// <summary>
    /// Who's on the share and how fast things are moving. Someone counts as on it while they have a transfer
    /// going, or made a request within <paramref name="window"/> (a page left open polls nothing, so a quiet
    /// visitor drops off after a while). Turned-away requests don't count.
    /// </summary>
    public ShareGlance Glance(TimeSpan window)
    {
        var since = this.time.GetUtcNow() - window;
        lock (this.gate)
        {
            var going = this.transfers.Where(t => !t.IsFinished).ToList();
            var people = Enumerable.Range(0, this.requests.Count)
                .Select(i => this.requests[this.requests.Count - 1 - i])
                .TakeWhile(r => r.Time >= since)
                .Where(r => r.Kind is not (ShareRequestKind.Refused or ShareRequestKind.WrongCode))
                .Select(r => r.Client)
                .Concat(going.Select(t => t.Client))
                .Distinct()
                .Count();
            var down = going.Where(t => t.Direction == ShareTransferDirection.Download).Sum(t => t.BytesPerSecond);
            var up = going.Where(t => t.Direction == ShareTransferDirection.Upload).Sum(t => t.BytesPerSecond);
            return new ShareGlance(people, down, up);
        }
    }

    /// <summary>A fresh start, for a share that's just been turned on.</summary>
    public void Clear()
    {
        lock (this.gate)
        {
            this.requests.Clear();
            this.transfers.Clear();
            this.version++;
        }
        this.Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Clears the log: every request, and the transfers that have finished. Those still going stay.</summary>
    public void ClearLog()
    {
        lock (this.gate)
        {
            this.requests.Clear();
            this.transfers.RemoveAll(t => t.IsFinished);
            this.version++;
        }
        this.Changed?.Invoke(this, EventArgs.Empty);
    }

    internal void Log(string client, ShareRequestKind kind, string detail, int status)
    {
        lock (this.gate)
        {
            this.requests.Add(new ShareRequest(this.time.GetUtcNow(), client, kind, detail, status));
            if (this.requests.Count > MaxRequests + TrimSlack)
                this.requests.RemoveRange(0, this.requests.Count - MaxRequests);
            this.version++;
        }
        this.Changed?.Invoke(this, EventArgs.Empty);
    }

    internal ShareTransfer Begin(string id, ShareTransferDirection direction, string name, string client, long total, long startOffset)
    {
        var transfer = new ShareTransfer(id, direction, name, client, total, startOffset, this.time.GetUtcNow());
        lock (this.gate)
        {
            this.transfers.Add(transfer);
            this.Trim();
            this.version++;
        }
        this.Changed?.Invoke(this, EventArgs.Empty);
        return transfer;
    }

    /// <summary>The upload with this tus id, still on the list.</summary>
    internal ShareTransfer? FindUpload(string id)
    {
        lock (this.gate)
            return this.transfers.LastOrDefault(t => t.Direction == ShareTransferDirection.Upload && t.Id == id);
    }

    internal void Finish(ShareTransfer transfer, ShareTransferState state)
    {
        transfer.Finish(state, this.time.GetUtcNow());
        lock (this.gate)
        {
            this.Trim();
            this.version++;
        }
        this.Changed?.Invoke(this, EventArgs.Empty);
    }

    internal DateTimeOffset Now => this.time.GetUtcNow();

    /// <summary>
    /// Speeds brought up to date, once a second while anything's moving. Transfers stalled for long enough are
    /// marked interrupted (a tus upload can still carry on later, as a new transfer), so they stop counting as going.
    /// </summary>
    internal void Sample()
    {
        var now = this.time.GetUtcNow();
        List<ShareTransfer> abandoned;
        lock (this.gate)
        {
            foreach (var transfer in this.transfers.Where(t => !t.IsFinished))
                transfer.Sample(now);
            abandoned = this.transfers.Where(t => !t.IsFinished && t.IsAbandoned(now)).ToList();
            foreach (var transfer in abandoned)
                transfer.Finish(ShareTransferState.Interrupted, now);
            if (abandoned.Count > 0)
                this.Trim();
        }
        if (abandoned.Count > 0)
            this.Changed?.Invoke(this, EventArgs.Empty);
    }

    void Trim()
    {
        var finished = this.transfers.Where(t => t.IsFinished).OrderByDescending(t => t.FinishedAt).Skip(MaxFinishedTransfers).ToList();
        foreach (var old in finished)
            this.transfers.Remove(old);
    }

    /// <summary>How a client is named in the activity: the tunnel hides who's at the other end.</summary>
    /// <summary>Who's asking: their address, or through the tunnel, the address it says it saw (its forwarded header).</summary>
    internal static string ClientName(IPAddress? address, bool tunneled, string? forwarded)
        => tunneled ? PublicLinkPrefix + (String.IsNullOrWhiteSpace(forwarded) ? "?" : forwarded.Trim())
            : address == null ? "Unknown" : address.IsIPv4MappedToIPv6 ? address.MapToIPv4().ToString() : address.ToString();
}
