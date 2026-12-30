using Microsoft.Extensions.DependencyInjection;
using Notcho.Chips;
using Notcho.Views;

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
        "Presentation", "MenuBar", "Draw", "WorldClock", "Clean", "Snap", "Tidy", "InUse", "Hosts", "Assistant", "Pixels", "Decor", "Guide", "Episode", "Ports", "Uptime", "Minutes", "Currency", "Today", "OnAir", "DiskMap", "Duplicates", "Uninstall"
    ];

    [Fact]
    public void EveryTabKeepsItsIdFromBeforeChips()
    {
        var builder = MauiApp.CreateBuilder(useDefaults: false);
        builder.AddNotchoDefaultChips();
        builder.AddNotchoChip<MirrorChip>();
        builder.AddNotchoChip<AirPlayChip>();
        builder.AddNotchoChip<CoreChip>();
        using var provider = builder.Services.BuildServiceProvider();

        var ids = provider.GetServices<ChipDescriptor>().SelectMany(d => d.Tabs).Select(t => t.Id).Order().ToArray();

        Assert.Equal(BeforeChips.Order().ToArray(), ids);
    }

    /// <summary>
    /// The tabs shown as parts of another, under its switch rather than with a row of their own: each names a tab that's
    /// there and isn't a part itself, and the list is what was merged, so a part isn't added or lost by accident.
    /// </summary>
    [Fact]
    public void PartsAreOfTabsThatAreThere()
    {
        var builder = MauiApp.CreateBuilder(useDefaults: false);
        builder.AddNotchoDefaultChips();
        builder.AddNotchoChip<MirrorChip>();
        builder.AddNotchoChip<AirPlayChip>();
        builder.AddNotchoChip<CoreChip>();
        using var provider = builder.Services.BuildServiceProvider();

        var tabs = provider.GetServices<ChipDescriptor>().SelectMany(d => d.Tabs).ToList();
        var parts = tabs.Where(t => t.Options.PartOf != null).ToDictionary(t => t.Id, t => t.Options.PartOf!);

        Assert.Equal(
            new Dictionary<string, string>
            {
                ["Units"] = "Calculator", ["Currency"] = "Calculator",
                ["Ports"] = "Processes", ["InUse"] = "Processes",
                ["Rss"] = "News", ["Social"] = "News",
                ["Minutes"] = "Episode",
                ["WorldClock"] = "Timer",
                ["Clean"] = "Tidy", ["DiskMap"] = "Tidy", ["Duplicates"] = "Tidy", ["Uninstall"] = "Tidy"
            }.OrderBy(p => p.Key),
            parts.OrderBy(p => p.Key));
        Assert.All(parts.Values, host => Assert.Contains(tabs, t => t.Id == host && t.Options.PartOf == null));
    }

    /// <summary>All tabs says what each tab is for under its name: a tab without a line is one nobody new will understand.</summary>
    [Fact]
    public void EveryTabSaysWhatItsFor()
    {
        var builder = MauiApp.CreateBuilder(useDefaults: false);
        builder.AddNotchoDefaultChips();
        builder.AddNotchoChip<MirrorChip>();
        builder.AddNotchoChip<AirPlayChip>();
        builder.AddNotchoChip<CoreChip>();
        builder.Services.AddNotchoServices();
        builder.Services.AddNotchoSdk();
        builder.Services.AddLogging();
        builder.Services.AddLocalization();
        // Get started is Core's own tab, whose strings the heads register.
        builder.Services.AddSingleton<GuideTabLocalized>();
        using var provider = builder.Services.BuildServiceProvider();

        var silent = provider.GetServices<ChipDescriptor>().SelectMany(d => d.Tabs)
            .Where(t => String.IsNullOrWhiteSpace(t.Options.About(provider)))
            .Select(t => t.Id)
            .ToList();

        Assert.Empty(silent);
    }

    /// <summary>
    /// A tour starts from anywhere (Settings, Get started), so a step that points at something opens where it is first: one
    /// that doesn't points at nothing, over whatever happened to be open.
    /// </summary>
    [Fact]
    public void EveryTourStepOpensWhatItPointsAt()
    {
        var builder = MauiApp.CreateBuilder(useDefaults: false);
        builder.AddNotchoDefaultChips();
        builder.AddNotchoChip<MirrorChip>();
        builder.AddNotchoChip<AirPlayChip>();
        builder.AddNotchoChip<CoreChip>();
        using var provider = builder.Services.BuildServiceProvider();

        var steps = provider.GetServices<ChipDescriptor>().SelectMany(d => d.Tours).SelectMany(t => t.Steps.Select(s => (Tour: t.RunKey, Step: s))).ToList();

        Assert.NotEmpty(steps);
        Assert.Empty(steps.Where(s => s.Step.Target != null && s.Step.Prepare == null).Select(s => $"{s.Tour}: {s.Step.Target}"));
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

    /// <summary>
    /// What a lifecycle is made from has to be registered too: a Notcho service made a singleton as its interface only
    /// (one that implements an interface needs <c>AsSelf</c>) can't be asked for by its class, and its chip fails at start.
    /// </summary>
    [Fact]
    public void EveryNotchoServiceALifecycleNeedsIsRegistered()
    {
        var builder = MauiApp.CreateBuilder(useDefaults: false);
        builder.AddNotchoDefaultChips();
        builder.AddNotchoChip<MirrorChip>();
        builder.AddNotchoChip<AirPlayChip>();
        builder.AddNotchoChip<CoreChip>();
        // What the host registers itself: Core's and the SDK's services, and the chips' storage and registry.
        builder.Services.AddNotchoServices();
        builder.Services.AddNotchoSdk();
        using var provider = builder.Services.BuildServiceProvider();
        var registered = builder.Services.Select(s => s.ServiceType).Concat([typeof(ChipStorage), typeof(ChipRegistry)]).ToHashSet();

        var missing = provider.GetServices<ChipDescriptor>()
            .SelectMany(d => d.Lifecycles.Select(l => (Chip: d.Id, l.Service)))
            .SelectMany(l => l.Service.GetConstructors().SelectMany(c => c.GetParameters())
                // Strings classes come from the host's AddStronglyTypedLocalizations.
                .Where(p => !p.HasDefaultValue && p.ParameterType.IsClass && p.ParameterType.Namespace?.StartsWith("Notcho") == true && !p.ParameterType.Name.EndsWith("Localized"))
                .Where(p => !registered.Contains(p.ParameterType))
                .Select(p => $"{l.Chip}: {l.Service.Name} needs {p.ParameterType.Name}"))
            .Distinct()
            .ToList();

        Assert.Empty(missing);
    }

    /// <summary>
    /// Each chip's part of Today is offered once: <c>chip.Today</c> registers it, so a <c>[Singleton]</c> on it as well
    /// would register it a second time, and everything it offers would show twice.
    /// </summary>
    [Fact]
    public void EveryPartOfTodayIsOfferedOnce()
    {
        var builder = MauiApp.CreateBuilder(useDefaults: false);
        builder.AddNotchoDefaultChips();

        var parts = builder.Services.Where(s => s.ServiceType == typeof(ITodaySource)).ToList();

        // chip.Today registers by the class; the generator, for a [Singleton], by a factory of its own.
        Assert.Empty(parts.Where(s => s.ImplementationType == null).Select(s => s.ImplementationFactory?.Method.Name));
        Assert.Empty(parts.GroupBy(s => s.ImplementationType).Where(g => g.Count() > 1).Select(g => g.Key!.Name));
        Assert.True(parts.Count >= 7);
    }

    /// <summary>
    /// Each chip's part of Today's wrap-up is gathered once: <c>chip.DayRecap</c> registers it, so a <c>[Singleton]</c> on it
    /// as well would gather everything it has twice.
    /// </summary>
    [Fact]
    public void EveryPartOfTheWrapUpIsGatheredOnce()
    {
        var builder = MauiApp.CreateBuilder(useDefaults: false);
        builder.AddNotchoDefaultChips();

        var parts = builder.Services.Where(s => s.ServiceType == typeof(IDayRecapSource)).ToList();

        Assert.Empty(parts.Where(s => s.ImplementationType == null).Select(s => s.ImplementationFactory?.Method.Name));
        Assert.Empty(parts.GroupBy(s => s.ImplementationType).Where(g => g.Count() > 1).Select(g => g.Key!.Name));
        Assert.Equal(["CalendarRecap", "MinutesRecap", "TasksRecap"], parts.Select(s => s.ImplementationType!.Name).Order());
    }
}
