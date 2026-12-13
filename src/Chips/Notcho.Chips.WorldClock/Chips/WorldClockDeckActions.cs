using Notcho.Services;
using Notcho.Services.Deck;
using static Notcho.Services.Deck.DeckKit;

namespace Notcho.Chips;

/// <summary>
/// A city's time on a key, drawn large, with the city under it; a press opens the World Clock. The id is saved in deck
/// layouts: never renamed.
/// </summary>
sealed class WorldClockDeckActions : IDeckActionSource
{
    /// <summary>The city a key follows when it names none: the first on the World Clock.</summary>
    const string FirstCity = "";

    readonly WorldClockService clock;
    readonly IServiceProvider services;
    readonly WorldClockDeckActionsLocalized l;
    readonly IReadOnlyList<DeckAction> actions;

    public WorldClockDeckActions(WorldClockService clock, IServiceProvider services, WorldClockDeckActionsLocalized l)
    {
        this.clock = clock;
        this.services = services;
        this.l = l;
        this.actions = this.Build().ToList();
        clock.Changed += (_, _) => this.Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>With the other live keys.</summary>
    public int Order => 82;

    public event EventHandler? Changed;

    public IEnumerable<DeckAction> Actions => this.actions;

    /// <summary>How a key names its city: the name and the zone, so two cities of one name stay apart.</summary>
    internal static string KeyOf(WorldClockPlace place) => $"{place.Name}|{place.Zone}";

    IEnumerable<DeckAction> Build()
    {
        DeckParameter city = new("city", this.l.City, DeckParameterKind.Choice, FirstCity)
        {
            Choices = () => [new DeckChoice(FirstCity, this.l.FirstCity), .. this.clock.Places.Select(p => new DeckChoice(KeyOf(p), p.Name))]
        };
        yield return new DeckAction
        {
            Id = "worldclock.time", Name = this.l.CityTime, Group = this.l.GroupLive, Look = Look("clock", null, Blue), Parameters = [city],
            Run = (_, _) => Done(() => this.services.GetRequiredService<INotches>().OpenPinned("WorldClock")),
            // The city's clock now, not the converter's planned time: a key is a clock.
            State = k => this.PlaceOf(k) is { } p && WorldClockService.At(p, DateTimeOffset.UtcNow, this.clock.Here) is { } at
                ? new DeckActionState(false, p.Name, at.Local.ToString("t"))
                : DeckActionState.Off,
            Describe = k => this.PlaceOf(k)?.Name ?? this.l.Clock
        };
    }

    /// <summary>The key's city, or the first when it names none (or one that's since been removed); null with no cities.</summary>
    WorldClockPlace? PlaceOf(Deck.DeckKey key)
        => key.Parameter("city") is { } wanted && this.clock.Places.FirstOrDefault(p => KeyOf(p) == wanted) is { } found
            ? found
            : this.clock.Places.FirstOrDefault();
}
