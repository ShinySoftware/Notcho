using System.Globalization;
using Microsoft.Extensions.Logging.Abstractions;
using Notcho.Services;
using Shiny.AiConversation;

namespace Notcho.Core.Tests;

/// <summary>
/// What the Assistant costs: a turn's tokens added to its month and service, old months dropped, a month's totals, the
/// person's own prices kept per service, the estimate made only from one, and the numbers written short.
/// </summary>
public sealed class AssistantCostTests
{
    static readonly DateTimeOffset December = new(2026, 12, 29, 10, 0, 0, TimeSpan.Zero);
    static readonly CultureInfo English = CultureInfo.GetCultureInfo("en-US");
    static readonly CultureInfo French = CultureInfo.GetCultureInfo("fr-FR");

    [Fact]
    public void Add_SumsTurns_ByMonthAndService()
    {
        IReadOnlyList<AssistantUsageEntry> totals = [];
        totals = AssistantCosts.Add(totals, December, "claude", new UsageSnapshot(1_000, 200, 400, null, 1_200));
        totals = AssistantCosts.Add(totals, December.AddHours(1), "claude", new UsageSnapshot(3_000, 800, null, null, null));
        totals = AssistantCosts.Add(totals, December, "openai", new UsageSnapshot(10, 5, null, null, null));
        totals = AssistantCosts.Add(totals, December.AddDays(3), "claude", new UsageSnapshot(7, 7, null, null, null));

        var month = AssistantCosts.Month(totals, "2026-12");
        Assert.Equal(["claude", "openai"], month.Select(t => t.ProviderId));
        Assert.Equal(new AssistantUsageEntry("2026-12", "claude", 4_000, 1_000, 400, 2), month[0]);
        Assert.Equal(new AssistantUsageEntry("2027-01", "claude", 7, 7, 0, 1), Assert.Single(AssistantCosts.Month(totals, "2027-01")));
    }

    [Fact]
    public void Add_OfNothingReported_ChangesNothing()
    {
        IReadOnlyList<AssistantUsageEntry> totals = [new("2026-12", "claude", 1, 1, 0, 1)];
        Assert.Same(totals, AssistantCosts.Add(totals, December, "claude", new UsageSnapshot(null, null, null, null, null)));
    }

    [Fact]
    public void Add_DropsMonthsPastAYear()
    {
        IReadOnlyList<AssistantUsageEntry> totals = [new("2025-11", "claude", 1, 1, 0, 1), new("2025-12", "claude", 2, 2, 0, 1)];
        totals = AssistantCosts.Add(totals, December, "claude", new UsageSnapshot(5, 5, null, null, null));
        Assert.Equal(["2025-12", "2026-12"], totals.Select(t => t.Month));
    }

    [Fact]
    public void Estimate_IsOnlyFromAPrice()
    {
        Assert.Null(AssistantCosts.Estimate(1_000_000, 1_000_000, null));
        // 2 million in at 3 a million, half a million out at 15 a million.
        Assert.Equal(13.5m, AssistantCosts.Estimate(2_000_000, 500_000, new AssistantPrice(3m, 15m)));
        Assert.Equal(0.0045m, AssistantCosts.Estimate(1_000, 100, new AssistantPrice(3m, 15m)));
    }

    [Fact]
    public void Prices_AreKeptPerService()
    {
        var lines = AssistantCosts.WithPrice([], "claude", new AssistantPrice(3m, 15.5m));
        lines = AssistantCosts.WithPrice(lines, "openai", new AssistantPrice(1.25m, 10m));
        lines = AssistantCosts.WithPrice(lines, "claude", new AssistantPrice(5m, 25m));

        Assert.Equal(new AssistantPrice(5m, 25m), AssistantCosts.PriceOf(lines, "claude"));
        Assert.Equal(new AssistantPrice(1.25m, 10m), AssistantCosts.PriceOf(lines, "openai"));
        Assert.Null(AssistantCosts.PriceOf(lines, "grok"));
        Assert.Null(AssistantCosts.PriceOf(AssistantCosts.WithPrice(lines, "claude", null), "claude"));
        Assert.Contains("openai|1.25|10", lines);
    }

    [Theory]
    [InlineData("3", "3")]
    [InlineData("3.5", "3.5")]
    [InlineData("3,5", "3.5")]
    [InlineData(" $ 0.15 ", "0.15")]
    [InlineData("", null)]
    [InlineData("abc", null)]
    [InlineData("-2", null)]
    public void ParsePrice_ReadsANumber_EitherDecimalSign(string typed, string? expected)
    {
        var want = expected == null ? (decimal?)null : Decimal.Parse(expected, CultureInfo.InvariantCulture);
        Assert.Equal(want, AssistantCosts.ParsePrice(typed, English));
        Assert.Equal(want, AssistantCosts.ParsePrice(typed, French));
    }

    [Theory]
    [InlineData(0, "0")]
    [InlineData(950, "950")]
    [InlineData(1_234, "1.2k")]
    [InlineData(12_345, "12.3k")]
    [InlineData(456_789, "457k")]
    [InlineData(4_500_000, "4.5M")]
    public void Tokens_AreWrittenShort(long tokens, string expected)
        => Assert.Equal(expected, AssistantCosts.Tokens(tokens, English));

    [Fact]
    public void Costs_AreWrittenForReading()
    {
        Assert.Equal("13.50", AssistantCosts.Cost(13.5m, English));
        Assert.Equal("< 0.01", AssistantCosts.Cost(0.0045m, English));
        Assert.Equal("0.00", AssistantCosts.Cost(0m, English));
        Assert.Equal("1,234.50", AssistantCosts.Cost(1234.5m, English));
        Assert.Equal("1.2k", AssistantCosts.Tokens(1_234, English));
        Assert.Equal("1,2k", AssistantCosts.Tokens(1_234, French));
    }

    [Fact]
    public void LocalServices_TakeNoPrice()
    {
        Assert.False(AssistantCosts.TakesPrice(AiProviderKind.Ollama));
        Assert.False(AssistantCosts.TakesPrice(AiProviderKind.OnDevice));
        Assert.False(AssistantCosts.TakesPrice(AiProviderKind.LmStudio));
        Assert.True(AssistantCosts.TakesPrice(AiProviderKind.Custom));
        Assert.True(AssistantCosts.TakesPrice(AiProviderKind.Anthropic));
    }

    [Fact]
    public void TheLog_KeepsTheMonth_InItsFile()
    {
        var path = Path.Combine(Path.GetTempPath(), $"notcho-usage-{Guid.NewGuid():N}.json");
        try
        {
            var log = new AssistantUsageLog(TimeProvider.System, NullLogger<AssistantUsageLog>.Instance) { FilePath = path };
            log.Record("claude", new UsageSnapshot(100, 20, null, null, null));
            log.Record("claude", new UsageSnapshot(50, 5, null, null, null));

            var again = new AssistantUsageLog(TimeProvider.System, NullLogger<AssistantUsageLog>.Instance) { FilePath = path };
            var claude = Assert.Single(again.Month());
            Assert.Equal((150L, 25L, 2), (claude.Input, claude.Output, claude.Replies));
        }
        finally
        {
            File.Delete(path);
        }
    }
}
