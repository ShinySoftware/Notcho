using System.Text;
using Shiny;
using Notcho.Platform;

namespace Notcho.Linux;

/// <summary>
/// The GDK clipboard, which says when it changes. On Wayland the compositor only tells the app that has
/// focus, so copies made elsewhere show up once the notch (or Settings) is next focused - or not at all;
/// on X11 every copy is seen.
/// </summary>
/// <remarks>
/// An image is read as a GDK texture (GDK decodes whatever image type the copy offers) and saved as PNG.
/// </remarks>
[Singleton]
sealed class LinuxClipboardWatcher : IClipboardWatcher
{
    /// <summary>KDE's hint, which KeePassXC and other password managers set on what they copy.</summary>
    const string PasswordHint = "x-kde-passwordManagerHint";

    Gdk.Clipboard? clipboard;
    /// <summary>The secret this app last copied, which isn't reported as a copy.</summary>
    string? concealedCopy;
    /// <summary>The image this app last put on the clipboard is next to be read, and isn't a new copy.</summary>
    bool ownImage;

    public event EventHandler<string>? TextCopied;
    public event EventHandler<byte[]>? ImageCopied;

    public void Start()
    {
        if (this.clipboard != null || Gdk.Display.GetDefault() is not { } display)
            return;

        this.clipboard = display.GetClipboard();
        this.clipboard.OnChanged += (_, _) => _ = this.ReadAsync();
    }

    async Task ReadAsync()
    {
        if (this.clipboard is not { } board)
            return;

        var own = this.ownImage;
        this.ownImage = false;
        try
        {
            var formats = board.GetFormats();
            if (formats.ContainMimeType(PasswordHint) || formats.ContainMimeType("text/uri-list"))
                return;

            var mimeTypes = formats.GetMimeTypes(out _) ?? [];
            var hasText = mimeTypes.Any(m => m.StartsWith("text/plain", StringComparison.Ordinal) || m is "UTF8_STRING" or "STRING" or "TEXT");
            var hasImage = mimeTypes.Any(m => m.StartsWith("image/", StringComparison.Ordinal));
            if (hasText || !hasImage)
            {
                var text = await board.ReadTextAsync();
                var secret = text == this.concealedCopy;
                this.concealedCopy = null;
                if (!String.IsNullOrEmpty(text) && !secret)
                    this.TextCopied?.Invoke(this, text);
            }
            else if (!own)
            {
                // Let go of as soon as the PNG's copied out: a screenshot's texture and its PNG are megabytes of native
                // memory the GC doesn't see, so it wouldn't hurry to finalize them.
                using var texture = await ReadTextureAsync(board);
                using var png = texture?.SaveToPngBytes();
                if (png != null && png.GetSize() > 0)
                    this.ImageCopied?.Invoke(this, png.GetRegionSpan<byte>(0, png.GetSize()).ToArray());
            }
        }
        catch (Exception)
        {
            // Not text (or an image) after all, or the owner went away before answering.
        }
    }

    /// <summary>
    /// gdk_clipboard_read_texture_async, which GirCore doesn't wrap as a task the way it does
    /// <see cref="Gdk.Clipboard.ReadTextAsync"/>: the same wrapping, done here.
    /// </summary>
    static Task<Gdk.Texture?> ReadTextureAsync(Gdk.Clipboard board)
    {
        var done = new TaskCompletionSource<Gdk.Texture?>();
        var callback = new Gio.Internal.AsyncReadyCallbackAsyncHandler((_, result, _) =>
        {
            try
            {
                done.TrySetResult(board.ReadTextureFinish(result));
            }
            catch (Exception e)
            {
                done.TrySetException(e);
            }
        });
        Gdk.Internal.Clipboard.ReadTextureAsync(board.Handle.DangerousGetHandle(), IntPtr.Zero, callback.NativeCallback, IntPtr.Zero);
        return done.Task;
    }

    public void SetText(string text, bool concealed = false)
    {
        if (Gdk.Display.GetDefault() is not { } display)
            return;

        // GirCore offers no union of providers to carry KDE's hint beside the text, so a secret is
        // only kept out of this watcher's own history: it's passed over when it comes back.
        this.concealedCopy = concealed ? text : null;
        var bytes = GLib.Bytes.New(Encoding.UTF8.GetBytes(text));
        display.GetClipboard().SetContent(Gdk.ContentProvider.NewForBytes("text/plain;charset=utf-8", bytes));
    }

    public void SetImage(byte[] png)
    {
        if (Gdk.Display.GetDefault() is not { } display)
            return;

        this.ownImage = true;
        var bytes = GLib.Bytes.New(png);
        display.GetClipboard().SetContent(Gdk.ContentProvider.NewForBytes("image/png", bytes));
    }
}
