using System.Globalization;
using Notcho.Chips;

namespace Notcho.Services;

/// <summary>Feeds's settings, under the names they always had.</summary>
public sealed class FeedsSettings : ChipSettings
{
    /// <summary>Never backed up: what names things on this computer, what you've made rather than chosen, and bookkeeping.</summary>
    static readonly HashSet<string> NotBackedUp = [nameof(NewsFilter), nameof(RssFilter)];

    public override IReadOnlySet<string> LocalKeys => NotBackedUp;

    /// <summary>The news networks the News tab reads, by key ("cbc"), in Settings' order.</summary>
    public IReadOnlyList<string> NewsNetworks
    {
        get => this.List(nameof(this.NewsNetworks)) ?? NewsNetwork.Defaults;
        set => this.Set(nameof(this.NewsNetworks), value.Distinct().ToArray());
    }

    /// <summary>The categories the News tab has a chip for, by key ("world").</summary>
    public IReadOnlyList<string> NewsCategories
    {
        get => this.List(nameof(this.NewsCategories)) ?? NewsCategory.Defaults;
        set => this.Set(nameof(this.NewsCategories), value.Distinct().ToArray());
    }

    /// <summary>The News tab's chip: a category's key.</summary>
    public string? NewsFilter
    {
        get => this.Text(nameof(this.NewsFilter));
        set => this.Set(nameof(this.NewsFilter), value ?? "", notify: false);
    }

    /// <summary>The RSS tab's feeds. Stored as "url|title" strings, in the order they were added.</summary>
    public IReadOnlyList<RssFeed> RssFeeds
    {
        get => (this.List(nameof(this.RssFeeds)) ?? [])
            .Select(s => s.Split('|', 2))
            .Where(p => p.Length == 2)
            .Select(p => new RssFeed(p[0], p[1]))
            .ToList();
        set => this.Set(nameof(this.RssFeeds), value.Select(f => f.Url.Replace("|", "%7C") + "|" + f.Title).ToArray());
    }

    /// <summary>The RSS tab's chip: a feed's address, or "all".</summary>
    public string? RssFilter
    {
        get => this.Text(nameof(this.RssFilter));
        set => this.Set(nameof(this.RssFilter), value ?? "", notify: false);
    }
}
