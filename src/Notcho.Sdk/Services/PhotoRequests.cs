using Shiny;

namespace Notcho.Services;

/// <summary>
/// A feature that takes photos on its own tab (the Mirror's camera), which another feature can ask for one through
/// <see cref="PhotoRequests"/>. A chip registers one as a singleton <see cref="IPhotoSource"/>; a feature asking takes
/// <c>IEnumerable&lt;IPhotoSource&gt;</c> and uses the first, so a head without a camera just doesn't offer it.
/// </summary>
public interface IPhotoSource
{
    /// <summary>The tab the photo is taken on, opened to take it.</summary>
    string TabId { get; }
}

/// <summary>
/// One photo asked for: who wants it (named on the camera's tab, "Taking a photo for the Assistant"), the tab to go back
/// to once it's taken, and what to do with the file.
/// </summary>
public sealed record PhotoRequest(string For, string ReturnTab, Action<string> Taken);

/// <summary>
/// Photos asked of a <see cref="IPhotoSource"/> by another feature, without either knowing the other: the Assistant asks
/// for a selfie, the Mirror's tab says who it's for, and its shutter hands the photo over (<see cref="Deliver"/>) instead
/// of keeping it for the File Tray. One request at a time; a newer one replaces it.
/// </summary>
[Singleton]
public sealed class PhotoRequests
{
    /// <summary>The photo being waited for, or null.</summary>
    public PhotoRequest? Pending { get; private set; }

    /// <summary>A request was made, taken or cancelled: the camera's tab shows or hides who it's for.</summary>
    public event EventHandler? Changed;

    /// <summary>Asks for a photo; the caller opens the source's tab.</summary>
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
