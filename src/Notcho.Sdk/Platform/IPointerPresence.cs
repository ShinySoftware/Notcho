namespace Notcho.Platform;

/// <summary>
/// Says when the pointer has really left the notch, for a head whose window system can lose the news (Linux through
/// XWayland), where the open panel would otherwise wait for it forever. A head that always hears it has none.
/// </summary>
public interface IPointerPresence
{
    /// <summary>
    /// Follows the notch's window until disposed. <paramref name="changed"/> is called on the main thread with false once
    /// the pointer is found to be elsewhere though the window says it's over the notch, and with true once the person has
    /// really moved it back. In between, the window's own enters and leaves aren't to be believed.
    /// </summary>
    IDisposable Track(Window notch, Action<bool> changed);
}
