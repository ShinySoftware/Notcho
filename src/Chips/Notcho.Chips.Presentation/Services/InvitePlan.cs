using Notcho.Platform;

namespace Notcho.Services;

/// <summary>
/// The invite screen's decisions, apart from any window so they can be tested: which displays it covers and which
/// address it gives out.
/// </summary>
public static class InvitePlan
{
    /// <summary>
    /// The displays the invite covers: every chosen one that's connected, in the order chosen. None chosen, or none of
    /// them connected: an external display when there are two or more (the projector or the lobby screen), else the only
    /// one, so it always shows somewhere. Empty only with no display at all.
    /// </summary>
    public static IReadOnlyList<ShowDisplay> Displays(IReadOnlyList<ShowDisplay> displays, IReadOnlyList<string> chosen)
    {
        if (displays.Count == 0)
            return [];
        var picked = chosen
            .Distinct()
            .Select(id => displays.FirstOrDefault(d => d.Id == id))
            .OfType<ShowDisplay>()
            .ToList();
        if (picked.Count > 0)
            return picked;
        var automatic = (displays.Count > 1 ? displays.FirstOrDefault(d => !d.IsBuiltIn) : null) ?? displays[0];
        return [automatic];
    }

    /// <summary>A display added to the chosen ones, or taken off them; all taken off is automatic again.</summary>
    public static string[] Toggle(IReadOnlyList<string> chosen, string displayId)
        => chosen.Contains(displayId) ? chosen.Where(id => id != displayId).ToArray() : [.. chosen, displayId];

    /// <summary>
    /// The address to give out: the public link while it's open (people off this network can reach it too), else this
    /// network's; null while the audience view is off.
    /// </summary>
    public static string? Address(string? publicUrl, string? localUrl)
        => String.IsNullOrEmpty(publicUrl) ? String.IsNullOrEmpty(localUrl) ? null : localUrl : publicUrl;
}
