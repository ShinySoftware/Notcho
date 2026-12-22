namespace Notcho.Services;

/// <summary>
/// Currency's settings. What's converted from and the currencies listed follow Settings sync; the amount, the currency
/// charted and the chart's range are the tab as it was last left on this computer.
/// </summary>
public sealed class CurrencySettings : ChipSettings
{
    static readonly HashSet<string> NotSynced = [nameof(CurrencyAmount), nameof(CurrencyCharted), nameof(CurrencyRange)];

    public override IReadOnlySet<string> MachineKeys => NotSynced;

    /// <summary>The currency the amount is in, its ISO code: the computer's region's to start with.</summary>
    public string CurrencyFrom
    {
        get => CurrencyCodes.Find(this.Text(nameof(this.CurrencyFrom)))?.Code ?? CurrencyCodes.Home();
        set => this.Set(nameof(this.CurrencyFrom), value);
    }

    /// <summary>The currencies it's converted into, in the person's order, never the one converted from.</summary>
    public IReadOnlyList<string> CurrencyList
    {
        get
        {
            var from = this.CurrencyFrom;
            var listed = this.List(nameof(this.CurrencyList));
            return listed == null
                ? CurrencyCodes.Defaults(from)
                : listed.Select(CurrencyCodes.Find).OfType<CurrencyCode>().Select(c => c.Code).Where(c => c != from).Distinct().ToArray();
        }
        set => this.Set(nameof(this.CurrencyList), value.Distinct(StringComparer.OrdinalIgnoreCase).ToArray());
    }

    /// <summary>The computer's own currency against the US dollar on Today, from Currency's live rate.</summary>
    public bool CurrencyOnToday
    {
        get => this.Bool(nameof(this.CurrencyOnToday), true);
        set => this.Set(nameof(this.CurrencyOnToday), value);
    }

    /// <summary>The amount as typed on the tab's keys.</summary>
    public string CurrencyAmount
    {
        get => this.Text(nameof(this.CurrencyAmount)) ?? "1";
        set => this.Set(nameof(this.CurrencyAmount), value, notify: false);
    }

    /// <summary>The listed currency the chart shows against the one converted from; empty for the first listed.</summary>
    public string CurrencyCharted
    {
        get => this.Text(nameof(this.CurrencyCharted)) ?? "";
        set => this.Set(nameof(this.CurrencyCharted), value, notify: false);
    }

    /// <summary>How far back the chart goes, by <see cref="ChartRange"/>'s name.</summary>
    public ChartRange CurrencyRange
    {
        get => Enum.TryParse<ChartRange>(this.Text(nameof(this.CurrencyRange)), out var range) ? range : ChartRange.Month;
        set => this.Set(nameof(this.CurrencyRange), value.ToString(), notify: false);
    }
}
