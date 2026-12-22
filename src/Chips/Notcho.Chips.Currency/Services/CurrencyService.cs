using System.Globalization;
using Notcho.Platform;
using Shiny;

namespace Notcho.Services;

/// <summary>What the tab's list is picking while the picker shows in its place.</summary>
public enum CurrencyPicking { None, From, List }

/// <summary>
/// The Currency tab's state and rates: the amount and what it's in, the currencies it's converted into, live or on a
/// past day, and the chart of one of them. Rates are fetched only while the tab shows (<see cref="RefreshAsync"/>), a
/// live one again after a minute, a past day's never, and a chart after a minute to an hour by its range.
/// </summary>
[Singleton]
public sealed class CurrencyService
{
    public const string TabId = "Currency";

    static readonly TimeSpan LiveStale = TimeSpan.FromMinutes(1);
    static readonly TimeSpan FailedRetry = TimeSpan.FromMinutes(1);

    readonly CurrencySettings settings;
    readonly CurrencyRates rates;
    readonly IClipboardWatcher clipboard;
    readonly TimeProvider time;
    readonly Dictionary<string, RateQuote> quotes = [];
    readonly Dictionary<string, RateSeries> charts = [];
    /// <summary>When a quote or a chart last failed, by the same key, so it's tried again after a minute rather than at once.</summary>
    readonly Dictionary<string, DateTime> failures = [];
    bool refreshing;
    bool refreshQueued;

    public CurrencyService(CurrencySettings settings, CurrencyRates rates, IClipboardWatcher clipboard, TimeProvider time)
    {
        this.settings = settings;
        this.rates = rates;
        this.clipboard = clipboard;
        this.time = time;
        this.Input = settings.CurrencyAmount;
        settings.Changed += (_, key) =>
        {
            // Picked here, or come from another computer by sync.
            if (key is nameof(CurrencySettings.CurrencyFrom) or nameof(CurrencySettings.CurrencyList))
                this.Raise();
        };
    }

    /// <summary>Something the tab shows changed: rates came, or a currency, the day or the range was picked.</summary>
    public event EventHandler? Changed;

    /// <summary>The amount was typed: the tab redraws its numbers in place.</summary>
    public event EventHandler? AmountChanged;

    DateTime UtcNow => this.time.GetUtcNow().UtcDateTime;

    /// <summary>Today on the computer's clock: a day picked is before it, or the rates are live.</summary>
    public DateOnly Today => DateOnly.FromDateTime(this.time.GetLocalNow().DateTime);

    public string From => this.settings.CurrencyFrom;

    public IReadOnlyList<string> Listed => this.settings.CurrencyList;

    /// <summary>The listed currency on the chart: the one picked, or the first.</summary>
    public string? Charted => this.Listed.Contains(this.settings.CurrencyCharted) ? this.settings.CurrencyCharted : this.Listed.FirstOrDefault();

    public ChartRange Range => this.settings.CurrencyRange;

    /// <summary>The past day the rates are for; null for live rates.</summary>
    public DateOnly? Day { get; private set; }

    public CurrencyPicking Picking { get; private set; }

    /// <summary>The amount as typed.</summary>
    public string Input { get; private set; }

    public double Amount => AmountInput.Value(this.Input);

    /// <summary>One unit of what's converted from in <paramref name="to"/>, live or on the day picked; null until it's come.</summary>
    public RateQuote? Quote(string to) => this.quotes.GetValueOrDefault(this.QuoteKey(to));

    /// <summary>The rate couldn't be read, the last time it was asked for.</summary>
    public bool Failed(string to) => this.failures.ContainsKey(this.QuoteKey(to));

    /// <summary>The amount in <paramref name="to"/>; null until its rate has come.</summary>
    public double? Converted(string to) => this.Quote(to) is { } quote ? this.Amount * quote.Rate : null;

    /// <summary>The chart of what's charted over the range picked; null until it's come.</summary>
    public RateSeries? Chart => this.Charted is { } to ? this.charts.GetValueOrDefault(this.ChartKey(to, this.Range)) : null;

    public bool ChartFailed => this.Charted is { } to && this.failures.ContainsKey(this.ChartKey(to, this.Range));

    /// <summary>A refresh is under way, for "Getting rates…" before the first answer.</summary>
    public bool IsRefreshing => this.refreshing;

    string QuoteKey(string to) => this.Day is { } day ? $"{this.From}{to}@{day:yyyy-MM-dd}" : $"{this.From}{to}";

    string ChartKey(string to, ChartRange range) => $"{this.From}{to}#{range}";

    /// <summary>A key on the tab's keypad.</summary>
    public void Press(string key)
    {
        this.Input = AmountInput.Press(this.Input, key);
        this.settings.CurrencyAmount = this.Input;
        this.AmountChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Converts from <paramref name="code"/>; it leaves the list if it was there.</summary>
    public void ConvertFrom(string code)
    {
        if (CurrencyCodes.Find(code) is not { } currency)
            return;
        var old = this.From;
        var listed = this.Listed.ToList();
        var at = listed.IndexOf(currency.Code);
        // Swapped places: what was converted from takes its place in the list, so nothing listed goes missing.
        if (at >= 0)
            listed[at] = old;
        this.settings.CurrencyFrom = currency.Code;
        this.settings.CurrencyList = listed.Where(c => c != currency.Code).ToArray();
        this.Picking = CurrencyPicking.None;
        Usage.Action("currency.from");
        this.Raise();
        _ = this.RefreshAsync();
    }

    /// <summary>Converts from the currency on the chart instead, and into what was converted from.</summary>
    public void Swap()
    {
        if (this.Charted is { } to)
        {
            var from = this.From;
            this.ConvertFrom(to);
            this.settings.CurrencyCharted = from;
        }
    }

    /// <summary>Lists a currency, or takes it off the list.</summary>
    public void Toggle(string code)
    {
        var listed = this.Listed.ToList();
        if (!listed.Remove(code))
            listed.Add(code);
        this.settings.CurrencyList = listed;
        this.Raise();
        _ = this.RefreshAsync();
    }

    /// <summary>Moves a listed currency one place up (or down, with a negative step).</summary>
    public void Move(string code, int step)
    {
        var listed = this.Listed.ToList();
        var from = listed.IndexOf(code);
        var to = from - step;
        if (from < 0 || to < 0 || to >= listed.Count)
            return;
        (listed[from], listed[to]) = (listed[to], listed[from]);
        this.settings.CurrencyList = listed;
    }

    /// <summary>Charts a listed currency.</summary>
    public void ChartOf(string code)
    {
        this.settings.CurrencyCharted = code;
        this.Raise();
        _ = this.RefreshAsync();
    }

    public void ChartOver(ChartRange range)
    {
        this.settings.CurrencyRange = range;
        this.Raise();
        _ = this.RefreshAsync();
    }

    /// <summary>Rates on a past day, or live with null (or today, or later).</summary>
    public void On(DateOnly? day)
    {
        var picked = day is { } d && d < this.Today ? d : (DateOnly?)null;
        if (picked == this.Day)
            return;
        this.Day = picked;
        Usage.Action("currency.day", ("live", picked == null ? "yes" : "no"));
        this.Raise();
        _ = this.RefreshAsync();
    }

    /// <summary>A day earlier or later; live once it reaches today.</summary>
    public void Step(int days) => this.On((this.Day ?? this.Today).AddDays(days));

    public void Pick(CurrencyPicking picking)
    {
        this.Picking = picking;
        this.Raise();
    }

    /// <summary>Puts the amount in <paramref name="to"/> on the clipboard with its code, "93.40 EUR"; or the amount typed, in what it's from.</summary>
    public void Copy(string to)
    {
        var amount = to == this.From ? this.Amount : this.Converted(to);
        if (amount is not { } value)
            return;
        var decimals = CurrencyCodes.Find(to)?.Decimals ?? 2;
        this.clipboard.SetText($"{value.ToString("F" + decimals, CultureInfo.InvariantCulture)} {to}");
        Usage.Action("currency.copy");
    }

    /// <summary>
    /// Fetches what the tab shows that's stale: each listed currency's rate (live, or on the day picked) and the chart.
    /// Raises <see cref="Changed"/> once at the end when any of it changed.
    /// </summary>
    public async Task RefreshAsync()
    {
        if (this.refreshing)
        {
            this.refreshQueued = true;
            return;
        }

        this.refreshing = true;
        var changed = false;
        try
        {
            do
            {
                this.refreshQueued = false;
                var from = this.From;
                var day = this.Day;
                var stale = this.Listed.Where(to => this.IsStale(this.QuoteKey(to), this.Quote(to), live: day == null)).ToList();
                var fetches = stale.Select(async to =>
                {
                    var key = day is { } d ? $"{from}{to}@{d:yyyy-MM-dd}" : $"{from}{to}";
                    var quote = day is { } on ? await this.rates.OnAsync(from, to, on).ConfigureAwait(true) : await this.rates.LiveAsync(from, to).ConfigureAwait(true);
                    return this.Keep(key, quote, this.quotes);
                }).ToList();

                if (this.Charted is { } charted && this.IsStale(this.ChartKey(charted, this.Range), this.Chart, live: true))
                {
                    var range = this.Range;
                    var key = this.ChartKey(charted, range);
                    async Task<bool> FetchChart() => this.Keep(key, await this.rates.SeriesAsync(from, charted, range).ConfigureAwait(true), this.charts);
                    fetches.Add(FetchChart());
                }
                var results = await Task.WhenAll(fetches).ConfigureAwait(true);
                changed |= results.Any(r => r);
            }
            while (this.refreshQueued);
        }
        finally
        {
            this.refreshing = false;
        }

        if (changed)
            this.Raise();
    }

    /// <summary>Keeps an answer, or notes the failure; says whether anything the tab shows changed. On the main thread, as every await here resumes there.</summary>
    bool Keep<T>(string key, T? answer, Dictionary<string, T> kept) where T : class
    {
        if (answer == null)
        {
            var first = !this.failures.ContainsKey(key);
            this.failures[key] = this.UtcNow;
            return first;
        }
        this.failures.Remove(key);
        var old = kept.GetValueOrDefault(key);
        kept[key] = answer;
        return !Same(old, answer);
    }

    /// <summary>The same as far as the tab shows: fetched again with nothing new doesn't build it again.</summary>
    static bool Same(object? old, object fresh) => (old, fresh) switch
    {
        (RateQuote a, RateQuote b) => a.Rate == b.Rate && a.Previous == b.Previous && a.Day == b.Day && a.Source == b.Source,
        (RateSeries a, RateSeries b) => a.Points.Count == b.Points.Count && a.Last == b.Last && a.First == b.First && a.Source == b.Source,
        _ => false
    };

    /// <summary>A live rate after a minute; a chart after a minute to an hour by its range; a past day's rate never.</summary>
    bool IsStale(string key, object? kept, bool live)
    {
        if (this.failures.TryGetValue(key, out var failedAt))
            return this.UtcNow - failedAt >= FailedRetry;
        var fetched = kept switch
        {
            RateQuote quote => quote.FetchedUtc,
            RateSeries series => series.FetchedUtc,
            _ => (DateTime?)null
        };
        if (fetched is not { } at)
            return true;
        var keep = kept is RateSeries ? Freshness(this.Range) : LiveStale;
        return live && this.UtcNow - at >= keep;
    }

    /// <summary>How long a chart over <paramref name="range"/> is kept before it's fetched again.</summary>
    static TimeSpan Freshness(ChartRange range) => range switch
    {
        ChartRange.Day => TimeSpan.FromMinutes(1),
        ChartRange.Week => TimeSpan.FromMinutes(5),
        _ => TimeSpan.FromHours(1)
    };

    void Raise() => this.Changed?.Invoke(this, EventArgs.Empty);
}
