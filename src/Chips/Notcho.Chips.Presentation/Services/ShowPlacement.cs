using Notcho.Platform;

namespace Notcho.Services;

/// <summary>Which display the slides go on and which the presenter window takes.</summary>
public static class ShowPlacement
{
    /// <summary>
    /// The chosen display if it's connected; otherwise an external one when there are two or more (the projector), else
    /// the only one. The presenter window takes the built-in display, or any other one; none with a single display.
    /// </summary>
    public static (ShowDisplay Audience, ShowDisplay? Presenter) Place(IReadOnlyList<ShowDisplay> displays, string? chosenId)
    {
        if (displays.Count == 0)
            throw new ArgumentException("There's no display to show on.", nameof(displays));
        var chosen = String.IsNullOrEmpty(chosenId) ? null : displays.FirstOrDefault(d => d.Id == chosenId);
        var audience = chosen
            ?? (displays.Count > 1 ? displays.FirstOrDefault(d => !d.IsBuiltIn) : null)
            ?? displays[0];
        var others = displays.Where(d => d.Id != audience.Id).ToList();
        var presenter = others.FirstOrDefault(d => d.IsBuiltIn) ?? others.FirstOrDefault();
        return (audience, presenter);
    }
}
