using Notcho.Services;
using Notcho.Views;
using static Notcho.Chips.SettingsKit;
using CommandCell = Shiny.Maui.Controls.Cells.CommandCell;
using CustomCell = Shiny.Maui.Controls.Cells.CustomCell;
using EntryCell = Shiny.Maui.Controls.Cells.EntryCell;
using LabelCell = Shiny.Maui.Controls.Cells.LabelCell;
using TableSection = Shiny.Maui.Controls.Sections.TableSection;

namespace Notcho.Pages;

/// <summary>
/// Settings ▸ World Clock: the cities on the tab, each moved up or down or removed, and a search of the bundled cities
/// (and every time zone by name) to add another; and, where there's a voice, the one city whose time is announced.
/// </summary>
sealed class WorldClockPage : ChipSettingsPage
{
    const int MostResults = 8;

    readonly WorldClockService clocks;
    readonly WorldClockSettings settings;
    readonly WorldClockAnnouncer announcer;
    readonly WorldClockPageLocalized l;
    SettingsPageHost page = null!;
    // Kept across rebuilds, as the Stocks page keeps its box: what was searched for, so its results stay listed.
    static string searchText = "";

    public WorldClockPage(WorldClockService clocks, WorldClockSettings settings, WorldClockAnnouncer announcer, WorldClockPageLocalized l)
    {
        this.clocks = clocks;
        this.settings = settings;
        this.announcer = announcer;
        this.l = l;
    }

    public override string Id => "WorldClock";
    public override string Title => this.l.WorldClock;
    public override string Keywords => this.l.Keywords;
    public override string? Description => this.l.Description;
    public override SettingsGroup Group => SettingsGroup.Glance;

    public override void Build(IList<TableSection> sections, SettingsPageHost page)
    {
        this.page = page;
        var section = Section(this.l.Cities, this.l.CitiesFooter);
        var places = this.clocks.Places;
        if (places.Count == 0)
            section.Cells.Add(new LabelCell { Title = this.l.NoCities, IsSelectable = false, TitleColor = Ui.Secondary });
        for (var i = 0; i < places.Count; i++)
            section.Cells.Add(this.PlaceCell(places[i], i, places.Count));
        this.AddSearch(section);
        sections.Add(section);
        if (this.announcer.IsSupported)
            sections.Add(this.AnnounceSection());
    }

    /// <summary>
    /// Announcing: which city (picked with the speaker beside it above), how often, quiet at night, and a button to hear it.
    /// Only the city line until one is picked.
    /// </summary>
    TableSection AnnounceSection()
    {
        var section = Section(this.l.Announce, this.l.AnnounceFooter);
        var announced = this.clocks.Announced;
        section.Cells.Add(new LabelCell
        {
            Title = announced == null ? this.l.NoneAnnounced : this.l.AnnouncingFormat(announced.Name),
            IconSource = Ui.SymbolSource("speaker.wave.2.fill", 16, announced == null ? Ui.Secondary : Ui.Indigo),
            IsSelectable = false
        });
        if (announced == null)
            return section;

        var every = ChoiceCell(this.l.AnnounceEvery, "clock", Ui.Indigo,
            [(60, this.l.Hourly), (30, this.l.HalfHourly), (15, this.l.QuarterHourly)],
            this.settings.WorldClockAnnounceEvery, minutes => this.settings.WorldClockAnnounceEvery = minutes);
        every.Description = this.l.AnnounceEveryNote;
        section.Cells.Add(every);

        var quiet = Switch(this.l.QuietAtNight, "moon.fill", Ui.Purple, this.settings.WorldClockAnnounceQuiet, on => this.settings.WorldClockAnnounceQuiet = on);
        quiet.Description = this.l.QuietAtNightNote;
        section.Cells.Add(quiet);
        section.Cells.Add(Button(this.l.HearNow, () => _ = this.announcer.AnnounceNowAsync()));
        return section;
    }

    CustomCell PlaceCell(WorldClockPlace place, int index, int count)
    {
        var buttons = new HorizontalStackLayout { Spacing = 4, VerticalOptions = LayoutOptions.Center };
        if (this.announcer.IsSupported)
            buttons.Children.Add(this.AnnounceButton(place));
        if (index > 0)
            buttons.Children.Add(Ui.SymbolButton("chevron.up", () => this.Change(() => this.clocks.Move(index, -1)), 12, Ui.Secondary, this.l.MoveUp, Ui.Separator));
        if (index < count - 1)
            buttons.Children.Add(Ui.SymbolButton("chevron.down", () => this.Change(() => this.clocks.Move(index, 1)), 12, Ui.Secondary, this.l.MoveDown, Ui.Separator));
        var remove = new Button { Text = this.l.Remove, FontSize = 12, Padding = new Thickness(10, 2), VerticalOptions = LayoutOptions.Center };
        remove.Clicked += (_, _) => this.Change(() => this.clocks.Remove(index));
        buttons.Children.Add(remove);

        return new CustomCell
        {
            Title = place.Name,
            Description = Describe(place, this.l.TimeZone),
            IconSource = Ui.SymbolSource("globe", 16, Ui.Indigo),
            IsSelectable = false,
            CustomContent = buttons
        };
    }

    /// <summary>The speaker beside a city: lit for the one announced, which it stops; on any other, it moves announcing there.</summary>
    View AnnounceButton(WorldClockPlace place)
    {
        var on = this.clocks.Announced is { } announced && WorldClockSettings.AnnounceKey(announced) == WorldClockSettings.AnnounceKey(place);
        return Ui.SymbolButton(
            on ? "speaker.wave.2.fill" : "speaker.slash.fill",
            () => this.Change(() => this.clocks.Announce(on ? null : place)),
            12,
            on ? Ui.Indigo : Ui.Secondary,
            on ? this.l.StopAnnouncing : this.l.AnnounceHere,
            Ui.Separator);
    }

    /// <summary>The search box, then what it found: each a row that adds its place to the tab.</summary>
    void AddSearch(TableSection section)
    {
        var box = new EntryCell
        {
            Title = this.l.FindCity,
            Placeholder = this.l.FindCityPlaceholder,
            Description = this.l.FindCityNote,
            ValueText = searchText,
            IconSource = Ui.SymbolSource("magnifyingglass", 16, Ui.Indigo)
        };
        SettingsForm.FitPlaceholder(box, this.l.FindCityPlaceholder);
        box.Completed += (_, _) =>
        {
            // Searched for as trimmed, front and back: spaces alone search for nothing.
            searchText = (box.ValueText ?? "").Trim();
            this.page.RebuildPage();
        };
        section.Cells.Add(box);

        if (searchText.Length == 0)
            return;
        var found = WorldCities.Search(searchText, MostResults);
        if (found.Count == 0)
            section.Cells.Add(new LabelCell { Title = this.l.NoMatch, IsSelectable = false, TitleColor = Ui.Orange });
        foreach (var place in found)
        {
            section.Cells.Add(new CommandCell
            {
                Title = place.Name,
                Description = Describe(place, this.l.TimeZone),
                IconSource = Ui.SymbolSource("plus.circle.fill", 16, Ui.Green),
                Command = new Command(() =>
                {
                    searchText = "";
                    this.Change(() => this.clocks.Add(place));
                })
            });
        }
    }

    void Change(Action change)
    {
        change();
        this.page.RebuildPage();
    }

    /// <summary>"Japan · Asia/Tokyo · UTC+09:00" for a city; "Time zone · …" for a zone picked by name.</summary>
    static string Describe(WorldClockPlace place, string timeZone)
    {
        var city = WorldCities.All.FirstOrDefault(c => c.Zone == place.Zone && c.Name == place.Name && place.Latitude != null);
        var offset = WorldCities.Zone(place.Zone) is { } zone ? Offset(zone.GetUtcOffset(DateTimeOffset.UtcNow)) : "";
        return String.Join(" · ", new[] { city?.Country ?? timeZone, place.Zone, offset }.Where(s => s.Length > 0));
    }

    static string Offset(TimeSpan offset)
        => offset == TimeSpan.Zero ? "UTC" : $"UTC{(offset < TimeSpan.Zero ? "-" : "+")}{offset.Duration():hh\\:mm}";
}
