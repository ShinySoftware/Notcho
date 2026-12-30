using Notcho.Platform;
using Notcho.Services;
using Notcho.Services.Deck;
using static Notcho.Services.Deck.DeckKit;

namespace Notcho.Chips;

/// <summary>
/// Capture's screenshots as Deck keys, with the quick tools' ids (<c>capture.area</c>, <c>capture.window</c>,
/// <c>capture.screen</c>) and the same call: <see cref="CaptureService.StartAsync"/>, the panel folded away first. So they
/// can be put on a phone's keys and found in the notch's search, each only where the head can take it. The Assistant
/// doesn't run them through <c>run_action</c>: it has <c>capture_screenshot</c>, which waits for the file (see
/// <c>DeckAiRules.OwnTools</c>).
/// </summary>
sealed class CaptureDeckActions : IDeckActionSource
{
    readonly CaptureService capture;
    readonly INotches notches;
    readonly IReadOnlyList<DeckAction> actions;

    public CaptureDeckActions(CaptureService capture, INotches notches, CaptureQuickToolsLocalized l, CaptureChipLocalized chip)
    {
        this.capture = capture;
        this.notches = notches;
        this.actions =
        [
            this.Take("capture.area", l.ShotArea, chip.Capture, "frame", CaptureScope.Area, () => true),
            // A window is pointed at on the screen, where the head can; elsewhere it's picked from the tab's list.
            this.Take("capture.window", l.ShotWindow, chip.Capture, "window", CaptureScope.Window, () => capture.ChoosesWindowsOnScreen),
            this.Take("capture.screen", l.ShotScreen, chip.Capture, "image", CaptureScope.Screen, () => true)
        ];
    }

    /// <summary>With the other keys that do something on the computer.</summary>
    public int Order => 88;

    /// <summary>A screenshot key has no state to light, so nothing ever changes.</summary>
    public event EventHandler? Changed
    {
        add { }
        remove { }
    }

    public IEnumerable<DeckAction> Actions => this.actions;

    DeckAction Take(string id, string name, string group, string icon, CaptureScope scope, Func<bool> also) => new()
    {
        Id = id,
        Name = name,
        Group = group,
        Look = Look(icon),
        Available = () => this.capture.Supports(CaptureMode.Screenshot, scope) && also(),
        Run = (_, _) => Done(() => _ = this.capture.StartAsync(scope, this.notches.FoldAway, mode: CaptureMode.Screenshot)),
        Describe = _ => name
    };
}
