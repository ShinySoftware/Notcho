using Notcho.Views;

namespace Notcho.Screen;

/// <summary>
/// The screen's gate: how long the pill counts down before a step <see cref="ScreenRisk"/> holds back, and what it says
/// meanwhile. The waiting itself is <see cref="ScreenTask.ConfirmAsync"/>, on the pill where the step happens, or in the
/// conversation's approval card where the head has no highlight.
/// </summary>
public static class ScreenGate
{
    /// <summary>The countdown to start with, in seconds.</summary>
    public const double DefaultCountdown = 3;

    /// <summary>The longest countdown Settings offers, in seconds.</summary>
    public const double LongestCountdown = 10;

    /// <summary>How long the pill waits for Now when there's no countdown (0 seconds) before it counts as a no.</summary>
    public static readonly TimeSpan LongestWait = TimeSpan.FromMinutes(2);

    /// <summary>The pill's words for a second of the countdown: the question and the seconds left ("Press “Send”? 3").</summary>
    public static string Caption(string question, int secondsLeft) => secondsLeft > 0 ? $"{question}  {secondsLeft}" : question;
}

/// <summary>
/// The colours the screen's highlight and marks can be drawn in (Settings ▸ Assistant ▸ Screen), stored by name; the
/// confirmation is always amber, so it never looks like the highlight's own colour.
/// </summary>
public static class ScreenColours
{
    /// <summary>The name stored for each, and the colour. The first is the one to start with.</summary>
    public static readonly IReadOnlyList<(string Name, Color Colour)> All =
    [
        ("purple", Ui.Purple),
        ("blue", Ui.Blue),
        ("teal", Ui.Teal),
        ("green", Ui.Green),
        ("pink", Ui.Pink),
        ("indigo", Ui.Indigo)
    ];

    /// <summary>The colour a confirmation waits in.</summary>
    public static readonly Color Waiting = Ui.Orange;

    /// <summary>The colour while the person has the computer.</summary>
    public static readonly Color Paused = Color.FromArgb("#8E8E93");

    /// <summary>The colour stored by <paramref name="name"/>; the first when it's empty or unknown.</summary>
    public static Color Of(string? name) => All.FirstOrDefault(c => c.Name == name).Colour ?? All[0].Colour;
}
