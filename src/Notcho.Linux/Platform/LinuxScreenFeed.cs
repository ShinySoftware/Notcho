using Microsoft.Maui.ApplicationModel;
using Notcho.Platform;
using SkiaSharp;

namespace Notcho.Linux;

/// <summary>
/// The screen as the Assistant sees it on Linux: the desktop portal's Screenshot, taken without its dialog, cut to the main
/// display, made at most <see cref="ScreenMap.LongSide"/> pixels on its long side and written as a JPEG in memory; the
/// picture the portal saved is deleted at once. The desktop asks the person the first time whether Notcho may take
/// screenshots, and remembers the answer, so nothing is asked here.
/// </summary>
/// <remarks>
/// Linux says less than the other heads: Wayland never says which window is in front or where the pointer is, so a look
/// has neither (the main display, as with no other app's window on a Mac), and the portal can't leave Notcho's own
/// windows out of the picture, so the notch and the panel can be in it.
/// </remarks>
[Singleton]
sealed class LinuxScreenFeed(IDisplayLayout layout, IDispatcher dispatcher) : IScreenFeed
{
    /// <summary>How much a JPEG gives up for size (0 to 100): enough to read a window's text.</summary>
    const int Quality = 72;

    /// <summary>The desktop's own dialog asks at the first look, so there's nothing to ask beforehand.</summary>
    public CapturePermission Permission => CapturePermission.Granted;

    public Task<bool> RequestPermissionAsync() => Task.FromResult(true);

    /// <remarks>
    /// The apps kept from the Assistant can't be left out of the picture: the portal's screenshot is the whole desktop, and
    /// Wayland says where no window is. Their controls are never read (the screen tools see to that).
    /// </remarks>
    public async Task<ScreenFrame> LookAsync(IReadOnlyCollection<string> hiddenApps, CancellationToken cancellationToken)
    {
        var displays = await dispatcher.DispatchAsync(layout.Displays);
        if (displays.Count == 0)
            throw new InvalidOperationException("There's no display to look at.");
        var path = await LinuxScreenCapture.TakeAsync(interactive: false, cancellationToken);
        try
        {
            return await Task.Run(() => Picture(path, displays), cancellationToken);
        }
        finally
        {
            File.Delete(path);
        }
    }

    /// <summary>The main display's part of the whole desktop's picture, as the screen tools see it.</summary>
    static ScreenFrame Picture(string path, IReadOnlyList<SnapDisplay> displays)
    {
        using var whole = SKBitmap.Decode(path) ?? throw new IOException("The screenshot couldn't be read.");
        var main = displays[0];
        var left = displays.Min(d => d.Frame.Left);
        var top = displays.Min(d => d.Frame.Top);
        var right = displays.Max(d => d.Frame.Right);
        // The picture is in the desktop's pixels, the displays in its logical units: a scaled desktop is wider in pixels.
        var scale = whole.Width / Math.Max(1, right - left);
        var crop = SKRectI.Round(new SKRect(
            (float)((main.Frame.Left - left) * scale),
            (float)((main.Frame.Top - top) * scale),
            (float)((main.Frame.Right - left) * scale),
            (float)((main.Frame.Bottom - top) * scale)));
        crop.Intersect(new SKRectI(0, 0, whole.Width, whole.Height));
        var display = new ScreenDisplay(main.Id, new CaptureRect(main.Frame.X, main.Frame.Y, main.Frame.Width, main.Frame.Height), scale);
        var size = ScreenMap.PictureSize(display);

        using var part = new SKBitmap(crop.Width, crop.Height);
        if (!whole.ExtractSubset(part, crop))
            throw new IOException("The screenshot couldn't be read.");
        using var small = part.Resize(new SKImageInfo(size.Width, size.Height, SKColorType.Bgra8888, SKAlphaType.Opaque), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
        using var data = (small ?? part).Encode(SKEncodedImageFormat.Jpeg, Quality);
        return new ScreenFrame(data.ToArray(), size.Width, size.Height, display, null, null);
    }
}
