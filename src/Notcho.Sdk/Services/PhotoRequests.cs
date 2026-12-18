using Shiny;

namespace Notcho.Services;

/// <summary>
/// Somewhere a photo can be taken when another feature asks for one through <see cref="PhotoRequests"/>: the Mirror's
/// camera on its tab, or a phone on the Deck's Scan page. A chip registers each as a singleton <see cref="IPhotoSource"/>;
/// a feature asking takes <c>IEnumerable&lt;IPhotoSource&gt;</c> and offers the ones <see cref="IsAvailable"/> now, each
/// by its own <see cref="Title"/>, so it never knows which chips they are and a head without any just doesn't offer one.
/// </summary>
public interface IPhotoSource
{
    /// <summary>
    /// The tab the photo is taken on, opened to take it; null when it's taken away from the computer (on a phone, which
    /// hears of the request itself).
    /// </summary>
    string? TabId { get; }

    /// <summary>What the asking feature's button says, in Notcho's language ("Take a selfie", "From your phone").</summary>
    string Title { get; }

    /// <summary>An SF Symbol for that button (with a Segoe glyph in the Windows head's SymbolGlyphs).</summary>
    string Symbol { get; }

    /// <summary>Whether a photo can come from here now: a phone source only while a phone is on its page. Read when offered.</summary>
    bool IsAvailable => true;
}

/// <summary>
/// One photo asked for: who wants it (named where it's taken, "Taking a photo for the Assistant"), the tab to go back to
/// once it's taken, and what to do with the file.
/// </summary>
public sealed record PhotoRequest(string For, string ReturnTab, Action<string> Taken);

/// <summary>
/// Photos asked of an <see cref="IPhotoSource"/> by another feature, without either knowing the other: the Assistant asks
/// for a selfie or a phone's photo, the Mirror's tab and the phone's Scan page say who it's for, and whichever takes one
/// first hands it over (<see cref="Deliver"/>) instead of keeping it for the File Tray. One request at a time; a newer
/// one replaces it. Its members are called on the main thread, since the Mirror's tab redraws as it changes.
/// </summary>
[Singleton]
public sealed class PhotoRequests
{
    /// <summary>The photo being waited for, or null.</summary>
    public PhotoRequest? Pending { get; private set; }

    /// <summary>A request was made, taken or cancelled: the camera's tab shows or hides who it's for.</summary>
    public event EventHandler? Changed;

    /// <summary>Asks for a photo; the caller opens the source's tab, when it has one.</summary>
    public void Ask(PhotoRequest request)
    {
        this.Pending = request;
        this.Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>A photo was taken: it goes to the request waiting, if there is one. Returns that request, now done.</summary>
    public PhotoRequest? Deliver(string path)
    {
        if (this.Pending is not { } request)
            return null;
        this.Pending = null;
        this.Changed?.Invoke(this, EventArgs.Empty);
        request.Taken(path);
        return request;
    }

    /// <summary>The request is dropped: the camera's tab goes back to keeping its photos.</summary>
    public void Cancel()
    {
        if (this.Pending == null)
            return;
        this.Pending = null;
        this.Changed?.Invoke(this, EventArgs.Empty);
    }
}

/// <summary>
/// A feature that takes a photo offered to it unasked: the phone's Scan page sending a page to the Assistant, which waits
/// with the next message. A chip registers one as a singleton <see cref="IPhotoTarget"/>; whoever offers photos takes
/// <c>IEnumerable&lt;IPhotoTarget&gt;</c> and offers the ones <see cref="IsReady"/>, so neither knows the other.
/// </summary>
public interface IPhotoTarget
{
    /// <summary>Lower case, unique, never renamed: a phone names it to send there (<c>assistant</c>).</summary>
    string Id { get; }

    /// <summary>What it's called, in Notcho's language, for where it's offered.</summary>
    string Name { get; }

    /// <summary>The tab the photo shows on once taken, opened for a moment to say it came; null for none.</summary>
    string? TabId { get; }

    /// <summary>Whether it takes photos now (the Assistant, once a service is set up).</summary>
    bool IsReady { get; }

    /// <summary>Takes the photos, which are the target's from here. Called on the main thread.</summary>
    Task TakeAsync(IReadOnlyList<string> paths);
}
