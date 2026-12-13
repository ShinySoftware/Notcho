using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Notcho.Chips;

namespace Notcho.Core.Tests;

/// <summary>
/// The names chips share one space for, each looked up by name alone, so two of the same quietly win over each other:
/// chip ids (their stored documents), tab ids (the strip, the last tab, widgets, backups), the setting names in every
/// chip's settings (a new chip's are first read from the one store Notcho had before chips, by name), and tab names in
/// each language (All tabs and the search show two of the same as one thing twice). See AGENTS.md.
/// </summary>
public sealed class ChipNamesTests
{
    internal static ServiceProvider Provider()
    {
        var builder = MauiApp.CreateBuilder(useDefaults: false);
        builder.Services.AddLogging().AddLocalization();
        builder.AddNotchoDefaultChips();
        builder.AddNotchoChip<MirrorChip>();
        builder.AddNotchoChip<AirPlayChip>();
        return builder.Services.BuildServiceProvider();
    }

    static IReadOnlyList<string> Repeated(IEnumerable<string> names) => names
        .GroupBy(n => n, StringComparer.OrdinalIgnoreCase)
        .Where(g => g.Count() > 1)
        .Select(g => g.Key)
        .ToList();

    [Fact]
    public void EveryChipHasItsOwnId()
    {
        using var provider = Provider();
        Assert.Empty(Repeated(provider.GetServices<ChipDescriptor>().Select(c => c.Id)));
    }

    [Fact]
    public void EveryTabHasItsOwnId()
    {
        using var provider = Provider();
        Assert.Empty(Repeated(provider.GetServices<ChipDescriptor>().SelectMany(c => c.Tabs).Select(t => t.Id)));
    }

    [Fact]
    public void NoTwoChipsHaveASettingOfTheSameName()
    {
        using var provider = Provider();
        var keys = provider.GetServices<ChipDescriptor>()
            .Where(c => c.Settings != null)
            .SelectMany(c =>
            {
                var noted = new Noting();
                var settings = c.Settings!.Create();
                settings.Bind(noted);
                c.Settings.Sweep(settings);
                return noted.Keys.Select(k => (Chip: c.Id, Key: k));
            })
            .ToList();
        // Read at all: a sweep that noted nothing would pass however names collide.
        Assert.Contains(keys, k => k.Chip == "draw" && k.Key == "DrawTools");

        var shared = keys
            .GroupBy(k => k.Key, StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Select(k => k.Chip).Distinct().Count() > 1)
            .Select(g => $"{g.Key}: {String.Join(", ", g.Select(k => k.Chip).Distinct())}")
            .ToList();

        Assert.Empty(shared);
    }

    [Theory]
    [InlineData("en")]
    [InlineData("fr")]
    [InlineData("es")]
    public void EveryTabHasItsOwnName(string language)
    {
        var before = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = new CultureInfo(language);
            using var provider = Provider();
            var names = provider.GetServices<ChipDescriptor>().SelectMany(c => c.Tabs).Select(t => t.Options.Name(provider)).ToList();

            Assert.All(names, n => Assert.False(String.IsNullOrWhiteSpace(n)));
            Assert.Empty(Repeated(names));
        }
        finally
        {
            CultureInfo.CurrentUICulture = before;
        }
    }

    /// <summary>Notes each setting's name as it's read; holds nothing, so every setting reads its default.</summary>
    internal sealed class Noting : IChipSettingsBackend
    {
        public HashSet<string> Keys { get; } = new(StringComparer.Ordinal);

        public JsonNode? Get(string key) => null;

        public void Set(string key, JsonNode? value) { }

        public void Note(string key, SettingKind kind) => this.Keys.Add(key);
    }
}
