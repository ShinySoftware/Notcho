using Notcho.Platform;
using Notcho.Services;
using Notcho.Services.Deck;
using Notcho.Views;
using static Notcho.Services.Deck.DeckKit;

namespace Notcho.Chips;

/// <summary>
/// Capture's screenshots, its recording, reading text and picking a colour as Deck keys, with the quick tools' ids
/// (<c>capture.area</c>, <c>capture.window</c>, <c>capture.screen</c>, <c>capture.record</c>, <c>capture.text</c>,
/// <c>capture.colour</c>) and the same call: <see cref="CaptureService.StartAsync"/>, the panel folded away first. So they
/// can be put on a phone's keys and found in the notch's search, each only where the head can take it. The Assistant
/// doesn't run them through <c>run_action</c>: it has <c>capture_screenshot</c>, which waits for the file (see
/// <c>DeckAiRules.OwnTools</c>).
/// </summary>
sealed class CaptureDeckActions : IDeckActionSource
{
    readonly CaptureService capture;
    readonly INotches notches;
    readonly IReadOnlyList<DeckAction> actions;

    public CaptureDeckActions(CaptureService capture, INotches notches, CaptureDeckActionsLocalized l, CaptureChipLocalized chip)
    {
        this.capture = capture;
        this.notches = notches;
        this.actions =
        [
            this.Take(CaptureActions.Area, l.ShotArea, chip.Capture, "frame", "rectangle.dashed", CaptureScope.Area, () => true),
            // A window is pointed at on the screen, where the head can; elsewhere it's picked from the tab's list.
            this.Take(CaptureActions.Window, l.ShotWindow, chip.Capture, "window", "macwindow", CaptureScope.Window, () => capture.ChoosesWindowsOnScreen),
            this.Take(CaptureActions.Screen, l.ShotScreen, chip.Capture, "image", "display", CaptureScope.Screen, () => true),
            new DeckAction
            {
                Id = CaptureActions.Record, Name = l.RecordArea, Group = chip.Capture, Look = Look("video", "stop", Red, stateful: true),
                Available = () => capture.Supports(CaptureMode.Record, CaptureScope.Area),
                PressStyle = _ => DeckPressStyle.TapOnUp,
                // Pressed again while it records (or counts down), it stops.
                Run = (_, _) => Done(() =>
                {
                    if (capture.State is CaptureState.CountingDown or CaptureState.Recording)
                        _ = capture.StopAsync();
                    else if (!capture.IsBusy)
                        _ = capture.StartAsync(CaptureScope.Area, notches.FoldAway, mode: CaptureMode.Record);
                }),
                State = _ => new DeckActionState(capture.State is CaptureState.CountingDown or CaptureState.Recording),
                Button = _ => new ActionButton("record.circle", Ui.Red),
                Describe = _ => l.RecordArea
            },
            this.Take(CaptureActions.Text, l.ReadText, chip.Capture, "file-text", "text.viewfinder", CaptureScope.Area, () => true, CaptureMode.Text),
            new DeckAction
            {
                Id = CaptureActions.Colour, Name = l.PickColour, Group = chip.Capture, Look = Look("droplet"),
                Available = () => capture.CanPickColour,
                PressStyle = _ => DeckPressStyle.TapOnUp,
                Run = (_, _) => Done(() =>
                {
                    if (!capture.IsBusy)
                        _ = capture.PickColourAsync(notches.FoldAway);
                }),
                Button = _ => new ActionButton("eyedropper", Ui.Pink),
                Describe = _ => l.PickColour
            }
        ];
        capture.Changed += (_, _) => this.Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>With the other keys that do something on the computer.</summary>
    public int Order => 88;

    /// <summary>The recording key lights while it records.</summary>
    public event EventHandler? Changed;

    public IEnumerable<DeckAction> Actions => this.actions;

    /// <summary>
    /// A key that takes one: on the way up, with nothing pressed between, as Capture's key always did (so right ⌘ held
    /// for ⌘C takes nothing), and never while another is being picked, counted down or recorded.
    /// </summary>
    DeckAction Take(string id, string name, string group, string icon, string symbol, CaptureScope scope, Func<bool> also, CaptureMode mode = CaptureMode.Screenshot) => new()
    {
        Id = id,
        Name = name,
        Group = group,
        Look = Look(icon),
        Available = () => this.capture.Supports(mode, scope) && also(),
        PressStyle = _ => DeckPressStyle.TapOnUp,
        Run = (_, _) => Done(() =>
        {
            if (!this.capture.IsBusy)
                _ = this.capture.StartAsync(scope, this.notches.FoldAway, mode: mode);
        }),
        Button = _ => new ActionButton(symbol, Ui.Blue),
        Describe = _ => name
    };
}

/// <summary>Capture's action ids, saved in deck layouts and bindings: never renamed.</summary>
static class CaptureActions
{
    public const string Area = "capture.area";
    public const string Window = "capture.window";
    public const string Screen = "capture.screen";
    public const string Record = "capture.record";
    public const string Text = "capture.text";
    public const string Colour = "capture.colour";

    /// <summary>What Capture's key could take, in the order the page offers them.</summary>
    public static readonly IReadOnlyList<string> All = [Area, Window, Screen, Record, Text, Colour];

    /// <summary>The action a <see cref="CaptureKeyAction"/> (Capture's key's choice before bindings) is.</summary>
    public static string Of(CaptureKeyAction action) => action switch
    {
        CaptureKeyAction.Window => Window,
        CaptureKeyAction.Screen => Screen,
        CaptureKeyAction.Record => Record,
        CaptureKeyAction.Text => Text,
        CaptureKeyAction.Colour => Colour,
        _ => Area
    };
}

/// <summary>
/// Capture's key (<see cref="CaptureChoices.ScreenshotKey"/>, off unless one was picked) as a binding of what it took
/// (<see cref="CaptureChoices.ScreenshotKeyAction"/>).
/// </summary>
sealed class CapturePressMigration(CaptureChoices settings) : IPressMigration
{
    public string ChipId => "capture";

    public IReadOnlyList<string> Settings => [nameof(CaptureChoices.ScreenshotKey), nameof(CaptureChoices.ScreenshotKeyAction)];

    public IEnumerable<MovedBinding> Move(PressKeysHere here)
    {
        var key = KeyBinding.Find(settings.ScreenshotKey);
        var action = Enum.TryParse<CaptureKeyAction>(settings.ScreenshotKeyAction, out var chosen) ? chosen : CaptureKeyAction.Area;
        // Only a key the head offers was ever watched.
        return key != null && here.Keys.Contains(key.Name) ? [MovedBinding.ForKey(key.Name, CaptureActions.Of(action))] : [];
    }
}
