namespace Notcho.Platform;

/// <summary>The system clipboard's text and images, watched for copies made in any app. One per head.</summary>
public interface IClipboardWatcher
{
    /// <summary>
    /// Text was copied, here or in another app. Raised on the main thread. Copies a password manager marks
    /// as concealed or transient, and copies of files, are not reported.
    /// </summary>
    event EventHandler<string>? TextCopied;

    /// <summary>
    /// An image was copied, here or in another app (a screenshot, an image copied from a browser), with no
    /// text beside it: as PNG bytes, whatever form it came in. Raised on the main thread, once the image is
    /// read and converted off it. Copies of files, and what <see cref="SetImage"/> puts there, are not
    /// reported. A head that can't read images never raises it.
    /// </summary>
    event EventHandler<byte[]>? ImageCopied;

    /// <summary>Starts watching. Called once, at startup.</summary>
    void Start();

    /// <summary>Puts text on the clipboard, as if it had just been copied.</summary>
    /// <param name="concealed">
    /// A secret (a generated password): marked the way password managers mark theirs, so clipboard
    /// histories - Notcho's own and the system's - leave it out.
    /// </param>
    void SetText(string text, bool concealed = false);

    /// <summary>Puts an image (PNG bytes) on the clipboard, ready to paste into any app that takes images.</summary>
    void SetImage(byte[] png);
}
