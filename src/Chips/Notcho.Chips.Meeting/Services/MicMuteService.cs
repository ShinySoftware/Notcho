using Microsoft.Extensions.Logging;
using Shiny;
using Notcho.Platform;

namespace Notcho.Services;

/// <summary>
/// Muting the microphone for every app at once, as a meeting wants: from a key tapped in any app (through the head's
/// <see cref="IGlobalKey"/>, as Capture's key is), the closed notch's crossed-out microphone, or a deck key. The head's
/// <see cref="IMicrophoneMute"/> does the muting; this keeps what it last said, so the notch can ask as often as it
/// likes without asking the system each time.
/// </summary>
/// <remarks>
/// A tap is the key down and up again with no other key pressed between, so a modifier used for a shortcut (right ⌘ C)
/// mutes nothing. A key another owner watches too is left to it: nothing is muted while both have it, and Settings says so.
/// </remarks>
[Singleton]
public sealed class MicMuteService : IChipLifecycle
{
    /// <summary>The mute key's owner with <see cref="IGlobalKey"/>: not "Mute", which reads as the sound's mute.</summary>
    public const string KeyOwner = "MicMute";

    readonly IMicrophoneMute? mute;
    readonly IGlobalKey? key;
    readonly MeetingSettings settings;
    readonly IDispatcher dispatcher;
    readonly ILogger logger;
    /// <summary>The key is down, and nothing else has been pressed since: up now, it's a tap.</summary>
    bool tapping;
    bool started;
    bool? muted;

    public MicMuteService(IEnumerable<IMicrophoneMute> mutes, IEnumerable<IGlobalKey> keys, MeetingSettings settings, IDispatcher dispatcher, ILogger<MicMuteService> logger)
    {
        this.mute = mutes.FirstOrDefault();
        this.key = keys.FirstOrDefault();
        this.settings = settings;
        this.dispatcher = dispatcher;
        this.logger = logger;
    }

    /// <summary>The head can mute the microphone.</summary>
    public bool IsSupported => this.mute != null;

    /// <summary>The microphone is muted now, as the system last said.</summary>
    public bool IsMuted => this.muted == true;

    /// <summary>There's a microphone to mute: false with none plugged in, or one that can't be muted.</summary>
    public bool HasMicrophone => this.muted != null;

    /// <summary>The microphone was muted or unmuted, from here or anywhere else. On the main thread.</summary>
    public event EventHandler? Changed;

    public Task StartAsync(CancellationToken ct)
    {
        if (this.started || this.mute == null)
            return Task.CompletedTask;
        this.started = true;
        this.mute.Changed += (_, _) => this.dispatcher.Dispatch(this.Read);
        this.Read();
        if (this.key != null)
        {
            this.key.Changed += (_, e) => this.OnKey(e);
            this.settings.Changed += (_, name) =>
            {
                if (name is nameof(MeetingSettings.MeetingMuteKey))
                    this.Follow();
            };
            this.Follow();
        }
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken ct)
    {
        this.key?.Stop(KeyOwner);
        return Task.CompletedTask;
    }

    /// <summary>Mutes an unmuted microphone, or unmutes a muted one.</summary>
    public void Toggle() => this.SetMuted(!this.IsMuted);

    /// <summary>Mutes or unmutes the microphone, with a sound saying which when Settings asks for one.</summary>
    public void SetMuted(bool value)
    {
        if (this.mute == null)
            return;
        this.mute.SetMuted(value);
        this.Read();
        this.logger.LogInformation("Microphone {State}", value ? "muted" : "unmuted");
        if (this.settings.MeetingMuteSound && this.muted == value)
            this.mute.PlayCue(value);
    }

    /// <summary>Asks the system again, and says so when it changed.</summary>
    void Read()
    {
        var now = this.mute?.IsMuted;
        if (now == this.muted)
            return;
        this.muted = now;
        this.Changed?.Invoke(this, EventArgs.Empty);
    }

    // ---------------------------------------------------------------------------------------------
    // The key
    // ---------------------------------------------------------------------------------------------

    /// <summary>The head can watch a key in other apps, and mute the microphone.</summary>
    public bool HasKeys => this.key != null && this.mute != null;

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
            var found = KeyBinding.Find(this.settings.MeetingMuteKey);
            return found != null && this.key?.Bindings.Contains(found.Name) == true ? found : null;
        }
    }

    /// <summary>The keys other owners (Dictation, Capture, Draw) watch now: not offered, and left to them.</summary>
    public IReadOnlySet<string> Taken => (this.key?.Watched ?? new Dictionary<string, string>())
        .Where(w => w.Key != KeyOwner)
        .Select(w => w.Value)
        .ToHashSet();

    /// <summary>The key chosen is another owner's too: nothing is muted with it.</summary>
    public bool IsTaken => this.Binding is { } binding && this.Taken.Contains(binding.Name);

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
        this.logger.LogInformation("Mute key on {Key}: {Watching}", binding.Name, watching ? "watching" : "not allowed yet");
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
            // Another feature has this key too: it's left to them.
            case GlobalKeyEvent.Up when this.tapping && !this.IsTaken:
                this.tapping = false;
                this.Toggle();
                break;
            // Right ⌘ held for ⌘C: a shortcut, not a mute. Esc mutes nothing either.
            default:
                this.tapping = false;
                break;
        }
    }
}
