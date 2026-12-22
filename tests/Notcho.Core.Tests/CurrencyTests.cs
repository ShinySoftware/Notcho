using System.Globalization;
using Notcho.Services;

namespace Notcho.Core.Tests;

/// <summary>
/// Currency: the answers of Yahoo Finance and the ECB read from canned replies (never the network), the keypad, how
/// amounts, rates and days are written, and that every currency offered has a name in every language.
/// </summary>
public sealed class CurrencyTests
{
    static readonly DateTime Now = new(2026, 12, 21, 12, 0, 0, DateTimeKind.Utc);

    static long Unix(int year, int month, int day, int hour) => new DateTimeOffset(year, month, day, hour, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds();

    /// <summary>A Yahoo chart answer with these bars, as it comes.</summary>
    static string Yahoo(double price, double previous, params (long Time, double? Close)[] bars)
    {
        var times = String.Join(",", bars.Select(b => b.Time));
        var closes = String.Join(",", bars.Select(b => b.Close?.ToString(CultureInfo.InvariantCulture) ?? "null"));
        return $$$"""{"chart":{"result":[{"meta":{"currency":"USD","symbol":"EURUSD=X","regularMarketPrice":{{{price.ToString(CultureInfo.InvariantCulture)}}},"chartPreviousClose":{{{previous.ToString(CultureInfo.InvariantCulture)}}},"gmtoffset":0},"timestamp":[{{{times}}}],"indicators":{"quote":[{"close":[{{{closes}}}]}]}}],"error":null}}""";
    }

    [Fact]
    public void ALiveRateIsThePriceNowAgainstTheLastClose()
    {
        var quote = RateAnswers.YahooLive(Yahoo(1.0707, 1.0671), Now)!;

        Assert.Equal(1.0707, quote.Rate);
        Assert.Equal(1.0671, quote.Previous);
        Assert.Null(quote.Day);
        Assert.Equal(RateSource.Yahoo, quote.Source);
        Assert.Equal(0.337, quote.ChangePercent!.Value, 3);
    }

    [Theory]
    [InlineData("""{"chart":{"result":null,"error":{"code":"Not Found"}}}""")]
    [InlineData("""{"chart":{"result":[{"meta":{"regularMarketPrice":0}}]}}""")]
    [InlineData("<html>Too many requests</html>")]
    [InlineData("")]
    public void NoAnswerIsNoRate(string json) => Assert.Null(RateAnswers.YahooLive(json, Now));

    /// <summary>Daily bars start at midnight in London: 23:00 UTC the day before in summer, 00:00 UTC in winter.</summary>
    [Theory]
    [InlineData(2024, 6, 9, 23, 2024, 6, 10)]
    [InlineData(2024, 12, 2, 0, 2024, 12, 2)]
    [InlineData(2024, 3, 31, 0, 2024, 3, 31)]
    public void ADailyBarIsTheDayItStartsInLondon(int y, int m, int d, int h, int dy, int dm, int dd)
        => Assert.Equal(new DateOnly(dy, dm, dd), RateAnswers.YahooDay(Unix(y, m, d, h)));

    [Fact]
    public void APastDayIsItsCloseOrTheLastTradingDayBeforeIt()
    {
        // The week of 10 June 2024 in summer time, as Yahoo sends it: no bars for the weekend of the 15th and 16th.
        var json = Yahoo(1.07, 1.07,
            (Unix(2024, 6, 9, 23), 1.0779), (Unix(2024, 6, 10, 23), 1.0764), (Unix(2024, 6, 11, 23), 1.0740),
            (Unix(2024, 6, 12, 23), 1.0813), (Unix(2024, 6, 13, 23), 1.0739), (Unix(2024, 6, 16, 23), 1.0702));

        var wednesday = RateAnswers.YahooOn(json, new DateOnly(2024, 6, 12), Now)!;
        Assert.Equal(1.0740, wednesday.Rate);
        Assert.Equal(new DateOnly(2024, 6, 12), wednesday.Day);
        Assert.Null(wednesday.Previous);

        var sunday = RateAnswers.YahooOn(json, new DateOnly(2024, 6, 16), Now)!;
        Assert.Equal(1.0739, sunday.Rate);
        Assert.Equal(new DateOnly(2024, 6, 14), sunday.Day);

        Assert.Null(RateAnswers.YahooOn(json, new DateOnly(2024, 6, 1), Now));
    }

    [Fact]
    public void AChartLeavesOutEmptyBars()
    {
        var series = RateAnswers.YahooSeries(Yahoo(1, 1, (Unix(2026, 12, 1, 0), 1.05), (Unix(2026, 12, 2, 0), null), (Unix(2026, 12, 3, 0), 1.07), (Unix(2026, 12, 4, 0), 1.06)), Now)!;

        Assert.Equal([1.05, 1.07, 1.06], series.Points.Select(p => p.Rate));
        Assert.Equal(1.07, series.High);
        Assert.Equal(1.05, series.Low);
        Assert.Equal(0.952, series.ChangePercent, 3);
        Assert.Null(RateAnswers.YahooSeries(Yahoo(1, 1, (Unix(2026, 12, 1, 0), 1.05)), Now));
    }

    [Fact]
    public void ALongChartIsThinnedKeepingItsEnds()
    {
        var points = Enumerable.Range(0, 7000).Select(i => new RatePoint(Now.AddDays(i - 7000), i)).ToList();

        var thinned = RateAnswers.Thin(points);

        Assert.Equal(RateAnswers.MostPoints, thinned.Count);
        Assert.Equal(0, thinned[0].Rate);
        Assert.Equal(6999, thinned[^1].Rate);
        Assert.True(thinned.Zip(thinned.Skip(1)).All(p => p.First.Utc < p.Second.Utc));
    }

    [Fact]
    public void TheEcbsRatesAreReadForADayAndOverASpan()
    {
        var day = RateAnswers.EcbRate("""{"amount":1.0,"base":"CAD","date":"2024-06-14","rates":{"JPY":114.12}}""", "JPY", live: false, Now)!;
        Assert.Equal(114.12, day.Rate);
        Assert.Equal(new DateOnly(2024, 6, 14), day.Day);
        Assert.Equal(RateSource.Ecb, day.Source);

        var latest = RateAnswers.EcbRate("""{"amount":1.0,"base":"USD","date":"2026-12-21","rates":{"EUR":0.93397}}""", "EUR", live: true, Now)!;
        Assert.Null(latest.Day);
        Assert.Null(RateAnswers.EcbRate("""{"message":"not found"}""", "VND", live: true, Now));

        var series = RateAnswers.EcbSeries("""{"amount":1.0,"base":"USD","start_date":"2024-06-10","end_date":"2024-06-14","rates":{"2024-06-11":{"EUR":0.93197},"2024-06-10":{"EUR":0.92971},"2024-06-12":{"EUR":0.92894}}}""", "EUR", Now)!;
        Assert.Equal([0.92971, 0.93197, 0.92894], series.Points.Select(p => p.Rate));
        Assert.Equal(new DateTime(2024, 6, 10), series.Points[0].Utc);
    }

    [Theory]
    [InlineData(ChartRange.Day, "2026-12-14")]
    [InlineData(ChartRange.Month, "2026-11-21")]
    [InlineData(ChartRange.FiveYears, "2021-12-21")]
    [InlineData(ChartRange.All, "1999-01-04")]
    public void TheEcbsChartStartsWhereItsRangeDoes(ChartRange range, string start)
        => Assert.Equal(DateOnly.Parse(start, CultureInfo.InvariantCulture), RateAnswers.EcbStart(range, new DateOnly(2026, 12, 21)));

    [Fact]
    public void YahooIsAskedForThePairByItsSymbol() => Assert.Equal("CADJPY=X", RateAnswers.YahooSymbol("CAD", "JPY"));

    [Theory]
    [InlineData("0", "7", "7")]
    [InlineData("7", "00", "700")]
    [InlineData("0", "00", "0")]
    [InlineData("12", ".", "12.")]
    [InlineData("12.", ".", "12.")]
    [InlineData("12.5", "0", "12.50")]
    [InlineData("1.2345", "6", "1.2345")]
    [InlineData("1.23", "00", "1.2300")]
    [InlineData("1.234", "00", "1.234")]
    [InlineData("123456789012", "3", "123456789012")]
    [InlineData("12.5", "⌫", "12.")]
    [InlineData("7", "⌫", "0")]
    [InlineData("1234.5", "AC", "0")]
    public void TheKeypadTypesTheAmount(string text, string key, string after) => Assert.Equal(after, AmountInput.Press(text, key));

    [Theory]
    [InlineData("1234.5", "en-US", "1,234.5")]
    [InlineData("1234.", "en-US", "1,234.")]
    [InlineData("1234.50", "fr-FR", "1\u202f234,50")]
    [InlineData("0", "es-ES", "0")]
    public void TheAmountShowsAsTypedInTheLanguagesWay(string text, string culture, string shown)
        => Assert.Equal(shown, AmountInput.Show(text, new CultureInfo(culture)));

    [Theory]
    [InlineData(161.715, 2)]
    [InlineData(1.0707, 4)]
    [InlineData(0.934, 4)]
    [InlineData(0.006183, 6)]
    [InlineData(0.0000383, 8)]
    public void ARateShowsEnoughDecimalsToTellItApart(double rate, int decimals) => Assert.Equal(decimals, CurrencyFormat.RateDecimals(rate));

    [Fact]
    public void AmountsChangesAndDaysAreWrittenInTheLanguagesWay()
    {
        var us = new CultureInfo("en-US");
        Assert.Equal("16,172", CurrencyFormat.Money(16171.5, 0, us));
        Assert.Equal("+0.42%", CurrencyFormat.Change(0.4216, us));
        Assert.Equal("−1.20%", CurrencyFormat.Change(-1.2, us));
        Assert.Equal("Fri, Dec 19, 2025", CurrencyFormat.Day(new DateOnly(2025, 12, 19), us));
        Assert.Equal("ven. 19 déc. 2025", CurrencyFormat.Day(new DateOnly(2025, 12, 19), new CultureInfo("fr-FR")));
    }

    [Theory]
    [InlineData("en")]
    [InlineData("fr")]
    [InlineData("es")]
    public void EveryCurrencyHasANameInEveryLanguage(string language)
    {
        var before = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = new CultureInfo(language);
            var unnamed = CurrencyCodes.All.Where(c => c.Name == c.Code).Select(c => c.Code).ToList();
            Assert.Empty(unnamed);
        }
        finally
        {
            CultureInfo.CurrentUICulture = before;
        }
    }

    [Fact]
    public void EveryCurrencyIsOfferedOnceAndTheEcbHasThirty()
    {
        Assert.Equal(CurrencyCodes.All.Count, CurrencyCodes.All.Select(c => c.Code).Distinct().Count());
        Assert.Equal(30, CurrencyCodes.All.Count(c => c.Ecb));
        Assert.Equal("EUR", CurrencyCodes.Find("eur")?.Code);
        Assert.Null(CurrencyCodes.Find("BGN"));
    }

    [Fact]
    public void TheListToStartWithNeverHasWhatsConvertedFrom()
    {
        Assert.Equal(["EUR", "GBP", "JPY", "CAD", "AUD"], CurrencyCodes.Defaults("USD"));
        Assert.Equal(["USD", "EUR", "GBP", "JPY", "AUD"], CurrencyCodes.Defaults("CAD"));
    }
}
