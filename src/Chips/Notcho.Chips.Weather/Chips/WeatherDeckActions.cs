using Notcho.Services;
using Notcho.Services.Deck;
using static Notcho.Services.Deck.DeckKit;

namespace Notcho.Chips;

/// <summary>
/// The weather on a key: a place's temperature now, drawn large, with the place under it. A press shows that place on
/// the Weather tab. The id is saved in deck layouts: never renamed.
/// </summary>
sealed class WeatherDeckActions : IDeckActionSource
{
    /// <summary>The place a key follows when it names none: whichever the tab shows.</summary>
    const string TabsPlace = "";

    readonly WeatherService weather;
    readonly IServiceProvider services;
    readonly WeatherDeckActionsLocalized l;
    readonly IReadOnlyList<DeckAction> actions;

    public WeatherDeckActions(WeatherService weather, IServiceProvider services, WeatherDeckActionsLocalized l)
    {
        this.weather = weather;
        this.services = services;
        this.l = l;
        this.actions = this.Build().ToList();
        weather.Changed += (_, _) => this.Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>With the other live keys, after the deck's own and before Presentation's.</summary>
    public int Order => 82;

    public event EventHandler? Changed;

    public IEnumerable<DeckAction> Actions => this.actions;

    IEnumerable<DeckAction> Build()
    {
        DeckParameter place = new("place", this.l.Place, DeckParameterKind.Choice, TabsPlace)
        {
            Choices = () => [new DeckChoice(TabsPlace, this.l.TabsPlace), .. this.weather.Places.Select(p => new DeckChoice(p.Key, p.Name))]
        };
        yield return new DeckAction
        {
            Id = "weather.now", Name = this.l.WeatherNow, Group = this.l.GroupLive, Look = Look("cloud", null, Blue), Parameters = [place],
            Run = (k, _) => Done(() =>
            {
                if (this.PlaceOf(k) is { } shown)
                    this.weather.Select(shown);
                this.services.GetRequiredService<INotches>().OpenPinned("Weather");
            }),
            State = k => this.PlaceOf(k) is { } p && this.weather.ReportFor(p) is { } report
                ? new DeckActionState(false, p.Name, WeatherService.Degrees(report.Temperature))
                : DeckActionState.Off,
            Describe = k => this.PlaceOf(k)?.Name ?? this.l.Weather
        };
    }

    /// <summary>The key's place, or the tab's when it names none (or one that's since been removed).</summary>
    WeatherPlace? PlaceOf(Deck.DeckKey key)
        => key.Parameter("place") is { } wanted && this.weather.Places.FirstOrDefault(p => p.Key == wanted) is { } found
            ? found
            : this.weather.SelectedPlace;
}
