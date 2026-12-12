using Microsoft.Extensions.Logging;
using Shiny;
using Notcho.Chips;
using Notcho.Platform;

namespace Notcho.Services;

/// <summary>What a tap of Capture's key takes.</summary>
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
/// Capture's key: a key chosen in Settings, tapped in any app, takes a screenshot (or starts and stops a recording),
/// through the head's <see cref="IGlobalKey"/> as Dictation's key is. A tap is the key down and up again with no other
/// key pressed between, so a modifier used for a shortcut (right ⌘ C) takes nothing. Off unless a key is chosen.
/// </summary>
/// <remarks>
/// A key another owner (Dictation) watches too is left to it: nothing is taken while both have it, and Settings says so.
/// Not allowed yet (Accessibility, on a Mac): asked again whenever Settings opens on Capture (<see cref="Follow"/>), as
/// the system says nothing when it's turned on.
/// </remarks>
[Singleton]
public sealed class CaptureKeyService : IChipLifecycle
{
    /// <summary>Capture's name for its key with <see cref="IGlobalKey"/>.</summary>
    public const string KeyOwner = "Capture";

    readonly IGlobalKey? key;
    readonly CaptureService capture;
    readonly CaptureChoices settings;
    readonly INotches notches;
    readonly ILogger logger;
    /// <summary>The key is down, and nothing else has been pressed since: up now, it's a tap.</summary>
    bool tapping;
    bool started;

    public CaptureKeyService(IEnumerable<IGlobalKey> keys, CaptureService capture, CaptureChoices settings, INotches notches, ILogger<CaptureKeyService> logger)
    {
        this.key = keys.FirstOrDefault();
        this.capture = capture;
        this.settings = settings;
        this.notches = notches;
        this.logger = logger;
    }

    /// <summary>The head can watch a key in other apps, and capture.</summary>
    public bool IsSupported => this.key != null && this.capture.IsAvailable;

    /// <summary>The system lets Notcho see the key in other apps (Accessibility, on a Mac).</summary>
    public bool IsTrusted => this.key?.IsTrusted == true;

    /// <summary>Asks for what <see cref="IsTrusted"/> needs.</summary>
    public void RequestTrust() => this.key?.RequestTrust();

    /// <summary>Watching for the key now (chosen, and allowed).</summary>
    public bool IsWatching => this.key?.Watched.ContainsKey(KeyOwner) == true;

    /// <summary>The keys the head offers.</summary>
    public IReadOnlyList<KeyBinding> Bindings => (this.key?.Bindings ?? []).Select(KeyBinding.Find).OfType<KeyBinding>().ToList();

    /// <summary>The key chosen, while the head offers it; null when off.</summary>
    public KeyBinding? Binding
    {
        get
        {
            var found = KeyBinding.Find(this.settings.ScreenshotKey);
            return found != null && this.key?.Bindings.Contains(found.Name) == true ? found : null;
        }
    }

    /// <summary>The keys other owners (Dictation) watch now: not offered, and left to them.</summary>
    public IReadOnlySet<string> Taken => (this.key?.Watched ?? new Dictionary<string, string>())
        .Where(w => w.Key != KeyOwner)
        .Select(w => w.Value)
        .ToHashSet();

    /// <summary>The key chosen is another owner's too: nothing is taken with it.</summary>
    public bool IsTaken => this.Binding is { } binding && this.Taken.Contains(binding.Name);

    /// <summary>What the key takes, among what the head can: an area screenshot when the one chosen isn't.</summary>
    public CaptureKeyAction Action
    {
        get
        {
            var chosen = Enum.TryParse<CaptureKeyAction>(this.settings.ScreenshotKeyAction, out var action) ? action : CaptureKeyAction.Area;
            return this.Actions.Contains(chosen) ? chosen : CaptureKeyAction.Area;
        }
    }

    /// <summary>
    /// What the key can take here. A window only where it's clicked on screen: a head that lists the windows in the
    /// tab has nothing to pick from in another app.
    /// </summary>
    public IReadOnlyList<CaptureKeyAction> Actions => Enum.GetValues<CaptureKeyAction>().Where(this.CanDo).ToList();

    bool CanDo(CaptureKeyAction action) => action switch
    {
        CaptureKeyAction.Window => this.capture.Supports(CaptureMode.Screenshot, CaptureScope.Window) && this.capture.ChoosesWindowsOnScreen,
        CaptureKeyAction.Screen => this.capture.Supports(CaptureMode.Screenshot, CaptureScope.Screen),
        CaptureKeyAction.Record => this.capture.Supports(CaptureMode.Record, CaptureScope.Area),
        CaptureKeyAction.Text => this.capture.Supports(CaptureMode.Text, CaptureScope.Area),
        CaptureKeyAction.Colour => this.capture.CanPickColour,
        _ =>this.capture.Supports(CaptureMode.Screenshot, CaptureScope.Area)
    };

    public Task StartAsync(CancellationToken ct)
    {
        if (this.started || !this.IsSupported)
            return Task.CompletedTask;
        this.started = true;
        this.key!.Changed += (_, e) => this.OnKey(e);
        this.settings.Changed += (_, name) =>
        {
            if (name is nameof(CaptureChoices.ScreenshotKey))
                this.Follow();
        };
        this.Follow();
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken ct)
    {
        this.key?.Stop(KeyOwner);
        return Task.CompletedTask;
    }

    /// <summary>Watching while a key is chosen. Public so Settings can try again once Accessibility may have been allowed.</summary>
    public void Follow()
    {
        if (this.key == null || !this.started)
            return;
        this.tapping = false;
        if (this.Binding is not { } binding)
        {
            this.key.Stop(KeyOwner);
            return;
        }
        var watching = this.key.Watch(KeyOwner, binding.Name);
        this.logger.LogInformation("Capture key on {Key}: {Watching}", binding.Name, watching ? "watching" : "not allowed yet");
    }

    void OnKey(GlobalKeyEventArgs e)
    {
        if (e.Owner != KeyOwner)
            return;
        switch (e.Event)
        {
            case GlobalKeyEvent.Down:
                this.tapping = true;
                break;
            case GlobalKeyEvent.Up when this.tapping:
                this.tapping = false;
                this.Take();
                break;
            // Right ⌘ held for ⌘C: a shortcut, not a screenshot.
            default:
                this.tapping = false;
                break;
        }
    }

    void Take()
    {
        // Dictation has this key too: it's left to Dictation.
        if (this.IsTaken)
            return;
        var action = this.Action;
        if (action == CaptureKeyAction.Record && this.capture.State == CaptureState.Recording)
        {
            _ = this.capture.StopAsync();
            return;
        }
        // A capture already being picked, counted down or recorded: one at a time.
        if (this.capture.IsBusy)
            return;
        this.logger.LogDebug("Capture key: {Action}", action);
        if (action == CaptureKeyAction.Colour)
        {
            _ = this.capture.PickColourAsync(this.notches.FoldAway);
            return;
        }
        var (mode, scope) = action switch
        {
            CaptureKeyAction.Window => (CaptureMode.Screenshot, CaptureScope.Window),
            CaptureKeyAction.Screen => (CaptureMode.Screenshot, CaptureScope.Screen),
            CaptureKeyAction.Record => (CaptureMode.Record, CaptureScope.Area),
            CaptureKeyAction.Text => (CaptureMode.Text, CaptureScope.Area),
            _ => (CaptureMode.Screenshot, CaptureScope.Area)
        };
        _ = this.capture.StartAsync(scope, this.notches.FoldAway, mode: mode);
    }
}
