using Notcho.Pages;
using Notcho.Services;
using Notcho.Views;

namespace Notcho.Chips;

/// <summary>
/// World Clock: the time in the cities you pick, with the sun up or down there, a slider for planning a meeting across
/// them, the first cities on the plate, and one city's time announced aloud. All worked out here from the system's time
/// zones; nothing is fetched.
/// </summary>
public sealed class WorldClockChip : NotchoChip
{
    public override string Id => "worldclock";

    public override void Configure(ChipBuilder chip)
    {
        chip.Services.AddWorldClockChipServices();
        chip.Services.AddStronglyTypedLocalizations();
        chip.Settings<WorldClockSettings>();
        chip.Tab<WorldClockTab>(t =>
        {
            t.Id = "WorldClock";
            t.Symbol = "globe";
            t.Name = sp => sp.GetRequiredService<WorldClockChipLocalized>().WorldClock;
            t.Keywords = sp => sp.GetRequiredService<WorldClockChipLocalized>().WorldClockKeywords;
            t.Group = TabGroup.Now;
            t.GroupOrder = 5;
            t.RebuildOn<WorldClockService>((s, h) => s.Changed += h, (s, h) => s.Changed -= h);
            // Opened afresh: the time now, not a meeting planned the last time it was open.
            t.OnOpen = sp => sp.GetRequiredService<WorldClockService>().PlanMinutes = null;
        });
        chip.SettingsPage<WorldClockPage>();
        chip.Item<WorldClockItem>();
        chip.DeckActions<WorldClockDeckActions>();
        chip.Lifecycle<WorldClockAnnouncer>();
    }
}

/// <summary>The World Clock tab's first cities and the time there, on the plate: one on a small plate, two from Medium up.</summary>
sealed class WorldClockItem : NotchItem
{
    readonly WorldClockService clocks;
    readonly TimeProvider time;
    readonly WorldClockChipLocalized l;

    public WorldClockItem(WorldClockService clocks, TimeProvider time, WorldClockChipLocalized l)
    {
        this.clocks = clocks;
        this.time = time;
        this.l = l;
        clocks.Changed += (_, _) => this.RaiseChanged();
    }

    public override string Id => "WorldClock";
    public override string Name => this.l.ItemWorldClock;
    public override string Symbol => "globe";
    public override Color Color => Ui.Indigo;
    public override string Tab => "WorldClock";
    public override int? PlateSettingsOrder => 25;
    public override string? PlateSettingsNote => this.l.PlateWorldClockNote;

    public override string Key => String.Join(',', this.clocks.Places.Take(2).Select(p => p.Zone + "|" + p.Name));

    /// <summary>The first city's time; with its name when medium, and the second city's when large.</summary>
    public override PeekPart? Widget(PeekKit kit, WidgetSize size)
    {
        var places = this.clocks.Places.Take(size == WidgetSize.Large ? 2 : 1).ToList();
        if (places.Count == 0 || (size == WidgetSize.Large && places.Count < 2))
            return base.Widget(kit, size);
        PeekPart? all = null;
        foreach (var place in places)
        {
            var lead = all == null ? PeekKit.Icon("globe", Ui.Indigo) : null;
            PeekPart part;
            Label clock;
            if (lead != null)
            {
                var row = PeekKit.Row(lead, this.Clock(place), Ui.Text, out var width, out clock, Widest);
                part = new PeekPart(row, width);
            }
            else
            {
                clock = PeekKit.Text(this.Clock(place), PeekKit.RightTextSize, Ui.Text, PeekKit.TextWidth(Widest));
                clock.VerticalOptions = LayoutOptions.Center;
                part = new PeekPart(clock, clock.WidthRequest);
            }
            kit.Follow(() => clock.Text = this.Clock(place));
            if (size > WidgetSize.Small)
                part = PeekKit.More(part, place.Name, out _, most: 90);
            all = all == null ? part : PeekKit.Beside(all, part);
        }
        return all;
    }

    public override View? Plate(PlateKit kit)
    {
        var places = this.clocks.Places.Take(kit.M.TwoLines ? 2 : 1).ToList();
        if (places.Count == 0)
            return null;

        var body = new HorizontalStackLayout { Spacing = kit.M.Spacing * 1.5, VerticalOptions = LayoutOptions.Center, Children = { kit.Symbol("globe", Ui.Indigo) } };
        foreach (var place in places)
        {
            var clock = kit.Main(this.Clock(place), width: kit.Widest(Widest, kit.M.Title) + 8);
            body.Children.Add(kit.Lines(clock.Centered(), kit.Sub(place.Name).Centered()));
            kit.Tick(() => clock.Text = this.Clock(place));
        }
        return kit.Tile(this, body);
    }

    /// <summary>The widest a clock here can read, in this language's time format, so a ticking tile never outgrows its room.</summary>
    static string Widest => new DateTime(2000, 1, 1, 22, 58, 0).ToString("t") + " -1";

    /// <summary>The time there now, with "+1" or "-1" when it's another day there than here.</summary>
    string Clock(WorldClockPlace place)
    {
        if (this.clocks.At(place, this.time.GetUtcNow()) is not { } at)
            return "--:--";
        var text = at.Local.ToString("t");
        return at.Days == 0 ? text : $"{text} {(at.Days > 0 ? "+" : "")}{at.Days}";
    }
}
