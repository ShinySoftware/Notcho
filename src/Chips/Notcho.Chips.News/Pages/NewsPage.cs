using Notcho.Chips;
using Notcho.Platform;
using Notcho.Services;
using Notcho.Views;
using static Notcho.Chips.SettingsKit;
using ButtonCell = Shiny.Maui.Controls.Cells.ButtonCell;
using CommandCell = Shiny.Maui.Controls.Cells.CommandCell;
using RadioCell = Shiny.Maui.Controls.Cells.RadioCell;
using CellBase = Shiny.Maui.Controls.Cells.CellBase;
using CustomCell = Shiny.Maui.Controls.Cells.CustomCell;
using EntryCell = Shiny.Maui.Controls.Cells.EntryCell;
using LabelCell = Shiny.Maui.Controls.Cells.LabelCell;
using SwitchCell = Shiny.Maui.Controls.Cells.SwitchCell;
using TableSection = Shiny.Maui.Controls.Sections.TableSection;
using Slider = Shiny.Maui.Controls.Slider;

namespace Notcho.Pages;

sealed class NewsPage : ChipSettingsPage
{
    readonly FeedsSettings settings;
    readonly NewsService news;
    readonly RssService rss;
    readonly NewsPageLocalized l;
    SettingsPageHost page = null!;

    public NewsPage(FeedsSettings settings, NewsService news, RssService rss, Notcho.Pages.NewsPageLocalized l)
    {
        this.settings = settings;
        this.news = news;
        this.rss = rss;
        this.l = l;
    }

    public override string Id => "News";
    public override string Title => this.l.News;
    public override string Keywords => this.l.Keywords;
    public override string? Description => this.l.Description;
    public override SettingsGroup Group => SettingsGroup.Glance;
    public override int Order => 70;

    public override void Build(IList<TableSection> sections, SettingsPageHost page)
    {
        this.page = page;
        sections.Add(this.NewsNetworksSection(this.settings, this.news));
        sections.Add(this.NewsCategoriesSection(this.settings, this.news));
        sections.Add(this.RssSection(this.rss));
    }
    /// <summary>What the RSS box last typed, and why it couldn't be added; null when it was. Kept across rebuilds.</summary>
    static string rssText = "";
    static string? rssError;

    TableSection NewsNetworksSection(FeedsSettings settings, NewsService news)
    {
        var section = Section(this.l.NewsNetworksTitle, this.l.NewsNetworksFooter);
        var chosen = settings.NewsNetworks;
        foreach (var network in NewsNetwork.All)
        {
            var key = network.Key;
            var color = Color.FromArgb(network.Color);
            var tint = color.GetLuminosity() < 0.5f ? color.WithLuminosity(0.6f) : color;
            var cell = Switch(network.Name, "newspaper.fill", tint, chosen.Contains(key), on => news.SetNetwork(key, on));
            var covers = String.Join(", ", NewsCategory.All.Where(c => network.Feeds.ContainsKey(c.Key)).Select(c => c.Name));
            cell.Description = network.Note == null ? covers : $"{covers}. {network.Note}";
            section.Cells.Add(cell);
        }
        return section;
    }

    TableSection NewsCategoriesSection(FeedsSettings settings, NewsService news)
    {
        var section = Section(this.l.NewsCategoriesTitle, this.l.NewsCategoriesFooter);
        var chosen = settings.NewsCategories;
        foreach (var newsCategory in NewsCategory.All)
        {
            var key = newsCategory.Key;
            section.Cells.Add(Switch(newsCategory.Name, "list.bullet", Ui.Red, chosen.Contains(key), on => news.SetCategory(key, on)));
        }
        return section;
    }

    /// <summary>The RSS tab's feeds, each removable, and a box to add another by its address or its site's.</summary>
    TableSection RssSection(RssService rss)
    {
        var feeds = rss.Feeds;
        var section = Section(this.l.RssTitle, feeds.Count == 0 ? this.l.NoRssFeeds : this.l.RssFooter);

        foreach (var feed in feeds)
        {
            var remove = new Button { Text = "Remove", FontSize = 12, Padding = new Thickness(10, 2), VerticalOptions = LayoutOptions.Center };
            remove.Clicked += (_, _) =>
            {
                rss.Remove(feed.Url);
                this.page.RebuildPage();
            };
            var host = Uri.TryCreate(feed.Url, UriKind.Absolute, out var uri) ? uri.Host : feed.Url;
            section.Cells.Add(new CustomCell { Title = feed.Title, Description = host, IconSource = Ui.SymbolSource("dot.radiowaves.up.forward", 16, Ui.Orange), IsSelectable = false, CustomContent = remove });
        }

        var add = new EntryCell { Title = this.l.AddRssFeed, Placeholder = this.l.RssPlaceholder, ValueText = rssText, IconSource = Ui.SymbolSource("link", 16, Ui.Secondary) };
        async void Add()
        {
            rssText = add.ValueText ?? "";
            if (rssText.Trim().Length == 0)
                return;
            add.Description = this.l.LookingForRss;
            rssError = await rss.AddAsync(rssText);
            if (rssError == null)
                rssText = "";
            this.page.RebuildPage();
        }
        add.Completed += (_, _) => Add();
        section.Cells.Add(add);

        if (rssError != null)
            section.Cells.Add(new LabelCell { Title = rssError, IsSelectable = false, TitleColor = Ui.Orange });
        return section;
    }
}
