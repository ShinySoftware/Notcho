using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Notcho.Chips;
using Notcho.Services;

namespace Notcho.Core.Tests;

/// <summary>Settings' search: names and keywords, by the start of each word, ignoring case and accents.</summary>
public sealed class SettingsSearchTests
{
    static readonly SettingsSearchEntry[] Entries =
    [
        new("General", "General", "launch at login, backup, restore"),
        new("Capture", "Tabs", "screenshot, screen recording, gif"),
        new("Mirror", "Tabs", "camera, webcam, capture, video call"),
        new("Phone Sync", "dav", "contacts, calendar, carddav"),
        new("Écran", "display", "luminosité")
    ];

    [Fact]
    public void FindsByNameAndByKeywords()
    {
        var found = SettingsSearch.Find(Entries, "capture").Select(e => e.Name);

        Assert.Equal(["Capture", "Mirror"], found);
    }

    [Theory]
    [InlineData("CAM", "Mirror")]
    [InlineData("screen rec", "Capture")]
    [InlineData("ecran", "Écran")]
    [InlineData("luminosite", "Écran")]
    [InlineData("phone", "Phone Sync")]
    [InlineData("  backup  ", "General")]
    public void EveryWordTypedStartsAWord(string query, string expected)
        => Assert.Equal([expected], SettingsSearch.Find(Entries, query).Select(e => e.Name));

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    [InlineData("amera")]
    [InlineData("camera backup")]
    public void FindsNothing(string? query)
        => Assert.Empty(SettingsSearch.Find(Entries, query));

    [Theory]
    [InlineData("camera", true)]
    [InlineData("  cam  ", true)]
    [InlineData("", false)]
    [InlineData("   ", false)]
    [InlineData(" - . ", false)]
    [InlineData(null, false)]
    public void OnlyLettersOrDigitsMakeASearch(string? query, bool search)
        => Assert.Equal(search, SettingsSearch.IsSearch(query));

    [Fact]
    public void ATabNamedAsItsPageIsOneResultWithBothKeywords()
    {
        var merged = SettingsSearch.Merge([new("Weather", "weather", "city, celsius"), new("weather", "weather", "forecast, rain")]);

        var entry = Assert.Single(merged);
        Assert.Equal("Weather", entry.Name);
        Assert.Single(SettingsSearch.Find(merged, "rain"));
        Assert.Single(SettingsSearch.Find(merged, "celsius"));
    }

    /// <summary>The real tabs, in English: "capture" finds Mirror too, the example the search was made for.</summary>
    [Fact]
    public void EveryTabHasKeywordsAndCaptureFindsMirror()
    {
        var culture = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = new CultureInfo("en");
        try
        {
            var builder = MauiApp.CreateBuilder(useDefaults: false);
            builder.AddNotchoDefaultChips();
            builder.AddNotchoChip<MirrorChip>();
            builder.AddNotchoChip<AirPlayChip>();
            builder.Services.AddLogging();
            using var provider = builder.Services.BuildServiceProvider();

            var tabs = provider.GetServices<ChipDescriptor>()
                .SelectMany(d => d.Tabs)
                .Select(t => (t.Id, Entry: new SettingsSearchEntry(t.Options.Name(provider), "Tabs", t.Options.Keywords(provider))))
                .ToList();

            Assert.Empty(tabs.Where(t => String.IsNullOrWhiteSpace(t.Entry.Keywords)).Select(t => t.Id));
            var found = SettingsSearch.Find(tabs.Select(t => t.Entry), "capture").Select(e => e.Name).ToList();
            Assert.Contains("Capture", found);
            Assert.Contains("Mirror", found);
        }
        finally
        {
            CultureInfo.CurrentUICulture = culture;
        }
    }
}
