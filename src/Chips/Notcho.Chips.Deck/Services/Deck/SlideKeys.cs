using Notcho.Chips;

namespace Notcho.Services.Deck;

/// <summary>
/// The slide keys (<c>slides.next</c>, <c>.previous</c>, <c>.start</c>, <c>.black</c>, <c>.white</c>, <c>.goto</c>, <c>.end</c>) with Notcho's own slide
/// show: while one runs they drive it directly (no keystrokes, no Accessibility); <c>slides.start</c> starts the deck open
/// in Notcho. Otherwise they press their keys in the app in front as they always have, so presenting in PowerPoint or
/// Keynote keeps working (B for black and W for white included, and a slide's number then Return for go to).
/// </summary>
public static class SlideKeys
{
    /// <summary>The go to key's action id.</summary>
    public const string GoTo = "slides.goto";

    /// <summary>
    /// Drives Notcho's show for the key, when there's one to drive. False: press the key's keystrokes instead.
    /// </summary>
    /// <param name="slide">For <see cref="GoTo"/>: the slide's number as the deck numbers it, from 1 (hidden slides counted).</param>
    public static bool Drive(ISlideShows? shows, string actionId, int? slide = null)
    {
        if (shows == null)
            return false;
        var show = shows.Current;
        if (actionId == GoTo)
        {
            if (slide is not { } number || number < 1)
                return show != null || shows.Open != null;
            if (show != null)
                shows.GoTo(number - 1);
            else if (shows.Open != null)
                shows.Start(number - 1);
            else
                return false;
            return true;
        }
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
            case "slides.white":
                shows.SetScreen(show.Screen == ShowScreen.White ? ShowScreen.Slide : ShowScreen.White);
                return true;
            case "slides.end":
                shows.End();
                return true;
            default:
                return false;
        }
    }

    /// <summary>
    /// The keystrokes that go to a slide in PowerPoint and Keynote: its number's digits, then Return. Empty for no number.
    /// </summary>
    public static IReadOnlyList<string> GoToKeys(int? slide)
        => slide is { } number && number >= 1
            ? [.. number.ToString(System.Globalization.CultureInfo.InvariantCulture).Select(d => d.ToString()), "Enter"]
            : [];

    /// <summary>The slide number a go to key holds, or null when it isn't one.</summary>
    public static int? SlideNumber(string? text)
        => int.TryParse(text?.Trim(), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var n) && n >= 1 ? n : null;

    /// <summary>A slide key can do something without keystrokes: a deck is open in Notcho (or showing).</summary>
    public static bool CanDrive(ISlideShows? shows) => shows?.Open != null || shows?.Current != null;

    /// <summary>The live label on <c>slides.next</c> while Notcho's show runs: "4 / 12".</summary>
    public static string? Label(ISlideShows? shows, string actionId)
        => actionId == "slides.next" && shows?.Current is { } show ? $"{show.Position} / {show.Count}" : null;
}
