namespace Notcho.Services;

/// <summary>
/// How many favourites the strip shows. There can be any number of them; the strip takes as many as fit at full size, from
/// the first, and the rest are in All tabs, where every favourite is listed by name.
/// </summary>
static class StripFit
{
    /// <summary>
    /// How many of the favourites fit across. The one that's open carries its name, so there's always room kept for the
    /// longest: the same favourites show whichever tab is open, rather than some coming and going as tabs are picked.
    /// </summary>
    /// <param name="count">How many favourites there are.</param>
    /// <param name="room">What's left of the strip's width for the favourites, once All tabs, the pin and Settings have theirs.</param>
    /// <param name="open">The width of the open tab's button, with the longest favourite's name.</param>
    /// <param name="button">The width of any other favourite's button, at full size.</param>
    public static int Count(int count, double room, double open, double button)
        => Math.Clamp(1 + (int)Math.Floor((room - open) / button), 0, count);
}
