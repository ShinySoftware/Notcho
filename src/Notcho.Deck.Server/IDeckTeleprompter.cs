namespace Notcho.Deck.Server;

/// <summary>
/// The computer's side of the teleprompter socket: the teleprompter as phones see it, and what they may ask of it.
/// Calls come on the sockets' threads; the teleprompter itself lives on the main thread, so an implementation hands
/// commands over to it and answers <see cref="Snapshot"/> from what it saw there last.
/// </summary>
public interface IDeckTeleprompter
{
    /// <summary>Where it stands now. Cheap: it's called many times a second while it scrolls.</summary>
    TeleprompterView Snapshot();

    void Do(TeleprompterCommand command);

    /// <summary>The script, running, speed, sizes or listening changed. May be raised on any thread.</summary>
    event EventHandler? Changed;

    /// <summary>The place (or the word being followed) moved. Raised often while it scrolls, on any thread.</summary>
    event EventHandler? Moved;
}
