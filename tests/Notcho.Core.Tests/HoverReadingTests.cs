using Notcho.Platform;
using Notcho.Services;

namespace Notcho.Core.Tests;

/// <summary>What the readings over the menu bar's icons say, from pretend sources.</summary>
public sealed class HoverReadingTests
{
    sealed class Battery(BatteryReading? reading) : IBatteryReader
    {
        public BatteryReading? Read() => reading;
    }

    static HoverService Make(IBatteryReader? battery = null)
    {
        var settings = new HoverSettings();
        settings.Bind(new DrawTests.MemorySettings());
        return new HoverService(settings, [], [], battery == null ? [] : [battery], [], [], [], [], [], [], new Inline(), new HoverServiceLocalized(Strings.For<HoverService>()), TestClock.Fixed());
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

    [Fact]
    public void TheBatterySaysItsChargeAndHowItsPowered()
    {
        var (_, _, lines) = Make(new Battery(new BatteryReading(81.6, Charging: true, OnPower: true))).Reading(MenuBarIconKind.Battery);
        Assert.Contains("82", lines[0]);
        Assert.Contains("charging", lines[0]);
        Assert.Equal("No battery", Make(new Battery(null)).Reading(MenuBarIconKind.Battery).Lines[0]);
    }

    [Fact]
    public void TheClockSaysTheWeekAndWithNothingPlayingNowPlayingSaysSo()
    {
        var service = Make();
        var (_, _, lines) = service.Reading(MenuBarIconKind.Clock);
        // The test clock's day, 1 June 2026, is in ISO week 23.
        Assert.Contains("23", lines[0]);
        Assert.Equal("Nothing's playing", service.Reading(MenuBarIconKind.NowPlaying).Lines[0]);
    }
}
