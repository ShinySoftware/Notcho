using System.Collections.Concurrent;
using Shiny.Net.HttpServer.Tus;

namespace Notcho.Share.Server;

/// <summary>A tus metadata value, or null when the client didn't send it (the indexer throws for a missing key).</summary>
static class Meta
{
    public static string? Get(TusMetadata? metadata, string key)
        => metadata != null && metadata.TryGetValue(key, out var value) ? value : null;
}

/// <summary>
/// A stream that tells a transfer about every byte read through it. Seeks pass straight through, so a
/// ranged download still starts where it was asked to.
/// </summary>
sealed class CountingStream(Stream inner, Action<long> counted) : Stream
{
    public override bool CanRead => inner.CanRead;
    public override bool CanSeek => inner.CanSeek;
    public override bool CanWrite => false;
    public override long Length => inner.Length;

    public override long Position
    {
        get => inner.Position;
        set => inner.Position = value;
    }

    public override int Read(byte[] buffer, int offset, int count) => this.Counted(inner.Read(buffer, offset, count));

    public override int Read(Span<byte> buffer) => this.Counted(inner.Read(buffer));

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        => this.Counted(await inner.ReadAsync(buffer, cancellationToken));

    public override async Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        => this.Counted(await inner.ReadAsync(buffer.AsMemory(offset, count), cancellationToken));

    public override long Seek(long offset, SeekOrigin origin) => inner.Seek(offset, origin);
    public override void Flush() { }
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    int Counted(int read)
    {
        if (read > 0)
            counted(read);
        return read;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            inner.Dispose();
        base.Dispose(disposing);
    }

    public override ValueTask DisposeAsync() => inner.DisposeAsync();
}

/// <summary>
/// The tus store on disk, watched: each chunk an upload sends is counted into its transfer as it's written,
/// so the notch sees the bytes arrive rather than a jump at the end of every chunk.
/// </summary>
sealed class TrackingTusStore(DiskTusStore inner, ShareActivity activity) : ITusStore
{
    /// <summary>Who's sending each upload, noted by the server as the chunk arrives (the store isn't told).</summary>
    readonly ConcurrentDictionary<string, string> clients = new();

    public DiskTusStore Disk => inner;

    public void NoteClient(string id, string client) => this.clients[id] = client;

    public ValueTask<string> CreateAsync(TusCreateRequest request, CancellationToken cancellationToken) => inner.CreateAsync(request, cancellationToken);

    public ValueTask<TusUpload?> GetAsync(string id, CancellationToken cancellationToken) => inner.GetAsync(id, cancellationToken)!;

    public async ValueTask<long> AppendAsync(string id, long offset, Stream data, CancellationToken cancellationToken)
    {
        var transfer = activity.FindUpload(id);
        if (transfer == null || transfer.IsFinished)
        {
            var upload = await inner.GetAsync(id, cancellationToken);
            var name = Meta.Get(upload?.Metadata, "filename") ?? id;
            var directory = Meta.Get(upload?.Metadata, "dir") ?? "";
            var shown = directory.Length == 0 ? name : $"{directory.Trim('/')}/{name}";
            transfer = activity.Begin(id, ShareTransferDirection.Upload, shown, this.clients.GetValueOrDefault(id, "Unknown"), upload?.Length ?? 0, offset);
        }
        else
        {
            transfer.ResumeAt(offset, activity.Now);
        }

        var counted = new CountingStream(data, bytes => transfer.Add(bytes, activity.Now));
        try
        {
            return await inner.AppendAsync(id, offset, counted, cancellationToken);
        }
        catch (Exception) when (!transfer.IsFinished)
        {
            // The connection went: the page will carry on from what was kept.
            transfer.State = ShareTransferState.Stalled;
            throw;
        }
    }

    public ValueTask SetLengthAsync(string id, long length, CancellationToken cancellationToken) => inner.SetLengthAsync(id, length, cancellationToken);

    public ValueTask SetExpirationAsync(string id, DateTimeOffset? expires, CancellationToken cancellationToken) => inner.SetExpirationAsync(id, expires, cancellationToken);

    public ValueTask ConcatenateAsync(string id, IReadOnlyList<string> partials, CancellationToken cancellationToken) => inner.ConcatenateAsync(id, partials, cancellationToken);

    public ValueTask<Stream> OpenReadAsync(string id, CancellationToken cancellationToken) => inner.OpenReadAsync(id, cancellationToken);

    public async ValueTask<bool> DeleteAsync(string id, CancellationToken cancellationToken)
    {
        // Terminated by the page (cancelled): off the list as failed, if it was still going.
        if (activity.FindUpload(id) is { IsFinished: false } transfer)
            activity.Finish(transfer, ShareTransferState.Failed);
        this.clients.TryRemove(id, out _);
        return await inner.DeleteAsync(id, cancellationToken);
    }

    public ValueTask<IReadOnlyList<string>> GetExpiredAsync(DateTimeOffset before, CancellationToken cancellationToken) => inner.GetExpiredAsync(before, cancellationToken);

    public void Forget(string id) => this.clients.TryRemove(id, out _);
}
