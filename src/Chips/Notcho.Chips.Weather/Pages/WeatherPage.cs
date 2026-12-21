using Notcho.Chips;
using Notcho.Platform;
using Notcho.Services;
using Notcho.Views;
using static Notcho.Chips.SettingsKit;
using ButtonCell = Shiny.Maui.Controls.Cells.ButtonCell;
using CommandCell = Shiny.Maui.Controls.Cells.CommandCell;
using RadioCell = Shiny.Maui.Controls.Cells.RadioCell;
using CellBase = Shiny.Maui.Controls.Cells.CellBase;
using CustomCell = Shiny.Maui.Controls.Cells.CustomCell;
using EntryCell = Shiny.Maui.Controls.Cells.EntryCell;
using LabelCell = Shiny.Maui.Controls.Cells.LabelCell;
using SwitchCell = Shiny.Maui.Controls.Cells.SwitchCell;
using TableSection = Shiny.Maui.Controls.Sections.TableSection;
using Slider = Shiny.Maui.Controls.Slider;

namespace Notcho.Pages;

sealed class WeatherPage : ChipSettingsPage
{
    readonly WeatherSettings settings;
    readonly WeatherService weather;
    readonly WeatherPageLocalized l;
    SettingsPageHost page = null!;

    public WeatherPage(WeatherSettings settings, WeatherService weather, Notcho.Pages.WeatherPageLocalized l)
    {
        this.settings = settings;
        this.weather = weather;
        this.l = l;
    }

    public override string Id => "Weather";
    public override string Title => this.l.Weather;
    public override string Keywords => this.l.Keywords;
    public override string? Description => this.l.Description;
    public override SettingsGroup Group => SettingsGroup.Glance;
    public override int Order => 50;
    public override bool ShowsInPanel => Ui.Platform.CanTypeInPanel;

    public override void Build(IList<TableSection> sections, SettingsPageHost page)
    {
        this.page = page;
        // Nothing to ask for where the platform can't locate: the places are the whole story.
        if (!this.weather.IsLocationUnavailable || this.weather.LocationProblem is { CanRetry: true })
            sections.Add(this.WeatherSection(this.settings, this.weather));
        sections.Add(this.TemperatureSection(this.settings, this.weather));
        sections.Add(this.PlacesSection(this.settings, this.weather));
    }
    // Kept across rebuilds of the page: the AppKit head never realises rows added to a page already on screen, so a
    // changed list is a fresh page, and the search must survive that.
    static string searchText = "";
    static IReadOnlyList<WeatherPlace> searchResults = [];

    TableSection WeatherSection(WeatherSettings settings, WeatherService weather)
    {
        // On Windows and Linux your location's name comes from OpenStreetMap, whose terms ask for this wherever
        // it's shown. The Mac names it with Apple's geocoder.
        var section = Section(this.l.Weather, OperatingSystem.IsMacOS() ? null : this.l.WeatherAttributionFormat(Shiny.Locations.NominatimOptions.Attribution));

        // Set once what it changes is made, below.
        Func<Task> ask = () => Task.CompletedTask;
        var allow = Button(this.l.AllowLocation, () => _ = ask());
        var showAllow = Optional(allow, false);
        SwitchCell? here = null;
        // The location access note and button that go with the switch.
        void ShowAccess(bool on)
        {
            var problem = on ? weather.LocationProblem : null;
            // With the command to run, where there's one: the tab has it to copy.
            here!.Description = String.Join("\n", new[] { problem?.Text, problem?.Command }.OfType<string>());
            showAllow(on && (problem?.CanRetry ?? !weather.IsLocationAuthorized));
        }
        async Task Ask()
        {
            here!.Description = this.l.LookingForYou;
            showAllow(false);
            await weather.UseMyLocationAsync();
            ShowAccess(settings.WeatherUseCurrentLocation);
        }
        ask = Ask;
        here = Switch(this.l.WeatherHere, "location.fill", Ui.Blue, settings.WeatherUseCurrentLocation, v =>
        {
            settings.WeatherUseCurrentLocation = v;
            _ = weather.RefreshAsync(force: true);
            if (v)
                _ = Ask();
            else
                ShowAccess(v);
        });
        ShowAccess(settings.WeatherUseCurrentLocation);
        section.Cells.Add(here);
        section.Cells.Add(allow);
        return section;
    }

    TableSection TemperatureSection(WeatherSettings settings, WeatherService weather)
    {
        var section = Section(this.l.TemperatureTitle, this.l.TemperatureFooter);
        foreach (var (key, text) in new[] { ("auto", this.l.TemperatureAuto), ("c", this.l.Celsius), ("f", this.l.Fahrenheit), ("both", this.l.TemperatureBoth) })
            section.Cells.Add(new RadioCell { Title = text, Value = key });

        RadioCell.SetSelectedValue(section, settings.TemperatureUnit);
        section.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == RadioCell.SelectedValueProperty.PropertyName && RadioCell.GetSelectedValue(section) is string key && key != settings.TemperatureUnit)
                weather.SetUnit(key);
        };
        return section;
    }

    TableSection PlacesSection(WeatherSettings settings, WeatherService weather)
    {
        var places = settings.WeatherPlaces;
        var section = Section(this.l.PlacesTitle, places.Count == 0 ? this.l.NoPlaces : this.l.PlacesFooter);

        foreach (var place in places)
        {
            var remove = new Button { Text = this.l.Remove, FontSize = 12, Padding = new Thickness(10, 2), VerticalOptions = LayoutOptions.Center };
            remove.Clicked += (_, _) =>
            {
                weather.Remove(place);
                this.page.RebuildPage();
            };
            section.Cells.Add(new CustomCell { Title = place.Name, IconSource = Ui.SymbolSource("mappin.circle.fill", 16, Ui.Red), IsSelectable = false, CustomContent = remove });
        }

        var search = new EntryCell { Title = this.l.AddCity, Placeholder = this.l.AddCityPlaceholder, ValueText = searchText, IconSource = Ui.SymbolSource("magnifyingglass", 16, Ui.Secondary) };
        async void Search()
        {
            // Searched for as trimmed, front and back: spaces alone search for nothing.
            searchText = (search.ValueText ?? "").Trim();
            if (searchText.Length == 0)
                return;
            searchResults = await weather.SearchAsync(searchText);
            if (searchResults.Count == 0)
                searchResults = [new WeatherPlace("", 0, 0)]; // a "nothing found" marker
            this.page.RebuildPage();
        }
        search.Completed += (_, _) => Search();
        section.Cells.Add(search);

        foreach (var result in searchResults)
        {
            if (result.Name.Length == 0)
            {
                section.Cells.Add(new LabelCell { Title = this.l.NothingFoundFormat(searchText), IsSelectable = false, TitleColor = Ui.Secondary });
                continue;
            }

            section.Cells.Add(new CommandCell
            {
                Title = result.Name,
                IconSource = Ui.SymbolSource("plus.circle.fill", 16, Ui.Green),
                ShowArrow = false,
                Command = new Command(() =>
                {
                    weather.Add(result);
                    searchText = "";
                    searchResults = [];
                    this.page.RebuildPage();
                })
            });
        }
        return section;
    }
}
