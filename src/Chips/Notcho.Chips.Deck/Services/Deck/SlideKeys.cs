using Notcho.Chips;

namespace Notcho.Services.Deck;

/// <summary>
/// The slide keys (<c>slides.next</c>, <c>.previous</c>, <c>.start</c>, <c>.black</c>, <c>.end</c>) with Notcho's own slide
/// show: while one runs they drive it directly (no keystrokes, no Accessibility); <c>slides.start</c> starts the deck open
/// in Notcho. Otherwise they press their keys in the app in front as they always have, so presenting in PowerPoint or
/// Keynote keeps working (B for black included).
/// </summary>
public static class SlideKeys
{
    /// <summary>Drives Notcho's show for the key, when there's one to drive. False: press the key's keystrokes instead.</summary>
    public static bool Drive(ISlideShows? shows, string actionId)
    {
        if (shows == null)
            return false;
        var show = shows.Current;
        if (actionId == "slides.start")
        {
            // Already running: nothing more to start, and no keystroke into the app behind the show.
            if (show != null)
                return true;
            if (shows.Open == null)
                return false;
            shows.Start();
            return true;
        }
        if (show == null)
            return false;
        switch (actionId)
        {
            case "slides.next":
                shows.Next();
                return true;
            case "slides.previous":
                shows.Previous();
                return true;
            case "slides.black":
                shows.SetScreen(show.Screen == ShowScreen.Black ? ShowScreen.Slide : ShowScreen.Black);
                return true;
            case "slides.end":
                shows.End();
                return true;
            default:
                return false;
        }
    }

    /// <summary>A slide key can do something without keystrokes: a deck is open in Notcho (or showing).</summary>
    public static bool CanDrive(ISlideShows? shows) => shows?.Open != null || shows?.Current != null;

    /// <summary>The live label on <c>slides.next</c> while Notcho's show runs: "4 / 12".</summary>
    public static string? Label(ISlideShows? shows, string actionId)
        => actionId == "slides.next" && shows?.Current is { } show ? $"{show.Position} / {show.Count}" : null;
}
