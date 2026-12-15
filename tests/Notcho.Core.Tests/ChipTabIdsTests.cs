using Microsoft.Extensions.DependencyInjection;
using Notcho.Chips;

namespace Notcho.Core.Tests;

/// <summary>
/// Tab ids are stored (the strip, the last tab, desktop widgets, backups) and named by items and plate tiles, so every
/// chip's tab keeps the id it had before chips: a tab left without one falls back to its chip's lower case id.
/// </summary>
public sealed class ChipTabIdsTests
{
    static readonly string[] BeforeChips =
    [
        "Media", "Deck", "Weather", "Sports", "Stocks", "News", "Rss", "Social", "Code", "Tray", "Stats", "Processes",
        "Capture", "Mirror", "Notes", "Tasks", "Clipboard", "Calendar", "Contacts", "Timer", "Awake", "Calculator", "Units",
        "Converter", "Passwords", "Share", "Prompter", "Translation", "Post", "Display", "AirPlay",
        // Since chips.
        "Presentation", "MenuBar", "Draw", "WorldClock", "Clean", "Snap", "Tidy", "InUse", "Hosts", "Assistant", "Pixels"
    ];

    [Fact]
    public void EveryTabKeepsItsIdFromBeforeChips()
    {
        var builder = MauiApp.CreateBuilder(useDefaults: false);
        builder.AddNotchoDefaultChips();
        builder.AddNotchoChip<MirrorChip>();
        builder.AddNotchoChip<AirPlayChip>();
        using var provider = builder.Services.BuildServiceProvider();

        var ids = provider.GetServices<ChipDescriptor>().SelectMany(d => d.Tabs).Select(t => t.Id).Order().ToArray();

        Assert.Equal(BeforeChips.Order().ToArray(), ids);
    }

    /// <summary>A lifecycle the container can't make fails its chip, and every chip that requires it, at start.</summary>
    [Fact]
    public void EveryChipsLifecyclesAreRegistered()
    {
        var builder = MauiApp.CreateBuilder(useDefaults: false);
        builder.AddNotchoDefaultChips();
        builder.AddNotchoChip<MirrorChip>();
        builder.AddNotchoChip<AirPlayChip>();
        using var provider = builder.Services.BuildServiceProvider();

        var missing = provider.GetServices<ChipDescriptor>()
            .SelectMany(d => d.Lifecycles.Select(l => (Chip: d.Id, l.Service)))
            .Where(l => builder.Services.All(s => s.ServiceType != l.Service))
            .Select(l => $"{l.Chip}: {l.Service.Name}")
            .ToList();

        Assert.Empty(missing);
    }
}
