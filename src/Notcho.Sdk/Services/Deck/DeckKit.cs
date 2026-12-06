using Shiny.Controls.MotionIcons;
using Notcho.Deck;

namespace Notcho.Services.Deck;

/// <summary>What every chip's deck actions are made with: the notch's colours, icons and labels.</summary>
public static class DeckKit
{
    // Colours for the "on" state, from the notch's palette.
    public const string Red = "#FF453A";
    public const string Green = "#30D158";
    public const string Yellow = "#FFD60A";
    public const string Orange = "#FF9F0A";
    public const string Blue = "#0A84FF";

    /// <summary>A Motion Icons name that exists, falling back to <paramref name="fallback"/>.</summary>
    public static string Icon(string name, string fallback = "circle")
        => MotionIconLibrary.TryGet(name, out _) ? name : MotionIconLibrary.TryGet(fallback, out _) ? fallback : MotionIconLibrary.Names.First();

    public static ActionLook Look(string icon, string? activeIcon = null, string accent = Blue, bool stateful = false)
        => new(Icon(icon), activeIcon == null ? null : Icon(activeIcon, icon), accent, stateful);

    public static string Minutes(double minutes) => minutes >= 60 && minutes % 60 == 0 ? $"{minutes / 60:0} h" : $"{minutes:0} min";

    public static Task Done(Action action)
    {
        action();
        return Task.CompletedTask;
    }
}

/// <summary>Time left on something counting down, as the notch shows it.</summary>
public static class Durations
{
    public static string Format(TimeSpan t)
        => t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{t.Minutes}:{t.Seconds:00}";

    /// <summary>"12:04": how long a recording has run, in minutes however long.</summary>
    public static string Elapsed(TimeSpan t) => $"{(int)t.TotalMinutes}:{t.Seconds:00}";
}
