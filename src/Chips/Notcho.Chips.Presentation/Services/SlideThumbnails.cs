using System.Collections.Concurrent;
using Shiny.Controls.Office.Presentation;
using Shiny.Controls.Office.Skia;
using SkiaSharp;

namespace Notcho.Services;

/// <summary>What a slide's picture is encoded as: PNG for Notcho's own windows, WebP for the phone (smaller).</summary>
public enum ThumbnailFormat { Png, Webp }

/// <summary>
/// Pictures of one open deck's slides, rendered offscreen with every animation played (no view, any thread), at one of
/// three widths, kept in memory until the deck closes. The deck card, the presenter window's next slide and strip, and
/// (step 7) the phone's thumbnails all come from here; the phone never gets the deck.
/// </summary>
/// <remarks>One render at a time: the renderer's fonts are shared, and a strip of thirty slides shouldn't take every core.</remarks>
public sealed class SlideThumbnails : IDisposable
{
    /// <summary>The widths there are: the strip, the phone's thumbnails, the next slide, and the audience view's phones.</summary>
    public static readonly IReadOnlyList<int> Widths = [160, 240, 480, 960];

    readonly SlideDeck deck;
    readonly ConcurrentDictionary<(int Slide, int Width, ThumbnailFormat Format), byte[]> cache = new();
    readonly SemaphoreSlim gate = new(1, 1);
    bool disposed;

    public SlideThumbnails(SlideDeck deck) => this.deck = deck;

    /// <summary>The width asked for, snapped to the nearest of <see cref="Widths"/> at or above it (the widest past them).</summary>
    public static int Snap(int width) => Widths.FirstOrDefault(w => w >= width, Widths[^1]);

    /// <summary>A picture already rendered, or null.</summary>
    public byte[]? Cached(int slide, int width, ThumbnailFormat format = ThumbnailFormat.Png)
        => this.cache.TryGetValue((slide, Snap(width), format), out var bytes) ? bytes : null;

    /// <summary>The slide's picture, rendered on a background thread the first time; null for a slide that isn't there.</summary>
    public async Task<byte[]?> GetAsync(int slide, int width, ThumbnailFormat format = ThumbnailFormat.Png, CancellationToken ct = default)
    {
        var key = (slide, Snap(width), format);
        if (this.cache.TryGetValue(key, out var cached))
            return cached;
        if (slide < 0 || slide >= this.deck.Slides.Count)
            return null;

        await this.gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            // Rendered while this one waited.
            if (this.cache.TryGetValue(key, out cached))
                return cached;
            if (this.disposed)
                return null;
            var bytes = await Task.Run(() => Render(this.deck, slide, key.Item2, format), ct).ConfigureAwait(false);
            this.cache[key] = bytes;
            return bytes;
        }
        finally
        {
            this.gate.Release();
        }
    }

    /// <summary>One slide at a width, encoded. Thread-independent: the exporter makes its own painter per call.</summary>
    public static byte[] Render(SlideDeck deck, int slide, int width, ThumbnailFormat format)
    {
        var png = SlideExporter.ToPng(deck, slide, width);
        if (format == ThumbnailFormat.Png)
            return png;
        using var bitmap = SKBitmap.Decode(png);
        using var image = SKImage.FromBitmap(bitmap);
        using var webp = image.Encode(SKEncodedImageFormat.Webp, 80);
        // No WebP encoder in this build of Skia: PNG is still a picture.
        return webp?.ToArray() ?? png;
    }

    public void Dispose()
    {
        this.disposed = true;
        this.cache.Clear();
    }
}
