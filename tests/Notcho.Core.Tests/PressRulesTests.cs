using Notcho.Deck;
using Notcho.Services;
using Notcho.Services.Deck;

namespace Notcho.Core.Tests;

/// <summary>
/// Held presses: how a trigger's downs and ups reach an action for each <see cref="DeckPressStyle"/> (Draw's pointer keys'
/// rules among them, moved here from Draw), and <see cref="DeckPress"/> doing what they say to a fake action's hold.
/// </summary>
public sealed class PressRulesTests
{
    static readonly DateTimeOffset T0 = new(2026, 12, 11, 9, 0, 0, TimeSpan.Zero);

    static DateTimeOffset At(double ms) => T0.AddMilliseconds(ms);

    static readonly PressHow Tap = new(DeckPressStyle.Tap);
    static readonly PressHow TapOnUp = new(DeckPressStyle.TapOnUp);
    static readonly PressHow Held = new(DeckPressStyle.Held);
    static readonly PressHow Hold = new(DeckPressStyle.Hold);

    // ---------------------------------------------------------------------------------------------
    // The rules
    // ---------------------------------------------------------------------------------------------

    [Fact]
    public void ATap_RunsOnTheWayDown_AndARepeatedDownIsNothing()
    {
        var rules = new PressRules();
        Assert.Equal([PressStep.Run], rules.Down(Tap, false, false, At(0)));
        Assert.Empty(rules.Down(Tap, false, false, At(30)));
        Assert.Empty(rules.Up(Tap, false, false, At(80)));
        Assert.Equal([PressStep.Run], rules.Down(Tap, false, false, At(200)));
    }

    [Fact]
    public void TapOnUp_PlaysOnTheWayUp_UnlessAnotherKeyWasPressedBetween()
    {
        var rules = new PressRules();
        Assert.Empty(rules.Down(TapOnUp, false, false, At(0)));
        Assert.Equal([PressStep.Run], rules.Up(TapOnUp, false, false, At(5000)));

        // A modifier used in a shortcut plays nothing.
        rules.Down(TapOnUp, false, false, At(6000));
        Assert.Empty(rules.OtherKey(TapOnUp));
        Assert.Empty(rules.Up(TapOnUp, false, false, At(6100)));
    }

    [Fact]
    public void Held_HoldsFromDownToUp_HoweverShort_AndAnotherKeyDoesNothing()
    {
        var rules = new PressRules();
        Assert.Equal([PressStep.Begin], rules.Down(Held, false, false, At(0)));
        Assert.Empty(rules.OtherKey(Held));
        Assert.Equal([PressStep.End], rules.Up(Held, true, false, At(40)));
        Assert.False(rules.IsHolding);
    }

    [Fact]
    public void Hold_HeldLong_IsLetGo_AndATapIsCalledOffThenRun()
    {
        var rules = new PressRules();
        Assert.Equal([PressStep.Begin], rules.Down(Hold, false, false, At(0)));
        Assert.True(rules.IsHolding);
        Assert.Equal([PressStep.End], rules.Up(Hold, true, false, At(1200)));

        rules.Down(Hold, false, false, At(2000));
        Assert.Equal([PressStep.CallOff, PressStep.Run], rules.Up(Hold, true, false, At(2000) + PressRules.TapTime - TimeSpan.FromMilliseconds(1)));

        // Exactly the tap's time is a hold, as Dictation's key always had it.
        rules.Down(Hold, false, false, At(3000));
        Assert.Equal([PressStep.End], rules.Up(Hold, true, false, At(3000) + PressRules.TapTime));
    }

    [Fact]
    public void Hold_AnotherKeyCallsItOff_AndItsUpIsNothing()
    {
        var rules = new PressRules();
        rules.Down(Hold, false, false, At(0));
        Assert.Equal([PressStep.CallOff], rules.OtherKey(Hold));
        Assert.Empty(rules.OtherKey(Hold));
        Assert.Empty(rules.Up(Hold, false, false, At(900)));
    }

    [Fact]
    public void Hold_PressedWhileGoingFromATap_EndsItOnTheWayUp()
    {
        var rules = new PressRules();
        // Hands free: the press neither holds nor is called off by another key; its up runs the action's tap, which ends it.
        Assert.Empty(rules.Down(Hold, true, false, At(0)));
        Assert.Empty(rules.OtherKey(Hold));
        Assert.Equal([PressStep.Run], rules.Up(Hold, true, false, At(2000)));
    }

    [Fact]
    public void CallingOff_CallsOffAHoldBegun_AndForgetsThePress()
    {
        var rules = new PressRules();
        rules.Down(Hold, false, false, At(0));
        Assert.Equal([PressStep.CallOff], rules.CallOff());
        Assert.Empty(rules.Up(Hold, false, false, At(100)));
        Assert.Empty(rules.CallOff());

        rules.Down(TapOnUp, false, false, At(200));
        Assert.Empty(rules.CallOff());
        Assert.Empty(rules.Up(TapOnUp, false, false, At(250)));
    }

    [Fact]
    public void AHeldPointerKey_ShowsWhileHeld_ATapPinsTheMagnifier_AndTheNextPressPicksItUp()
    {
        var pins = new PressHow(DeckPressStyle.HoldTapPins);
        var rules = new PressRules();

        Assert.Equal([PressStep.Begin], rules.Down(pins, active: false, pinned: false, At(0)));
        Assert.Equal([PressStep.End], rules.Up(pins, active: true, pinned: false, At(2000)));

        Assert.Equal([PressStep.Begin], rules.Down(pins, active: false, pinned: false, At(3000)));
        Assert.Equal([PressStep.Pin], rules.Up(pins, active: true, pinned: false, At(3150)));

        // Held again, it follows the pointer, and goes when let go, however briefly.
        Assert.Equal([PressStep.Unpin], rules.Down(pins, active: true, pinned: true, At(5000)));
        Assert.Equal([PressStep.End], rules.Up(pins, active: true, pinned: false, At(5100)));

        // A tool that doesn't pin just goes after a tap.
        var plain = new PressHow(DeckPressStyle.HoldOrToggle);
        rules.Down(plain, active: false, pinned: false, At(6000));
        Assert.Equal([PressStep.End], rules.Up(plain, active: true, pinned: false, At(6100)));
    }

    [Fact]
    public void AToggledPointerKey_ShowsOnOnePress_HidesOnTheNext_AndALongPressPinsOrUnpinsTheMagnifier()
    {
        var pins = new PressHow(DeckPressStyle.HoldTapPins, Toggles: true);
        var rules = new PressRules();

        Assert.Equal([PressStep.Begin], rules.Down(pins, active: false, pinned: false, At(0)));
        Assert.Empty(rules.Up(pins, active: true, pinned: false, At(2000)));

        Assert.Empty(rules.Down(pins, active: true, pinned: false, At(3000)));
        Assert.Equal([PressStep.Pin], rules.Up(pins, active: true, pinned: false, At(3600)));

        rules.Down(pins, active: true, pinned: true, At(4000));
        Assert.Equal([PressStep.Unpin], rules.Up(pins, active: true, pinned: true, At(4500)));

        rules.Down(pins, active: true, pinned: true, At(5000));
        Assert.Equal([PressStep.End], rules.Up(pins, active: true, pinned: true, At(5100)));

        // A spotlight held long just goes: it doesn't pin.
        var plain = new PressHow(DeckPressStyle.HoldOrToggle, Toggles: true);
        rules.Down(plain, active: true, pinned: false, At(6000));
        Assert.Equal([PressStep.End], rules.Up(plain, active: true, pinned: false, At(7000)));
    }

    [Fact]
    public void APointerKey_StoppedMeanwhile_HasNothingToTakeAway()
    {
        var plain = new PressHow(DeckPressStyle.HoldOrToggle);
        var rules = new PressRules();
        rules.Down(plain, active: false, pinned: false, At(0));
        // Esc or a right click stopped it while the key was held.
        Assert.Empty(rules.Up(plain, active: false, pinned: false, At(900)));
    }

    [Fact]
    public void PushToTalk_KeepsTheTapItAlwaysHad()
        => Assert.Equal(PushToTalkGesture.TapLength, PressRules.TapTime);

    // ---------------------------------------------------------------------------------------------
    // A trigger pressing an action
    // ---------------------------------------------------------------------------------------------

    [Fact]
    public async Task AHold_IsLetGoOnTheWayUp_WithItsTokenNotCancelled()
    {
        var clock = new ManualClock(T0);
        var action = new FakeAction(DeckPressStyle.Hold);
        var press = new DeckPress(action.Action, Key, clock);

        await press.DownAsync();
        Assert.True(press.IsHolding);
        clock.Advance(TimeSpan.FromSeconds(1));
        await press.UpAsync();

        Assert.False(press.IsHolding);
        Assert.Equal(["hold", "let go"], action.Log);
    }

    [Fact]
    public async Task ATapOfAHold_CallsTheHoldOff_ThenRuns()
    {
        var clock = new ManualClock(T0);
        var action = new FakeAction(DeckPressStyle.Hold);
        var press = new DeckPress(action.Action, Key, clock);

        await press.DownAsync();
        clock.Advance(TimeSpan.FromMilliseconds(100));
        await press.UpAsync();

        Assert.Equal(["hold", "called off", "run"], action.Log);
    }

    [Fact]
    public async Task AnUpWhileTheHoldIsStillStarting_WaitsForIt_SoNoHoldIsLeftGoing()
    {
        var clock = new ManualClock(T0);
        var starting = new TaskCompletionSource();
        var action = new FakeAction(DeckPressStyle.Held, starting.Task);
        var press = new DeckPress(action.Action, Key, clock);

        var down = press.DownAsync();
        var up = press.UpAsync();
        Assert.False(up.IsCompleted);
        Assert.Equal(["hold"], action.Log);

        starting.SetResult();
        await down;
        await up;
        Assert.Equal(["hold", "let go"], action.Log);
        Assert.False(press.IsHolding);
    }

    [Fact]
    public async Task AToggledHold_StaysAcrossPresses_AndCallingOffEndsIt()
    {
        var clock = new ManualClock(T0);
        var action = new FakeAction(DeckPressStyle.HoldOrToggle) { Toggles = true };
        var press = new DeckPress(action.Action, Key, clock);

        await press.DownAsync();
        await press.UpAsync();
        Assert.True(press.IsHolding);

        // Esc: the press was over, but what it left going is called off.
        await press.CallOffAsync();
        Assert.False(press.IsHolding);
        Assert.Equal(["hold", "called off"], action.Log);
    }

    [Fact]
    public async Task EndingWhatSomethingElseStarted_RunsTheActionsOwnToggle()
    {
        var clock = new ManualClock(T0);
        var action = new FakeAction(DeckPressStyle.HoldOrToggle) { Toggles = true, IsActive = true };
        var press = new DeckPress(action.Action, Key, clock);

        // On from the tab's button: the key's next press takes it away.
        await press.DownAsync();
        await press.UpAsync();
        Assert.Equal(["run"], action.Log);
    }

    [Fact]
    public async Task ABeginWithAHoldLeftGoing_LetsTheOldOneGoFirst()
    {
        var clock = new ManualClock(T0);
        var action = new FakeAction(DeckPressStyle.HoldOrToggle) { Toggles = true };
        var press = new DeckPress(action.Action, Key, clock);

        await press.DownAsync();
        await press.UpAsync();
        // Stopped by something else (a right click): the next press shows it again.
        action.IsActive = false;
        await press.DownAsync();

        Assert.Equal(["hold", "let go", "hold"], action.Log);
        Assert.True(press.IsHolding);
    }

    [Fact]
    public async Task PinsAndUnpins_GoToThePin()
    {
        var clock = new ManualClock(T0);
        var action = new FakeAction(DeckPressStyle.HoldTapPins);
        var press = new DeckPress(action.Action, Key, clock);

        await press.DownAsync();
        clock.Advance(TimeSpan.FromMilliseconds(100));
        await press.UpAsync();
        Assert.Equal(["hold", "pin"], action.Log);

        action.IsPinned = true;
        clock.Advance(TimeSpan.FromSeconds(2));
        await press.DownAsync();
        action.IsPinned = false;
        clock.Advance(TimeSpan.FromMilliseconds(50));
        await press.UpAsync();
        Assert.Equal(["hold", "pin", "unpin", "let go"], action.Log);
    }

    [Fact]
    public async Task AnActionWithoutAHold_IsRunWhereAHoldWouldBegin()
    {
        var action = new FakeAction(DeckPressStyle.Held, hold: false);
        var press = new DeckPress(action.Action, Key, new ManualClock(T0));
        await press.DownAsync();
        await press.UpAsync();
        Assert.Equal(["run"], action.Log);
        Assert.False(action.Action.IsHeld);
    }

    [Fact]
    public async Task AFailingAction_IsLogged_AndTheNextPressStillReachesIt()
    {
        var calls = 0;
        var action = new DeckAction
        {
            Id = "test.fail", Name = "", Group = "", Look = DeckKit.Look("play"),
            Run = (_, _) => ++calls == 1 ? throw new InvalidOperationException("no") : Task.CompletedTask
        };
        var press = new DeckPress(action, Key, new ManualClock(T0));
        await press.DownAsync();
        await press.UpAsync();
        await press.DownAsync();
        Assert.Equal(2, calls);
    }

    static readonly DeckKey Key = new() { Id = "k", ActionId = "test.held" };

    /// <summary>An action that writes down what reaches it.</summary>
    sealed class FakeAction
    {
        public List<string> Log { get; } = [];
        public bool IsActive { get; set; }
        public bool IsPinned { get; set; }
        public bool Toggles { get; init; }
        public DeckAction Action { get; }

        public FakeAction(DeckPressStyle style, Task? starting = null, bool hold = true) => this.Action = new DeckAction
        {
            Id = "test.held", Name = "", Group = "", Look = DeckKit.Look("play"),
            PressStyle = _ => style,
            Toggles = _ => this.Toggles,
            Run = (_, _) =>
            {
                this.Log.Add("run");
                return Task.CompletedTask;
            },
            Hold = hold ? (_, ct) => this.HoldAsync(ct, starting) : null,
            Pin = (_, pinned) =>
            {
                this.Log.Add(pinned ? "pin" : "unpin");
                return Task.CompletedTask;
            },
            State = _ => new DeckActionState(this.IsActive) { IsPinned = this.IsPinned }
        };

        async Task<IAsyncDisposable> HoldAsync(CancellationToken ct, Task? starting)
        {
            this.Log.Add("hold");
            if (starting != null)
                await starting;
            this.IsActive = true;
            return new DeckHold(() =>
            {
                this.Log.Add(ct.IsCancellationRequested ? "called off" : "let go");
                this.IsActive = false;
                return ValueTask.CompletedTask;
            });
        }
    }

    /// <summary>A clock moved by hand.</summary>
    sealed class ManualClock(DateTimeOffset now) : TimeProvider
    {
        DateTimeOffset now = now;

        public override DateTimeOffset GetUtcNow() => this.now;

        public void Advance(TimeSpan by) => this.now += by;
    }
}
