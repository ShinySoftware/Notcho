namespace Notcho.Services;

/// <summary>
/// EWMH's struts for a band kept clear along an edge (<c>_NET_WM_STRUT_PARTIAL</c>'s twelve numbers: left, right, top and
/// bottom, then each one's start and end along its edge), measured from the edges of the whole desktop in the X server's
/// pixels, as the window manager reads them. A band on an edge where two displays meet reserves nothing: a strut there would
/// reach across the display beyond it. The Linux head's, apart from it so it's tested.
/// </summary>
public static class PlateStruts
{
    /// <param name="desktop">Every display's frame together, in points.</param>
    /// <param name="band">The band to keep clear, in points.</param>
    /// <param name="scale">The X server's pixels to a point.</param>
    public static long[] For(Rect desktop, Rect band, PlateEdge edge, int scale)
    {
        long P(double points) => (long)Math.Round(points * scale);
        var struts = new long[12];
        const double Near = 1;
        var onDesktopEdge = edge switch
        {
            PlateEdge.Left => band.Left - desktop.Left < Near,
            PlateEdge.Right => desktop.Right - band.Right < Near,
            PlateEdge.Top => band.Top - desktop.Top < Near,
            _ => desktop.Bottom - band.Bottom < Near
        };
        if (!onDesktopEdge)
            return struts;
        switch (edge)
        {
            case PlateEdge.Left:
                struts[0] = Math.Max(0, P(band.Right - desktop.Left));
                struts[4] = P(band.Top - desktop.Top);
                struts[5] = P(band.Bottom - desktop.Top) - 1;
                break;
            case PlateEdge.Right:
                struts[1] = Math.Max(0, P(desktop.Right - band.Left));
                struts[6] = P(band.Top - desktop.Top);
                struts[7] = P(band.Bottom - desktop.Top) - 1;
                break;
            case PlateEdge.Top:
                struts[2] = Math.Max(0, P(band.Bottom - desktop.Top));
                struts[8] = P(band.Left - desktop.Left);
                struts[9] = P(band.Right - desktop.Left) - 1;
                break;
            default:
                struts[3] = Math.Max(0, P(desktop.Bottom - band.Top));
                struts[10] = P(band.Left - desktop.Left);
                struts[11] = P(band.Right - desktop.Left) - 1;
                break;
        }
        return struts;
    }
}
