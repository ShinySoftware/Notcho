using Notcho.Services;

namespace Notcho.Core.Tests;

/// <summary>Several plates: today's kept as it was, added ones' lines, and the rules for where a plate may go.</summary>
public class PlateSettingsTests
{
    static AppSettings Settings()
    {
        var app = new AppSettings();
        app.Bind(new DrawTests.MemorySettings());
        return app;
    }

    [Fact]
    public void TodaysPlateReadsTheSettingsItAlwaysHad()
    {
        var app = Settings();
        app.PlateOn = true;
        app.PlateEdge = PlateEdge.Left;
        app.PlateItems = ["Clock", "Cpu"];
        var first = new FirstPlateSettings(app);
        Assert.Equal(PlateSettings.FirstId, first.Id);
        Assert.True(first.On);
        Assert.Equal(PlateEdge.Left, first.Edge);
        Assert.Equal(["Clock", "Cpu"], first.Items);
        Assert.Empty(app.AddedPlates);
    }

    [Fact]
    public void AnAddedPlateKeepsItsOwnLines()
    {
        var app = Settings();
        var plate = new AddedPlateSettings(app, "plate-2");
        plate.On = true;
        plate.Items = ["Clock", "Battery"];
        plate.Edge = PlateEdge.Right;
        plate.Size = PlateSize.Large;
        plate.Fill = NotchFill.Frosted;
        plate.ShowDelay = 300;

        var again = new AddedPlateSettings(app, "plate-2");
        Assert.True(again.On);
        Assert.Equal(["Clock", "Battery"], again.Items);
        Assert.Equal(PlateEdge.Right, again.Edge);
        Assert.Equal(PlateSize.Large, again.Size);
        Assert.Equal(NotchFill.Frosted, again.Fill);
        Assert.Equal(300, again.ShowDelay);
        // The place is this computer's, apart from what syncs.
        Assert.Single(app.AddedPlates);
        Assert.Single(app.AddedPlatePlaces);
        Assert.Contains(nameof(AppSettings.AddedPlatePlaces), app.MachineKeys);
        Assert.DoesNotContain(nameof(AppSettings.AddedPlates), app.MachineKeys);
        // Today's plate is untouched.
        Assert.False(app.PlateOn);
    }

    [Fact]
    public void FloatingPlacesAreKeptApart()
    {
        var app = Settings();
        var first = new FirstPlateSettings(app);
        var added = new AddedPlateSettings(app, "plate-2");
        first.FloatingPositions = new Dictionary<string, Point> { [""] = new(10, 20) };
        added.FloatingPositions = new Dictionary<string, Point> { [""] = new(30, 40) };
        Assert.Equal(new Point(10, 20), first.FloatingPositions[""]);
        Assert.Equal(new Point(30, 40), added.FloatingPositions[""]);
    }

    [Fact]
    public void IdsCountOnFromTwo()
    {
        Assert.Equal("plate-2", PlateSettings.NextId([]));
        Assert.Equal("plate-3", PlateSettings.NextId(["plate-2"]));
        Assert.Equal("plate-2", PlateSettings.NextId(["plate-3"]));
    }

    [Fact]
    public void OneDockedPlateAnEdgeAndNeverANewOneAtTheTop()
    {
        var app = Settings();
        var first = new FirstPlateSettings(app) { On = true, Edge = PlateEdge.Bottom, Position = PlatePosition.AboveDock };
        var added = new AddedPlateSettings(app, "plate-2") { On = true, Edge = PlateEdge.Left, Position = PlatePosition.AboveDock };
        IPlateSettings[] all = [first, added];

        Assert.Equal([PlateEdge.Left, PlateEdge.Right], PlateSettings.FreeEdges(added, all));
        Assert.Equal([PlateEdge.Bottom, PlateEdge.Right], PlateSettings.FreeEdges(first, all));

        // Floating takes no edge.
        added.Position = PlatePosition.Floating;
        Assert.Equal([PlateEdge.Bottom, PlateEdge.Left, PlateEdge.Right], PlateSettings.FreeEdges(first, all));
    }

    [Fact]
    public void APlateAlreadyAtTheTopKeepsIt()
    {
        var app = Settings();
        var first = new FirstPlateSettings(app) { On = true, Edge = PlateEdge.Top };
        Assert.Contains(PlateEdge.Top, PlateSettings.FreeEdges(first, [first]));
    }

    [Fact]
    public void ANewPlateGoesWhereThereIsRoom()
    {
        var app = Settings();
        var first = new FirstPlateSettings(app) { On = true, Edge = PlateEdge.Bottom };
        Assert.Equal((PlateEdge.Left, PlatePosition.AboveDock), PlateSettings.PlaceForNew([first]));
        var left = new AddedPlateSettings(app, "plate-2") { On = true, Edge = PlateEdge.Left };
        var right = new AddedPlateSettings(app, "plate-3") { On = true, Edge = PlateEdge.Right };
        Assert.Equal((PlateEdge.Bottom, PlatePosition.Floating), PlateSettings.PlaceForNew([first, left, right]));
    }

    [Fact]
    public void AnAddedPlateHearsOnlyItsOwnLists()
    {
        var added = new AddedPlateSettings(Settings(), "plate-2");
        Assert.Equal(PlateChange.Restyled, added.ChangeOf(nameof(AppSettings.AddedPlates)));
        Assert.Equal(PlateChange.None, added.ChangeOf(nameof(AppSettings.PlateItems)));
        var first = new FirstPlateSettings(Settings());
        Assert.Equal(PlateChange.None, first.ChangeOf(nameof(AppSettings.AddedPlates)));
        Assert.Equal(PlateChange.OnOff, first.ChangeOf(nameof(AppSettings.PlateOn)));
    }
}
