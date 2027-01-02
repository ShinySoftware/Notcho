using Microsoft.Extensions.Logging;
using Notcho.Deck;

namespace Notcho.Services.Deck;

/// <summary>
/// The keys phones are holding (<see cref="IKeysHub.KeyDown"/>, <see cref="IKeysHub.KeyUp"/>), each by its connection and
/// the key, put in order by the phone's number for the press: one-way calls overlap on the way, so a down and its up can
/// arrive either way round, and the keep-alives with them.
/// </summary>
/// <remarks>
/// <para>
/// A down with a newer number starts that press (an older one still down is let go first); the same number again is the
/// phone saying it's still held; an older one is passed over. An up for the press that's down lets it go; an up for a
/// newer press than any seen is a tap that lost its down on the way (the down, then the up, at once), and that press's down
/// is then passed over when it comes.
/// </para>
/// <para>
/// A press heard of last more than <see cref="PressRules.LostHold"/> ago is called off (the line went, the page was
/// hidden), and so is every press a connection has when it ends. A timer looks every half of that, only while some key is
/// held.
/// </para>
/// </remarks>
sealed class PhoneHolds : IDisposable
{
    readonly IDeckKeys keys;
    readonly TimeProvider time;
    readonly ILogger logger;
    readonly Dictionary<(string Connection, string Key), Slot> slots = new();
    ITimer? timer;

    public PhoneHolds(IDeckKeys keys, ILogger logger, TimeProvider? time = null)
    {
        this.keys = keys;
        this.logger = logger;
        this.time = time ?? TimeProvider.System;
    }

    /// <summary>The keys held now, by every phone.</summary>
    public int Held
    {
        get
        {
            lock (this.slots)
                return this.slots.Values.Count(s => s.Down);
        }
    }

    /// <summary>A phone's key went down, or is still down.</summary>
    public void Down(string connection, string deviceId, string id, int press)
    {
        lock (this.slots)
        {
            var slot = this.slots.GetValueOrDefault((connection, id));
            if (slot != null && press == slot.Press)
            {
                // Still held: heard of again. A press already over (its up came first) stays over.
                slot.Heard = this.time.GetUtcNow();
                return;
            }
            if (slot != null && press < slot.Press)
                return;

            if (slot is { Down: true })
                this.Send(() => this.keys.KeyUpAsync(id, connection, lost: false));
            var started = new Slot(press) { Down = true, Heard = this.time.GetUtcNow() };
            started.Result = this.Start(() => this.keys.KeyDownAsync(id, deviceId, connection, CancellationToken.None));
            this.slots[(connection, id)] = started;
            this.timer ??= this.time.CreateTimer(_ => this.Sweep(), null, PressRules.LostHold / 2, PressRules.LostHold / 2);
        }
    }

    /// <summary>A phone's key was let go: what its press came to.</summary>
    public async Task<PressResult> UpAsync(string connection, string deviceId, string id, int press)
    {
        Task<PressResult> down;
        Task up;
        lock (this.slots)
        {
            var slot = this.slots.GetValueOrDefault((connection, id));
            if (slot != null && (press < slot.Press || (press == slot.Press && !slot.Down)))
                return PressResult.Ok;

            if (slot != null && press == slot.Press)
            {
                slot.Down = false;
                down = slot.Result;
            }
            else
            {
                // An up before its down: a tap, the press's down passed over when it comes.
                if (slot is { Down: true })
                    this.Send(() => this.keys.KeyUpAsync(id, connection, lost: false));
                var tap = new Slot(press) { Down = false, Heard = this.time.GetUtcNow() };
                tap.Result = this.Start(() => this.keys.KeyDownAsync(id, deviceId, connection, CancellationToken.None));
                this.slots[(connection, id)] = tap;
                down = tap.Result;
            }
            up = this.Send(() => this.keys.KeyUpAsync(id, connection, lost: false));
        }
        var result = await down.ConfigureAwait(false);
        await up.ConfigureAwait(false);
        return result;
    }

    /// <summary>A phone's connection ended: every key it held is called off.</summary>
    public void Lost(string connection)
    {
        lock (this.slots)
        {
            foreach (var (key, slot) in this.slots.Where(s => s.Key.Connection == connection).ToList())
            {
                this.slots.Remove(key);
                if (slot.Down)
                    this.Send(() => this.keys.KeyUpAsync(key.Key, connection, lost: true));
            }
        }
    }

    /// <summary>Calls off every press not heard of for <see cref="PressRules.LostHold"/>; the timer's, and the tests'.</summary>
    internal void Sweep()
    {
        lock (this.slots)
        {
            var now = this.time.GetUtcNow();
            foreach (var (key, slot) in this.slots.Where(s => s.Value.Down && now - s.Value.Heard > PressRules.LostHold).ToList())
            {
                // Kept a while longer, over, so its up (if the phone comes back) is passed over rather than taken for a tap.
                slot.Down = false;
                slot.Heard = now;
                this.Send(() => this.keys.KeyUpAsync(key.Key, key.Connection, lost: true));
            }
            // Over presses are kept only to pass over their late downs and keep-alives.
            foreach (var key in this.slots.Where(s => !s.Value.Down && now - s.Value.Heard > PressRules.LostHold).Select(s => s.Key).ToList())
                this.slots.Remove(key);
            if (this.slots.Values.Any(s => s.Down))
                return;
            this.timer?.Dispose();
            this.timer = null;
        }
    }

    public void Dispose()
    {
        lock (this.slots)
        {
            this.timer?.Dispose();
            this.timer = null;
        }
    }

    /// <summary>
    /// Starts a call to the deck while the lock is held, so the deck is asked in the order decided here (it takes each
    /// on the main thread, in the order asked); what it answers is awaited outside.
    /// </summary>
    Task<PressResult> Start(Func<Task<PressResult>> call)
    {
        try
        {
            return call();
        }
        catch (Exception ex)
        {
            this.logger.LogWarning(ex, "A phone's held key couldn't reach the deck");
            return Task.FromResult(new PressResult(PressStatus.Failed));
        }
    }

    Task Send(Func<Task> call)
    {
        try
        {
            var task = call();
            task.ContinueWith(t => this.logger.LogWarning(t.Exception, "A phone's held key failed"), TaskContinuationOptions.OnlyOnFaulted);
            return task;
        }
        catch (Exception ex)
        {
            this.logger.LogWarning(ex, "A phone's held key couldn't reach the deck");
            return Task.CompletedTask;
        }
    }

    /// <summary>One key one phone has: the number of its last press, and whether that press is down.</summary>
    sealed class Slot(int press)
    {
        public int Press => press;
        public bool Down;
        public DateTimeOffset Heard;
        /// <summary>What the press's down came to, for its up's answer.</summary>
        public Task<PressResult> Result = Task.FromResult(PressResult.Ok);
    }
}
