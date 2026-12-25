using System.Diagnostics;
using Microsoft.Extensions.Logging;
using Notcho.Lighting;

namespace Notcho.Services;

/// <summary>
/// Commands for the lights from a phone's sliders, which send several a second while a finger drags: one at a time for
/// each target, and while one is on its way only the latest waits, merged with anything else waiting for that target (a
/// colour and a brightness dragged together both land). So a slow light (a Hue room is a request per light, paced by the
/// bridge) is never sent a queue of stale steps, and the last value the finger left is always the one sent.
/// </summary>
/// <param name="send">Sends a command to a target: <see cref="LightsService.SetAsync"/>, or the tests' recorder.</param>
/// <param name="spacing">
/// The least time between the starts of two commands to one target (the music's lights, sent many a second), or null for
/// none: a slider sends no faster than a finger moves.
/// </param>
sealed class LightsSender(Func<string, LightCommand, Task> send, ILogger logger, Func<string, TimeSpan>? spacing = null)
{
    readonly Lock gate = new();
    readonly Dictionary<string, LightCommand> waiting = [];
    readonly HashSet<string> sending = [];

    /// <summary>A command for a target: sent now if nothing is on its way to that target, else kept (merged) until it's done.</summary>
    public void Post(string target, LightCommand command)
    {
        lock (this.gate)
        {
            this.waiting[target] = this.waiting.TryGetValue(target, out var before) ? Merge(before, command) : command;
            if (!this.sending.Add(target))
                return;
        }
        _ = Task.Run(() => this.PumpAsync(target));
    }

    /// <summary>Whether anything is on its way or waiting, for any target.</summary>
    public bool IsBusy
    {
        get
        {
            lock (this.gate)
                return this.sending.Count > 0;
        }
    }

    async Task PumpAsync(string target)
    {
        while (this.Next(target) is { } command)
        {
            var started = Stopwatch.GetTimestamp();
            try
            {
                await send(target, command).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                // Said once here; the lights' next read puts the phone right.
                logger.LogInformation(ex, "Couldn't change the lights {Target}", target);
            }
            var wait = (spacing?.Invoke(target) ?? TimeSpan.Zero) - Stopwatch.GetElapsedTime(started);
            if (wait > TimeSpan.Zero)
                await Task.Delay(wait).ConfigureAwait(false);
        }
    }

    /// <summary>What's waiting for a target, taken; null (and the target free again) when nothing is.</summary>
    LightCommand? Next(string target)
    {
        lock (this.gate)
        {
            if (this.waiting.Remove(target, out var command))
                return command;
            this.sending.Remove(target);
            return null;
        }
    }

    /// <summary>
    /// Two commands for one target as one, the later winning: what it sets replaces what the earlier set, a colour drops
    /// an earlier white (and the other way round), and off drops everything else, since a light that's off takes nothing
    /// else (Hue's bridge refuses a brightness for it).
    /// </summary>
    internal static LightCommand Merge(LightCommand before, LightCommand after)
    {
        if (after.On == false)
            return new LightCommand { On = false, Transition = after.Transition };
        return new LightCommand
        {
            On = after.On ?? before.On,
            Brightness = after.Brightness ?? before.Brightness,
            Color = after.Color ?? (after.ColorTemperatureKelvin != null ? null : before.Color),
            ColorTemperatureKelvin = after.Color != null ? null : after.ColorTemperatureKelvin ?? before.ColorTemperatureKelvin,
            Transition = after.Transition
        };
    }
}
