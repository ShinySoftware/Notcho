namespace Notcho.Platform;

/// <summary>
/// The mouse buttons a capture took, so a button already held as the pointer crossed (a drag that reached the edge) is
/// let go of here: its up goes through to this computer and isn't sent on, as the other computer never had its down.
/// Otherwise this computer would think the button still held, and drag with it when the pointer came back. Used on the
/// capture's thread alone, and started again with each capture.
/// </summary>
public sealed class CapturedButtons
{
    readonly HashSet<int> down = [];

    /// <summary>
    /// A button went down or up while capturing: true when it's taken (kept from this computer and sent on), false for
    /// the up of a button held from before, which goes through here and is sent nowhere.
    /// </summary>
    public bool Take(int which, bool isDown)
    {
        if (isDown)
        {
            this.down.Add(which);
            return true;
        }
        return this.down.Remove(which);
    }

    /// <summary>A new capture: nothing taken yet.</summary>
    public void Clear() => this.down.Clear();
}
