using Notcho.Pages;
using Notcho.Services;
using Notcho.Views;

namespace Notcho.Chips;

/// <summary>Social: posts from the accounts you follow, fetched when the tab opens and every minute while it shows.</summary>
public sealed class SocialChip : NotchoChip
{
    public override string Id => "social";

    public override void Configure(ChipBuilder chip)
    {
        chip.Services.AddSocialChipServices();
        chip.Services.AddStronglyTypedLocalizations();
        chip.Settings<SocialSettings>();
        chip.Services.AddSingleton<SocialRefresh>();
        chip.Tab((sp, host) => new SocialTab(sp.GetRequiredService<SocialService>(), sp.GetRequiredService<RemoteImages>(), host.OpenSettings, sp.GetRequiredService<TimeProvider>(), sp.GetRequiredService<SocialTabLocalized>(), sp.GetRequiredService<ILauncher>()), t =>
        {
            t.Id = "Social";
            // A part of News's tab, under its switch, rather than a row of its own.
            t.PartOf = "News";
            t.Symbol = "bubble.left.and.bubble.right.fill";
            t.Name = sp => sp.GetRequiredService<SocialChipLocalized>().Social;
            t.Keywords = sp => sp.GetRequiredService<SocialChipLocalized>().SocialKeywords;
            t.About = sp => sp.GetRequiredService<SocialChipLocalized>().SocialAbout;
            t.Group = TabGroup.Info;
            t.GroupOrder = 3;
            t.RebuildOn<SocialService>((s, h) => s.Changed += h, (s, h) => s.Changed -= h);
            t.OnOpen = sp => _ = sp.GetRequiredService<SocialService>().RefreshAsync();
            t.RefreshWhileShown<SocialRefresh>();
        });
        chip.SettingsPage<SocialPage>();
    }
}

sealed class SocialRefresh(SocialService social) : IRefreshable
{
    public Task RefreshAsync(CancellationToken ct) => social.RefreshAsync();
}
