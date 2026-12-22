using System.Globalization;
using Microsoft.Extensions.Logging;
using Notcho.Chips;
using Notcho.Views;

namespace Notcho.Services;

/// <summary>
/// The computer's own currency against the US dollar for Today's top: the live rate, how it's moved today, and the other
/// way round. Asked for only when Today refreshes, and again once it's ten minutes old.
/// </summary>
/// <remarks>Registered by <c>chip.Today</c> alone: a <c>[Singleton]</c> as well would offer it twice.</remarks>
public sealed class CurrencyToday(
    CurrencySettings settings,
    CurrencyRates rates,
    TimeProvider time,
    ILogger<CurrencyToday> logger,
    Notcho.Services.CurrencyTodayLocalized l
) : ITodaySource
{
    /// <summary>What it's shown against.</summary>
    public const string Dollar = "USD";

    static readonly TimeSpan Fresh = TimeSpan.FromMinutes(10);
    static readonly TimeSpan RetryAfter = TimeSpan.FromMinutes(2);

    RateQuote? quote;
    string? quoted;
    DateTime triedUtc = DateTime.MinValue;

    public string Id => "currency";

    public int Order => 15;

    public bool IsAvailable => settings.CurrencyOnToday && Local() != null;

    public event EventHandler? Changed;

    /// <summary>The computer's region's currency, or null where that's the dollar itself.</summary>
    static string? Local() => CurrencyCodes.Home() is var home && home != Dollar ? home : null;

    public IEnumerable<TodayEntry> Entries(DateOnly today, DateTime now) => [];

    public IEnumerable<TodayGlance> Glances(DateTime now)
    {
        if (!settings.CurrencyOnToday || Local() is not { } local || local != this.quoted || this.quote is not { Rate: > 0 } quote)
            return [];

        var culture = CultureInfo.CurrentCulture;
        var change = quote.ChangePercent;
        var tint = change switch
        {
            > 0 => Ui.Green,
            < 0 => Ui.Red,
            _ => Ui.Secondary
        };
        var back = l.InverseFormat(Dollar, CurrencyFormat.Rate(1 / quote.Rate, culture), local);
        var detail = change is { } percent ? l.ChangeFormat(CurrencyFormat.Change(percent, culture)) + " · " + back : back;
        return
        [
            new TodayGlance("currency", "dollarsign.circle", tint, CurrencyFormat.Rate(quote.Rate, culture), l.AgainstFormat(local, Dollar))
            {
                Detail = detail,
                Tab = CurrencyService.TabId
            }
        ];
    }

    public async Task RefreshAsync(CancellationToken ct)
    {
        if (!settings.CurrencyOnToday || Local() is not { } local)
            return;
        var nowUtc = time.GetUtcNow().UtcDateTime;
        var fresh = local == this.quoted && this.quote != null && nowUtc - this.quote.FetchedUtc < Fresh;
        if (fresh || nowUtc - this.triedUtc < RetryAfter)
            return;

        this.triedUtc = nowUtc;
        try
        {
            var got = await rates.LiveAsync(local, Dollar).ConfigureAwait(true);
            if (got != null)
            {
                this.quote = got;
                this.quoted = local;
                this.Changed?.Invoke(this, EventArgs.Empty);
            }
        }
        catch (Exception ex)
        {
            logger.LogDebug(ex, "No rate for Today");
        }
    }
}
