using System.Globalization;

namespace Notcho.Services;

/// <summary>A city the World Clock offers: its name and country (in English), its IANA time zone and where it is.</summary>
public sealed record WorldCity(string Name, string Country, string Zone, double Latitude, double Longitude);

/// <summary>
/// A place on the World Clock tab: a city from <see cref="WorldCities"/>, or any IANA time zone picked by name, which
/// has no coordinates and so no sun or moon.
/// </summary>
public sealed record WorldClockPlace(string Name, string Zone, double? Latitude, double? Longitude)
{
    public static WorldClockPlace Of(WorldCity city) => new(city.Name, city.Zone, city.Latitude, city.Longitude);
}

/// <summary>
/// The cities the World Clock's search knows, a few hundred of the world's big and well-known ones, bundled so a search
/// needs no network; and every IANA time zone the system has, for anywhere else.
/// </summary>
static class WorldCities
{
    static readonly CompareInfo Compare = CultureInfo.InvariantCulture.CompareInfo;
    const CompareOptions Loose = CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace;
    static readonly Dictionary<string, TimeZoneInfo?> Zones = new(StringComparer.OrdinalIgnoreCase);
    static IReadOnlyList<WorldCity>? all;
    static IReadOnlyList<string>? ianaZones;

    /// <summary>Every bundled city, the zone's main city before others in the same zone.</summary>
    public static IReadOnlyList<WorldCity> All => all ??= Parse(Table);

    /// <summary>The first city in a zone: where "here" is taken to be, for its sun, when only the zone is known.</summary>
    public static WorldCity? ForZone(string zone) =>
        All.FirstOrDefault(c => String.Equals(c.Zone, zone, StringComparison.OrdinalIgnoreCase))
        ?? (Renamed.TryGetValue(zone, out var other) ? All.FirstOrDefault(c => String.Equals(c.Zone, other, StringComparison.OrdinalIgnoreCase)) : null);

    /// <summary>A zone's city as people say it: "America/Argentina/Buenos_Aires" is "Buenos Aires".</summary>
    public static string ZoneName(string zone) => zone[(zone.LastIndexOf('/') + 1)..].Replace('_', ' ');

    /// <summary>
    /// Zones IANA has renamed, each name to the other: a place saved under the old name still finds its zone on a
    /// system that only has the new one (Linux's tzdata dropped "Europe/Kiev"), and the new name still finds it on an
    /// older system that only has the old one.
    /// </summary>
    static readonly Dictionary<string, string> Renamed = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Europe/Kiev"] = "Europe/Kyiv",
        ["Europe/Kyiv"] = "Europe/Kiev",
    };

    /// <summary>
    /// Zones a system may not have, each with one that keeps the same clock all year: Windows maps no zone of its own to
    /// Xinjiang's time (UTC+6, no summer time), which Bangladesh keeps too. Only ever tried once the zone itself isn't
    /// found, so a system that has it uses its own.
    /// </summary>
    static readonly Dictionary<string, string> SameClock = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Asia/Urumqi"] = "Asia/Dhaka",
    };

    /// <summary>The time zone for an IANA id, looked up once; null for one this system doesn't have.</summary>
    public static TimeZoneInfo? Zone(string id)
    {
        lock (Zones)
        {
            if (!Zones.TryGetValue(id, out var zone))
            {
                zone = Find(id);
                Zones[id] = zone;
            }
            return zone;
        }
    }

    /// <summary>The system's zone for an IANA id, or for its other name when IANA has renamed it.</summary>
    static TimeZoneInfo? Find(string id)
    {
        if (TimeZoneInfo.TryFindSystemTimeZoneById(id, out var found))
            return found;
        if (Renamed.TryGetValue(id, out var other) && TimeZoneInfo.TryFindSystemTimeZoneById(other, out var renamed))
            return renamed;
        if (SameClock.TryGetValue(id, out var same) && TimeZoneInfo.TryFindSystemTimeZoneById(same, out var alike))
            return alike;
        return null;
    }

    /// <summary>A zone's IANA id, on Windows too, where the system's ids are Windows' own ("Eastern Standard Time").</summary>
    public static string? IanaId(TimeZoneInfo zone)
    {
        if (zone.HasIanaId)
            return zone.Id;
        return TimeZoneInfo.TryConvertWindowsIdToIanaId(zone.Id, out var iana) ? iana : null;
    }

    /// <summary>
    /// The places a search finds, best first: cities whose name starts with what was typed, then whose name or country
    /// has it, ignoring case and accents ("sao" finds São Paulo); then time zones by their IANA id ("Asia/", "Kolkata").
    /// </summary>
    public static IReadOnlyList<WorldClockPlace> Search(string query, int limit)
    {
        var typed = query.Trim();
        if (typed.Length == 0)
            return [];

        var cities = All
            .Select(c => (City: c, Rank: Rank(c, typed)))
            .Where(c => c.Rank < int.MaxValue)
            .OrderBy(c => c.Rank)
            .Select(c => WorldClockPlace.Of(c.City))
            .ToList();
        var zones = IanaZones()
            .Where(z => Has(z, typed) || Has(ZoneName(z), typed))
            .Where(z => cities.All(c => !String.Equals(c.Zone, z, StringComparison.OrdinalIgnoreCase) || !Has(c.Name, ZoneName(z))))
            .Select(z => new WorldClockPlace(ZoneName(z), z, null, null));
        return cities.Concat(zones).Take(limit).ToList();
    }

    static int Rank(WorldCity city, string typed)
    {
        if (Compare.IsPrefix(city.Name, typed, Loose))
            return 0;
        if (city.Name.Split(' ', '-').Any(w => Compare.IsPrefix(w, typed, Loose)))
            return 1;
        if (Has(city.Name, typed))
            return 2;
        if (Compare.IsPrefix(city.Country, typed, Loose))
            return 3;
        if (Has(city.Country, typed) || Has(city.Zone, typed))
            return 4;
        return int.MaxValue;
    }

    static bool Has(string text, string typed) => Compare.IndexOf(text, typed, Loose) >= 0;

    /// <summary>Every zone the system has, by IANA id, without the "Etc/GMT+5" kind nobody looks for by name.</summary>
    static IReadOnlyList<string> IanaZones()
        => ianaZones ??= TimeZoneInfo.GetSystemTimeZones()
            .Select(IanaId)
            .OfType<string>()
            .Where(z => z.Contains('/') && !z.StartsWith("Etc/", StringComparison.Ordinal))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Order(StringComparer.Ordinal)
            .ToList();

    static IReadOnlyList<WorldCity> Parse(string table)
        => table.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(line => line.Split('|'))
            .Where(p => p.Length == 5)
            .Select(p => new WorldCity(p[0], p[1], p[2], Double.Parse(p[3], CultureInfo.InvariantCulture), Double.Parse(p[4], CultureInfo.InvariantCulture)))
            .ToList();

    /// <summary>Name, country, IANA zone, latitude, longitude: a zone's main city first.</summary>
    const string Table = """
        New York|United States|America/New_York|40.71|-74.01
        Los Angeles|United States|America/Los_Angeles|34.05|-118.24
        Chicago|United States|America/Chicago|41.88|-87.63
        Denver|United States|America/Denver|39.74|-104.99
        Phoenix|United States|America/Phoenix|33.45|-112.07
        Houston|United States|America/Chicago|29.76|-95.37
        Philadelphia|United States|America/New_York|39.95|-75.17
        San Antonio|United States|America/Chicago|29.42|-98.49
        San Diego|United States|America/Los_Angeles|32.72|-117.16
        Dallas|United States|America/Chicago|32.78|-96.80
        Austin|United States|America/Chicago|30.27|-97.74
        San Jose|United States|America/Los_Angeles|37.34|-121.89
        San Francisco|United States|America/Los_Angeles|37.77|-122.42
        Seattle|United States|America/Los_Angeles|47.61|-122.33
        Portland|United States|America/Los_Angeles|45.52|-122.68
        Las Vegas|United States|America/Los_Angeles|36.17|-115.14
        Salt Lake City|United States|America/Denver|40.76|-111.89
        Boston|United States|America/New_York|42.36|-71.06
        Washington|United States|America/New_York|38.91|-77.04
        Atlanta|United States|America/New_York|33.75|-84.39
        Miami|United States|America/New_York|25.76|-80.19
        Orlando|United States|America/New_York|28.54|-81.38
        Detroit|United States|America/Detroit|42.33|-83.05
        Minneapolis|United States|America/Chicago|44.98|-93.27
        St. Louis|United States|America/Chicago|38.63|-90.20
        Nashville|United States|America/Chicago|36.16|-86.78
        New Orleans|United States|America/Chicago|29.95|-90.07
        Charlotte|United States|America/New_York|35.23|-80.84
        Pittsburgh|United States|America/New_York|40.44|-79.99
        Indianapolis|United States|America/Indiana/Indianapolis|39.77|-86.16
        Kansas City|United States|America/Chicago|39.10|-94.58
        Anchorage|United States|America/Anchorage|61.22|-149.90
        Honolulu|United States|Pacific/Honolulu|21.31|-157.86
        Toronto|Canada|America/Toronto|43.65|-79.38
        Montreal|Canada|America/Toronto|45.50|-73.57
        Ottawa|Canada|America/Toronto|45.42|-75.70
        Quebec City|Canada|America/Toronto|46.81|-71.21
        Vancouver|Canada|America/Vancouver|49.28|-123.12
        Calgary|Canada|America/Edmonton|51.05|-114.07
        Edmonton|Canada|America/Edmonton|53.55|-113.49
        Winnipeg|Canada|America/Winnipeg|49.90|-97.14
        Regina|Canada|America/Regina|50.45|-104.61
        Halifax|Canada|America/Halifax|44.65|-63.57
        St. John's|Canada|America/St_Johns|47.56|-52.71
        Whitehorse|Canada|America/Whitehorse|60.72|-135.06
        Mexico City|Mexico|America/Mexico_City|19.43|-99.13
        Guadalajara|Mexico|America/Mexico_City|20.66|-103.35
        Monterrey|Mexico|America/Monterrey|25.69|-100.32
        Cancún|Mexico|America/Cancun|21.16|-86.85
        Tijuana|Mexico|America/Tijuana|32.51|-117.04
        Guatemala City|Guatemala|America/Guatemala|14.63|-90.51
        San Salvador|El Salvador|America/El_Salvador|13.69|-89.22
        Tegucigalpa|Honduras|America/Tegucigalpa|14.07|-87.19
        Managua|Nicaragua|America/Managua|12.11|-86.24
        San José|Costa Rica|America/Costa_Rica|9.93|-84.08
        Panama City|Panama|America/Panama|8.98|-79.52
        Havana|Cuba|America/Havana|23.11|-82.37
        Kingston|Jamaica|America/Jamaica|17.97|-76.79
        Santo Domingo|Dominican Republic|America/Santo_Domingo|18.49|-69.93
        Port-au-Prince|Haiti|America/Port-au-Prince|18.54|-72.34
        San Juan|Puerto Rico|America/Puerto_Rico|18.47|-66.11
        Nassau|Bahamas|America/Nassau|25.05|-77.35
        Bridgetown|Barbados|America/Barbados|13.10|-59.61
        Port of Spain|Trinidad and Tobago|America/Port_of_Spain|10.66|-61.51
        Nuuk|Greenland|America/Nuuk|64.18|-51.69
        Hamilton|Bermuda|Atlantic/Bermuda|32.29|-64.78
        São Paulo|Brazil|America/Sao_Paulo|-23.55|-46.63
        Rio de Janeiro|Brazil|America/Sao_Paulo|-22.91|-43.17
        Brasília|Brazil|America/Sao_Paulo|-15.79|-47.88
        Belo Horizonte|Brazil|America/Sao_Paulo|-19.92|-43.94
        Porto Alegre|Brazil|America/Sao_Paulo|-30.03|-51.23
        Salvador|Brazil|America/Bahia|-12.97|-38.50
        Fortaleza|Brazil|America/Fortaleza|-3.73|-38.53
        Recife|Brazil|America/Recife|-8.05|-34.88
        Manaus|Brazil|America/Manaus|-3.12|-60.02
        Buenos Aires|Argentina|America/Argentina/Buenos_Aires|-34.60|-58.38
        Córdoba|Argentina|America/Argentina/Cordoba|-31.42|-64.18
        Santiago|Chile|America/Santiago|-33.45|-70.67
        Easter Island|Chile|Pacific/Easter|-27.11|-109.35
        Lima|Peru|America/Lima|-12.05|-77.04
        Bogotá|Colombia|America/Bogota|4.71|-74.07
        Medellín|Colombia|America/Bogota|6.24|-75.58
        Caracas|Venezuela|America/Caracas|10.48|-66.90
        Guayaquil|Ecuador|America/Guayaquil|-2.17|-79.92
        Quito|Ecuador|America/Guayaquil|-0.18|-78.47
        Galápagos|Ecuador|Pacific/Galapagos|-0.74|-90.31
        La Paz|Bolivia|America/La_Paz|-16.49|-68.12
        Asunción|Paraguay|America/Asuncion|-25.26|-57.58
        Montevideo|Uruguay|America/Montevideo|-34.90|-56.16
        Georgetown|Guyana|America/Guyana|6.80|-58.16
        Paramaribo|Suriname|America/Paramaribo|5.85|-55.20
        Cayenne|French Guiana|America/Cayenne|4.92|-52.31
        Stanley|Falkland Islands|Atlantic/Stanley|-51.70|-57.85
        London|United Kingdom|Europe/London|51.51|-0.13
        Manchester|United Kingdom|Europe/London|53.48|-2.24
        Birmingham|United Kingdom|Europe/London|52.49|-1.89
        Edinburgh|United Kingdom|Europe/London|55.95|-3.19
        Glasgow|United Kingdom|Europe/London|55.86|-4.25
        Belfast|United Kingdom|Europe/London|54.60|-5.93
        Cardiff|United Kingdom|Europe/London|51.48|-3.18
        Dublin|Ireland|Europe/Dublin|53.35|-6.26
        Paris|France|Europe/Paris|48.86|2.35
        Lyon|France|Europe/Paris|45.76|4.84
        Marseille|France|Europe/Paris|43.30|5.37
        Toulouse|France|Europe/Paris|43.60|1.44
        Nice|France|Europe/Paris|43.70|7.27
        Bordeaux|France|Europe/Paris|44.84|-0.58
        Brussels|Belgium|Europe/Brussels|50.85|4.35
        Antwerp|Belgium|Europe/Brussels|51.22|4.40
        Amsterdam|Netherlands|Europe/Amsterdam|52.37|4.90
        Rotterdam|Netherlands|Europe/Amsterdam|51.92|4.48
        Luxembourg|Luxembourg|Europe/Luxembourg|49.61|6.13
        Berlin|Germany|Europe/Berlin|52.52|13.40
        Hamburg|Germany|Europe/Berlin|53.55|9.99
        Munich|Germany|Europe/Berlin|48.14|11.58
        Frankfurt|Germany|Europe/Berlin|50.11|8.68
        Cologne|Germany|Europe/Berlin|50.94|6.96
        Stuttgart|Germany|Europe/Berlin|48.78|9.18
        Düsseldorf|Germany|Europe/Berlin|51.23|6.77
        Zurich|Switzerland|Europe/Zurich|47.38|8.54
        Geneva|Switzerland|Europe/Zurich|46.20|6.14
        Bern|Switzerland|Europe/Zurich|46.95|7.45
        Vienna|Austria|Europe/Vienna|48.21|16.37
        Madrid|Spain|Europe/Madrid|40.42|-3.70
        Barcelona|Spain|Europe/Madrid|41.39|2.17
        Valencia|Spain|Europe/Madrid|39.47|-0.38
        Seville|Spain|Europe/Madrid|37.39|-5.98
        Bilbao|Spain|Europe/Madrid|43.26|-2.93
        Palma|Spain|Europe/Madrid|39.57|2.65
        Las Palmas|Spain|Atlantic/Canary|28.12|-15.44
        Lisbon|Portugal|Europe/Lisbon|38.72|-9.14
        Porto|Portugal|Europe/Lisbon|41.15|-8.61
        Funchal|Portugal|Atlantic/Madeira|32.65|-16.91
        Ponta Delgada|Portugal|Atlantic/Azores|37.74|-25.67
        Rome|Italy|Europe/Rome|41.90|12.50
        Milan|Italy|Europe/Rome|45.46|9.19
        Naples|Italy|Europe/Rome|40.85|14.27
        Turin|Italy|Europe/Rome|45.07|7.69
        Florence|Italy|Europe/Rome|43.77|11.26
        Venice|Italy|Europe/Rome|45.44|12.32
        Palermo|Italy|Europe/Rome|38.12|13.36
        Valletta|Malta|Europe/Malta|35.90|14.51
        Monaco|Monaco|Europe/Monaco|43.74|7.42
        Andorra la Vella|Andorra|Europe/Andorra|42.51|1.52
        Gibraltar|Gibraltar|Europe/Gibraltar|36.14|-5.35
        Copenhagen|Denmark|Europe/Copenhagen|55.68|12.57
        Oslo|Norway|Europe/Oslo|59.91|10.75
        Bergen|Norway|Europe/Oslo|60.39|5.32
        Tromsø|Norway|Europe/Oslo|69.65|18.96
        Longyearbyen|Svalbard|Arctic/Longyearbyen|78.22|15.65
        Stockholm|Sweden|Europe/Stockholm|59.33|18.07
        Gothenburg|Sweden|Europe/Stockholm|57.71|11.97
        Helsinki|Finland|Europe/Helsinki|60.17|24.94
        Reykjavík|Iceland|Atlantic/Reykjavik|64.15|-21.94
        Tórshavn|Faroe Islands|Atlantic/Faroe|62.01|-6.77
        Tallinn|Estonia|Europe/Tallinn|59.44|24.75
        Riga|Latvia|Europe/Riga|56.95|24.11
        Vilnius|Lithuania|Europe/Vilnius|54.69|25.28
        Warsaw|Poland|Europe/Warsaw|52.23|21.01
        Kraków|Poland|Europe/Warsaw|50.06|19.94
        Gdańsk|Poland|Europe/Warsaw|54.35|18.65
        Prague|Czechia|Europe/Prague|50.08|14.44
        Bratislava|Slovakia|Europe/Bratislava|48.15|17.11
        Budapest|Hungary|Europe/Budapest|47.50|19.04
        Ljubljana|Slovenia|Europe/Ljubljana|46.06|14.51
        Zagreb|Croatia|Europe/Zagreb|45.81|15.98
        Split|Croatia|Europe/Zagreb|43.51|16.44
        Belgrade|Serbia|Europe/Belgrade|44.79|20.45
        Sarajevo|Bosnia and Herzegovina|Europe/Sarajevo|43.86|18.41
        Podgorica|Montenegro|Europe/Podgorica|42.44|19.26
        Skopje|North Macedonia|Europe/Skopje|42.00|21.43
        Tirana|Albania|Europe/Tirane|41.33|19.82
        Athens|Greece|Europe/Athens|37.98|23.73
        Thessaloniki|Greece|Europe/Athens|40.64|22.94
        Sofia|Bulgaria|Europe/Sofia|42.70|23.32
        Bucharest|Romania|Europe/Bucharest|44.43|26.10
        Chișinău|Moldova|Europe/Chisinau|47.01|28.86
        Kyiv|Ukraine|Europe/Kyiv|50.45|30.52
        Lviv|Ukraine|Europe/Kyiv|49.84|24.03
        Odesa|Ukraine|Europe/Kyiv|46.48|30.73
        Minsk|Belarus|Europe/Minsk|53.90|27.57
        Moscow|Russia|Europe/Moscow|55.76|37.62
        Saint Petersburg|Russia|Europe/Moscow|59.93|30.36
        Kaliningrad|Russia|Europe/Kaliningrad|54.71|20.51
        Samara|Russia|Europe/Samara|53.20|50.15
        Yekaterinburg|Russia|Asia/Yekaterinburg|56.84|60.61
        Omsk|Russia|Asia/Omsk|54.99|73.37
        Novosibirsk|Russia|Asia/Novosibirsk|55.03|82.92
        Krasnoyarsk|Russia|Asia/Krasnoyarsk|56.01|92.87
        Irkutsk|Russia|Asia/Irkutsk|52.29|104.28
        Yakutsk|Russia|Asia/Yakutsk|62.03|129.73
        Vladivostok|Russia|Asia/Vladivostok|43.12|131.89
        Magadan|Russia|Asia/Magadan|59.56|150.81
        Petropavlovsk-Kamchatsky|Russia|Asia/Kamchatka|53.02|158.65
        Istanbul|Türkiye|Europe/Istanbul|41.01|28.98
        Ankara|Türkiye|Europe/Istanbul|39.93|32.86
        Izmir|Türkiye|Europe/Istanbul|38.42|27.14
        Nicosia|Cyprus|Asia/Nicosia|35.19|33.38
        Dubai|United Arab Emirates|Asia/Dubai|25.20|55.27
        Abu Dhabi|United Arab Emirates|Asia/Dubai|24.45|54.38
        Doha|Qatar|Asia/Qatar|25.29|51.53
        Manama|Bahrain|Asia/Bahrain|26.23|50.59
        Kuwait City|Kuwait|Asia/Kuwait|29.38|47.99
        Riyadh|Saudi Arabia|Asia/Riyadh|24.71|46.68
        Jeddah|Saudi Arabia|Asia/Riyadh|21.49|39.19
        Mecca|Saudi Arabia|Asia/Riyadh|21.39|39.86
        Muscat|Oman|Asia/Muscat|23.59|58.41
        Tehran|Iran|Asia/Tehran|35.69|51.39
        Baghdad|Iraq|Asia/Baghdad|33.31|44.36
        Erbil|Iraq|Asia/Baghdad|36.19|44.01
        Damascus|Syria|Asia/Damascus|33.51|36.28
        Beirut|Lebanon|Asia/Beirut|33.89|35.50
        Amman|Jordan|Asia/Amman|31.95|35.93
        Jerusalem|Israel|Asia/Jerusalem|31.77|35.21
        Tel Aviv|Israel|Asia/Jerusalem|32.09|34.78
        Gaza|Palestine|Asia/Gaza|31.50|34.47
        Sanaa|Yemen|Asia/Aden|15.37|44.19
        Tbilisi|Georgia|Asia/Tbilisi|41.72|44.79
        Yerevan|Armenia|Asia/Yerevan|40.18|44.51
        Baku|Azerbaijan|Asia/Baku|40.41|49.87
        Kabul|Afghanistan|Asia/Kabul|34.56|69.21
        Tashkent|Uzbekistan|Asia/Tashkent|41.30|69.24
        Samarkand|Uzbekistan|Asia/Samarkand|39.65|66.96
        Almaty|Kazakhstan|Asia/Almaty|43.24|76.89
        Astana|Kazakhstan|Asia/Almaty|51.17|71.45
        Bishkek|Kyrgyzstan|Asia/Bishkek|42.87|74.59
        Dushanbe|Tajikistan|Asia/Dushanbe|38.56|68.79
        Ashgabat|Turkmenistan|Asia/Ashgabat|37.96|58.33
        Karachi|Pakistan|Asia/Karachi|24.86|67.01
        Lahore|Pakistan|Asia/Karachi|31.55|74.34
        Islamabad|Pakistan|Asia/Karachi|33.68|73.05
        Kolkata|India|Asia/Kolkata|22.57|88.36
        Delhi|India|Asia/Kolkata|28.61|77.21
        Mumbai|India|Asia/Kolkata|19.08|72.88
        Bengaluru|India|Asia/Kolkata|12.97|77.59
        Chennai|India|Asia/Kolkata|13.08|80.27
        Hyderabad|India|Asia/Kolkata|17.39|78.49
        Pune|India|Asia/Kolkata|18.52|73.86
        Ahmedabad|India|Asia/Kolkata|23.02|72.57
        Jaipur|India|Asia/Kolkata|26.91|75.79
        Goa|India|Asia/Kolkata|15.50|73.83
        Kathmandu|Nepal|Asia/Kathmandu|27.72|85.32
        Thimphu|Bhutan|Asia/Thimphu|27.47|89.64
        Dhaka|Bangladesh|Asia/Dhaka|23.81|90.41
        Chittagong|Bangladesh|Asia/Dhaka|22.36|91.78
        Colombo|Sri Lanka|Asia/Colombo|6.93|79.86
        Malé|Maldives|Indian/Maldives|4.18|73.51
        Shanghai|China|Asia/Shanghai|31.23|121.47
        Beijing|China|Asia/Shanghai|39.90|116.41
        Guangzhou|China|Asia/Shanghai|23.13|113.26
        Shenzhen|China|Asia/Shanghai|22.54|114.06
        Chengdu|China|Asia/Shanghai|30.57|104.07
        Chongqing|China|Asia/Shanghai|29.56|106.55
        Wuhan|China|Asia/Shanghai|30.59|114.31
        Xi'an|China|Asia/Shanghai|34.34|108.94
        Hangzhou|China|Asia/Shanghai|30.27|120.16
        Nanjing|China|Asia/Shanghai|32.06|118.80
        Tianjin|China|Asia/Shanghai|39.34|117.36
        Lhasa|China|Asia/Shanghai|29.65|91.17
        Ürümqi|China|Asia/Urumqi|43.83|87.62
        Hong Kong|Hong Kong|Asia/Hong_Kong|22.32|114.17
        Macau|Macau|Asia/Macau|22.20|113.54
        Taipei|Taiwan|Asia/Taipei|25.03|121.57
        Kaohsiung|Taiwan|Asia/Taipei|22.63|120.30
        Ulaanbaatar|Mongolia|Asia/Ulaanbaatar|47.89|106.91
        Tokyo|Japan|Asia/Tokyo|35.68|139.69
        Osaka|Japan|Asia/Tokyo|34.69|135.50
        Kyoto|Japan|Asia/Tokyo|35.01|135.77
        Nagoya|Japan|Asia/Tokyo|35.18|136.91
        Sapporo|Japan|Asia/Tokyo|43.06|141.35
        Fukuoka|Japan|Asia/Tokyo|33.59|130.40
        Naha|Japan|Asia/Tokyo|26.21|127.68
        Seoul|South Korea|Asia/Seoul|37.57|126.98
        Busan|South Korea|Asia/Seoul|35.18|129.08
        Pyongyang|North Korea|Asia/Pyongyang|39.04|125.76
        Bangkok|Thailand|Asia/Bangkok|13.76|100.50
        Chiang Mai|Thailand|Asia/Bangkok|18.79|98.98
        Phuket|Thailand|Asia/Bangkok|7.88|98.39
        Ho Chi Minh City|Vietnam|Asia/Ho_Chi_Minh|10.82|106.63
        Hanoi|Vietnam|Asia/Ho_Chi_Minh|21.03|105.85
        Da Nang|Vietnam|Asia/Ho_Chi_Minh|16.05|108.20
        Phnom Penh|Cambodia|Asia/Phnom_Penh|11.56|104.92
        Vientiane|Laos|Asia/Vientiane|17.98|102.63
        Yangon|Myanmar|Asia/Yangon|16.87|96.20
        Kuala Lumpur|Malaysia|Asia/Kuala_Lumpur|3.14|101.69
        Penang|Malaysia|Asia/Kuala_Lumpur|5.41|100.33
        Kuching|Malaysia|Asia/Kuching|1.55|110.36
        Singapore|Singapore|Asia/Singapore|1.35|103.82
        Jakarta|Indonesia|Asia/Jakarta|-6.21|106.85
        Surabaya|Indonesia|Asia/Jakarta|-7.26|112.75
        Makassar|Indonesia|Asia/Makassar|-5.15|119.43
        Denpasar|Indonesia|Asia/Makassar|-8.65|115.22
        Jayapura|Indonesia|Asia/Jayapura|-2.53|140.72
        Manila|Philippines|Asia/Manila|14.60|120.98
        Cebu|Philippines|Asia/Manila|10.32|123.89
        Bandar Seri Begawan|Brunei|Asia/Brunei|4.90|114.94
        Dili|Timor-Leste|Asia/Dili|-8.56|125.57
        Sydney|Australia|Australia/Sydney|-33.87|151.21
        Canberra|Australia|Australia/Sydney|-35.28|149.13
        Melbourne|Australia|Australia/Melbourne|-37.81|144.96
        Brisbane|Australia|Australia/Brisbane|-27.47|153.03
        Gold Coast|Australia|Australia/Brisbane|-28.02|153.40
        Cairns|Australia|Australia/Brisbane|-16.92|145.77
        Perth|Australia|Australia/Perth|-31.95|115.86
        Adelaide|Australia|Australia/Adelaide|-34.93|138.60
        Hobart|Australia|Australia/Hobart|-42.88|147.33
        Darwin|Australia|Australia/Darwin|-12.46|130.84
        Lord Howe Island|Australia|Australia/Lord_Howe|-31.55|159.08
        Auckland|New Zealand|Pacific/Auckland|-36.85|174.76
        Wellington|New Zealand|Pacific/Auckland|-41.29|174.78
        Christchurch|New Zealand|Pacific/Auckland|-43.53|172.64
        Queenstown|New Zealand|Pacific/Auckland|-45.03|168.66
        Chatham Islands|New Zealand|Pacific/Chatham|-43.95|-176.55
        Suva|Fiji|Pacific/Fiji|-18.14|178.44
        Port Moresby|Papua New Guinea|Pacific/Port_Moresby|-9.44|147.18
        Nouméa|New Caledonia|Pacific/Noumea|-22.28|166.46
        Port Vila|Vanuatu|Pacific/Efate|-17.73|168.32
        Honiara|Solomon Islands|Pacific/Guadalcanal|-9.43|159.95
        Apia|Samoa|Pacific/Apia|-13.83|-171.76
        Pago Pago|American Samoa|Pacific/Pago_Pago|-14.28|-170.70
        Nukuʻalofa|Tonga|Pacific/Tongatapu|-21.14|-175.20
        Papeete|French Polynesia|Pacific/Tahiti|-17.53|-149.57
        Nuku Hiva|French Polynesia|Pacific/Marquesas|-8.91|-140.10
        Avarua|Cook Islands|Pacific/Rarotonga|-21.21|-159.78
        Hagåtña|Guam|Pacific/Guam|13.47|144.75
        Tarawa|Kiribati|Pacific/Tarawa|1.45|173.03
        Kiritimati|Kiribati|Pacific/Kiritimati|1.87|-157.43
        Majuro|Marshall Islands|Pacific/Majuro|7.09|171.38
        Cairo|Egypt|Africa/Cairo|30.04|31.24
        Alexandria|Egypt|Africa/Cairo|31.20|29.92
        Lagos|Nigeria|Africa/Lagos|6.52|3.38
        Abuja|Nigeria|Africa/Lagos|9.08|7.40
        Accra|Ghana|Africa/Accra|5.60|-0.19
        Abidjan|Côte d'Ivoire|Africa/Abidjan|5.36|-4.01
        Dakar|Senegal|Africa/Dakar|14.72|-17.47
        Bamako|Mali|Africa/Bamako|12.64|-8.00
        Casablanca|Morocco|Africa/Casablanca|33.57|-7.59
        Rabat|Morocco|Africa/Casablanca|34.02|-6.84
        Marrakesh|Morocco|Africa/Casablanca|31.63|-7.99
        Algiers|Algeria|Africa/Algiers|36.75|3.06
        Tunis|Tunisia|Africa/Tunis|36.81|10.18
        Tripoli|Libya|Africa/Tripoli|32.89|13.19
        Khartoum|Sudan|Africa/Khartoum|15.50|32.56
        Juba|South Sudan|Africa/Juba|4.86|31.57
        Addis Ababa|Ethiopia|Africa/Addis_Ababa|9.03|38.74
        Asmara|Eritrea|Africa/Asmara|15.32|38.93
        Djibouti|Djibouti|Africa/Djibouti|11.59|43.15
        Mogadishu|Somalia|Africa/Mogadishu|2.05|45.32
        Nairobi|Kenya|Africa/Nairobi|-1.29|36.82
        Mombasa|Kenya|Africa/Nairobi|-4.04|39.67
        Kampala|Uganda|Africa/Kampala|0.35|32.58
        Kigali|Rwanda|Africa/Kigali|-1.94|30.06
        Dar es Salaam|Tanzania|Africa/Dar_es_Salaam|-6.79|39.21
        Zanzibar|Tanzania|Africa/Dar_es_Salaam|-6.17|39.20
        Kinshasa|DR Congo|Africa/Kinshasa|-4.44|15.27
        Lubumbashi|DR Congo|Africa/Lubumbashi|-11.66|27.48
        Brazzaville|Congo|Africa/Brazzaville|-4.26|15.24
        Luanda|Angola|Africa/Luanda|-8.84|13.23
        Douala|Cameroon|Africa/Douala|4.05|9.77
        Yaoundé|Cameroon|Africa/Douala|3.85|11.50
        Libreville|Gabon|Africa/Libreville|0.42|9.47
        Lusaka|Zambia|Africa/Lusaka|-15.39|28.32
        Harare|Zimbabwe|Africa/Harare|-17.83|31.05
        Lilongwe|Malawi|Africa/Blantyre|-13.96|33.79
        Maputo|Mozambique|Africa/Maputo|-25.97|32.57
        Gaborone|Botswana|Africa/Gaborone|-24.63|25.92
        Windhoek|Namibia|Africa/Windhoek|-22.56|17.08
        Johannesburg|South Africa|Africa/Johannesburg|-26.20|28.05
        Cape Town|South Africa|Africa/Johannesburg|-33.92|18.42
        Durban|South Africa|Africa/Johannesburg|-29.86|31.02
        Pretoria|South Africa|Africa/Johannesburg|-25.75|28.19
        Antananarivo|Madagascar|Indian/Antananarivo|-18.88|47.51
        Port Louis|Mauritius|Indian/Mauritius|-20.16|57.50
        Saint-Denis|Réunion|Indian/Reunion|-20.88|55.45
        Victoria|Seychelles|Indian/Mahe|-4.62|55.45
        Freetown|Sierra Leone|Africa/Freetown|8.48|-13.23
        Monrovia|Liberia|Africa/Monrovia|6.30|-10.80
        Conakry|Guinea|Africa/Conakry|9.64|-13.58
        Ouagadougou|Burkina Faso|Africa/Ouagadougou|12.37|-1.52
        Niamey|Niger|Africa/Niamey|13.51|2.11
        N'Djamena|Chad|Africa/Ndjamena|12.13|15.06
        Lomé|Togo|Africa/Lome|6.13|1.22
        Cotonou|Benin|Africa/Porto-Novo|6.37|2.39
        Nouakchott|Mauritania|Africa/Nouakchott|18.08|-15.98
        Praia|Cape Verde|Atlantic/Cape_Verde|14.93|-23.51
        McMurdo Station|Antarctica|Antarctica/McMurdo|-77.85|166.67
        """;
}
