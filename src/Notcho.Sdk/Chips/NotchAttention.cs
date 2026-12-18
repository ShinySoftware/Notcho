namespace Notcho.Chips;

/// <summary>
/// Something wrong that the closed notch should show at a glance, whatever its parts say: a site that went down, a
/// certificate about to run out. While one asks for it the closed notch is washed in its colour and outlined, over the
/// fill chosen in Settings and under its parts, so it reads from across the room. A chip registers one as a singleton
/// <see cref="INotchAttention"/>; Core asks every one and uses the first that wants attention, so the notch never knows
/// which feature it is. A feature says why in a part of its own (a <see cref="NotchItem"/>): this is only the colour.
/// </summary>
/// <remarks>
/// Asking is for what's wrong and stays wrong until someone acts, never for news: a feature keeps it off while
/// presentation mode is on (<see cref="IPresentationMode"/>), so a red notch never shows on a shared screen mid-talk.
/// </remarks>
public interface INotchAttention
{
    /// <summary>The colour the closed notch is washed in now, or null for none.</summary>
    Color? Attention { get; }

    /// <summary>Changes whenever <see cref="Attention"/> does, so the notch is built again only then.</summary>
    string Key { get; }

    /// <summary>The attention asked for changed. Any thread.</summary>
    event EventHandler? Changed;
}
