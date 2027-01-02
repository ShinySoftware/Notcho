using Microsoft.Extensions.Logging.Abstractions;
using Notcho.Chips;
using Notcho.Deck;
using Notcho.Services;
using Notcho.Services.Deck;
using static Notcho.Core.Tests.DrawTests;

namespace Notcho.Core.Tests;

/// <summary>
/// Quick buttons: any action as a button under every tab or on the closed notch, kept as bindings in the one store, drawn
/// as the action says and pressed as a Deck key is; and the quick tools once picked carried over to them.
/// </summary>
public class QuickButtonsTests
{
    /// <summary>A stateful action whose state, button and panel folding the test sets.</summary>
    sealed class Lit(string id, string? symbol = null, bool folds = false)
    {
        public bool On { get; set; }
        public bool Available { get; set; } = true;
        public int Runs { get; private set; }
        public List<string?> Tools { get; } = [];

        public DeckAction Action => new()
        {
            Id = id, Name = id, Group = "Test", Look = DeckKit.Look("home", "star", "#FF0000", stateful: true),
            Available = () => this.Available,
            Parameters = [new DeckParameter("tool", "Tool", DeckParameterKind.Choice, "pen")],
            Run = (k, _) => DeckKit.Done(() =>
            {
                this.Runs++;
                this.Tools.Add(k.Parameter("tool"));
            }),
            State = _ => new DeckActionState(this.On),
            Button = symbol == null ? _ => null : _ => new ActionButton(symbol, Colors.Blue),
            FoldsPanel = folds,
            Describe = k => k.Parameter("tool") ?? id
        };
    }

    static async Task<(PressRig Rig, QuickToolsService Buttons)> Make(params Lit[] actions)
    {
        var rig = await PressRig.Make(actions.Select(a => (Func<DeckAction>)(() => a.Action)), null, []);
        rig.Settings.ClickToOpen = true;
        return (rig, new QuickToolsService(rig.Presses, rig.Settings, rig.Host, NullLogger<QuickToolsService>.Instance));
    }

    [Fact]
    public async Task AButton_IsAnyAction_InItsPlace_InTheStoresOrder()
    {
        var timer = new Lit("timer.toggle", "timer");
        var draw = new Lit("draw.tool");
        var (_, buttons) = await Make(timer, draw);

        buttons.Add(PressTriggers.ButtonBar, "draw.tool", new Dictionary<string, string> { ["tool"] = "arrow" });
        buttons.Add(PressTriggers.ButtonNotch, "timer.toggle");
        buttons.Add(PressTriggers.ButtonBar, "timer.toggle");

        Assert.Equal(["draw.tool", "timer.toggle"], buttons.Bar.Select(b => b.ActionId));
        Assert.Equal(["timer.toggle"], buttons.Notch.Select(b => b.ActionId));
        // Its words are its key's, its look the action's symbol, else its Deck icon in its accent.
        var arrow = buttons.Bar[0];
        Assert.Equal(("draw.tool: arrow", null, "home"), (arrow.Name, arrow.Symbol, arrow.Icon));
        Assert.Equal(Color.FromArgb("#FF0000").ToArgbHex(), arrow.Tint.ToArgbHex());
        Assert.Equal(("timer", Colors.Blue.ToArgbHex()), (buttons.Bar[1].Symbol, buttons.Bar[1].Tint.ToArgbHex()));
    }

    [Fact]
    public async Task AButton_LightsWhileItsActionIsOn_AndGoesWithIt()
    {
        var timer = new Lit("timer.toggle");
        var (rig, buttons) = await Make(timer);
        buttons.Add(PressTriggers.ButtonBar, "timer.toggle");
        var before = QuickToolsService.KeyOf(buttons.Bar);

        timer.On = true;
        var lit = Assert.Single(buttons.Bar);
        Assert.True(lit.IsOn);
        Assert.Equal("star", lit.Icon);
        Assert.NotEqual(before, QuickToolsService.KeyOf(buttons.Bar));

        timer.Available = false;
        Assert.Empty(buttons.Bar);
        Assert.Single(buttons.All);
    }

    [Fact]
    public async Task TheNotchsButtons_ShowOnlyWhileItOpensOnAClick()
    {
        var timer = new Lit("timer.toggle");
        var (rig, buttons) = await Make(timer);
        buttons.Add(PressTriggers.ButtonNotch, "timer.toggle");
        Assert.Single(buttons.Notch);

        rig.Settings.ClickToOpen = false;

        Assert.Empty(buttons.Notch);
    }

    [Fact]
    public async Task APress_TapsTheAction_WithItsParameters_FoldingThePanelOnlyAsItStarts()
    {
        var draw = new Lit("draw.tool", folds: true);
        var (_, buttons) = await Make(draw);
        var id = buttons.Add(PressTriggers.ButtonBar, "draw.tool", new Dictionary<string, string> { ["tool"] = "arrow" })!.Id;
        var folded = 0;

        buttons.Press(id, "bar", () => folded++);
        draw.On = true;
        buttons.Press(id, "bar", () => folded++);

        Assert.Equal(2, draw.Runs);
        Assert.Equal(["arrow", "arrow"], draw.Tools);
        Assert.Equal(1, folded);
    }

    [Fact]
    public async Task AButton_MovesBetweenPlaces_AndAmongItsOwn()
    {
        var (_, buttons) = await Make(new Lit("a"), new Lit("b"), new Lit("c"));
        var a = buttons.Add(PressTriggers.ButtonBar, "a")!.Id;
        buttons.Add(PressTriggers.ButtonNotch, "b");
        var c = buttons.Add(PressTriggers.ButtonBar, "c")!.Id;

        buttons.Shift(c, -1);
        Assert.Equal(["c", "a"], buttons.Bar.Select(b => b.ActionId));
        buttons.Shift(c, -1);
        Assert.Equal(["c", "a"], buttons.Bar.Select(b => b.ActionId));

        buttons.MoveTo(a, PressTriggers.ButtonNotch);
        Assert.Equal(["c"], buttons.Bar.Select(b => b.ActionId));
        Assert.Equal(["b", "a"], buttons.Notch.Select(b => b.ActionId));

        buttons.Remove(a);
        Assert.Equal(["b"], buttons.Notch.Select(b => b.ActionId));
    }

    [Fact]
    public void TheQuickToolsPicked_BecomeButtons_ADrawToolsThroughDraw()
    {
        var draw = new DrawPressMigration(Bound(new DrawSettings()));

        var moved = PressesMigration.Buttons([draw], ["capture.area", "draw.arrow", "draw.clear"], ["timer.toggle"], []);

        Assert.Equal(
        [
            (PressTriggers.ButtonBar, "bar", "capture.area", (string?)null),
            (PressTriggers.ButtonBar, "bar", "draw.tool", "arrow"),
            (PressTriggers.ButtonBar, "bar", "draw.clear", null),
            (PressTriggers.ButtonNotch, "notch", "timer.toggle", null)
        ], moved.Select(b => (b.Trigger, b.Place, b.ActionId, b.Parameter("tool"))));
        Assert.Equal(["b-1", "b-2", "b-3", "b-4"], moved.Select(b => b.Id));
    }

    [Fact]
    public async Task TheQuickToolsPicked_AreCarriedOverOnce_LeavingTheSettings()
    {
        var stored = new MemorySettings();
        var first = new AppSettings();
        first.Bind(stored);
        first.QuickToolsBar = ["timer.toggle"];

        var rig = await PressRig.Make([() => new Lit("timer.toggle").Action], stored, []);
        Assert.Equal(["timer.toggle"], rig.Presses.All.Where(b => PressTriggers.IsButton(b.Trigger)).Select(b => b.ActionId));
        Assert.Equal(["timer.toggle"], rig.Settings.QuickToolsBar);

        await rig.Presses.StopAsync(CancellationToken.None);
        var again = await PressRig.Make([() => new Lit("timer.toggle").Action], stored, []);
        Assert.Single(again.Presses.All, b => PressTriggers.IsButton(b.Trigger));
    }

    static T Bound<T>(T settings) where T : ChipSettings
    {
        settings.Bind(new MemorySettings());
        return settings;
    }
}
