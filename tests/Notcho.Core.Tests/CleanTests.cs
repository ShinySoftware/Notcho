using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging.Abstractions;
using Notcho.Chips;
using Notcho.Platform;
using Notcho.Services;

namespace Notcho.Core.Tests;

/// <summary>
/// Cleaning the computer: the countdown, the hold of Esc that finishes early, what each mode blocks, the hard maximum,
/// and the service between the tab, the deck and the head's blocker (driven through a fake of it on a fake clock, as the
/// heads' taps and hooks can't run in a test). Above all, that nothing ever leaves the keyboard blocked.
/// </summary>
public sealed class CleanTests
{
    static readonly DateTimeOffset Nine = new(2026, 12, 12, 9, 0, 0, TimeSpan.Zero);

    // ---------------------------------------------------------------------------------------------
    // The session's arithmetic
    // ---------------------------------------------------------------------------------------------

    [Fact]
    public void Remaining_CountsDown_AndShowsWholeSecondsRoundedUp()
    {
        var session = new CleanSession(CleanMode.Screen, TimeSpan.FromMinutes(1), Nine);

        Assert.Equal(TimeSpan.FromMinutes(1), session.Shown(Nine));
        Assert.Equal(TimeSpan.FromSeconds(60), session.Shown(Nine.AddMilliseconds(400)));
        Assert.Equal(TimeSpan.FromSeconds(59), session.Shown(Nine.AddSeconds(1)));
        Assert.Equal(TimeSpan.FromSeconds(1), session.Shown(Nine.AddSeconds(59.5)));
        Assert.Equal(TimeSpan.Zero, session.Remaining(Nine.AddMinutes(3)));
    }

    [Fact]
    public void Remaining_IsNeverMoreThanTheWhole_WhenTheClockIsSetBack()
        => Assert.Equal(TimeSpan.FromMinutes(1), new CleanSession(CleanMode.Keyboard, TimeSpan.FromMinutes(1), Nine).Remaining(Nine.AddHours(-2)));

    [Fact]
    public void Over_WhenTheTimeRunsOut()
    {
        var session = new CleanSession(CleanMode.Keyboard, TimeSpan.FromSeconds(30), Nine);

        Assert.Null(session.Over(Nine.AddSeconds(29.9)));
        Assert.Equal(CleanEnd.TimeUp, session.Over(Nine.AddSeconds(30)));
    }

    [Theory]
    [InlineData(0, 60)]
    [InlineData(-5, 60)]
    [InlineData(3, 10)]
    [InlineData(30, 30)]
    [InlineData(300, 300)]
    [InlineData(3600, 300)]
    public void Clamp_KeepsALengthWithinTheHardMaximum(double seconds, double expected)
        => Assert.Equal(TimeSpan.FromSeconds(expected), CleanSession.Clamp(TimeSpan.FromSeconds(seconds)));

    [Fact]
    public void Limit_IsTheLengthAndTheBackstop_NeverPastTheMaximum()
    {
        var session = new CleanSession(CleanMode.Everything, TimeSpan.FromHours(4), Nine);

        Assert.Equal(CleanSession.Maximum, session.Duration);
        Assert.Equal(CleanSession.Maximum + CleanSession.Backstop, session.Limit);
    }

    [Fact]
    public void EveryLengthOffered_IsWithinTheMaximum_AndTheDefaultIsOne()
    {
        Assert.All(CleanSession.Durations, d => Assert.Equal(d, CleanSession.Clamp(d)));
        Assert.Contains(CleanSession.DefaultDuration, CleanSession.Durations);
        Assert.Equal(TimeSpan.FromMinutes(1), CleanSession.DefaultDuration);
    }

    // ---------------------------------------------------------------------------------------------
    // Holding Esc
    // ---------------------------------------------------------------------------------------------

    [Fact]
    public void HoldingEscape_FillsOverThreeSeconds_ThenFinishes()
    {
        var session = new CleanSession(CleanMode.Screen, TimeSpan.FromMinutes(1), Nine);
        session.Press(CleanKey.EscapeDown, Nine.AddSeconds(10));

        Assert.Equal(0.5, session.Hold(Nine.AddSeconds(11.5)), 6);
        Assert.Null(session.Over(Nine.AddSeconds(12.9)));
        Assert.Equal(CleanEnd.Escape, session.Over(Nine.AddSeconds(13)));
    }

    [Fact]
    public void RepeatsOfEscape_DontStartTheHoldAgain()
    {
        var session = new CleanSession(CleanMode.Screen, TimeSpan.FromMinutes(1), Nine);
        session.Press(CleanKey.EscapeDown, Nine);
        session.Press(CleanKey.EscapeDown, Nine.AddSeconds(2));

        Assert.Equal(CleanEnd.Escape, session.Over(Nine.AddSeconds(3)));
    }

    [Fact]
    public void LettingGoOfEscape_StartsTheHoldAgain()
    {
        var session = new CleanSession(CleanMode.Screen, TimeSpan.FromMinutes(1), Nine);
        session.Press(CleanKey.EscapeDown, Nine);
        session.Press(CleanKey.EscapeUp, Nine.AddSeconds(2));

        Assert.Equal(0, session.Hold(Nine.AddSeconds(2.5)));
        session.Press(CleanKey.EscapeDown, Nine.AddSeconds(4));
        Assert.Null(session.Over(Nine.AddSeconds(6)));
        Assert.Equal(CleanEnd.Escape, session.Over(Nine.AddSeconds(7)));
    }

    [Fact]
    public void AnotherKeyWhileEscapeIsHeld_SpoilsTheHold_UntilEscapeIsLetGo()
    {
        var session = new CleanSession(CleanMode.Screen, TimeSpan.FromMinutes(1), Nine);
        session.Press(CleanKey.EscapeDown, Nine);
        session.Press(CleanKey.Other, Nine.AddSeconds(1));
        // Esc's own repeats carry on, but a palm on the keyboard never finishes it.
        session.Press(CleanKey.EscapeDown, Nine.AddSeconds(1.5));

        Assert.Equal(0, session.Hold(Nine.AddSeconds(10)));
        Assert.Null(session.Over(Nine.AddSeconds(10)));

        session.Press(CleanKey.EscapeUp, Nine.AddSeconds(11));
        session.Press(CleanKey.EscapeDown, Nine.AddSeconds(12));
        Assert.Equal(CleanEnd.Escape, session.Over(Nine.AddSeconds(15)));
    }

    [Fact]
    public void OtherKeysAlone_DoNothing()
    {
        var session = new CleanSession(CleanMode.Keyboard, TimeSpan.FromMinutes(1), Nine);
        session.Press(CleanKey.Other, Nine);
        session.Press(CleanKey.EscapeDown, Nine.AddSeconds(1));

        Assert.Equal(CleanEnd.Escape, session.Over(Nine.AddSeconds(4)));
    }

    // ---------------------------------------------------------------------------------------------
    // The modes
    // ---------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(CleanMode.Keyboard, false, false, true)]
    [InlineData(CleanMode.Screen, true, false, false)]
    [InlineData(CleanMode.Everything, true, true, false)]
    public void EachModeBlocksWhatItSays(CleanMode mode, bool blacksOut, bool blocksPointer, bool finishButton)
    {
        Assert.Equal(blacksOut, mode.BlacksOut());
        Assert.Equal(blocksPointer, mode.BlocksPointer());
        Assert.Equal(finishButton, mode.HasFinishButton());
    }

    [Fact]
    public void TheTabOffersEveryMode_InOrder()
        => Assert.Equal([CleanMode.Keyboard, CleanMode.Screen, CleanMode.Everything], CleanModes.All);

    // ---------------------------------------------------------------------------------------------
    // The service
    // ---------------------------------------------------------------------------------------------

    [Fact]
    public void Start_BlocksInTheMode_WithTheHeadsOwnLimit()
    {
        var (clean, blocker, _) = Make();

        Assert.True(clean.Start(CleanMode.Screen));

        Assert.True(clean.IsRunning);
        Assert.Equal(CleanMode.Screen, blocker.Mode);
        Assert.Equal(TimeSpan.FromMinutes(1) + CleanSession.Backstop, blocker.Limit);
        Assert.Equal("1:00", blocker.Face!.Time);
    }

    [Fact]
    public void TheCountdownIsShown_ThenTheCleanEndsWhenTimeRunsOut()
    {
        var (clean, blocker, clock) = Make();
        clean.Start(CleanMode.Keyboard);

        clock.Advance(TimeSpan.FromSeconds(20));
        Assert.Equal("0:40", blocker.Face!.Time);
        Assert.True(blocker.Blocking);

        clock.Advance(TimeSpan.FromSeconds(41));
        Assert.False(clean.IsRunning);
        Assert.False(blocker.Blocking);
        Assert.Equal(CleanEnd.TimeUp, clean.LastEnd);
    }

    [Fact]
    public void HoldingEscape_ShowsTheFill_ThenEndsTheClean()
    {
        var (clean, blocker, clock) = Make();
        clean.Start(CleanMode.Everything);

        blocker.Press(CleanKey.EscapeDown);
        clock.Advance(TimeSpan.FromSeconds(1.5));
        Assert.Equal(0.5, blocker.Face!.Hold, 2);

        clock.Advance(TimeSpan.FromSeconds(1.6));
        Assert.False(clean.IsRunning);
        Assert.False(blocker.Blocking);
        Assert.Equal(CleanEnd.Escape, clean.LastEnd);
    }

    [Fact]
    public void TheIndicatorsFinish_EndsTheClean()
    {
        var (clean, blocker, _) = Make();
        clean.Start(CleanMode.Keyboard);

        blocker.PressFinish();

        Assert.False(clean.IsRunning);
        Assert.False(blocker.Blocking);
        Assert.Equal(CleanEnd.Finish, clean.LastEnd);
    }

    [Fact]
    public void TheHeadStoppingByItself_EndsTheClean()
    {
        var (clean, blocker, _) = Make();
        clean.Start(CleanMode.Screen);

        blocker.EndByItself();

        Assert.False(clean.IsRunning);
        Assert.Equal(CleanEnd.System, clean.LastEnd);
    }

    [Fact]
    public void AHeadThatWontStart_LeavesNothingBlocked()
    {
        var (clean, blocker, _) = Make();
        blocker.Refuses = true;

        Assert.False(clean.Start(CleanMode.Everything));

        Assert.False(clean.IsRunning);
        Assert.True(clean.StartFailed);
        Assert.False(blocker.Blocking);
        Assert.True(blocker.Stops > 0);
    }

    [Fact]
    public void AHeadThatThrowsStarting_LeavesNothingBlocked()
    {
        var (clean, blocker, _) = Make();
        blocker.Throws = true;

        Assert.False(clean.Start(CleanMode.Screen));

        Assert.False(clean.IsRunning);
        Assert.False(blocker.Blocking);
        Assert.True(blocker.Stops > 0);
    }

    [Fact]
    public void AnOverlayThatCantBeDrawn_EndsTheClean()
    {
        var (clean, blocker, clock) = Make();
        clean.Start(CleanMode.Screen);
        blocker.ThrowsShowing = true;

        clock.Advance(TimeSpan.FromSeconds(1));

        Assert.False(clean.IsRunning);
        Assert.False(blocker.Blocking);
    }

    [Fact]
    public void WithoutAccessibility_NothingStarts()
    {
        var (clean, blocker, _) = Make();
        blocker.Trusted = false;

        Assert.False(clean.Start(CleanMode.Keyboard));
        Assert.Null(blocker.Mode);
    }

    [Fact]
    public void OneCleanAtATime()
    {
        var (clean, blocker, _) = Make();
        clean.Start(CleanMode.Keyboard);

        Assert.False(clean.Start(CleanMode.Everything));
        Assert.Equal(CleanMode.Keyboard, blocker.Mode);
    }

    [Fact]
    public async Task QuittingNotcho_StopsTheClean()
    {
        var (clean, blocker, _) = Make();
        clean.Start(CleanMode.Everything);

        await clean.StopAsync(CancellationToken.None);

        Assert.False(clean.IsRunning);
        Assert.False(blocker.Blocking);
    }

    [Fact]
    public void TheLengthIsSettings_KeptWithinTheMaximum()
    {
        var stored = new DrawTests.MemorySettings();
        var (clean, blocker, _) = Make(stored);
        Assert.Equal(TimeSpan.FromMinutes(1), clean.Duration);

        clean.Duration = TimeSpan.FromMinutes(2);
        Assert.Equal(120, stored.Get(nameof(CleanSettings.CleanSeconds))!.GetValue<double>());

        stored.Set(nameof(CleanSettings.CleanSeconds), JsonValue.Create(86400.0));
        clean.Start(CleanMode.Screen);
        Assert.Equal(CleanSession.Maximum + CleanSession.Backstop, blocker.Limit);
    }

    [Fact]
    public void AHeadWithoutABlocker_HasNoClean()
    {
        var settings = new CleanSettings();
        settings.Bind(new DrawTests.MemorySettings());
        var clean = new CleanService([], settings, new Inline(), new Clock(), NullLogger<CleanService>.Instance, new CleanServiceLocalized(Strings.For<CleanService>()));

        Assert.False(clean.IsSupported);
        Assert.False(clean.Start(CleanMode.Keyboard));
    }

    // ---------------------------------------------------------------------------------------------
    // The deck
    // ---------------------------------------------------------------------------------------------

    [Fact]
    public async Task ADeckKey_StartsItsMode_AndAnyFinishesIt()
    {
        var (clean, blocker, _) = Make();
        var deck = new CleanDeckActions(clean, new Inline(), new CleanChipLocalized(Strings.For<CleanChip>()));
        var actions = deck.Actions.ToDictionary(a => a.Id);
        Assert.Equal(["clean.keyboard", "clean.screen", "clean.everything"], actions.Keys);
        var key = new Notcho.Deck.DeckKey { Id = "k1", ActionId = "clean.screen" };

        await actions["clean.screen"].Run(key, CancellationToken.None);
        Assert.Equal(CleanMode.Screen, blocker.Mode);
        Assert.True(actions["clean.screen"].State(key).IsActive);
        Assert.False(actions["clean.keyboard"].State(key).IsActive);

        await actions["clean.keyboard"].Run(key, CancellationToken.None);
        Assert.False(clean.IsRunning);
    }

    // ---------------------------------------------------------------------------------------------
    // Fakes
    // ---------------------------------------------------------------------------------------------

    static (CleanService Clean, FakeBlocker Blocker, Clock Clock) Make(DrawTests.MemorySettings? stored = null)
    {
        var settings = new CleanSettings();
        settings.Bind(stored ?? new DrawTests.MemorySettings());
        var blocker = new FakeBlocker();
        var clock = new Clock();
        var clean = new CleanService([blocker], settings, new Inline(), clock, NullLogger<CleanService>.Instance, new CleanServiceLocalized(Strings.For<CleanService>()));
        return (clean, blocker, clock);
    }

    sealed class FakeBlocker : IInputBlocker
    {
        public bool Trusted { get; set; } = true;
        public bool Refuses { get; set; }
        public bool Throws { get; set; }
        public bool ThrowsShowing { get; set; }
        public CleanMode? Mode { get; private set; }
        public TimeSpan Limit { get; private set; }
        public CleanFace? Face { get; private set; }
        public bool Blocking { get; private set; }
        public int Stops { get; private set; }

        public bool IsTrusted => this.Trusted;

        public void RequestTrust()
        {
        }

        public bool Start(CleanMode mode, CleanFace face, TimeSpan limit)
        {
            if (this.Throws)
                throw new InvalidOperationException("No tap");
            if (this.Refuses)
                return false;
            this.Mode = mode;
            this.Face = face;
            this.Limit = limit;
            this.Blocking = true;
            return true;
        }

        public void Show(CleanFace face)
        {
            if (this.ThrowsShowing)
                throw new InvalidOperationException("No window");
            this.Face = face;
        }

        public void Stop()
        {
            this.Blocking = false;
            this.Stops++;
        }

        public void Press(CleanKey key) => this.Key?.Invoke(this, key);

        public void PressFinish() => this.FinishPressed?.Invoke(this, EventArgs.Empty);

        public void EndByItself() => this.Ended?.Invoke(this, EventArgs.Empty);

        public event EventHandler<CleanKey>? Key;

        public event EventHandler? FinishPressed;

        public event EventHandler? Ended;
    }

    /// <summary>A clock that moves only when told, firing each timer (once, or every period) as its time comes.</summary>
    sealed class Clock : TimeProvider
    {
        readonly List<FakeTimer> timers = [];

        public DateTimeOffset Now { get; private set; } = Nine;

        public override DateTimeOffset GetUtcNow() => this.Now;

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var timer = new FakeTimer(this, callback, state);
            timer.Change(dueTime, period);
            this.timers.Add(timer);
            return timer;
        }

        /// <summary>Moves on, stopping at each timer due on the way so it sees the time it was due.</summary>
        public void Advance(TimeSpan by)
        {
            var until = this.Now + by;
            var next = this.Next(until);
            while (next != null)
            {
                this.Now = next.DueAt!.Value;
                next.Fire();
                next = this.Next(until);
            }
            this.Now = until;
        }

        FakeTimer? Next(DateTimeOffset until) => this.timers
            .Where(t => t.DueAt is { } at && at <= until)
            .MinBy(t => t.DueAt);

        sealed class FakeTimer(Clock clock, TimerCallback callback, object? state) : ITimer
        {
            TimeSpan period = Timeout.InfiniteTimeSpan;

            public DateTimeOffset? DueAt { get; private set; }

            public bool Change(TimeSpan dueTime, TimeSpan period)
            {
                this.period = period;
                this.DueAt = dueTime == Timeout.InfiniteTimeSpan ? null : clock.Now + dueTime;
                return true;
            }

            public void Fire()
            {
                this.DueAt = this.period == Timeout.InfiniteTimeSpan || this.period <= TimeSpan.Zero ? null : clock.Now + this.period;
                callback(state);
            }

            public void Dispose() => this.DueAt = null;

            public ValueTask DisposeAsync()
            {
                this.Dispose();
                return ValueTask.CompletedTask;
            }
        }
    }

    sealed class Inline : IDispatcher
    {
        public bool IsDispatchRequired => false;

        public bool Dispatch(Action action)
        {
            action();
            return true;
        }

        public bool DispatchDelayed(TimeSpan delay, Action action) => true;

        public IDispatcherTimer CreateTimer() => throw new NotSupportedException();
    }
}
