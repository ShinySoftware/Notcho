namespace Notcho.Services;

/// <summary>Something played over everything on purpose, for a few seconds. Stored by name: never renamed.</summary>
public enum DecorCelebrationKind
{
    /// <summary>Confetti fluttering down.</summary>
    Confetti,
    /// <summary>Nachos and their fixins raining down, tumbling, as on Notcho's website.</summary>
    Nachos,
    /// <summary>Rockets rising and bursting into sparks that fall and fade.</summary>
    Fireworks
}

/// <summary>
/// What plays a celebration asked for on purpose (Draw's celebration tools): the decorations, which have the art and
/// Settings for how long and how much, without the asker knowing about them. Taken as an
/// <see cref="IEnumerable{T}"/>: without one (no decorations, or a computer that can't), the tools aren't offered.
/// </summary>
public interface ICelebrationPlayer
{
    /// <summary>This computer can play them over everything (macOS and Windows).</summary>
    bool CanPlay { get; }

    /// <summary>Plays one now, over everything (a slide show too), in place of one still playing. Any thread.</summary>
    void Play(DecorCelebrationKind kind);

    /// <summary>Takes away one still playing, at once (Esc). Any thread.</summary>
    void Stop();

    /// <summary>
    /// The keys each celebration had before they were Draw's tools, given up as they're asked for: empty from then on,
    /// so they're moved once. Only those with a key.
    /// </summary>
    IReadOnlyList<(DecorCelebrationKind Kind, string Key)> GiveUpKeys();
}
