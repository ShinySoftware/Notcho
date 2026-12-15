namespace Notcho.Platform;

/// <summary>
/// How long the computer has gone without the keyboard, mouse or trackpad, for work that should wait until nobody is
/// using it (Tidy's automatic cleans). Optional: a head registers one where the system can say.
/// </summary>
public interface IIdleTime
{
    /// <summary>The time since the last key, click or pointer move, or null when the system can't say just now.</summary>
    TimeSpan? SinceInput();
}
