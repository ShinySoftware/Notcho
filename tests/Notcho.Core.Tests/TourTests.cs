using Notcho.Chips;
using Notcho.Services;

namespace Notcho.Core.Tests;

public class TourTests
{
    static TourDefinition Tour(TourTrigger trigger, params string?[] since) => new(
        "t", "chip", 1, trigger, _ => "T",
        since.Select(v => new TourStepDefinition(null, _ => v, _ => null, Shiny.Maui.Controls.TooltipPlacement.Auto, null, false, null, null, v)).ToList());

    [Fact]
    public void WhatsNewIsEveryStepFromAfterTheLastToursVersionUpToTheRunningOne()
    {
        var tours = new[] { Tour(TourTrigger.WhatsNew, "5.0", "5.1", "5.2", "5.3") };
        var steps = TourService.WhatsNewSteps(tours, "5.0.1", "5.2");
        Assert.Equal(["5.1", "5.2"], steps.Select(s => s.Since));
    }

    [Fact]
    public void WhatsNewLeavesOutOtherToursAndStepsWithoutAVersion()
    {
        var tours = new[] { Tour(TourTrigger.Manual, "5.1"), Tour(TourTrigger.WhatsNew, null, "5.1") };
        var steps = TourService.WhatsNewSteps(tours, "5.0", "5.1");
        Assert.Single(steps);
    }

    [Fact]
    public void NothingIsNewWhenAlreadyOnTheLatestToursVersion()
        => Assert.Empty(TourService.WhatsNewSteps([Tour(TourTrigger.WhatsNew, "5.1")], "5.1", "5.1"));

    [Fact]
    public void ABumpedVersionIsANewRunKey()
    {
        var one = new TourDefinition("drop", "tray", 1, TourTrigger.Manual, _ => "", []);
        Assert.Equal("tour:tray:drop:v1", one.RunKey);
        Assert.NotEqual(one.RunKey, (one with { Version = 2 }).RunKey);
    }
}
