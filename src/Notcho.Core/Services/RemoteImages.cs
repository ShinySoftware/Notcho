using Shiny;

namespace Notcho.Services;

/// <summary>
/// Small pictures off the web - avatars on the Social and GitHub tabs - held in memory once fetched, so a
/// tab rebuilt every few minutes doesn't fetch them again. A fetch under way is shared, not repeated.
/// </summary>
[Singleton]
public sealed class RemoteImages
{
    /// <summary>Enough for every avatar a few tabs show; past it the oldest go.</summary>
    const int MaxImages = 300;

    readonly HttpClient http = new() { Timeout = TimeSpan.FromSeconds(15) };
    readonly Dictionary<string, byte[]> images = new();
    readonly Queue<string> order = new();
    readonly Dictionary<string, Task<byte[]?>> loads = new();

    public byte[]? Cached(string url) => this.images.GetValueOrDefault(url);

    public Task<byte[]?> GetAsync(string url)
    {
        if (this.images.TryGetValue(url, out var bytes))
            return Task.FromResult<byte[]?>(bytes);
        if (this.loads.TryGetValue(url, out var loading))
            return loading;

        var load = this.LoadAsync(url);
        // One that finished at once (an address that can't be fetched) has already let go of its entry.
        if (!load.IsCompleted)
            this.loads[url] = load;
        return load;
    }

    async Task<byte[]?> LoadAsync(string url)
    {
        try
        {
            var bytes = await this.http.GetByteArrayAsync(url).ConfigureAwait(true);
            this.images[url] = bytes;
            this.order.Enqueue(url);
            while (this.order.Count > MaxImages)
                this.images.Remove(this.order.Dequeue());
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
}
