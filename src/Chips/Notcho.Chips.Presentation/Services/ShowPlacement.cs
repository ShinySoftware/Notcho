using Notcho.Platform;

namespace Notcho.Services;

/// <summary>
/// Where a person asked the slide show to go: the displays the slides play on, and the display the presenter window
/// takes. Automatic for both (nothing chosen) is what the show always did, so nobody who never chooses sees a change.
/// </summary>
/// <param name="Slides">The displays the slides play on, by id, the main one first; empty for automatic.</param>
/// <param name="Presenter">The presenter window's display, by id; empty for automatic, <see cref="NoPresenter"/> for none.</param>
public sealed record ShowScreens(IReadOnlyList<string> Slides, string Presenter)
{
    /// <summary>The presenter choice that keeps the presenter window closed.</summary>
    public const string NoPresenter = "none";

    /// <summary>Nothing chosen: the slides on an external display when there is one, the presenter window on another.</summary>
    public static readonly ShowScreens Automatic = new([], "");

    /// <summary>The slides go where Notcho picks.</summary>
    public bool SlidesAutomatic => this.Slides.Count == 0;

    /// <summary>The presenter window goes where Notcho picks.</summary>
    public bool PresenterAutomatic => this.Presenter.Length == 0;

    /// <summary>No presenter window, even with a display free for one.</summary>
    public bool PresenterNone => this.Presenter == NoPresenter;

    /// <summary>
    /// The display added to the slides' displays, or taken off them (all taken off is automatic again). A display added
    /// that held the presenter window takes it back to automatic: a display shows one or the other.
    /// </summary>
    public ShowScreens ToggleSlides(string displayId)
    {
        if (this.Slides.Contains(displayId))
            return this with { Slides = this.Slides.Where(id => id != displayId).ToList() };
        return new ShowScreens([.. this.Slides, displayId], this.Presenter == displayId ? "" : this.Presenter);
    }

    /// <summary>A display on the slides or off them, whichever it is already (a phone says which, so two presses never undo each other).</summary>
    public ShowScreens WithSlidesOn(string displayId, bool on)
        => on == this.Slides.Contains(displayId) ? this : this.ToggleSlides(displayId);

    /// <summary>The presenter window's display (empty for automatic, <see cref="NoPresenter"/> for none); a display that showed slides stops.</summary>
    public ShowScreens WithPresenter(string presenter)
        => new(this.Slides.Where(id => id != presenter).ToList(), presenter);

    /// <summary>The slides on every display chosen alone, or automatic for empty; the presenter window as it was unless it was there.</summary>
    public ShowScreens WithSlides(string displayId)
        => displayId.Length == 0
            ? this with { Slides = [] }
            : new ShowScreens([displayId], this.Presenter == displayId ? "" : this.Presenter);

    /// <summary>Whether two choices are the same, list and all (a record compares its list by reference).</summary>
    public bool SameAs(ShowScreens other) => this.Presenter == other.Presenter && this.Slides.SequenceEqual(other.Slides);

    /// <summary>
    /// The choice as stored: the slides' displays (<c>SlideShowDisplays</c>), or, for anyone who chose one display before
    /// there could be several, that one (<c>SlideShowDisplay</c>), and the presenter's display (<c>SlideShowPresenterDisplay</c>).
    /// </summary>
    public static ShowScreens From(IReadOnlyList<string> slides, string? single, string? presenter)
    {
        var chosen = slides.Where(id => id.Length > 0).Distinct().ToList();
        if (chosen.Count == 0 && !String.IsNullOrEmpty(single))
            chosen.Add(single);
        return new ShowScreens(chosen, presenter ?? "");
    }
}

/// <summary>Where the show's windows go on the displays connected now.</summary>
/// <param name="Slides">The displays the slides fill, never empty: the main one first.</param>
/// <param name="Presenter">The presenter window's display, or null for none (one display, all of them showing slides, or None chosen).</param>
public sealed record ShowLayout(IReadOnlyList<ShowDisplay> Slides, ShowDisplay? Presenter)
{
    /// <summary>
    /// The main slides display: the first one chosen, or the one Notcho picked. What follows the show (Draw from the phone,
    /// <see cref="Chips.ISlideShows.Screen"/>) follows this one, and a show in a window opens here.
    /// </summary>
    public ShowDisplay Main => this.Slides[0];
}

/// <summary>Which displays the slides go on and which the presenter window takes.</summary>
public static class ShowPlacement
{
    /// <summary>
    /// The slides on every chosen display that's connected, the first chosen first. None chosen, or none of them connected:
    /// an external display when there are two or more (the projector), never the presenter's chosen one, else the only one,
    /// so the slides always show somewhere. The presenter window on its chosen display if it's connected and not showing
    /// slides, else (automatic) the built-in display or any other one not showing slides; none with None chosen, or with
    /// no display left over. One display: the slides alone, whatever was chosen.
    /// </summary>
    public static ShowLayout Place(IReadOnlyList<ShowDisplay> displays, ShowScreens screens)
    {
        if (displays.Count == 0)
            throw new ArgumentException("There's no display to show on.", nameof(displays));

        var chosenPresenter = screens.PresenterAutomatic || screens.PresenterNone ? null : displays.FirstOrDefault(d => d.Id == screens.Presenter);
        var slides = screens.Slides
            .Distinct()
            .Select(id => displays.FirstOrDefault(d => d.Id == id))
            .OfType<ShowDisplay>()
            .ToList();
        if (slides.Count == 0)
        {
            var free = displays.Where(d => d.Id != chosenPresenter?.Id).ToList();
            var picked = (displays.Count > 1 ? free.FirstOrDefault(d => !d.IsBuiltIn) : null) ?? free.FirstOrDefault() ?? displays[0];
            slides.Add(picked);
        }

        ShowDisplay? presenter = null;
        if (!screens.PresenterNone)
        {
            var others = displays.Where(d => slides.All(s => s.Id != d.Id)).ToList();
            presenter = chosenPresenter != null && others.Contains(chosenPresenter)
                ? chosenPresenter
                : others.FirstOrDefault(d => d.IsBuiltIn) ?? others.FirstOrDefault();
        }
        return new ShowLayout(slides, presenter);
    }

    /// <summary>The one display chosen for the slides (the setting before there could be several): <see cref="Place(IReadOnlyList{ShowDisplay}, ShowScreens)"/>.</summary>
    public static (ShowDisplay Audience, ShowDisplay? Presenter) Place(IReadOnlyList<ShowDisplay> displays, string? chosenId)
    {
        var layout = Place(displays, ShowScreens.From([], chosenId, ""));
        return (layout.Main, layout.Presenter);
    }
}
