using System.Diagnostics.CodeAnalysis;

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
public sealed record SideShelfContext(double Width, double Height, Action Close, Action<bool> Hold);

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
    /// What the shelf shows changed while it's out (a shot landed): the side makes its view again. On the main thread.
    /// </summary>
    event EventHandler? Changed;
}

public static class SideShelfChipBuilderExtensions
{
    /// <summary>Something this chip offers for the side notches (see <see cref="ISideShelf"/>).</summary>
    public static ChipBuilder SideShelf<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] T>(this ChipBuilder chip) where T : class, ISideShelf
    {
        chip.Services.AddSingleton<ISideShelf, T>();
        return chip;
    }
}
