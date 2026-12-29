using System.Globalization;
using System.Resources;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;

namespace Notcho.Core.Tests;

/// <summary>
/// Every string table in Core, the SDK, every chip, and the phone app's SDK and pages, in English, French and Spanish: each
/// one reaches IStringLocalizer through the class it belongs to (as its generated FooLocalized does), and has every key in
/// all three languages. The phone app's own shell (a WebAssembly app, which a test can't load) is checked from its files.
/// </summary>
public class LocalizationTests
{
    static readonly string[] Translations = ["fr", "es"];

    /// <summary>Core, every assembly the default chips and the heads' own chips (Mirror, AirPlay) bring, and the phone's pages.</summary>
    static readonly System.Reflection.Assembly[] Assemblies = new[] { typeof(Notcho.DefaultChips).Assembly, typeof(Notcho.Chips.MirrorChip).Assembly, typeof(Notcho.Chips.AirPlayChip).Assembly }
        .SelectMany(a => a.GetReferencedAssemblies().Append(a.GetName()))
        .Where(n => n.Name!.StartsWith("Notcho.", StringComparison.Ordinal))
        .Select(System.Reflection.Assembly.Load)
        .Append(typeof(Notcho.App).Assembly)
        .Append(typeof(Notcho.Deck.Web.DeckBar).Assembly)
        .Append(typeof(Notcho.Deck.Pages.Keys.KeysPage).Assembly)
        .Append(typeof(Notcho.Deck.Pages.Remote.RemotePad).Assembly)
        .Append(typeof(Notcho.Deck.Pages.Gamepad.GamepadPad).Assembly)
        .Append(typeof(Notcho.Deck.Pages.Prompter.PrompterPage).Assembly)
        .Append(typeof(Notcho.Deck.Pages.Sound.SoundPage).Assembly)
        .Append(typeof(Notcho.Deck.Pages.Lights.LightsPad).Assembly)
        .Append(typeof(Notcho.Deck.Pages.Microphone.MicrophonePad).Assembly)
        .Append(typeof(Notcho.Deck.Pages.Scan.ScanPad).Assembly)
        .Append(typeof(Notcho.Deck.Pages.Uptime.UptimeDeckPage).Assembly)
        .DistinctBy(a => a.FullName)
        .ToArray();

    static System.Reflection.Assembly Named(string name) => Assemblies.Single(a => a.GetName().Name == name);

    /// <summary>
    /// The class each Foo.resources belongs to, with its assembly: "Notcho.Chips.Awake|Notcho.Views.KeepAwakeTab" for
    /// Notcho.Views.KeepAwakeTab.resources in the Awake chip.
    /// </summary>
    public static TheoryData<string> Tables()
    {
        var data = new TheoryData<string>();
        var tables = Assemblies.SelectMany(a => a.GetManifestResourceNames().Where(n => n.EndsWith(".resources")).Select(n => $"{a.GetName().Name}|{n[..^".resources".Length]}"));
        foreach (var table in tables)
            data.Add(table);
        return data;
    }

    [Theory]
    [MemberData(nameof(Tables))]
    public void EveryKeyIsInEveryLanguage(string assemblyAndTable)
    {
        var parts = assemblyAndTable.Split('|');
        var Core = Named(parts[0]);
        var table = parts[1];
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

    /// <summary>Notcho.Deck.Web's own tables (the pairing screen), as files: a key and its placeholders in every language.</summary>
    public static TheoryData<string> DeckWebTables()
    {
        var data = new TheoryData<string>();
        var folder = Path.Combine(RepoRoot(), "src", "Notcho.Deck.Web");
        var english = Directory.EnumerateFiles(folder, "*.resx", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}") && !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"))
            .Where(f => Path.GetFileNameWithoutExtension(f).IndexOf('.') < 0);
        foreach (var file in english)
            data.Add(Path.GetRelativePath(folder, file));
        return data;
    }

    [Theory]
    [MemberData(nameof(DeckWebTables))]
    public void DeckWebKeysAreInEveryLanguage(string relative)
    {
        var path = Path.Combine(RepoRoot(), "src", "Notcho.Deck.Web", relative);
        var english = ReadResx(path);
        Assert.NotEmpty(english);
        foreach (var code in Translations)
        {
            var translatedPath = Path.ChangeExtension(path, $".{code}.resx");
            Assert.True(File.Exists(translatedPath), $"{relative} has no {code} translation");
            var translated = ReadResx(translatedPath);
            var missing = english.Keys.Where(k => !translated.ContainsKey(k)).ToList();
            Assert.True(missing.Count == 0, $"{relative} ({code}) is missing {string.Join(", ", missing)}");
            var different = english.Where(e => !Placeholders(e.Value).SetEquals(Placeholders(translated[e.Key]))).Select(e => e.Key).ToList();
            Assert.True(different.Count == 0, $"{relative} ({code}): {string.Join(", ", different)} have different placeholders from English");
        }
    }

    static Dictionary<string, string> ReadResx(string path)
        => System.Xml.Linq.XDocument.Load(path).Root!.Elements("data")
            .ToDictionary(d => (string)d.Attribute("name")!, d => (string?)d.Element("value") ?? "");

    /// <summary>The checkout, found from the test's own folder upwards.</summary>
    static string RepoRoot()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder != null && !File.Exists(Path.Combine(folder.FullName, "Notcho.slnx")))
            folder = folder.Parent;
        return folder?.FullName ?? throw new DirectoryNotFoundException("Notcho.slnx not found above the test.");
    }

    [Fact]
    public void FrenchIsFrench()
    {
        var factory = new ServiceCollection().AddLogging().AddLocalization().BuildServiceProvider().GetRequiredService<IStringLocalizerFactory>();
        var localizer = factory.Create(typeof(Notcho.Chips.AwakeChip).Assembly.GetType("Notcho.Views.KeepAwakeTab")!);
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
