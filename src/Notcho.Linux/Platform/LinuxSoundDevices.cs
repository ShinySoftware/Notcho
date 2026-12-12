using System.Diagnostics;
using Shiny;
using Notcho.Platform;

namespace Notcho.Linux;

/// <summary>
/// Every sink and source through <c>pactl</c>, which PulseAudio and PipeWire (pipewire-pulse) both answer, read by
/// <see cref="PulseAudioList"/>; monitors of sinks are left out, as they aren't microphones. Changes are heard from a
/// <c>pactl subscribe</c> that runs only while something listens here, and is killed when the last listener goes or the app
/// does. Every call is a process, so none is made on the main thread: the phone's Sound page reads and sets on the hub's.
/// </summary>
[Singleton]
sealed class LinuxSoundDevices : ISoundDevices, IDisposable
{
    readonly Lock gate = new();
    readonly Lazy<bool> supported = new(() => Command.Read("pactl", "info") != null);
    EventHandler? changed;
    Process? subscriber;
    /// <summary>Bumped each time listening starts or stops, so a subscriber thread from before knows to end.</summary>
    int generation;
    bool exitHooked;

    public bool IsSupported => this.supported.Value;

    public IReadOnlyList<SoundDeviceInfo> Devices()
    {
        if (Command.Read("pactl", "info") is not { } info)
            return [];
        var (sink, source) = PulseAudioList.Defaults(info);
        var devices = new List<SoundDeviceInfo>();
        if (Command.Read("pactl", "list", "sinks") is { } sinks)
            devices.AddRange(PulseAudioList.Parse(sinks, AudioDirection.Output, sink));
        if (Command.Read("pactl", "list", "sources") is { } sources)
            devices.AddRange(PulseAudioList.Parse(sources, AudioDirection.Input, source));
        return devices;
    }

    public void SetDefault(string id, AudioDirection direction)
        => Command.Read("pactl", direction == AudioDirection.Output ? "set-default-sink" : "set-default-source", id);

    public void SetVolume(string id, AudioDirection direction, float volume)
        => Command.Read("pactl", direction == AudioDirection.Output ? "set-sink-volume" : "set-source-volume", id, PulseAudioList.Percent(volume));

    public void SetMuted(string id, AudioDirection direction, bool muted)
        => Command.Read("pactl", direction == AudioDirection.Output ? "set-sink-mute" : "set-source-mute", id, muted ? "1" : "0");

    public event EventHandler? Changed
    {
        add
        {
            lock (this.gate)
            {
                var first = this.changed == null;
                this.changed += value;
                if (first && this.changed != null)
                    this.Subscribe();
            }
        }
        remove
        {
            lock (this.gate)
            {
                this.changed -= value;
                if (this.changed == null)
                    this.Unsubscribe();
            }
        }
    }

    /// <summary>
    /// Starts a <c>pactl subscribe</c> on a thread of its own, started again if the sound server restarts, until listening
    /// stops. Under the gate.
    /// </summary>
    void Subscribe()
    {
        var mine = ++this.generation;
        if (!this.exitHooked)
        {
            this.exitHooked = true;
            // Disposal isn't certain at exit, so the process is also killed when the runtime shuts down.
            AppDomain.CurrentDomain.ProcessExit += (_, _) => this.Dispose();
        }
        var thread = new Thread(() => this.Listen(mine))
        {
            IsBackground = true,
            Name = "pactl subscribe (sound devices)"
        };
        thread.Start();
    }

    void Listen(int mine)
    {
        while (this.Current(mine))
        {
            try
            {
                using var process = Process.Start(Command.Info("pactl", true, "subscribe"));
                if (process == null)
                    return;
                lock (this.gate)
                {
                    if (mine == this.generation)
                        this.subscriber = process;
                    else
                        Kill(process);
                }
                while (process.StandardOutput.ReadLine() is { } line)
                {
                    if (PulseAudioList.Matters(line))
                        this.changed?.Invoke(this, EventArgs.Empty);
                }
            }
            catch
            {
                // No pactl: nothing to hear.
                return;
            }
            // The sound server went away (or listening stopped, which killed it): tried again in a while if still wanted.
            if (this.Current(mine))
                Thread.Sleep(5000);
        }
    }

    bool Current(int mine)
    {
        lock (this.gate)
            return mine == this.generation && this.changed != null;
    }

    /// <summary>Stops the subscriber. Under the gate.</summary>
    void Unsubscribe()
    {
        this.generation++;
        if (this.subscriber is { } process)
            Kill(process);
        this.subscriber = null;
    }

    public void Dispose()
    {
        lock (this.gate)
        {
            this.changed = null;
            this.Unsubscribe();
        }
    }

    static void Kill(Process process)
    {
        try
        {
            process.Kill();
        }
        catch
        {
            // Already gone.
        }
    }
}
