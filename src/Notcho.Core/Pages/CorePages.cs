using Notcho.Services;

namespace Notcho;

/// <summary>Notcho's own pages of Settings, for what isn't any one feature's. Chips' pages go by their own ids.</summary>
static class CorePages
{
    public const string General = "General";
    public const string Notch = "Notch";
    public const string Tabs = "Tabs";
    public const string Plate = "Plate";
    /// <summary>The features no tab's gear opens the settings of. Only in the notch's panel: the window's sidebar lists every page.</summary>
    public const string More = "More";
    /// <summary>No page of its own any more (it's the end of General), kept so an old link to it opens General.</summary>
    public const string About = "About";
    /// <summary>Open source licenses: opened from the end of General, which is what's marked while it shows (see <see cref="Under"/>).</summary>
    public const string Licenses = "Licenses";

    /// <summary>One of Notcho's own, rather than a feature's.</summary>
    public static bool Has(string id) => id is General or Notch or Tabs or Plate or More or About or Licenses;

    /// <summary>The page to show for an id: General for About, which is part of General now; any other as it is.</summary>
    public static string Page(string id) => id == About ? General : id;

    /// <summary>
    /// The page one is opened from, or itself when it's listed: General for the licenses, and for a feature's page shown
    /// among Notcho's own, More. Where Back goes, and which is marked.
    /// </summary>
    public static string Under(string id) => Page(id) switch
    {
        Licenses => General,
        var page when Has(page) => page,
        _ => More
    };

    /// <summary>Notcho's pages, as the open notch's search finds them.</summary>
    public static IReadOnlyList<AskPage> AskPages(SettingsPageLocalized l, bool hasPlate)
    {
        List<AskPage> pages =
        [
            new(General, l.General, l.GeneralKeywords + ", " + l.AboutKeywords),
            new(Notch, l.Notch, l.NotchKeywords),
            new(Tabs, l.Tabs, l.TabsKeywords),
            new(Licenses, l.Licenses, l.LicensesKeywords)
        ];
        if (hasPlate)
            pages.Add(new AskPage(Plate, l.CategoryPlate, l.PlateKeywords));
        return pages;
    }
}
