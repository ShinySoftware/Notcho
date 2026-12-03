using System.Globalization;
using System.Resources;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;

namespace Notcho.Core.Tests;

/// <summary>
/// Every string table in Core, in English, French and Spanish: each one reaches IStringLocalizer through the
/// class it belongs to (as its generated FooLocalized does), and has every key in all three languages.
/// </summary>
public class LocalizationTests
{
    static readonly System.Reflection.Assembly Core = typeof(Notcho.App).Assembly;
    static readonly string[] Translations = ["fr", "es"];

    /// <summary>The class each Foo.resources belongs to: Notcho.Views.KeepAwakeTab for Notcho.Views.KeepAwakeTab.resources.</summary>
    public static TheoryData<string> Tables()
    {
        var data = new TheoryData<string>();
        foreach (var name in Core.GetManifestResourceNames().Where(n => n.EndsWith(".resources")))
            data.Add(name[..^".resources".Length]);
        return data;
    }

    [Theory]
    [MemberData(nameof(Tables))]
    public void EveryKeyIsInEveryLanguage(string table)
    {
        var owner = Core.GetType(table);
        Assert.True(owner != null, $"{table}.resx has no class {table} beside it");

        var factory = new ServiceCollection().AddLogging().AddLocalization().BuildServiceProvider().GetRequiredService<IStringLocalizerFactory>();
        var localizer = factory.Create(owner!);
        var english = new ResourceManager(table, Core).GetResourceSet(CultureInfo.InvariantCulture, true, false)!
            .Cast<System.Collections.DictionaryEntry>()
            .ToDictionary(e => (string)e.Key, e => (string)e.Value!);
        Assert.NotEmpty(english);

        foreach (var code in Translations)
        {
            var culture = CultureInfo.GetCultureInfo(code);
            var translated = new ResourceManager(table, Core).GetResourceSet(culture, true, false);
            Assert.True(translated != null, $"{table} has no {code} translation");
            var keys = translated!.Cast<System.Collections.DictionaryEntry>().Select(e => (string)e.Key).ToHashSet();
            var missing = english.Keys.Where(k => !keys.Contains(k)).ToList();
            Assert.True(missing.Count == 0, $"{table}.{code}.resx is missing {string.Join(", ", missing)}");

            var before = CultureInfo.CurrentUICulture;
            CultureInfo.CurrentUICulture = culture;
            try
            {
                var notFound = english.Keys.Where(k => localizer[k].ResourceNotFound).ToList();
                Assert.True(notFound.Count == 0, $"IStringLocalizer can't find {string.Join(", ", notFound)} in {table} ({code})");
            }
            finally
            {
                CultureInfo.CurrentUICulture = before;
            }

            // The same number of {0} placeholders, or a Format method throws (or drops a value) in that language.
            foreach (var (key, text) in english)
            {
                var other = translated.GetString(key)!;
                Assert.True(Placeholders(text).SetEquals(Placeholders(other)), $"{table}.{code}.resx: {key} has different placeholders from English");
            }
        }
    }

    [Fact]
    public void FrenchIsFrench()
    {
        var factory = new ServiceCollection().AddLogging().AddLocalization().BuildServiceProvider().GetRequiredService<IStringLocalizerFactory>();
        var localizer = factory.Create(Core.GetType("Notcho.Views.KeepAwakeTab")!);
        var before = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("fr-CA");
            Assert.Equal("Arrêter", localizer["Stop"]);
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("es-MX");
            Assert.Equal("Detener", localizer["Stop"]);
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("de-DE");
            Assert.Equal("Stop", localizer["Stop"]);
        }
        finally
        {
            CultureInfo.CurrentUICulture = before;
        }
    }

    static HashSet<string> Placeholders(string text)
        => System.Text.RegularExpressions.Regex.Matches(text, @"\{(\d+)[^}]*\}").Select(m => m.Groups[1].Value).ToHashSet();
}
