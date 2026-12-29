using Notcho.Pages;
using Notcho.Services;
using Notcho.Views;

namespace Notcho.Chips;

/// <summary>
/// Currency: an amount converted into the currencies you list, at live rates or on a past day, and a chart of any of them
/// over a day to all the years there are. Rates come from Yahoo Finance, the ECB's reference rates when it won't answer;
/// fetched only while the tab shows.
/// </summary>
public sealed class CurrencyChip : NotchoChip
{
    public override string Id => "currency";

    public override void Configure(ChipBuilder chip)
    {
        chip.Services.AddCurrencyChipServices();
        chip.Services.AddStronglyTypedLocalizations();
        chip.Settings<CurrencySettings>();
        chip.Services.AddSingleton<CurrencyRefresh>();
        chip.Tab<CurrencyTab>(t =>
        {
            t.Id = CurrencyService.TabId;
            // A part of Calculator's tab, under its switch, rather than a row of its own.
            t.PartOf = "Calculator";
            t.Symbol = "dollarsign.circle";
            t.Name = sp => sp.GetRequiredService<CurrencyChipLocalized>().Currency;
            t.Keywords = sp => sp.GetRequiredService<CurrencyChipLocalized>().Keywords;
            t.About = sp => sp.GetRequiredService<CurrencyChipLocalized>().About;
            t.Group = TabGroup.Tools;
            t.GroupOrder = 2;
            t.RebuildOn<CurrencyService>((s, h) => s.Changed += h, (s, h) => s.Changed -= h);
            t.OnOpen = sp => _ = sp.GetRequiredService<CurrencyService>().RefreshAsync();
            t.RefreshWhileShown<CurrencyRefresh>();
        });
        chip.SettingsPage<CurrencyPage>();
        chip.Today<CurrencyToday>();
        // The Assistant converts amounts, at today's rates or a past day's.
        chip.AiTools<CurrencyAiTools>();
    }
}

/// <summary>About once a minute while the tab shows: the service fetches what's gone stale.</summary>
sealed class CurrencyRefresh(CurrencyService currency) : IRefreshable
{
    public Task RefreshAsync(CancellationToken ct) => currency.RefreshAsync();
}
