using Microsoft.Extensions.Logging;
using Shiny;
using Notcho.Platform;

namespace Notcho.Services;

/// <summary>What asking to hold Focus did.</summary>
public enum FocusHold
{
    /// <summary>This head can't set Focus: nothing was done.</summary>
    Unsupported,

    /// <summary>Notcho turned Focus on for this holder.</summary>
    TurnedOn,

    /// <summary>Another feature of Notcho already has Focus on: this holder shares it, and the last to let go turns it off.</summary>
    Joined,

    /// <summary>Focus was already on, the person's own: it's left alone now and never turned off by Notcho.</summary>
    LeftAlone,

    /// <summary>The system wouldn't turn it on: <see cref="FocusHoldResult.Problem"/> says why.</summary>
    Failed
}

/// <summary>What asking to hold Focus did, and the system's reason when it failed.</summary>
public sealed record FocusHoldResult(FocusHold Outcome, string? Problem = null)
{
    /// <summary>
    /// Focus is on because of Notcho, this holder among others: the holder keeps a record of it, so a Notcho that quits
    /// before letting go puts it back at the next start (<see cref="FocusModeService.PutBackLeftoverAsync"/>).
    /// </summary>
    public bool Ours => this.Outcome is FocusHold.TurnedOn or FocusHold.Joined;
}

/// <summary>
/// Who holds Focus on, and whether Notcho turned it on: the bookkeeping behind <see cref="FocusModeService"/>, kept apart
/// from the system so it can be tested. Several features may want Focus at once (a talk, a work phase of the Timer, a
/// meeting): the first turns it on, the last to let go turns it off, and a Focus the person had on is never Notcho's.
/// </summary>
public sealed class FocusHolds
{
    readonly HashSet<string> holders = new(StringComparer.Ordinal);

    /// <summary>Notcho turned Focus on (or is turning it on) and nobody has turned it off since.</summary>
    public bool NotchoTurnedOn { get; private set; }

    /// <summary>The features that want Focus on now, by owner name.</summary>
    public IReadOnlyCollection<string> Holders => this.holders;

    public bool IsHeldBy(string owner) => this.holders.Contains(owner);

    /// <summary>
    /// An owner wants Focus on. <paramref name="before"/> is whether it's on now, null where the system can't say. Turned
    /// on (<see cref="FocusHold.TurnedOn"/>) unless Notcho has it on already or the person does; the caller then sets it,
    /// and calls <see cref="Failed"/> when the system wouldn't.
    /// </summary>
    public FocusHold Hold(string owner, bool? before)
    {
        this.holders.Add(owner);
        if (this.NotchoTurnedOn)
            return FocusHold.Joined;
        if (!TurnOn(before))
            return FocusHold.LeftAlone;
        // Counted as Notcho's before the system is asked: letting go while the shortcut still runs must still turn it off.
        this.NotchoTurnedOn = true;
        return FocusHold.TurnedOn;
    }

    /// <summary>Turning Focus on for <paramref name="owner"/> failed: it holds nothing, and Focus isn't Notcho's.</summary>
    public void Failed(string owner)
    {
        this.holders.Remove(owner);
        this.NotchoTurnedOn = false;
    }

    /// <summary>
    /// An owner lets go. True when Focus should go off now: it was the last holder and Notcho turned Focus on. Whether the
    /// system says it's off already is the caller's to ask (<see cref="TurnOff"/>).
    /// </summary>
    public bool Release(string owner)
    {
        if (!this.holders.Remove(owner))
            return false;
        if (this.holders.Count > 0 || !this.NotchoTurnedOn)
            return false;
        this.NotchoTurnedOn = false;
        return true;
    }

    /// <summary>
    /// An owner's record says Notcho turned Focus on for it and never turned it off (it quit first, or is quitting now).
    /// True when Focus should go off: nobody else holds it. Anybody who does inherits it, and turns it off when done.
    /// </summary>
    public bool PutBack(string owner)
    {
        this.holders.Remove(owner);
        if (this.holders.Count > 0)
        {
            this.NotchoTurnedOn = true;
            return false;
        }
        this.NotchoTurnedOn = false;
        return true;
    }

    /// <summary>Focus is turned on unless it's known to be on already (macOS can't say, so it's turned on regardless).</summary>
    public static bool TurnOn(bool? before) => before != true;

    /// <summary>Focus Notcho turned on is turned off again, unless it's known to be off already.</summary>
    public static bool TurnOff(bool? now) => now != false;
}

/// <summary>
/// Focus (Do Not Disturb) for every feature that turns it on: presentation mode, the Timer's work phases, and whatever
/// comes next. Each holds it by its own owner name ("Presentation", "Timer"), and Focus goes off when the last lets go,
/// and only if Notcho turned it on. Calls are taken one at a time, since a shortcut turning Focus on can take seconds
/// and letting go mid-way must wait for it. A holder keeps its own record of <see cref="FocusHoldResult.Ours"/> in its
/// settings, written before it asks, so a Notcho that quits holding Focus turns it off at the next start.
/// </summary>
/// <remarks>
/// macOS can't say whether a Focus is on, so there a Focus the person had on before is turned on again and then off at
/// the end; GNOME can, and a Do Not Disturb the person had on is never touched.
/// </remarks>
[Singleton]
public sealed class FocusModeService
{
    readonly IFocusMode? mode;
    readonly ILogger<FocusModeService> logger;
    readonly FocusHolds holds = new();
    readonly SemaphoreSlim gate = new(1, 1);

    public FocusModeService(IEnumerable<IFocusMode> modes, ILogger<FocusModeService> logger)
    {
        this.mode = modes.FirstOrDefault();
        this.logger = logger;
    }

    /// <summary>What silencing notifications is called here; <see cref="DesktopFocus.None"/> where it can't be set.</summary>
    public DesktopFocus Kind => this.mode?.Kind ?? DesktopFocus.None;

    /// <summary>This head can turn Focus on and off.</summary>
    public bool IsSupported => this.Kind != DesktopFocus.None;

    /// <summary>The shortcuts Focus needs that aren't made yet (macOS); empty when it's ready, or can't be set at all.</summary>
    public IReadOnlyList<string> ShortcutsMissing => this.IsSupported ? this.mode!.ShortcutsMissing : [];

    /// <summary>Opens Shortcuts on a new shortcut with this name.</summary>
    public void MakeShortcut(string name) => this.mode?.MakeShortcut(name);

    /// <summary>Notcho has Focus on now, for one feature or several.</summary>
    public bool IsOnByNotcho => this.holds.NotchoTurnedOn;

    public bool IsHeldBy(string owner) => this.holds.IsHeldBy(owner);

    /// <summary>Whether Focus is on; null where the system doesn't say, or reading it failed.</summary>
    public bool? Read()
    {
        try
        {
            return this.mode?.IsOn;
        }
        catch (Exception ex)
        {
            this.logger.LogWarning(ex, "Couldn't read Focus");
            return null;
        }
    }

    /// <summary>
    /// <paramref name="owner"/> wants Focus on, until <see cref="ReleaseAsync"/>. Turns it on unless Notcho has it on
    /// already or the person does. The system is asked off the main thread; a failure comes back as a sentence to show.
    /// </summary>
    public async Task<FocusHoldResult> HoldAsync(string owner)
    {
        if (!this.IsSupported)
            return new FocusHoldResult(FocusHold.Unsupported);
        await this.gate.WaitAsync();
        try
        {
            var before = this.holds.NotchoTurnedOn ? null : await Task.Run(this.Read);
            var outcome = this.holds.Hold(owner, before);
            if (outcome != FocusHold.TurnedOn)
                return new FocusHoldResult(outcome);
            try
            {
                await Task.Run(() => this.mode!.Set(true));
                return new FocusHoldResult(FocusHold.TurnedOn);
            }
            catch (Exception ex)
            {
                this.holds.Failed(owner);
                this.logger.LogWarning(ex, "Couldn't turn on Focus for {Owner}", owner);
                return new FocusHoldResult(FocusHold.Failed, ex.Message);
            }
        }
        finally
        {
            this.gate.Release();
        }
    }

    /// <summary>
    /// <paramref name="owner"/> is done with Focus. The last holder turns it off, if Notcho turned it on and the system
    /// doesn't say it's off already. Waits for a turn on still running. Nothing happens for an owner that holds nothing.
    /// </summary>
    public async Task ReleaseAsync(string owner)
    {
        await this.gate.WaitAsync();
        try
        {
            if (this.holds.Release(owner))
                await this.TurnOffAsync();
        }
        finally
        {
            this.gate.Release();
        }
    }

    /// <summary>
    /// An owner's record from a Notcho that quit holding Focus: turned off now, unless another feature holds it in this
    /// run (which then turns it off when done). For a chip's start.
    /// </summary>
    public async Task PutBackLeftoverAsync(string owner)
    {
        if (!this.IsSupported)
            return;
        await this.gate.WaitAsync();
        try
        {
            if (this.holds.PutBack(owner))
                await this.TurnOffAsync();
        }
        finally
        {
            this.gate.Release();
        }
    }

    /// <summary>
    /// At quit, on the calling thread and without waiting for a turn on that may still run: <paramref name="owner"/>'s
    /// record says it holds Focus Notcho turned on, so it goes off unless another feature still holds it.
    /// </summary>
    public void PutBackNow(string owner)
    {
        if (!this.IsSupported || !this.holds.PutBack(owner))
            return;
        if (FocusHolds.TurnOff(this.Read()))
            this.TrySetOff();
    }

    async Task TurnOffAsync()
    {
        var now = await Task.Run(this.Read);
        if (FocusHolds.TurnOff(now))
            await Task.Run(this.TrySetOff);
    }

    void TrySetOff()
    {
        try
        {
            this.mode?.Set(false);
        }
        catch (Exception ex)
        {
            this.logger.LogWarning(ex, "Couldn't turn off Focus");
        }
    }
}
