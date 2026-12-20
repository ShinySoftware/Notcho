using Shiny;

namespace Notcho.Chips;

/// <summary>
/// Something the closed notch wears for a while: a Santa hat's fur along its bottom edge in December, cheese melting
/// down it. Drawn over the closed notch's black, its own size, once each time the notch is built, and never taking a
/// click. A chip registers one as a singleton <see cref="INotchDressing"/>; Core asks every one and uses the first that's
/// dressed, so the notch never knows which feature it is.
/// </summary>
public interface INotchDressing
{
    /// <summary>What the notch wears now, or null for nothing.</summary>
    IDrawable? Dress { get; }

    /// <summary>
    /// What the plate beside the notch wears along its bottom edge, or along each island's, so the two match; null leaves it bare.
    /// The notch keeps the showy piece (a hat's bobble). It has the few points below the widgets and no more.
    /// </summary>
    IDrawable? PlateDress => null;

    /// <summary>
    /// What a plate that isn't the notch's wears along its top edge (snow settled on it), or null to leave it bare. Under
    /// the tiles, never over them, a few points deep. A plate down the side of the screen wears nothing.
    /// </summary>
    IDrawable? PlateCap => null;

    /// <summary>Changes whenever <see cref="Dress"/> does, so the notch is built again only then.</summary>
    string Key { get; }

    /// <summary>What it wears changed. Any thread.</summary>
    event EventHandler? Changed;
}

/// <summary>
/// Something worth celebrating happened (a timer done, a task list cleared, a key on the deck): a feature says so here
/// without knowing who's listening, and the screen's decorations, if they're on, throw confetti. Nothing at all happens
/// when nobody listens.
/// </summary>
[Singleton]
public sealed class Celebrations
{
    /// <summary>Something was celebrated: the argument says what, for the logs ("timer", "tasks", "deck").</summary>
    public event EventHandler<string>? Celebrated;

    /// <summary>Celebrates. Any thread.</summary>
    public void Celebrate(string what) => this.Celebrated?.Invoke(this, what);
}
