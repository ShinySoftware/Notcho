using Microsoft.Extensions.Logging;
using Notcho.Chips;
using Notcho.Services;
using Shiny.Glint.Client;
using Shiny.Glint.Protocol;

namespace Notcho.Tests;

/// <summary>
/// The trail sent with an error or a crash: controls named by id and never by their text, usage on it whether shared or
/// not, and what Glint hears kept to what crash reports promise. Breadcrumbs' sink is one for the process, so these run
/// one at a time.
/// </summary>
[Collection(nameof(BreadcrumbTests))]
[CollectionDefinition(nameof(BreadcrumbTests), DisableParallelization = true)]
public sealed class BreadcrumbTests : IDisposable
{
    readonly List<Crumb> heard = [];

    public BreadcrumbTests() => Breadcrumbs.Listen(crumb =>
    {
        lock (this.heard)
            this.heard.Add(crumb);
    });

    public void Dispose() => Breadcrumbs.Listen(null);

    Crumb Last()
    {
        lock (this.heard)
            return this.heard[^1];
    }

    [Fact]
    public void AControlIsNamedByItsIdNeverItsText()
    {
        // A chip's text, and so its AutomationId, may be a file's or a contact's name.
        Breadcrumbs.Pressed(new Border { AutomationId = "Holiday photos.jpg" });
        Assert.Equal("Pressed a button", Last().Message);

        Breadcrumbs.Pressed(new Border().Named("tray.clear"));
        Assert.Equal("Pressed tray.clear", Last().Message);

        Breadcrumbs.Pressed(new Border { AutomationId = "Alice Smith" }, symbol: "trash");
        Assert.Equal("Pressed trash", Last().Message);
        Assert.Equal(CrumbKind.Action, Last().Kind);
        Assert.Equal("ui.click", Last().Category);
    }

    [Fact]
    public void AControlInsideANamedOneGoesByItsName()
    {
        var label = new Label { Text = "Send to" };
        _ = new Border { Content = label }.Tour("tray.send-to");
        Breadcrumbs.Pressed(label);
        Assert.Equal("Pressed tray.send-to", Last().Message);

        // A breadcrumb name over a tour's, and a name too long to be an id passed over.
        var inner = new Border().Named(new string('x', 100));
        _ = new Border { Content = inner }.Named("calendar.day").Tour("calendar.tour");
        Breadcrumbs.Pressed(inner);
        Assert.Equal("Pressed calendar.day", Last().Message);
    }

    [Fact]
    public void ASwitchAChoiceAndANumberSayWhatTheyWereSetTo()
    {
        Breadcrumbs.Toggled(new Switch(), true, "bolt.fill");
        Assert.Equal("Switched on bolt.fill", Last().Message);

        // A choice by its place: its words may be a calendar's name.
        Breadcrumbs.Picked(new Border { AutomationId = "Work" }, 2);
        Assert.Equal("Picked in a row of choices", Last().Message);
        Assert.Equal("2", Last().Data!["index"]);

        Breadcrumbs.Set(new Stepper(), 12.5, "timer");
        Assert.Equal("Set timer", Last().Message);
        Assert.Equal("12.5", Last().Data!["value"]);
    }

    [Fact]
    public void UsageNotSharedIsStillOnTheTrail()
    {
        // Nothing listens to the usage source here, as with Share usage data off.
        Usage.Action("deck/media.play", ("from", "phone"), ("empty", null));
        var crumb = Last();
        Assert.Equal(CrumbKind.Action, crumb.Kind);
        Assert.Equal("deck/media.play", crumb.Message);
        Assert.Equal("phone", crumb.Data!["from"]);
        Assert.False(crumb.Data.ContainsKey("empty"));

        Usage.Screen("tab/tray");
        Assert.Equal(CrumbKind.Navigation, Last().Kind);
    }

    [Fact]
    public void NobodyListeningCostsNothingAndNeverThrows()
    {
        Breadcrumbs.Listen(null);
        Assert.False(Breadcrumbs.IsListening);
        Breadcrumbs.Pressed((BindableObject?)null);
        Breadcrumbs.Listen(_ => throw new InvalidOperationException());
        Breadcrumbs.Toggled(new Switch(), false);
    }
}

/// <summary>What Glint keeps on the trail, as the feedback library sets it up.</summary>
public sealed class GlintBreadcrumbTests
{
    [Fact]
    public void ARequestKeepsOnlyWhereItWent()
    {
        var crumb = GlintBreadcrumbs.Scrub(new Breadcrumb
        {
            Type = BreadcrumbType.Http,
            Category = "http",
            Message = "PROPFIND https://dav.example.com/calendars/alice/work [207]",
            Data = new() { ["method"] = "PROPFIND", ["url"] = "https://dav.example.com:8443/calendars/alice/work", ["status_code"] = "207", ["duration_ms"] = "12" }
        })!;
        Assert.Equal("PROPFIND https://dav.example.com:8443 [207]", crumb.Message);
        Assert.False(crumb.Data!.ContainsKey("url"));
        Assert.Equal("https://dav.example.com:8443", crumb.Data["host"]);
        Assert.Equal("12", crumb.Data["duration_ms"]);
    }

    [Fact]
    public void GlintsOwnLogsGoAndTheWordingAloneStays()
    {
        Assert.Null(GlintBreadcrumbs.Scrub(new Breadcrumb { Type = BreadcrumbType.Log, Category = "Notcho.Services.TrayService", Message = "Couldn't keep /Users/alice/Secret.pdf" }));
        var kept = new Breadcrumb { Type = BreadcrumbType.Log, Category = LogTemplates.Category, Message = "Couldn't keep {Path}" };
        Assert.Same(kept, GlintBreadcrumbs.Scrub(kept));

        var options = new GlintOptions();
        GlintBreadcrumbs.Configure(options);
        Assert.Equal(LogLevel.None, options.Breadcrumbs.MinimumLogLevel);
    }

    [Fact]
    public void ALogIsKeptByItsWordingNeverItsValues()
    {
        var trail = new List<Breadcrumb>();
        var options = new GlintOptions
        {
            BeforeBreadcrumb = crumb =>
            {
                lock (trail)
                    trail.Add(crumb);
                return crumb;
            }
        };
        using var provider = new LogTemplates();
        LogTemplates.Target = new GlintClient(options, []);
        try
        {
            var notcho = provider.CreateLogger("Notcho.Services.TrayService");
            notcho.LogInformation("Couldn't keep {Path}", "/Users/alice/Secret.pdf");
            notcho.LogDebug("Too fine to keep {Thing}", "x");
            var other = provider.CreateLogger("Some.Library");
            other.LogInformation("Chatter {Value}", 1);
            other.LogWarning(new IOException("disk"), "Went wrong with {Name}", "Alice");
        }
        finally
        {
            LogTemplates.Target = null;
        }

        Assert.Equal(["Couldn't keep {Path}", "Went wrong with {Name}"], trail.Select(c => c.Message));
        Assert.DoesNotContain(trail, c => c.Message!.Contains("alice", StringComparison.OrdinalIgnoreCase));
        Assert.Equal("IOException", trail[1].Data!["exception"]);
        Assert.Equal(EventLevel.Warning, trail[1].Level);
    }
}
