using System.Runtime.InteropServices.WindowsRuntime;
using Shiny;
using Notcho.Platform;
using Clipboard = global::Windows.ApplicationModel.DataTransfer.Clipboard;
using DataPackage = global::Windows.ApplicationModel.DataTransfer.DataPackage;
using ClipboardContentOptions = global::Windows.ApplicationModel.DataTransfer.ClipboardContentOptions;
using StandardDataFormats = global::Windows.ApplicationModel.DataTransfer.StandardDataFormats;
using global::Windows.Graphics.Imaging;
using global::Windows.Storage.Streams;

namespace Notcho.Windows;

/// <summary>The Windows clipboard, which says when it changes.</summary>
/// <remarks>
/// An image (a Win+Shift+S snip, an image copied from a browser) is read as the clipboard's bitmap and
/// encoded as PNG with Windows.Graphics.Imaging, on the thread pool. Its alpha is ignored: a screenshot's
/// bitmap often carries an empty alpha channel that would make it all transparent.
/// </remarks>
[Singleton]
sealed class WindowsClipboardWatcher(IDispatcher dispatcher) : IClipboardWatcher
{
    /// <summary>
    /// Formats a copy carries to keep itself out of clipboard managers and history: what password
    /// managers set. Files copied in Explorer are left to the file tray.
    /// </summary>
    static readonly string[] Skipped =
    [
        "ExcludeClipboardContentFromMonitorProcessing",
        "Clipboard Viewer Ignore",
        StandardDataFormats.StorageItems
    ];

    bool started;
    /// <summary>The image this app last put on the clipboard is next to be read, and isn't a new copy.</summary>
    bool ownImage;

    public event EventHandler<string>? TextCopied;
    public event EventHandler<byte[]>? ImageCopied;

    public void Start()
    {
        if (this.started)
            return;
        this.started = true;
        // Raised on the thread that subscribed: this is called from the UI thread at startup.
        Clipboard.ContentChanged += (_, _) => _ = this.ReadAsync();
    }

    async Task ReadAsync()
    {
        var own = this.ownImage;
        this.ownImage = false;
        try
        {
            var content = Clipboard.GetContent();
            if (content.AvailableFormats.Any(f => Skipped.Contains(f)))
                return;

            if (content.Contains(StandardDataFormats.Text))
            {
                var text = await content.GetTextAsync();
                if (!String.IsNullOrEmpty(text))
                    dispatcher.Dispatch(() => this.TextCopied?.Invoke(this, text));
            }
            else if (content.Contains(StandardDataFormats.Bitmap) && !own)
            {
                var reference = await content.GetBitmapAsync();
                using var stream = await reference.OpenReadAsync();
                var png = await Task.Run(() => ToPngAsync(stream));
                if (png != null)
                    dispatcher.Dispatch(() => this.ImageCopied?.Invoke(this, png));
            }
        }
        catch (Exception)
        {
            // Another app holds the clipboard open; the copy is missed, which is no worse than not watching.
        }
    }

    static async Task<byte[]?> ToPngAsync(IRandomAccessStream stream)
    {
        var decoder = await BitmapDecoder.CreateAsync(stream);
        using var bitmap = await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore);
        using var png = new InMemoryRandomAccessStream();
        var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, png);
        encoder.SetSoftwareBitmap(bitmap);
        await encoder.FlushAsync();

        var bytes = new byte[png.Size];
        png.Seek(0);
        await png.ReadAsync(bytes.AsBuffer(), (uint)bytes.Length, InputStreamOptions.None);
        return bytes;
    }

    public void SetText(string text, bool concealed = false)
    {
        try
        {
            var package = new DataPackage();
            package.SetText(text);
            if (concealed)
            {
                // Kept out of other clipboard managers (and this one) by the format, and out of Win+V's
                // history and cloud sync by the options.
                package.SetData(Skipped[0], "");
                Clipboard.SetContentWithOptions(package, new ClipboardContentOptions { IsAllowedInHistory = false, IsRoamable = false });
            }
            else
            {
                Clipboard.SetContent(package);
            }
            Clipboard.Flush();
        }
        catch (Exception)
        {
            // Held open by another app for the moment.
        }
    }

    public async void SetImage(byte[] png)
    {
        try
        {
            var stream = new InMemoryRandomAccessStream();
            await stream.WriteAsync(png.AsBuffer());
            stream.Seek(0);

            var package = new DataPackage();
            package.SetBitmap(RandomAccessStreamReference.CreateFromStream(stream));
            this.ownImage = true;
            Clipboard.SetContent(package);
            Clipboard.Flush();
        }
        catch (Exception)
        {
            // Held open by another app for the moment.
            this.ownImage = false;
        }
    }
}
