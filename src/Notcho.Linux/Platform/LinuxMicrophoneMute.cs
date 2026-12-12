using System.Diagnostics;
using Shiny;
using Notcho.Platform;

namespace Notcho.Linux;

/// <summary>
/// The default source's mute through <c>pactl</c>, which PulseAudio and PipeWire both answer: every app hears silence.
/// Changes are heard from <c>pactl subscribe</c> while something listens. Muted here, a new default source (a headset
/// plugged in) is muted too.
/// </summary>
[Singleton]
sealed class LinuxMicrophoneMute : IMicrophoneMute
{
    const string Source = "@DEFAULT_SOURCE@";

    EventHandler? changed;
    Process? subscription;
    /// <summary>Notcho muted the microphone and nothing has unmuted it since: a new default source is muted too.</summary>
    volatile bool held;

    public bool? IsMuted
    {
        get
        {
            // "Mute: yes", untranslated (see Command.Info).
            var output = Command.Read("pactl", "get-source-mute", Source)?.Trim();
            if (output == null || !output.StartsWith("Mute:", StringComparison.Ordinal))
                return null;
            var muted = output.EndsWith("yes", StringComparison.Ordinal);
            if (!muted)
                this.held = false;
            return muted;
        }
    }

    public void SetMuted(bool muted)
    {
        this.held = muted;
        Command.Read("pactl", "set-source-mute", Source, muted ? "1" : "0");
    }

    public event EventHandler? Changed
    {
        add
        {
            this.changed += value;
            this.Subscribe();
        }
        remove => this.changed -= value;
    }

    /// <summary>Listens to the sound server's events on a thread of its own: a source changed, or the server's default did.</summary>
    void Subscribe()
    {
        if (this.subscription != null)
            return;
        try
        {
            this.subscription = Process.Start(Command.Info("pactl", true, "subscribe"));
        }
        catch
        {
            this.subscription = null;
        }
        if (this.subscription == null)
            return;

        var output = this.subscription.StandardOutput;
        _ = Task.Run(async () =>
        {
            while (await output.ReadLineAsync().ConfigureAwait(false) is { } line)
                this.Heard(line);
        });
    }

    void Heard(string line)
    {
        // "Event 'change' on source #52", "Event 'change' on server #-1" (a new default source).
        var server = line.Contains(" on server ", StringComparison.Ordinal);
        if (!server && !line.Contains(" on source ", StringComparison.Ordinal))
            return;
        if (server && this.held)
            Command.Read("pactl", "set-source-mute", Source, "1");
        this.changed?.Invoke(this, EventArgs.Empty);
    }
}
