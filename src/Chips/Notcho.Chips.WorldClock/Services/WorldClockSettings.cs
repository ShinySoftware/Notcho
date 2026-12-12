using System.Globalization;

namespace Notcho.Services;

/// <summary>The World Clock's settings: the places on its tab, in order, and the one city whose time is announced.</summary>
public sealed class WorldClockSettings : ChipSettings
{
    /// <summary>Shown until changed in Settings: three cities most people have a meeting with sooner or later.</summary>
    public static readonly IReadOnlyList<WorldClockPlace> Defaults =
    [
        new("New York", "America/New_York", 40.71, -74.01),
        new("London", "Europe/London", 51.51, -0.13),
        new("Tokyo", "Asia/Tokyo", 35.68, 139.69)
    ];

    /// <summary>
    /// The World Clock tab's places, in order. Stored as "name|zone|latitude|longitude" strings, the coordinates empty
    /// for a time zone picked by name; the same zone may come more than once under different names.
    /// </summary>
    public IReadOnlyList<WorldClockPlace> WorldClockPlaces
    {
        get => this.List(nameof(this.WorldClockPlaces)) is { } stored
            ? stored.Select(Parse).OfType<WorldClockPlace>().ToList()
            : Defaults;
        set => this.Set(nameof(this.WorldClockPlaces), value.Select(Format).ToArray());
    }

    /// <summary>The announcement choices, in minutes: on the hour there, every half hour, every quarter hour.</summary>
    public static readonly IReadOnlyList<int> AnnounceChoices = [60, 30, 15];

    /// <summary>
    /// The one place whose time is spoken, as its <see cref="AnnounceKey"/>; empty for none. One only, as several
    /// would mostly fall due on the same minute and talk over each other.
    /// </summary>
    public string WorldClockAnnounce
    {
        get => this.Text(nameof(this.WorldClockAnnounce)) ?? "";
        set => this.Set(nameof(this.WorldClockAnnounce), value);
    }

    /// <summary>How often the time is announced, in minutes of that place's clock: 60, 30 or 15.</summary>
    public int WorldClockAnnounceEvery
    {
        get
        {
            var every = (int)this.Double(nameof(this.WorldClockAnnounceEvery), 60);
            return AnnounceChoices.Contains(every) ? every : 60;
        }
        set => this.Set(nameof(this.WorldClockAnnounceEvery), (double)(AnnounceChoices.Contains(value) ? value : 60));
    }

    /// <summary>Whether announcements keep quiet at night here (see <see cref="WorldClockMath.IsQuietHours"/>), on to start with.</summary>
    public bool WorldClockAnnounceQuiet
    {
        get => this.Bool(nameof(this.WorldClockAnnounceQuiet), true);
        set => this.Set(nameof(this.WorldClockAnnounceQuiet), value);
    }

    /// <summary>
    /// What names a place for <see cref="WorldClockAnnounce"/>: its zone and name, so the same zone under two names (or a
    /// place moved up or down the list) is still told apart.
    /// </summary>
    public static string AnnounceKey(WorldClockPlace place) => place.Zone + "|" + place.Name;

    /// <summary>A stored place, or null for a line that can't be read (which is left out rather than failing the tab).</summary>
    internal static WorldClockPlace? Parse(string stored)
    {
        var parts = stored.Split('|');
        if (parts.Length != 4 || parts[0].Length == 0 || parts[1].Length == 0)
            return null;
        return new WorldClockPlace(parts[0], parts[1], Number(parts[2]), Number(parts[3]));
    }

    internal static string Format(WorldClockPlace place)
        => String.Join('|', place.Name.Replace("|", " "), place.Zone, Text(place.Latitude), Text(place.Longitude));

    static double? Number(string text) => System.Double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) ? n : null;

    static string Text(double? n) => n?.ToString(CultureInfo.InvariantCulture) ?? "";
}
