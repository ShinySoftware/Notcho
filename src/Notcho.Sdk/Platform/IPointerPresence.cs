namespace Notcho.Platform;

/// <summary>
/// Says when the pointer has really left the notch, for a head whose window system can lose the news (Linux through
/// XWayland), where the open panel would otherwise wait for it forever. A head that always hears it has none.
/// </summary>
public interface IPointerPresence
{
    /// <summary>
    /// Follows the notch's window until disposed. <paramref name="changed"/> is called on the main thread with false once
    /// the pointer is found to be elsewhere without having been seen to leave, and with true when it's next over the notch.
    /// </summary>
    IDisposable Track(Window notch, Action<bool> changed);
}
