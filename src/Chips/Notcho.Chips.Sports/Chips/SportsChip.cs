using Notcho.Pages;
using Notcho.Services;
using Notcho.Views;

namespace Notcho.Chips;

/// <summary>Sports: scores for the leagues and teams you follow; a game picked for the closed notch and the plate, like a Live Activity.</summary>
public sealed class SportsChip : NotchoChip
{
    public override string Id => "sports";

    public override void Configure(ChipBuilder chip)
    {
        chip.Services.AddSportsChipServices();
        chip.Services.AddStronglyTypedLocalizations();
        chip.Settings<SportsSettings>();
        chip.Tab((sp, host) => new SportsTab(sp.GetRequiredService<SportsService>(), host.OpenSettings, sp.GetRequiredService<SportsTabLocalized>()), t =>
        {
            t.Id = "Sports";
            t.Symbol = "sportscourt.fill";
            t.Name = sp => sp.GetRequiredService<SportsItemLocalized>().Sports;
            t.Keywords = sp => sp.GetRequiredService<SportsItemLocalized>().SportsKeywords;
            t.About = sp => sp.GetRequiredService<SportsItemLocalized>().SportsAbout;
            t.Group = TabGroup.Now;
            t.GroupOrder = 4;
            t.RebuildOn<SportsService>((s, h) => s.Changed += h, (s, h) => s.Changed -= h);
            t.RefreshWhileShown<SportsRefresh>();
            // Like the calendar, coming back starts on today's scores.
            t.OnOpen = sp =>
            {
                var sports = sp.GetRequiredService<SportsService>();
                sports.Reset();
                _ = sports.RefreshAsync();
            };
        });
        chip.SettingsPage<SportsSettingsPage>();
        chip.Notch<SportsNotch>();
        chip.Item<SportsItem>();
        chip.Today<SportsToday>();
        chip.Services.AddSingleton<SportsRefresh>();
        chip.Lifecycle<SportsRefresh>();
    }
}

/// <summary>The scores, fetched at launch and whenever asked; the service decides what's stale.</summary>
sealed class SportsRefresh(SportsService sports) : IRefreshable, IChipLifecycle
{
    public Task RefreshAsync(CancellationToken ct) => sports.RefreshAsync();

    public Task StartAsync(CancellationToken ct)
    {
        _ = sports.RefreshAsync();
        return Task.CompletedTask;
    }
}

/// <summary>
/// Every 20 seconds while a game is on - the one picked for the closed notch, or one on the Sports tab while it's open -
/// the scores are fetched again. One loop at a time; it ends itself once nothing is on, and starts again when the
/// scores, the tab or the mode change. On the minute otherwise, while they show or a game is picked.
/// </summary>
sealed class SportsNotch(SportsService sports, IDispatcher dispatcher) : NotchBehaviour
{
    /// <summary>How often a game that's on is fetched again.</summary>
    static readonly TimeSpan PollEvery = TimeSpan.FromSeconds(20);

    bool polling;
    bool disposed;
    INotch? notch;

    public override void Attach(INotch notch)
    {
        this.notch = notch;
        this.On(h => sports.Changed += h, h => sports.Changed -= h, this.Poll);
    }

    protected override void Detached() => this.disposed = true;

    bool Showing => this.notch?.IsShowing("Sports") == true;

    public override void OnTick(INotch notch)
    {
        // Scores refresh themselves when stale; only asked while they show, or a game is picked for the closed notch.
        if (this.Showing || sports.PinnedKey != null)
            _ = sports.RefreshAsync();
        this.Poll();
    }

    void Poll()
    {
        if (this.disposed || this.polling || !sports.NeedsPolling(this.Showing))
            return;
        this.polling = true;
        dispatcher.DispatchDelayed(PollEvery, () =>
        {
            this.polling = false;
            // A notch whose display went stops here, or it would poll (and stay alive) for as long as a game is on.
            if (this.disposed || !sports.NeedsPolling(this.Showing))
                return;
            _ = sports.RefreshAsync();
            this.Poll();
        });
    }
}

/// <summary>The game picked on the Sports tab, while it's on: the logos either side of the score, on the closed notch and the plate.</summary>
sealed class SportsItem : NotchItem
{
    const double LogoSize = 16;
    readonly SportsService sports;
    readonly SportsItemLocalized l;

    public SportsItem(SportsService sports, SportsItemLocalized l)
    {
        this.sports = sports;
        this.l = l;
        sports.Changed += (_, _) => this.RaiseChanged();
    }

    public override string Id => "Sports";
    public override string Name => this.l.ItemSports;
    public override string Symbol => "sportscourt.fill";
    public override Color Color => Ui.Green;
    public override string Tab => "Sports";
    public override int? PeekSettingsOrder => 2;
    public override int PeekOrder => 150;
    public override int? PlateSettingsOrder => 2;
    public override string? PeekSettingsNote => this.l.PeekSportsNote;
    public override string? PlateSettingsNote => this.l.PeekSportsNote;
    public override string Key => this.sports.PeekKey + "|" + this.sports.PinnedGame?.Signature;

    public override void Refresh(INotch? notch)
    {
        // The plate asks for a picked game; the closed notch is asked on the notch's own clock (see SportsNotch).
        if (notch == null && this.sports.PinnedKey != null)
            _ = this.sports.RefreshAsync();
    }

    public override PeekPart? Peek(PeekKit kit)
    {
        if (this.sports.PinnedGame is not { } game)
            return null;
        var text = $"{game.Away.Score ?? "0"}-{game.Home.Score ?? "0"}";
        var score = PeekKit.Text(text, PeekKit.RightTextSize, Ui.Text, PeekKit.TextWidth(text));
        score.VerticalOptions = LayoutOptions.Center;
        var live = new HorizontalStackLayout
        {
            Spacing = PeekKit.RightSpacing,
            VerticalOptions = LayoutOptions.Center,
            Children = { SportsLogo.Create(this.sports, game.Away.Team.Logo, LogoSize), score, SportsLogo.Create(this.sports, game.Home.Team.Logo, LogoSize) }
        };
        return new PeekPart(live, 2 * LogoSize + 2 * PeekKit.RightSpacing + score.WidthRequest);
    }

    public override View? Plate(PlateKit kit)
    {
        if (this.sports.PinnedGame is not { } game)
            return null;
        var logo = kit.M.Art * 0.7;
        var score = kit.Main($"{game.Away.Score ?? "0"} – {game.Home.Score ?? "0"}");
        var status = kit.Sub(game.Status);
        var body = new HorizontalStackLayout
        {
            Spacing = kit.M.Spacing,
            VerticalOptions = LayoutOptions.Center,
            Children = { SportsLogo.Create(this.sports, game.Away.Team.Logo, logo), kit.Lines(score.Centered(), status.Centered()), SportsLogo.Create(this.sports, game.Home.Team.Logo, logo) }
        };
        return kit.Tile(this, body);
    }
}
