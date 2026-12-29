using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.AI;
using Notcho.Chips;
using Notcho.Platform;
using Notcho.Services;
using Shiny.DocumentConvert;
using Shiny.Locations;

namespace Notcho.Core.Tests;

/// <summary>
/// The tools the Clipboard, File Tray, Weather, Currency and Stocks chips give the Assistant: which are offered with
/// writing off and on, what they answer against fakes (canned HTTP for the rates, prices and forecasts), and that a
/// password manager's concealed copy never reaches the model. Monday 21 December 2026, twenty past two (UTC) throughout.
/// </summary>
public sealed class ChipAiToolsTests : IDisposable
{
    static readonly DateTimeOffset Now = new(2026, 12, 21, 14, 20, 0, TimeSpan.Zero);

    readonly string folder = Path.Combine(Path.GetTempPath(), "notcho-aitools-" + Guid.NewGuid().ToString("N"));
    readonly Clock clock = new();

    public ChipAiToolsTests() => Directory.CreateDirectory(this.folder);

    public void Dispose() => Directory.Delete(this.folder, recursive: true);

    // -------------------------------------------------------------------------------------------------
    // Clipboard
    // -------------------------------------------------------------------------------------------------

    (ClipboardAiTools Tools, ClipboardService Clipboard, FakeClipboard Watcher) Clipboard()
    {
        var settings = new ClipboardSettings();
        settings.Bind(new DrawTests.MemorySettings());
        var watcher = new FakeClipboard();
        var clipboard = new ClipboardService(settings, watcher, new Inline(), this.clock);
        return (new ClipboardAiTools(clipboard, new Inline(), this.clock, new ClipboardAiToolsLocalized(Strings.For<ClipboardAiTools>())), clipboard, watcher);
    }

    [Fact]
    public void TheClipboardCopiesOnlyWithWritingOn()
    {
        var (tools, _, _) = Clipboard();
        Assert.Equal("clipboard", tools.Id);
        Assert.True(tools.HasWriteTools);
        Assert.False(((IAiToolSource)tools).OnByDefault);
        Assert.Equal(["clipboard_history"], Names(tools, write: false));
        Assert.Equal(["clipboard_history", "clipboard_copy"], Names(tools, write: true));
    }

    [Fact]
    public async Task TheHistoryIsTheTextCopiedNewestFirstWithoutPictures()
    {
        var (tools, _, watcher) = Clipboard();
        watcher.CopyElsewhere("Meet at the station at six");
        this.clock.Now = Now.AddMinutes(1);
        watcher.CopyElsewhere("https://example.com/tickets");
        this.clock.Now = Now.AddMinutes(2);
        watcher.CopyImageElsewhere();

        var clips = (await Call(tools, "clipboard_history")).GetProperty("clips").EnumerateArray().ToList();
        Assert.Equal(["https://example.com/tickets", "Meet at the station at six"], clips.Select(c => c.GetProperty("text").GetString()));
        Assert.Equal("2026-12-21 14:21", clips[0].GetProperty("copied").GetString());
        Assert.Equal("link", clips[0].GetProperty("kind").GetString());
    }

    [Fact]
    public async Task TheHistoryIsCountedSearchedAndCutShort()
    {
        var (tools, _, watcher) = Clipboard();
        for (var i = 0; i < 5; i++)
        {
            this.clock.Now = Now.AddMinutes(i);
            watcher.CopyElsewhere($"note {i}");
        }
        this.clock.Now = Now.AddMinutes(10);
        watcher.CopyElsewhere(new string('x', ClipboardAiTools.MostLength + 500));

        var two = (await Call(tools, "clipboard_history", ("count", 2))).GetProperty("clips");
        Assert.Equal(2, two.GetArrayLength());
        var cut = two[0];
        Assert.Equal(ClipboardAiTools.MostLength, cut.GetProperty("text").GetString()!.Length);
        Assert.Equal(ClipboardAiTools.MostLength + 500, cut.GetProperty("cut_from").GetInt32());

        var found = (await Call(tools, "clipboard_history", ("query", "NOTE 3"))).GetProperty("clips");
        Assert.Equal("note 3", Assert.Single(found.EnumerateArray()).GetProperty("text").GetString());
    }

    [Fact]
    public async Task AConcealedCopyNeverReachesTheModel()
    {
        var (tools, clipboard, watcher) = Clipboard();
        watcher.CopyElsewhere("Shopping list");
        // A password manager's copy, and Notcho's own generated password, both marked concealed.
        watcher.CopyElsewhere("hunter2-correct-horse", concealed: true);
        watcher.SetText("Gx7!pQ2#vL9m", concealed: true);

        Assert.DoesNotContain(clipboard.Items, i => i.Text.Contains("hunter2") || i.Text.Contains("Gx7"));
        var answer = (await Call(tools, "clipboard_history", ("count", 50))).GetRawText();
        Assert.Contains("Shopping list", answer);
        Assert.DoesNotContain("hunter2", answer);
        Assert.DoesNotContain("Gx7", answer);
        var searched = (await Call(tools, "clipboard_history", ("query", "hunter2"))).GetProperty("clips");
        Assert.Equal(0, searched.GetArrayLength());
    }

    [Fact]
    public async Task CopyingPutsTheTextOnTheClipboardAndAtTheTopOfTheHistory()
    {
        var (tools, clipboard, watcher) = Clipboard();
        watcher.CopyElsewhere("older");
        this.clock.Now = Now.AddMinutes(1);

        Assert.Equal("Copied.", await CallText(tools, "clipboard_copy", ("text", "Flight BA117, seat 32A")));
        Assert.Equal("Flight BA117, seat 32A", watcher.Text);
        Assert.False(watcher.Concealed);
        Assert.Equal("Flight BA117, seat 32A", clipboard.Items[0].Text);
        Assert.Equal("There's no text to copy.", await CallText(tools, "clipboard_copy", ("text", "  ")));
    }

    // -------------------------------------------------------------------------------------------------
    // File Tray
    // -------------------------------------------------------------------------------------------------

    (TrayAiTools Tools, FileTrayService Tray) Tray(IScreenCapture? capture = null)
    {
        var settings = new TraySettings();
        settings.Bind(new DrawTests.MemorySettings());
        var tray = new FileTrayService(settings, new NoFileActions(), new FileTrayServiceLocalized(Strings.For<FileTrayService>()), time: this.clock);
        var tools = new TrayAiTools(tray, new Inline(), capture == null ? [] : [capture], new TrayAiToolsLocalized(Strings.For<TrayAiTools>()))
        {
            Folder = Path.Combine(this.folder, "Saved")
        };
        return (tools, tray);
    }

    string File(string name, string text)
    {
        var path = Path.Combine(this.folder, name);
        System.IO.File.WriteAllText(path, text);
        return path;
    }

    [Fact]
    public void TheTraySavesTextOnlyWithWritingOn()
    {
        var (tools, _) = Tray();
        Assert.Equal("tray", tools.Id);
        Assert.True(tools.HasWriteTools);
        Assert.Equal(["tray_list", "tray_read"], Names(tools, write: false));
        Assert.Equal(["tray_list", "tray_read", "tray_add_text"], Names(tools, write: true));
    }

    [Fact]
    public async Task TheListHasEachFilesNameKindSizeAndWhenItCame()
    {
        var (tools, tray) = Tray();
        var notes = File("notes.md", "# Plan\nShip it");
        var photo = File("receipt.jpg", "not really a picture");
        tray.Add([notes, photo, this.folder]);

        var files = (await Call(tools, "tray_list")).GetProperty("files").EnumerateArray().ToList();
        Assert.Equal(["notes.md", "receipt.jpg", Path.GetFileName(this.folder)], files.Select(f => f.GetProperty("name").GetString()));
        Assert.Equal(["text", "picture", "folder"], files.Select(f => f.GetProperty("kind").GetString()));
        Assert.Equal(new FileInfo(notes).Length, files[0].GetProperty("size").GetInt64());
        Assert.Equal(TimeZoneInfo.ConvertTime(Now, TimeZoneInfo.Local).ToString("yyyy-MM-dd HH:mm"), files[0].GetProperty("added").GetString());
        Assert.False(files[2].TryGetProperty("size", out _));
    }

    [Fact]
    public async Task ATextFileIsReadByItsNameAndCutShort()
    {
        var (tools, tray) = Tray();
        tray.Add([File("Notes.md", "# Plan\nShip it"), File("big.log", new string('a', TrayAiTools.MostText + 10))]);

        var notes = await Call(tools, "tray_read", ("name", "notes.md"));
        Assert.Equal("Notes.md", notes.GetProperty("name").GetString());
        Assert.Equal("# Plan\nShip it", notes.GetProperty("text").GetString());
        Assert.False(notes.TryGetProperty("cut", out _));

        var big = await Call(tools, "tray_read", ("name", "big"));
        Assert.Equal(TrayAiTools.MostText, big.GetProperty("text").GetString()!.Length);
        Assert.True(big.GetProperty("cut").GetBoolean());

        Assert.StartsWith("There's no file of that name", await CallText(tools, "tray_read", ("name", "missing.txt")));
    }

    [Fact]
    public async Task APdfIsReadAsItsText()
    {
        var (tools, tray) = Tray();
        var pdf = Path.Combine(this.folder, "Invoice.pdf");
        var source = File("invoice.md", "# Invoice\n\nTotal due by Friday: 120 euros.");
        await new DocumentConverter().ConvertFileAsync(source, pdf, cancellationToken: TestContext.Current.CancellationToken);
        tray.Add([pdf]);

        var text = (await Call(tools, "tray_read", ("name", "Invoice.pdf"))).GetProperty("text").GetString()!;
        Assert.Contains("Invoice", text);
        Assert.Contains("120 euros", text);
    }

    [Fact]
    public async Task APictureIsReadWhereTheHeadReadsPictures()
    {
        var photo = File("whiteboard.png", "pixels");
        var (blind, blindTray) = Tray();
        blindTray.Add([photo]);
        Assert.Equal("This computer can't read the text in pictures.", await CallText(blind, "tray_read", ("name", "whiteboard.png")));

        var (tools, tray) = Tray(new ReadingCapture("Q1 goals\nHire two"));
        tray.Add([photo]);
        Assert.Equal("Q1 goals\nHire two", (await Call(tools, "tray_read", ("name", "whiteboard"))).GetProperty("text").GetString());
    }

    [Fact]
    public async Task TextIsSavedIntoTheTrayAsAFile()
    {
        var (tools, tray) = Tray();
        Assert.Equal("Saved in the tray as Summary.md.", await CallText(tools, "tray_add_text", ("name", "Summary.md"), ("text", "Done.")));
        Assert.Equal("Saved in the tray as Summary 2.md.", await CallText(tools, "tray_add_text", ("name", "Summary.md"), ("text", "Again.")));
        // No folder of the model's choosing, and no extension that isn't text.
        Assert.Equal("Saved in the tray as run.sh-oops.app.txt.", await CallText(tools, "tray_add_text", ("name", "../../run.sh-oops.app"), ("text", "echo")));

        Assert.Equal(3, tray.Files.Count);
        Assert.All(tray.Files, f => Assert.Equal(Path.Combine(this.folder, "Saved"), Path.GetDirectoryName(f)));
        Assert.Equal("Done.", System.IO.File.ReadAllText(tray.Files[0]));
        Assert.Equal("A file needs a name and its text.", await CallText(tools, "tray_add_text", ("name", "empty.txt")));
    }

    // -------------------------------------------------------------------------------------------------
    // Weather
    // -------------------------------------------------------------------------------------------------

    const string Forecast = """
        {"utc_offset_seconds":3600,
         "current":{"temperature_2m":6.4,"weather_code":61,"is_day":1},
         "hourly":{"time":["2026-12-21T15:00","2026-12-21T16:00","2026-12-21T17:00"],"temperature_2m":[6.0,5.2,4.4],"weather_code":[61,3,0],"is_day":[1,1,0],"precipitation_probability":[80,40,null]},
         "daily":{"time":["2026-12-21","2026-12-22"],"weather_code":[61,2],"temperature_2m_max":[7.2,9.0],"temperature_2m_min":[2.1,3.4],"precipitation_probability_max":[85,10]}}
        """;

    (WeatherAiTools Tools, FakeHttp Http) Weather(params WeatherPlace[] places)
    {
        var settings = new WeatherSettings();
        settings.Bind(new DrawTests.MemorySettings());
        settings.WeatherUseCurrentLocation = false;
        settings.TemperatureUnit = "c";
        settings.WeatherPlaces = places;
        var http = new FakeHttp(_ => Forecast);
        var weather = new WeatherService(settings, this.clock, new NoGeocoder()) { Handler = () => http };
        return (new WeatherAiTools(weather, new Inline(), new WeatherAiToolsLocalized(Strings.For<WeatherAiTools>())), http);
    }

    [Fact]
    public void TheWeatherOnlyReads()
    {
        var (tools, _) = Weather();
        Assert.Equal("weather", tools.Id);
        Assert.False(tools.HasWriteTools);
        Assert.Equal(["weather_now"], Names(tools, write: false));
        Assert.Equal(["weather_now"], Names(tools, write: true));
    }

    [Fact]
    public async Task TheWeatherIsNowAndTheForecastForThePlaces()
    {
        var (tools, http) = Weather(new WeatherPlace("Paris, Île-de-France, France", 48.857, 2.352), new WeatherPlace("Lyon, France", 45.76, 4.83));

        var answer = await Call(tools, "weather_now", ("place", "paris"));
        Assert.Equal("°C", answer.GetProperty("unit").GetString());
        var paris = Assert.Single(answer.GetProperty("places").EnumerateArray());
        Assert.Equal("Paris, Île-de-France, France", paris.GetProperty("place").GetString());
        Assert.Equal(6, paris.GetProperty("now").GetProperty("temperature").GetDouble());
        Assert.Equal(WeatherService.Describe(61), paris.GetProperty("now").GetProperty("conditions").GetString());
        Assert.Equal(7, paris.GetProperty("today").GetProperty("high").GetDouble());
        var hours = paris.GetProperty("hours").EnumerateArray().ToList();
        Assert.Equal("2026-12-21 15:00", hours[0].GetProperty("time").GetString());
        Assert.Equal(80, hours[0].GetProperty("precipitation_chance").GetInt32());
        Assert.False(hours[2].TryGetProperty("precipitation_chance", out _));
        Assert.Equal(["2026-12-21", "2026-12-22"], paris.GetProperty("days").EnumerateArray().Select(d => d.GetProperty("date").GetString()));

        // Both places were fetched; asked again while fresh, neither is fetched again.
        Assert.Equal(2, http.Asked.Count);
        var all = await Call(tools, "weather_now");
        Assert.Equal(2, all.GetProperty("places").GetArrayLength());
        Assert.Equal(2, http.Asked.Count);
    }

    [Fact]
    public async Task APlaceThatIsntTheirsIsNotLookedUp()
    {
        var (tools, http) = Weather(new WeatherPlace("Paris, France", 48.857, 2.352));
        var answer = await Call(tools, "weather_now", ("place", "Tokyo"));
        Assert.Equal("That isn't one of the user's places.", answer.GetProperty("error").GetString());
        Assert.Equal(["Paris, France"], answer.GetProperty("places").EnumerateArray().Select(p => p.GetString()));
        Assert.Empty(http.Asked);

        var (none, _) = Weather();
        Assert.StartsWith("There are no places", await CallText(none, "weather_now"));
    }

    // -------------------------------------------------------------------------------------------------
    // Currency
    // -------------------------------------------------------------------------------------------------

    CurrencyAiTools Currency(FakeHttp http)
        => new(new CurrencyRates(this.clock) { Handler = () => http }, this.clock, new CurrencyAiToolsLocalized(Strings.For<CurrencyAiTools>()));

    [Fact]
    public void CurrencyOnlyReads()
    {
        var tools = Currency(new FakeHttp(_ => "{}"));
        Assert.Equal("currency", tools.Id);
        Assert.False(tools.HasWriteTools);
        Assert.Equal(["currency_convert"], Names(tools, write: false));
        Assert.Equal(["currency_convert"], Names(tools, write: true));
    }

    [Fact]
    public async Task AnAmountIsConvertedAtTheRateNow()
    {
        var http = new FakeHttp(_ => """{"chart":{"result":[{"meta":{"regularMarketPrice":0.9512,"chartPreviousClose":0.95}}]}}""");
        var answer = await Call(Currency(http), "currency_convert", ("amount", 250), ("from", "usd"), ("to", "EUR"));
        Assert.Contains("USDEUR=X", Assert.Single(http.Asked));
        Assert.Equal("USD", answer.GetProperty("from").GetString());
        Assert.Equal(237.8, answer.GetProperty("converted").GetDouble());
        Assert.Equal(0.9512, answer.GetProperty("rate").GetDouble());
        Assert.True(answer.GetProperty("live").GetBoolean());
        Assert.Equal("Yahoo Finance", answer.GetProperty("source").GetString());
    }

    [Fact]
    public async Task APastDaysRateIsThatDaysClose()
    {
        // Daily bars at midnight in London: 1, 2 and 3 December 2025, the 3rd after the day asked for.
        var http = new FakeHttp(_ => """{"chart":{"result":[{"timestamp":[1764547200,1764633600,1764720000],"indicators":{"quote":[{"close":[155.1,155.9,156.4]}]}}]}}""");
        var answer = await Call(Currency(http), "currency_convert", ("amount", "10"), ("from", "USD"), ("to", "JPY"), ("date", "2025-12-02"));
        Assert.Equal(1559, answer.GetProperty("converted").GetDouble());
        Assert.Equal("2025-12-02", answer.GetProperty("rate_of").GetString());
        Assert.Contains("period1=", Assert.Single(http.Asked));
    }

    [Fact]
    public async Task CurrencyTurnsAwayWhatIsntACurrencyOrADate()
    {
        var http = new FakeHttp(_ => "{}");
        var tools = Currency(http);
        Assert.StartsWith("Give both currencies", await CallText(tools, "currency_convert", ("amount", 5), ("from", "dollars"), ("to", "EUR")));
        Assert.Equal("Give the amount as a number.", await CallText(tools, "currency_convert", ("amount", "lots"), ("from", "USD"), ("to", "EUR")));
        Assert.Equal("Give the date as yyyy-MM-dd.", await CallText(tools, "currency_convert", ("amount", 5), ("from", "USD"), ("to", "EUR"), ("date", "last Tuesday")));
        Assert.Empty(http.Asked);
        // Neither Yahoo nor, for a currency the ECB hasn't, the fallback.
        Assert.Equal("No rate from USD to AED could be found.", await CallText(tools, "currency_convert", ("amount", 5), ("from", "USD"), ("to", "AED")));
    }

    // -------------------------------------------------------------------------------------------------
    // Stocks
    // -------------------------------------------------------------------------------------------------

    static string Chart(string symbol, string name, double price, double previous) =>
        "{\"chart\":{\"result\":[{\"meta\":{\"symbol\":\"" + symbol + "\",\"shortName\":\"" + name + "\",\"currency\":\"USD\",\"fullExchangeName\":\"NasdaqGS\"," +
        "\"regularMarketPrice\":" + price.ToString(System.Globalization.CultureInfo.InvariantCulture) + ",\"previousClose\":" + previous.ToString(System.Globalization.CultureInfo.InvariantCulture) + ",\"regularMarketTime\":1766326800}," +
        "\"indicators\":{\"quote\":[{\"close\":[" + previous.ToString(System.Globalization.CultureInfo.InvariantCulture) + "," + price.ToString(System.Globalization.CultureInfo.InvariantCulture) + "]}]}}]}}";

    (StocksAiTools Tools, StocksService Stocks, FakeHttp Http) Stocks(params string[] followed)
    {
        var settings = new StocksSettings();
        settings.Bind(new DrawTests.MemorySettings());
        settings.StockSymbols = followed;
        var http = new FakeHttp(request => request.Contains("NOPE") ? null : request.Contains("AAPL") ? Chart("AAPL", "Apple Inc.", 250.5, 245) : Chart("MSFT", "Microsoft", 480, 482));
        var stocks = new StocksService(settings, this.clock, new StocksServiceLocalized(Strings.For<StocksService>())) { Handler = () => http };
        return (new StocksAiTools(stocks, new Inline(), this.clock, new StocksAiToolsLocalized(Strings.For<StocksAiTools>())), stocks, http);
    }

    [Fact]
    public void StocksOnlyRead()
    {
        var (tools, _, _) = Stocks();
        Assert.Equal("stocks", tools.Id);
        Assert.False(tools.HasWriteTools);
        Assert.Equal(["stocks_quote", "stocks_followed"], Names(tools, write: false));
        Assert.Equal(["stocks_quote", "stocks_followed"], Names(tools, write: true));
    }

    [Fact]
    public async Task AnySymbolIsQuotedWithTheDaysChange()
    {
        var (tools, _, _) = Stocks("MSFT");
        var quotes = (await Call(tools, "stocks_quote", ("symbols", new[] { "aapl", "NOPE" }))).GetProperty("quotes").EnumerateArray().ToList();
        Assert.Equal("AAPL", quotes[0].GetProperty("symbol").GetString());
        Assert.Equal("Apple Inc.", quotes[0].GetProperty("name").GetString());
        Assert.Equal(250.5, quotes[0].GetProperty("price").GetDouble());
        Assert.Equal(2.24, quotes[0].GetProperty("change_percent").GetDouble());
        Assert.Equal("USD", quotes[0].GetProperty("currency").GetString());
        Assert.Equal("NOPE", quotes[1].GetProperty("symbol").GetString());
        Assert.Equal("Not found", quotes[1].GetProperty("error").GetString());
    }

    [Fact]
    public async Task TheFollowedSymbolsAreGivenInOrderAndNotFetchedTwiceWhileFresh()
    {
        var (tools, stocks, http) = Stocks("MSFT", "AAPL");
        var followed = (await Call(tools, "stocks_followed")).GetProperty("followed").EnumerateArray().ToList();
        Assert.Equal(["MSFT", "AAPL"], followed.Select(f => f.GetProperty("symbol").GetString()));
        Assert.Equal(-2, followed[0].GetProperty("change").GetDouble());
        Assert.Equal(2, http.Asked.Count);

        // Asked for by quote while fresh: what the tab has, without fetching.
        var quote = (await Call(tools, "stocks_quote", ("symbols", "msft"))).GetProperty("quotes")[0];
        Assert.Equal(480, quote.GetProperty("price").GetDouble());
        Assert.Equal(2, http.Asked.Count);
        Assert.NotNull(stocks.Get("MSFT"));
    }

    // -------------------------------------------------------------------------------------------------
    // Helpers and fakes
    // -------------------------------------------------------------------------------------------------

    static List<string> Names(IAiToolSource source, bool write) => source.GetTools(write).Select(t => t.Name).ToList();

    static async Task<string> CallText(IAiToolSource source, string name, params (string Name, object? Value)[] args)
    {
        var tool = (AIFunction)source.GetTools(write: true).Single(t => t.Name == name);
        var arguments = new AIFunctionArguments();
        foreach (var (key, value) in args)
            arguments[key] = value is string or null ? value : JsonSerializer.SerializeToElement(value, TestJson.Default.Options);
        return (string)(await tool.InvokeAsync(arguments, TestContext.Current.CancellationToken))!;
    }

    static async Task<JsonElement> Call(IAiToolSource source, string name, params (string Name, object? Value)[] args)
        => JsonDocument.Parse(await CallText(source, name, args)).RootElement.Clone();

    sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = ChipAiToolsTests.Now;
        public override DateTimeOffset GetUtcNow() => this.Now;
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }

    sealed class Inline : IDispatcher
    {
        public bool IsDispatchRequired => false;
        public bool Dispatch(Action action)
        {
            action();
            return true;
        }
        public bool DispatchDelayed(TimeSpan delay, Action action) => true;
        public IDispatcherTimer CreateTimer() => throw new NotSupportedException();
    }

    /// <summary>The system clipboard as every head treats it: a copy marked concealed is never reported.</summary>
    sealed class FakeClipboard : IClipboardWatcher
    {
        public event EventHandler<string>? TextCopied;
        public event EventHandler<byte[]>? ImageCopied;

        public string? Text { get; private set; }
        public bool Concealed { get; private set; }

        public void Start() { }

        public void SetText(string text, bool concealed = false)
        {
            this.Text = text;
            this.Concealed = concealed;
        }

        public void SetImage(byte[] png) { }

        /// <summary>Something copied in another app, reported unless it was marked concealed.</summary>
        public void CopyElsewhere(string text, bool concealed = false)
        {
            this.SetText(text, concealed);
            if (!concealed)
                this.TextCopied?.Invoke(this, text);
        }

        /// <summary>A picture copied: not one that decodes, so it never lands, as the tool never shows one anyway.</summary>
        public void CopyImageElsewhere() => this.ImageCopied?.Invoke(this, [1, 2, 3]);
    }

    /// <summary>Answers every request with the text given for its address (or a 404 for none), and keeps the addresses.</summary>
    sealed class FakeHttp(Func<string, string?> answer) : HttpMessageHandler
    {
        public List<string> Asked { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var url = request.RequestUri!.ToString();
            this.Asked.Add(url);
            var body = answer(url);
            return Task.FromResult(body == null
                ? new HttpResponseMessage(HttpStatusCode.NotFound)
                : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
        }
    }

    sealed class NoGeocoder : IGeocoder
    {
        public bool IsSupported => false;
        public Task<IReadOnlyList<Shiny.Locations.Placemark>> ReverseGeocode(Position position, CancellationToken cancelToken = default) => Task.FromResult<IReadOnlyList<Shiny.Locations.Placemark>>([]);
    }

    sealed class NoFileActions : IFileActions
    {
        public void Copy(IReadOnlyList<string> paths) { }
        public void Reveal(IReadOnlyList<string> paths) { }
        public string FileManagerName => "Finder";
        public void Open(string path) { }
        public string? ShareName => null;
        public string ShareSymbol => "square.and.arrow.up";
        public void Share(IReadOnlyList<string> paths) { }
    }

    /// <summary>A head that reads the text in a picture file, always the same text.</summary>
    sealed class ReadingCapture(string text) : IScreenCapture
    {
        public bool ReadsFileText => true;
        public Task<string> RecogniseFileTextAsync(string path, CancellationToken cancellationToken) => Task.FromResult(text);
        public CapturePermission Permission => CapturePermission.Granted;
        public bool Supports(CaptureMode mode, CaptureScope scope) => true;
        public CaptureExtras Extras(CaptureMode mode) => CaptureExtras.None;
        public string? Note => null;
        public bool ChoosesWindowsOnScreen => false;
        public Task<bool> RequestPermissionAsync() => Task.FromResult(true);
        public string? PermissionSettingsName => null;
        public bool OpenPermissionSettings() => true;
        public IReadOnlyList<CaptureDisplay> Displays => [];
        public string? SystemFolder => null;
        public string MovieExtension => ".mov";
        public Task<CaptureTarget?> ChooseAsync(CaptureScope scope, string? displayId, CancellationToken cancellationToken) => Task.FromResult<CaptureTarget?>(null);
        public Task ScreenshotAsync(CaptureTarget target, CaptureSettings settings, string path, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task<ICaptureRecording> RecordAsync(CaptureTarget target, CaptureSettings settings, string path, CancellationToken cancellationToken) => throw new NotSupportedException();
    }
}

/// <summary>The arguments the tests hand a tool, as the JSON a model's call is parsed into.</summary>
[System.Text.Json.Serialization.JsonSerializable(typeof(int))]
[System.Text.Json.Serialization.JsonSerializable(typeof(double))]
[System.Text.Json.Serialization.JsonSerializable(typeof(string[]))]
sealed partial class TestJson : System.Text.Json.Serialization.JsonSerializerContext;
