using Microsoft.Extensions.Logging.Abstractions;
using Notcho.Platform;
using Notcho.Services;

namespace Notcho.Core.Tests;

/// <summary>
/// Focus sessions and Focus (Do Not Disturb): the session's phases and counts, today's tally across midnight, who holds
/// Focus and when it's put back, and the Timer's service between them (driven through a fake clock and a fake Focus, as
/// the heads' own can't run in a test).
/// </summary>
public sealed class FocusTests
{
    static readonly DateTimeOffset Nine = new(2026, 12, 11, 9, 0, 0, TimeSpan.Zero);
    static readonly FocusPlan Plan = FocusPlan.Default;
    static readonly FocusPlan Auto = FocusPlan.Default with { AutoStart = true };

    // ---------------------------------------------------------------------------------------------
    // The session
    // ---------------------------------------------------------------------------------------------

    [Fact]
    public void Start_RunsTheFirstWorkPhase()
    {
        var s = new FocusSession();
        s.Start(Plan, Nine);

        Assert.True(s.IsActive);
        Assert.True(s.IsRunning);
        Assert.Equal(FocusPhase.Work, s.Phase);
        Assert.Equal(TimeSpan.FromMinutes(25), s.Remaining(Nine));
        Assert.Equal(TimeSpan.FromMinutes(15), s.Remaining(Nine.AddMinutes(10)));
        Assert.True(s.WantsFocus);
    }

    [Fact]
    public void Elapse_BeforeTheEnd_DoesNothing()
    {
        var s = new FocusSession();
        s.Start(Plan, Nine);

        Assert.Null(s.Elapse(Plan, Nine.AddMinutes(24)));
        Assert.Equal(FocusPhase.Work, s.Phase);
    }

    [Fact]
    public void Elapse_AtTheEnd_CountsTheWork_AndWaitsForAClickToStartTheBreak()
    {
        var s = new FocusSession();
        s.Start(Plan, Nine);

        var change = s.Elapse(Plan, Nine.AddMinutes(25));

        Assert.Equal(new FocusChange(FocusPhase.Work, FocusPhase.ShortBreak, true, TimeSpan.FromMinutes(25)), change);
        Assert.True(s.IsWaiting);
        Assert.Equal(FocusPhase.ShortBreak, s.Phase);
        Assert.Equal(TimeSpan.FromMinutes(5), s.Remaining(Nine.AddMinutes(30)));
        Assert.False(s.WantsFocus);

        s.Continue(Nine.AddMinutes(27));
        Assert.True(s.IsRunning);
        Assert.Equal(TimeSpan.FromMinutes(5), s.Remaining(Nine.AddMinutes(27)));
    }

    [Fact]
    public void Elapse_WithAutoStart_RunsTheNextPhaseAtOnce()
    {
        var s = new FocusSession();
        s.Start(Auto, Nine);

        s.Elapse(Auto, Nine.AddMinutes(25));

        Assert.True(s.IsRunning);
        Assert.Equal(FocusPhase.ShortBreak, s.Phase);
        Assert.Equal(TimeSpan.FromMinutes(2), s.Remaining(Nine.AddMinutes(28)));
    }

    [Fact]
    public void EveryFourthFinishedWorkPhase_EarnsALongBreak_ThenTheCountStartsAgain()
    {
        var s = new FocusSession();
        var now = Nine;
        s.Start(Auto, now);
        var breaks = new List<FocusPhase>();
        for (var i = 0; i < 10; i++)
        {
            now += s.Remaining(now);
            var change = s.Elapse(Auto, now)!;
            if (change.Next != FocusPhase.Work)
                breaks.Add(change.Next!.Value);
        }

        Assert.Equal([FocusPhase.ShortBreak, FocusPhase.ShortBreak, FocusPhase.ShortBreak, FocusPhase.LongBreak, FocusPhase.ShortBreak], breaks);
        Assert.Equal(TimeSpan.FromMinutes(15), Auto.Length(FocusPhase.LongBreak));
    }

    [Fact]
    public void Skip_EndsWorkUncounted_ButKeepsTheTimeWorked_AndStartsTheBreak()
    {
        var s = new FocusSession();
        s.Start(Plan, Nine);

        var change = s.Skip(Plan, Nine.AddMinutes(10));

        Assert.Equal(new FocusChange(FocusPhase.Work, FocusPhase.ShortBreak, false, TimeSpan.FromMinutes(10)), change);
        Assert.True(s.IsRunning);
        Assert.Equal(0, s.SinceLongBreak);
    }

    [Fact]
    public void Skip_ABreak_StartsWork()
    {
        var s = new FocusSession();
        s.Start(Plan, Nine);
        s.Elapse(Plan, Nine.AddMinutes(25));

        var change = s.Skip(Plan, Nine.AddMinutes(26));

        Assert.Equal(new FocusChange(FocusPhase.ShortBreak, FocusPhase.Work, false, TimeSpan.Zero), change);
        Assert.Equal(FocusPhase.Work, s.Phase);
        Assert.True(s.IsRunning);
        Assert.True(s.WantsFocus);
    }

    [Fact]
    public void Skipped_WorkDoesntCountTowardsTheLongBreak()
    {
        var plan = Plan with { LongEvery = 2 };
        var s = new FocusSession();
        s.Start(plan, Nine);
        s.Skip(plan, Nine.AddMinutes(1));
        s.Skip(plan, Nine.AddMinutes(2));

        var change = s.Elapse(plan, Nine.AddMinutes(27));

        Assert.Equal(FocusPhase.ShortBreak, change!.Next);
        Assert.Equal(1, s.SinceLongBreak);
    }

    [Fact]
    public void Pause_HoldsTheTimeLeft_UntilResumed()
    {
        var s = new FocusSession();
        s.Start(Plan, Nine);
        s.TogglePause(Nine.AddMinutes(5));

        Assert.True(s.IsPaused);
        Assert.Equal(TimeSpan.FromMinutes(20), s.Remaining(Nine.AddHours(2)));
        Assert.Null(s.Elapse(Plan, Nine.AddHours(2)));
        Assert.True(s.WantsFocus);

        s.TogglePause(Nine.AddHours(2));
        Assert.True(s.IsRunning);
        Assert.Equal(TimeSpan.FromMinutes(20), s.Remaining(Nine.AddHours(2)));
    }

    [Fact]
    public void TogglePause_StartsThePhaseWaiting()
    {
        var s = new FocusSession();
        s.Start(Plan, Nine);
        s.Elapse(Plan, Nine.AddMinutes(25));

        s.TogglePause(Nine.AddMinutes(40));

        Assert.True(s.IsRunning);
        Assert.Equal(Nine.AddMinutes(45), s.EndsAt);
    }

    [Fact]
    public void Stop_EndsTheSession_CountingWorkPartWay()
    {
        var s = new FocusSession();
        s.Start(Plan, Nine);

        var change = s.Stop(Nine.AddMinutes(12));

        Assert.Equal(new FocusChange(FocusPhase.Work, null, false, TimeSpan.FromMinutes(12)), change);
        Assert.False(s.IsActive);
        Assert.False(s.WantsFocus);
        Assert.Null(s.Stop(Nine.AddMinutes(13)));
        Assert.Null(s.Skip(Plan, Nine.AddMinutes(13)));
    }

    [Fact]
    public void WantsFocus_OnlyWhileWorkRunsOrIsPaused()
    {
        var s = new FocusSession();
        Assert.False(s.WantsFocus);
        s.Start(Plan, Nine);
        Assert.True(s.WantsFocus);
        s.Elapse(Plan, Nine.AddMinutes(25));
        Assert.False(s.WantsFocus);
        s.Continue(Nine.AddMinutes(25));
        s.Elapse(Plan, Nine.AddMinutes(30));
        // Work waiting for its click doesn't silence anything yet.
        Assert.True(s.IsWaiting);
        Assert.Equal(FocusPhase.Work, s.Phase);
        Assert.False(s.WantsFocus);
    }

    // ---------------------------------------------------------------------------------------------
    // Today's tally
    // ---------------------------------------------------------------------------------------------

    static readonly DateOnly Today = new(2026, 12, 11);

    [Fact]
    public void Day_AddsSessionsAndMinutes_OnTheSameDay()
    {
        var day = new FocusDay(Today, 0, 0)
            .Add(Today, new FocusChange(FocusPhase.Work, FocusPhase.ShortBreak, true, TimeSpan.FromMinutes(25)))
            .Add(Today, new FocusChange(FocusPhase.Work, null, false, TimeSpan.FromMinutes(7.5)));

        Assert.Equal(new FocusDay(Today, 1, 32.5), day);
    }

    [Fact]
    public void Day_StartsAgainAtMidnight()
    {
        var yesterday = new FocusDay(Today.AddDays(-1), 6, 150);

        Assert.Equal(new FocusDay(Today, 0, 0), yesterday.On(Today));
        Assert.Equal(new FocusDay(Today, 1, 25), yesterday.Add(Today, new FocusChange(FocusPhase.Work, FocusPhase.ShortBreak, true, TimeSpan.FromMinutes(25))));
    }

    [Fact]
    public void Day_ReadsWhatItWrote_AndNothingFromNothing()
    {
        Assert.Equal(DateOnly.MinValue, FocusDay.ParseDay(""));
        Assert.Equal(DateOnly.MinValue, FocusDay.ParseDay("not a day"));
        Assert.Equal(Today, FocusDay.ParseDay("2026-12-11"));

        var settings = NewSettings();
        Assert.Equal(new FocusDay(Today, 0, 0), settings.ReadDay().On(Today));
        settings.WriteDay(new FocusDay(Today, 3, 80));
        Assert.Equal(new FocusDay(Today, 3, 80), settings.ReadDay());
        Assert.Equal("2026-12-11", settings.TimerFocusDay);
    }

    [Fact]
    public void Settings_DefaultToTheUsualPomodoro()
    {
        var settings = NewSettings();

        Assert.Equal(FocusPlan.Default, settings.ReadPlan());
        Assert.False(settings.TimerFocusDoNotDisturb);
        settings.TimerFocusLongEvery = 99;
        Assert.Equal(TimerSettings.MaxLongEvery, settings.TimerFocusLongEvery);
    }

    // ---------------------------------------------------------------------------------------------
    // Holding Focus
    // ---------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(false)]
    [InlineData(null)]
    public void Hold_TurnsFocusOn_WhenItIsntKnownToBeOn(bool? before)
    {
        var holds = new FocusHolds();

        Assert.Equal(FocusHold.TurnedOn, holds.Hold("Timer", before));
        Assert.True(holds.NotchoTurnedOn);
        Assert.True(holds.Release("Timer"));
        Assert.False(holds.NotchoTurnedOn);
    }

    [Fact]
    public void Hold_LeavesThePersonsOwnFocusAlone_AndNeverTurnsItOff()
    {
        var holds = new FocusHolds();

        Assert.Equal(FocusHold.LeftAlone, holds.Hold("Timer", true));
        Assert.False(holds.NotchoTurnedOn);
        Assert.False(holds.Release("Timer"));
    }

    [Fact]
    public void TwoHolders_TheLastToLetGoTurnsItOff()
    {
        var holds = new FocusHolds();

        Assert.Equal(FocusHold.TurnedOn, holds.Hold("Presentation", false));
        Assert.Equal(FocusHold.Joined, holds.Hold("Timer", null));
        Assert.False(holds.Release("Presentation"));
        Assert.True(holds.NotchoTurnedOn);
        Assert.True(holds.Release("Timer"));
    }

    [Fact]
    public void Release_OfAnOwnerHoldingNothing_DoesNothing()
    {
        var holds = new FocusHolds();
        holds.Hold("Presentation", false);

        Assert.False(holds.Release("Timer"));
        Assert.True(holds.NotchoTurnedOn);
    }

    [Fact]
    public void Failed_LeavesNothingHeld()
    {
        var holds = new FocusHolds();
        holds.Hold("Timer", false);

        holds.Failed("Timer");

        Assert.False(holds.NotchoTurnedOn);
        Assert.False(holds.IsHeldBy("Timer"));
        Assert.Equal(FocusHold.TurnedOn, holds.Hold("Timer", false));
    }

    [Fact]
    public void PutBack_TurnsALeftoverOff_UnlessSomeoneElseHoldsItNow()
    {
        var alone = new FocusHolds();
        Assert.True(alone.PutBack("Timer"));

        var shared = new FocusHolds();
        shared.Hold("Presentation", true);
        Assert.False(shared.PutBack("Timer"));
        // The talk inherits it: Focus goes off when the talk ends.
        Assert.True(shared.Release("Presentation"));
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(null, true)]
    [InlineData(false, false)]
    public void TurnOff_UnlessKnownToBeOffAlready(bool? now, bool expected) => Assert.Equal(expected, FocusHolds.TurnOff(now));

    [Theory]
    [InlineData(true, false, false, FocusHoldStep.Hold)]
    [InlineData(true, false, true, FocusHoldStep.None)]
    [InlineData(true, true, false, FocusHoldStep.None)]
    [InlineData(false, true, false, FocusHoldStep.Release)]
    [InlineData(false, true, true, FocusHoldStep.Release)]
    [InlineData(false, false, false, FocusHoldStep.None)]
    public void StepFor_HoldsWhileWorkWantsIt(bool wanted, bool held, bool refused, FocusHoldStep expected)
        => Assert.Equal(expected, FocusSessionService.StepFor(wanted, held, refused));

    [Fact]
    public async Task FocusModeService_PresentationAndTimer_ShareOneFocus()
    {
        var mode = new FakeFocus(on: false);
        var focus = new FocusModeService([mode], NullLogger<FocusModeService>.Instance);

        Assert.Equal(FocusHold.TurnedOn, (await focus.HoldAsync("Presentation")).Outcome);
        Assert.Equal(FocusHold.Joined, (await focus.HoldAsync("Timer")).Outcome);
        await focus.ReleaseAsync("Timer");
        Assert.True(mode.On);
        await focus.ReleaseAsync("Presentation");
        Assert.False(mode.On);
        Assert.Equal([true, false], mode.Sets);
    }

    [Fact]
    public async Task FocusModeService_NeverTurnsOffTheirOwn()
    {
        var mode = new FakeFocus(on: true);
        var focus = new FocusModeService([mode], NullLogger<FocusModeService>.Instance);

        var result = await focus.HoldAsync("Timer");
        await focus.ReleaseAsync("Timer");

        Assert.Equal(FocusHold.LeftAlone, result.Outcome);
        Assert.False(result.Ours);
        Assert.True(mode.On);
        Assert.Empty(mode.Sets);
    }

    [Fact]
    public async Task FocusModeService_AFailureSaysWhy_AndHoldsNothing()
    {
        var mode = new FakeFocus(on: false) { Refuse = "Make the shortcut" };
        var focus = new FocusModeService([mode], NullLogger<FocusModeService>.Instance);

        var result = await focus.HoldAsync("Timer");

        Assert.Equal(new FocusHoldResult(FocusHold.Failed, "Make the shortcut"), result);
        Assert.False(focus.IsHeldBy("Timer"));
        Assert.False(focus.IsOnByNotcho);
    }

    [Fact]
    public async Task FocusModeService_WithoutAHeadsFocus_IsUnsupported()
    {
        var focus = new FocusModeService([], NullLogger<FocusModeService>.Instance);

        Assert.False(focus.IsSupported);
        Assert.Empty(focus.ShortcutsMissing);
        Assert.Equal(FocusHold.Unsupported, (await focus.HoldAsync("Timer")).Outcome);
    }

    // ---------------------------------------------------------------------------------------------
    // The Timer's service
    // ---------------------------------------------------------------------------------------------

    [Fact]
    public async Task Service_WorkTurnsOnFocus_TheBreakTurnsItOff_AndTheRecordFollows()
    {
        var (service, clock, mode, settings, _) = Make(dnd: true);

        service.Start();
        await service.FocusSettled;
        Assert.True(mode.On);
        Assert.True(settings.TimerFocusRestore);

        clock.Advance(TimeSpan.FromMinutes(25));
        await service.FocusSettled;
        Assert.False(mode.On);
        Assert.False(settings.TimerFocusRestore);
        Assert.True(service.IsWaiting);
        Assert.Equal(FocusPhase.ShortBreak, service.Phase);
    }

    [Fact]
    public async Task Service_WithoutDoNotDisturb_LeavesFocusAlone()
    {
        var (service, _, mode, _, _) = Make(dnd: false);

        service.Start();
        await service.FocusSettled;

        Assert.False(mode.On);
        Assert.Empty(mode.Sets);
    }

    [Fact]
    public async Task Service_PhaseEnd_ChimesAndSaysSo_AndCountsToday()
    {
        var (service, clock, _, settings, shell) = Make(dnd: false);
        var ended = 0;
        service.PhaseEnded += (_, _) => ended++;

        service.Start();
        clock.Advance(TimeSpan.FromMinutes(25));
        await service.FocusSettled;

        Assert.Equal(1, ended);
        Assert.Equal(1, shell.Alerts);
        Assert.Equal(1, service.Today.Sessions);
        Assert.Equal(25, service.Today.Minutes, 3);
        Assert.Equal(1, settings.ReadDay().Sessions);
    }

    [Fact]
    public async Task Service_StopTurnsFocusOff_AndCountsTheMinutesWorked()
    {
        var (service, clock, mode, _, _) = Make(dnd: true);

        service.Start();
        clock.Advance(TimeSpan.FromMinutes(10));
        service.Stop();
        await service.FocusSettled;

        Assert.False(mode.On);
        Assert.False(service.IsActive);
        Assert.Equal(0, service.Today.Sessions);
        Assert.Equal(10, service.Today.Minutes, 3);
    }

    [Fact]
    public async Task Service_StartingAPlainCountdown_EndsTheSession()
    {
        var settings = NewSettings();
        settings.TimerFocusDoNotDisturb = true;
        var clock = new FakeClock();
        var shell = new Shell();
        var mode = new FakeFocus(on: false);
        var countdown = new CountdownService(new Inline(), clock, shell);
        var service = new FocusSessionService(new Inline(), clock, shell, settings, countdown, new FocusModeService([mode], NullLogger<FocusModeService>.Instance));

        service.Start();
        await service.FocusSettled;
        countdown.Start(TimeSpan.FromMinutes(5));
        await service.FocusSettled;

        Assert.False(service.IsActive);
        Assert.False(mode.On);
        Assert.False(service.Shown);
    }

    [Fact]
    public async Task Service_PutsBackALeftoverFocusAtStart()
    {
        var mode = new FakeFocus(on: true);
        var (service, _, _, settings, _) = Make(dnd: true, mode: mode);
        settings.TimerFocusRestore = true;

        await service.StartAsync(CancellationToken.None);

        Assert.False(mode.On);
        Assert.False(settings.TimerFocusRestore);
    }

    [Fact]
    public async Task Service_TurningDoNotDisturbOnMidWork_TurnsFocusOnNow()
    {
        var (service, _, mode, settings, _) = Make(dnd: false);

        service.Start();
        settings.TimerFocusDoNotDisturb = true;
        await service.FocusSettled;
        Assert.True(mode.On);

        settings.TimerFocusDoNotDisturb = false;
        await service.FocusSettled;
        Assert.False(mode.On);
    }

    static TimerSettings NewSettings()
    {
        var settings = new TimerSettings();
        settings.Bind(new DrawTests.MemorySettings());
        return settings;
    }

    // ---------------------------------------------------------------------------------------------
    // The one-press timer (timer.toggle, once the timer's quick tool)
    // ---------------------------------------------------------------------------------------------

    static (Services.Deck.DeckAction Toggle, CountdownService Countdown) OnePress()
    {
        var (focus, clock, _, _, shell) = Make(dnd: false);
        var countdown = new CountdownService(new Inline(), clock, shell);
        var actions = new Chips.TimerDeckActions(countdown, focus, new Chips.TimerDeckActionsLocalized(Strings.For<Chips.TimerDeckActions>()));
        return (actions.Actions.Single(a => a.Id == Chips.TimerDeckActions.ToggleId), countdown);
    }

    static readonly Deck.DeckKey Key = new() { Id = "k", ActionId = Chips.TimerDeckActions.ToggleId };

    [Fact]
    public async Task OnePress_StartsFiveMinutes_ThenPauses_ThenResumes()
    {
        var (toggle, countdown) = OnePress();
        Assert.Equal("timer.toggle", toggle.Id);
        Assert.False(toggle.State(Key).IsActive);
        Assert.Equal("timer", toggle.Button(Key)?.Symbol);

        await toggle.Run(Key, CancellationToken.None);
        Assert.True(countdown.IsRunning);
        Assert.Equal(TimeSpan.FromMinutes(5), countdown.Duration);
        Assert.True(toggle.State(Key).IsActive);

        await toggle.Run(Key, CancellationToken.None);
        Assert.True(countdown.IsPaused);
        Assert.False(toggle.State(Key).IsActive);

        await toggle.Run(Key, CancellationToken.None);
        Assert.True(countdown.IsRunning);
    }

    [Fact]
    public async Task OnePress_StartsAsLongAsTheLastCountdown()
    {
        var (toggle, countdown) = OnePress();
        countdown.Start(TimeSpan.FromMinutes(25));
        countdown.Cancel();

        await toggle.Run(Key, CancellationToken.None);

        Assert.True(countdown.IsRunning);
        Assert.Equal(TimeSpan.FromMinutes(25), countdown.Duration);
    }

    static (FocusSessionService Service, FakeClock Clock, FakeFocus Mode, TimerSettings Settings, Shell Shell) Make(bool dnd, FakeFocus? mode = null)
    {
        var settings = NewSettings();
        settings.TimerFocusDoNotDisturb = dnd;
        var clock = new FakeClock();
        var shell = new Shell();
        var dispatcher = new Inline();
        mode ??= new FakeFocus(on: false);
        var focus = new FocusModeService([mode], NullLogger<FocusModeService>.Instance);
        var countdown = new CountdownService(dispatcher, clock, shell);
        var service = new FocusSessionService(dispatcher, clock, shell, settings, countdown, focus);
        return (service, clock, mode, settings, shell);
    }

    /// <summary>A clock that stands still until told, and fires the timers it made when their time comes.</summary>
    sealed class FakeClock : TimeProvider
    {
        readonly List<FakeTimer> timers = [];

        public DateTimeOffset Now { get; private set; } = Nine;

        public override DateTimeOffset GetUtcNow() => this.Now;

        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var timer = new FakeTimer(this, callback, state);
            timer.Change(dueTime, period);
            this.timers.Add(timer);
            return timer;
        }

        public void Advance(TimeSpan by)
        {
            this.Now += by;
            var due = this.timers.Where(t => t.DueAt is { } at && at <= this.Now).ToList();
            foreach (var timer in due)
                timer.Fire();
        }

        sealed class FakeTimer(FakeClock clock, TimerCallback callback, object? state) : ITimer
        {
            public DateTimeOffset? DueAt { get; private set; }

            public bool Change(TimeSpan dueTime, TimeSpan period)
            {
                this.DueAt = dueTime == Timeout.InfiniteTimeSpan ? null : clock.Now + dueTime;
                return true;
            }

            public void Fire()
            {
                this.DueAt = null;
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

    sealed class FakeFocus(bool on) : IFocusMode
    {
        public bool On { get; private set; } = on;

        public List<bool> Sets { get; } = [];

        public string? Refuse { get; init; }

        public DesktopFocus Kind => DesktopFocus.DoNotDisturb;

        public bool? IsOn => this.On;

        public IReadOnlyList<string> ShortcutsMissing => [];

        public void MakeShortcut(string name) { }

        public void Set(bool on)
        {
            if (this.Refuse != null)
                throw new InvalidOperationException(this.Refuse);
            this.Sets.Add(on);
            this.On = on;
        }
    }

    sealed class Shell : IPlatformShell
    {
        public int Alerts { get; private set; }

        public event EventHandler? ScreensChanged;

        public string LoginItemsLocation => "";

        public void Hide(Window window) { }

        public void Present(Window window) { }

        public void Quit() => this.ScreensChanged?.Invoke(this, EventArgs.Empty);

        public void PlayAlert() => this.Alerts++;

        public bool OpenCalendarPrivacySettings() => false;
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
