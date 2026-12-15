namespace Notcho.Platform;

/// <summary>
/// Locks the computer now, as the system's own Lock Screen does: the session stays as it was behind the lock screen, and
/// the person's password (or Touch ID, Windows Hello) opens it again. For the Deck's Lock key, so a phone can lock the
/// computer its owner has walked away from. One per head that can; a head that registers none hides the key.
/// </summary>
public interface IScreenLock
{
    /// <summary>This system can be locked from here now: the call or the tool it takes is there.</summary>
    bool IsSupported { get; }

    /// <summary>
    /// Locks the screen. False when the system wouldn't, for the caller to say so; it never asks for anything first. On
    /// the main thread.
    /// </summary>
    bool Lock();
}
