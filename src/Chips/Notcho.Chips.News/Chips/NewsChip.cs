using Notcho.Pages;
using Notcho.Services;
using Notcho.Views;

namespace Notcho.Chips;

/// <summary>News and RSS: two tabs on the same feeds, each fetched when its tab opens and every minute while it shows.</summary>
public sealed class NewsChip : NotchoChip
{
    public override string Id => "news";

    public override void Configure(ChipBuilder chip)
    {
        chip.Services.AddNewsChipServices();
        chip.Services.AddStronglyTypedLocalizations();
        chip.Settings<FeedsSettings>();
        chip.Services.AddSingleton<NewsRefresh>();
        chip.Services.AddSingleton<RssRefresh>();
        chip.Tab((sp, host) =>
        {
            var l = sp.GetRequiredService<FeedTabLocalized>();
            return new FeedTab(sp.GetRequiredService<NewsService>(), l.News, "newspaper.fill", Ui.Red, l.NewsEmpty, host.OpenSettings, sp.GetRequiredService<TimeProvider>(), l);
        }, t =>
        {
            t.Id = "News";
            t.Symbol = "newspaper.fill";
            t.Name = sp => sp.GetRequiredService<NewsChipLocalized>().News;
            t.Keywords = sp => sp.GetRequiredService<NewsChipLocalized>().NewsKeywords;
            t.About = sp => sp.GetRequiredService<NewsChipLocalized>().NewsAbout;
            t.Group = TabGroup.Info;
            t.GroupOrder = 1;
            t.RebuildOn<NewsService>((s, h) => s.Changed += h, (s, h) => s.Changed -= h);
            // The stories are fetched when the tab opens (each feed only once it's ten minutes old), and while it shows.
            t.OnOpen = sp => _ = sp.GetRequiredService<NewsService>().RefreshAsync();
            t.RefreshWhileShown<NewsRefresh>();
        });
        chip.Tab((sp, host) =>
        {
            var l = sp.GetRequiredService<FeedTabLocalized>();
            return new FeedTab(sp.GetRequiredService<RssService>(), l.Rss, "dot.radiowaves.up.forward", Ui.Orange, l.RssEmpty, host.OpenSettings, sp.GetRequiredService<TimeProvider>(), l);
        }, t =>
        {
            t.Id = "Rss";
            t.Symbol = "dot.radiowaves.up.forward";
            t.Name = sp => sp.GetRequiredService<NewsChipLocalized>().Rss;
            t.Keywords = sp => sp.GetRequiredService<NewsChipLocalized>().RssKeywords;
            t.About = sp => sp.GetRequiredService<NewsChipLocalized>().RssAbout;
            t.Group = TabGroup.Info;
            t.GroupOrder = 2;
            t.RebuildOn<RssService>((s, h) => s.Changed += h, (s, h) => s.Changed -= h);
            t.OnOpen = sp => _ = sp.GetRequiredService<RssService>().RefreshAsync();
            t.RefreshWhileShown<RssRefresh>();
        });
        chip.SettingsPage<NewsPage>();
    }
}

sealed class NewsRefresh(NewsService news) : IRefreshable
{
    public Task RefreshAsync(CancellationToken ct) => news.RefreshAsync();
}

sealed class RssRefresh(RssService rss) : IRefreshable
{
    public Task RefreshAsync(CancellationToken ct) => rss.RefreshAsync();
}
