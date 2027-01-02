using Shiny;
using Notcho.Chips;
using Notcho.Platform;
using Notcho.Services.Deck;

namespace Notcho.Services;

/// <summary>What a tap of Capture's key took, before keys were bindings: read once, as they're carried over.</summary>
public enum CaptureKeyAction
{
    /// <summary>A screenshot of an area dragged out.</summary>
    Area,
    /// <summary>A screenshot of a window clicked on.</summary>
    Window,
    /// <summary>A screenshot of the whole display.</summary>
    Screen,
    /// <summary>A recording of an area dragged out; tapped again, it stops.</summary>
    Record,
    /// <summary>The text in an area dragged out, copied.</summary>
    Text,
    /// <summary>The colour picker: the colour clicked, copied.</summary>
    Colour
}

/// <summary>
/// Capture's key, for its Settings page: a binding of one of Capture's actions (<see cref="CaptureActions"/>), tapped in
/// any app, watched by Notcho's presses. A tap is the key down and up again with no other key pressed between, so a
/// modifier used for a shortcut (right ⌘ C) takes nothing. Off unless a key is chosen.
/// </summary>
[Singleton]
public sealed class CaptureKeyService
{
    readonly IPressBindings presses;
    readonly CaptureService capture;

    public CaptureKeyService(IPressBindings presses, CaptureService capture)
    {
        this.presses = presses;
        this.capture = capture;
    }

    /// <summary>The head can watch a key in other apps, and capture.</summary>
    public bool IsSupported => this.presses.HasKeys && this.capture.IsAvailable;

    public IPressBindings Presses => this.presses;

    /// <summary>The key bound to any of Capture's actions, the first; null when there's none.</summary>
    public PressBinding? Binding => this.presses.All.FirstOrDefault(b => b.IsKey && CaptureActions.All.Contains(b.ActionId));

    /// <summary>What Capture can take here, by action id, in the order the page offers them (the key's choices).</summary>
    public IReadOnlyList<string> Actions => CaptureActions.All.Where(this.CanDo).ToList();

    /// <summary>
    /// What a key can take here. A window only where it's clicked on screen: a head that lists the windows in the tab has
    /// nothing to pick from in another app.
    /// </summary>
    bool CanDo(string action) => action switch
    {
        CaptureActions.Window => this.capture.Supports(CaptureMode.Screenshot, CaptureScope.Window) && this.capture.ChoosesWindowsOnScreen,
        CaptureActions.Screen => this.capture.Supports(CaptureMode.Screenshot, CaptureScope.Screen),
        CaptureActions.Record => this.capture.Supports(CaptureMode.Record, CaptureScope.Area),
        CaptureActions.Text => this.capture.Supports(CaptureMode.Text, CaptureScope.Area),
        CaptureActions.Colour => this.capture.CanPickColour,
        _ => this.capture.Supports(CaptureMode.Screenshot, CaptureScope.Area)
    };

    /// <summary>The key now takes <paramref name="action"/>.</summary>
    public void Take(string action)
    {
        if (this.Binding is { } binding)
            this.presses.Update(binding.Id, b => b with { ActionId = action });
    }
}
