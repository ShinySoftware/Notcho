namespace Notcho.Services;

/// <summary>
/// Whether the pointer held at the top of a display is being pushed on up, past the plate, to the menu bar the system hides
/// there: fed every move the head sees (where it is, how far up it was pushed, in points, and when, in milliseconds on a
/// steady clock). Moves no more than a moment apart are one push; a pause, or the pointer leaving the top, starts again.
/// So resting on the plate, or a nudge reaching it, never brings the menu bar out: only a push that carries on does.
/// </summary>
public sealed class MenuBarPush
{
    /// <summary>Moves closer together than this are one push.</summary>
    public const long Gap = 150;

    /// <summary>How far a push goes on up against the top before the menu bar comes out, in points.</summary>
    public const double Distance = 60;

    /// <summary>How near the very top the pointer has to be to be against it, in points.</summary>
    const double AtTop = 1;

    (long Last, double Distance)? push;

    /// <summary>
    /// A move: true when it brings the menu bar out (and the next push starts over). <paramref name="fromTop"/> is how far
    /// below the display's top the pointer is; <paramref name="up"/> how far up it was pushed (negative going down).
    /// </summary>
    public bool Moved(double fromTop, double up, long milliseconds)
    {
        if (fromTop > AtTop || up <= 0)
        {
            // Away from the top, or coming down: whatever was pushed is let go of. Sideways along the top keeps it.
            if (fromTop > AtTop || up < 0)
                this.push = null;
            return false;
        }
        var so = this.push is { } going && milliseconds - going.Last <= Gap ? going.Distance + up : up;
        if (so >= Distance)
        {
            this.push = null;
            return true;
        }
        this.push = (milliseconds, so);
        return false;
    }

    public void Reset() => this.push = null;
}
