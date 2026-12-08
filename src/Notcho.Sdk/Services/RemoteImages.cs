using Shiny;

namespace Notcho.Services;

/// <summary>
/// Small pictures off the web - avatars on the Social and GitHub tabs - held in memory once fetched, so a
/// tab rebuilt every few minutes doesn't fetch them again. A fetch under way is shared, not repeated.
/// </summary>
[Singleton]
public sealed class RemoteImages
{
    /// <summary>Enough for every avatar a few tabs show; past it the least recently used go.</summary>
    const int MaxImages = 300;
    /// <summary>The most all of them may weigh together, whatever their number.</summary>
    const long MaxBytes = 48L * 1024 * 1024;
    /// <summary>Bigger than this (a full-size photo, not an avatar) and it's handed over but not kept.</summary>
    const int MaxImageBytes = 4 * 1024 * 1024;

    readonly HttpClient http = new() { Timeout = TimeSpan.FromSeconds(15) };
    /// <summary>Each image's place in <see cref="order"/>, most recently used last.</summary>
    readonly Dictionary<string, LinkedListNode<(string Url, byte[] Bytes)>> images = new();
    readonly LinkedList<(string Url, byte[] Bytes)> order = new();
    readonly Dictionary<string, Task<byte[]?>> loads = new();
    long bytesHeld;

    public byte[]? Cached(string url) => this.Touch(url);

    public Task<byte[]?> GetAsync(string url)
    {
        if (this.Touch(url) is { } bytes)
            return Task.FromResult<byte[]?>(bytes);
        if (this.loads.TryGetValue(url, out var loading))
            return loading;

        var load = this.LoadAsync(url);
        // One that finished at once (an address that can't be fetched) has already let go of its entry.
        if (!load.IsCompleted)
            this.loads[url] = load;
        return load;
    }

    /// <summary>The image if it's kept, moved to the most recently used end.</summary>
    byte[]? Touch(string url)
    {
        if (!this.images.TryGetValue(url, out var node))
            return null;
        this.order.Remove(node);
        this.order.AddLast(node);
        return node.Value.Bytes;
    }

    async Task<byte[]?> LoadAsync(string url)
    {
        try
        {
            var bytes = await this.http.GetByteArrayAsync(url).ConfigureAwait(true);
            if (bytes.Length <= MaxImageBytes)
                this.Keep(url, bytes);
            return bytes;
        }
        catch
        {
            return null;
        }
        finally
        {
            this.loads.Remove(url);
        }
    }

    void Keep(string url, byte[] bytes)
    {
        if (this.images.Remove(url, out var old))
        {
            this.order.Remove(old);
            this.bytesHeld -= old.Value.Bytes.Length;
        }
        this.images[url] = this.order.AddLast((url, bytes));
        this.bytesHeld += bytes.Length;
        while (this.order.Count > MaxImages || this.bytesHeld > MaxBytes)
        {
            var oldest = this.order.First!;
            this.order.RemoveFirst();
            this.images.Remove(oldest.Value.Url);
            this.bytesHeld -= oldest.Value.Bytes.Length;
        }
    }
}
