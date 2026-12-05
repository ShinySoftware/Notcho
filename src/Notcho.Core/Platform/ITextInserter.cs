namespace Notcho.Platform;

/// <summary>How dictated text goes into the app in front.</summary>
public enum InsertMethod
{
    /// <summary>On the clipboard, then ⌘V / Ctrl+V, then the clipboard put back.</summary>
    Paste,
    /// <summary>Typed, key by key.</summary>
    Type
}

/// <summary>What happened to dictated text.</summary>
public enum InsertResult
{
    /// <summary>It went into the app in front.</summary>
    Inserted,
    /// <summary>It couldn't be typed there (a password field, Secure Keyboard Entry, not allowed): it's on the clipboard instead.</summary>
    LeftOnClipboard
}

/// <summary>
/// Puts dictated text where the cursor is, in whatever app is in front. One per head that can. The clipboard item it
/// pastes from is marked transient, so clipboard managers (Notcho's Clipboard tab among them) don't keep it.
/// </summary>
public interface ITextInserter
{
    /// <summary>The system lets Notcho press keys in other apps now.</summary>
    bool IsTrusted { get; }

    Task<InsertResult> InsertAsync(string text, InsertMethod method, bool restoreClipboard);

    /// <summary>Puts text on the clipboard (Copy in the recent list, and where typing it in failed).</summary>
    void Copy(string text);

    /// <summary>A short sound: <paramref name="start"/> when listening starts, else when the text has gone in.</summary>
    void PlayCue(bool start) { }
}
