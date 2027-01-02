using System.Diagnostics.CodeAnalysis;
using Shiny;

namespace Notcho.Chips;

/// <summary>
/// What a shelf is given as it's made for a side: its room, and the side's own controls.
/// </summary>
/// <param name="Width">The shelf's width, in points: narrower than the panel, so a shelf lays out for it.</param>
/// <param name="Height">Its height: a list inside grows to it and scrolls past it.</param>
/// <param name="Close">Folds the side away, for something picked that's done with it (a file opened).</param>
/// <param name="Hold">
/// Keeps the side out while true even with the pointer gone (a confirmation waiting for its second press), as a tab's
/// <c>HoldsOpen</c> keeps the panel; false lets it fold away again as usual.
/// </param>
/// <param name="OpenTab">Opens a tab in the notch's panel, pinned (a tile's or a row's own tab).</param>
public sealed record SideShelfContext(double Width, double Height, Action Close, Action<bool> Hold, Action<string>? OpenTab = null);

/// <summary>
/// Something a side can hold, offered by a chip (<c>chip.SideShelf&lt;T&gt;()</c>): what lands (Capture's Landed), the File
/// Tray, the menu bar's hidden items. Settings ▸ Sides picks one for each edge, so the side knows no chip. Its view is made
/// each time the side opens, for the side's width and height, and its state lives in the chip's services.
/// </summary>
public interface ISideShelf
{
    /// <summary>Lower case, unique, never renamed: it's saved as the shelf picked for an edge (<c>landed</c>).</summary>
    string Id { get; }

    /// <summary>Its name in Settings ▸ Sides and over it on the side.</summary>
    string Name { get; }

    /// <summary>Its SF Symbol, beside its name.</summary>
    string Symbol { get; }

    /// <summary>The head can show it (Capture's Landed needs a head that captures).</summary>
    bool IsAvailable => true;

    /// <summary>Where it comes among the shelves offered: lower first.</summary>
    int Order => 100;

    /// <summary>The shelf's view, made fresh each time the side slides out, on the main thread.</summary>
    View Create(SideShelfContext context);

    /// <summary>The side folded away: anything the shelf was waiting on (a question asked once) is let go of.</summary>
    void Closed() { }

    /// <summary>
    /// Files dropped on the side take it (the File Tray's): a drag reaching its lip opens it where the head sees the drag
    /// (<see cref="Platform.IFileDrag"/>), and a drop on it is <see cref="Drop"/>.
    /// </summary>
    bool TakesFiles => false;

    /// <summary>Files were dropped on the side, on the main thread.</summary>
    void Drop(IReadOnlyList<string> paths) { }

    /// <summary>
    /// The shelf has keys (Landed's arrows, Return, Space and typing to find), so its side's window may take the keyboard
    /// while it's out, as the panel's may while the pointer is on it (<see cref="Platform.IPlatformUi.AllowTyping"/>).
    /// </summary>
    bool TakesKeys => false;

    /// <summary>
    /// A key pressed while the side's window has the keyboard, named as <see cref="Platform.IPlatformUi.TrackKeys"/> names
    /// them ("Down", "Return", "Primary+c", "a"); true when the shelf used it. On the main thread.
    /// </summary>
    bool Key(string name) => false;

    /// <summary>
    /// What the shelf shows changed while it's out (a shot landed): the side makes its view again. On the main thread.
    /// </summary>
    event EventHandler? Changed;
}

/// <summary>
/// A feature asking for its shelf to peek out of its side for a moment (something landed) without knowing about the sides:
/// the side holding that shelf slides out where the pointer isn't needed, and folds away again after
/// <see cref="For"/> unless the pointer comes onto it. Nothing happens when no side holds it, one is already out, or
/// presentation mode is on.
/// </summary>
[Singleton]
public sealed class SidePeeks
{
    /// <summary>How long a peek stays out with the pointer elsewhere.</summary>
    public static readonly TimeSpan For = TimeSpan.FromSeconds(3);

    /// <summary>A shelf, by its id, asked to peek. On the main thread.</summary>
    public event EventHandler<string>? Asked;

    /// <summary>Asks for the shelf (<see cref="ISideShelf.Id"/>) to peek out of its side. On the main thread.</summary>
    public void Peek(string shelfId) => this.Asked?.Invoke(this, shelfId);
}

/// <summary>
/// Shelves that come and go with what's running: one for every tab that can be a side (Notcho's own, which knows the tabs),
/// the readings. Registered with <c>chip.SideShelves&lt;T&gt;()</c>; each shelf's id is as lasting as a lone shelf's.
/// </summary>
public interface ISideShelfSource
{
    /// <summary>What it offers now.</summary>
    IReadOnlyList<ISideShelf> Shelves { get; }
}

public static class SideShelfChipBuilderExtensions
{
    /// <summary>A source of shelves this chip offers for the side notches (see <see cref="ISideShelfSource"/>).</summary>
    public static ChipBuilder SideShelves<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] T>(this ChipBuilder chip) where T : class, ISideShelfSource
    {
        chip.Services.AddSingleton<ISideShelfSource, T>();
        return chip;
    }

    /// <summary>Something this chip offers for the side notches (see <see cref="ISideShelf"/>).</summary>
    public static ChipBuilder SideShelf<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] T>(this ChipBuilder chip) where T : class, ISideShelf
    {
        chip.Services.AddSingleton<ISideShelf, T>();
        return chip;
    }
}
