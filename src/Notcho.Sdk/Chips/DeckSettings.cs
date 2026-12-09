using TableSection = Shiny.Maui.Controls.Sections.TableSection;

namespace Notcho.Chips;

/// <summary>
/// Sections a chip adds to Settings ▸ Deck, for something of its own that belongs with the Deck (Presentation's slide show
/// and what paired phones may do with it). Registered in the chip's services as <c>IDeckSettingsSource</c>; the Deck's
/// page adds them after its own, in <see cref="Order"/>.
/// </summary>
public interface IDeckSettingsSource
{
    /// <summary>Its place among the other chips' sections.</summary>
    int Order { get; }

    /// <summary>Whether it has anything to show here (a head that can't present has no slide show settings).</summary>
    bool IsShown { get; }

    /// <summary>Adds its sections; <paramref name="page"/> rebuilds the page after a change that shows or hides rows.</summary>
    void Build(IList<TableSection> sections, SettingsPageHost page);
}
