namespace Notcho.Drop;

public enum DropDirection
{
    Sending,
    Receiving
}

public enum DropTransferState
{
    /// <summary>Offered, waiting for the other side to say yes.</summary>
    Waiting,
    Moving,
    Done,
    /// <summary>Turned down: <see cref="DropTransfer.Reason"/> says why.</summary>
    Refused,
    Failed,
    Cancelled
}

/// <summary>One offer and its files, on either side. Updated from network threads; read from the UI.</summary>
public sealed class DropTransfer
{
    long bytesDone;
    long sampledBytes;
    DateTimeOffset sampledAt;

    public DropTransfer(string id, DropDirection direction, string peerName, DateTimeOffset started)
    {
        this.Id = id;
        this.Direction = direction;
        this.PeerName = peerName;
        this.Started = started;
        this.sampledAt = started;
    }

    public string Id { get; internal set; }
    public DropDirection Direction { get; }
    public string PeerName { get; }

    /// <summary>On the receiving side, the sender's certificate's fingerprint: who it really is, whatever it calls itself.</summary>
    public string? PeerFingerprint { get; init; }
    public DateTimeOffset Started { get; }
    public IReadOnlyList<DropFile> Files { get; internal set; } = [];
    public long TotalBytes => this.Files.Sum(f => f.Size);
    public long BytesDone => Interlocked.Read(ref this.bytesDone);
    public double Progress => this.TotalBytes <= 0 ? (this.State == DropTransferState.Done ? 1 : 0) : Math.Clamp((double)this.BytesDone / this.TotalBytes, 0, 1);
    public DropTransferState State { get; internal set; } = DropTransferState.Waiting;

    /// <summary>One of <see cref="DropReasons"/> when refused, failed or cancelled.</summary>
    public string? Reason { get; internal set; }

    /// <summary>Where the files were saved, on the receiving side once done.</summary>
    public IReadOnlyList<string> Saved { get; internal set; } = [];

    /// <summary>Bytes a second, from the last <see cref="Sample"/>.</summary>
    public double BytesPerSecond { get; private set; }

    public bool IsActive => this.State is DropTransferState.Waiting or DropTransferState.Moving;

    internal void Add(long bytes) => Interlocked.Add(ref this.bytesDone, bytes);

    /// <summary>Works out the speed since the last call.</summary>
    public void Sample(DateTimeOffset now)
    {
        var done = this.BytesDone;
        var seconds = (now - this.sampledAt).TotalSeconds;
        if (seconds <= 0)
            return;
        var rate = (done - this.sampledBytes) / seconds;
        this.BytesPerSecond = this.BytesPerSecond <= 0 ? rate : this.BytesPerSecond * 0.6 + rate * 0.4;
        this.sampledBytes = done;
        this.sampledAt = now;
    }

    internal void Finish(DropTransferState state, string? reason = null)
    {
        this.State = state;
        this.Reason = reason;
    }
}
