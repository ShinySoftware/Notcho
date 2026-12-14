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

sealed class SportsSettingsPage : ChipSettingsPage
{
    readonly SportsService sports;
    readonly SportsSettingsPageLocalized l;
    SettingsPageHost page = null!;

    /// <summary>How many teams the box suggests as you type.</summary>
    const int TeamSuggestions = 6;

    public SportsSettingsPage(SportsService sports, Notcho.Pages.SportsSettingsPageLocalized l)
    {
        this.sports = sports;
        this.l = l;
    }

    public override string Id => "Sports";
    public override string Title => this.l.Sports;
    public override string Keywords => this.l.Keywords;
    public override string? Description => this.l.Description;
    public override SettingsGroup Group => SettingsGroup.Glance;
    public override int Order => 60;

    public override void Build(IList<TableSection> sections, SettingsPageHost page)
    {
        this.page = page;
        // Teams first, so the team box is near the top of the window (see TeamsSection).
        sections.Add(this.TeamsSection(this.sports));
        sections.Add(this.LeaguesSection(this.sports));
    }

    TableSection LeaguesSection(SportsService sports)
    {
        var section = Section(this.l.LeaguesTitle, this.l.LeaguesFooter);
        var followed = sports.Leagues.Select(l => l.Key).ToHashSet();
        foreach (var league in SportsLeague.All)
        {
            var key = league.Key;
            var cell = Switch(league.Name, "sportscourt.fill", Ui.Green, followed.Contains(key), on => sports.SetLeagueFollowed(key, on));
            SetLogoIcon(sports, league.Logo, cell);
            section.Cells.Add(cell);
        }
        return section;
    }

    /// <summary>
    /// A league's or team's logo on its row: straight away when it's loaded, otherwise set on the row in
    /// place when it arrives, so the page isn't built again once per logo. The row's own symbol stays if
    /// it can't be had.
    /// </summary>
    static async void SetLogoIcon(SportsService sports, string? url, CellBase cell)
    {
        if (url == null)
            return;
        var cached = sports.CachedLogo(url);
        if (cached != null)
        {
            cell.IconSource = SportsLogo.FromBytes(cached);
            return;
        }
        var bytes = await sports.LogoAsync(url);
        if (bytes != null)
            cell.IconSource = SportsLogo.FromBytes(bytes);
    }

    /// <summary>
    /// Your teams, then a box that suggests teams from the followed leagues as you type. A team is only
    /// ever added by picking a suggestion, so what's typed can't become a team ESPN doesn't know.
    /// </summary>
    TableSection TeamsSection(SportsService sports)
    {
        var favourites = sports.Favourites;
        var section = Section(this.l.MyTeams, favourites.Count == 0 ? this.l.NoTeams : this.l.TeamsFooter);

        // The box first, above the teams: its suggestions open below it and don't flip up when the window
        // runs out, so it has to sit high in the window however many teams there are.
        this.AddTeamPicker(section, sports, favourites);

        foreach (var team in favourites)
        {
            var remove = new Button { Text = "Remove", FontSize = 12, Padding = new Thickness(10, 2), VerticalOptions = LayoutOptions.Center };
            remove.Clicked += (_, _) =>
            {
                sports.ToggleFavourite(team);
                this.page.RebuildPage();
            };
            var cell = new CustomCell { Title = team.Name, Description = SportsLeague.Find(team.League)?.Name ?? "", IconSource = Ui.SymbolSource("star.fill", 16, Ui.Yellow), IsSelectable = false, CustomContent = remove };
            SetLogoIcon(sports, team.Logo, cell);
            section.Cells.Add(cell);
        }
        return section;
    }

    /// <summary>
    /// The add-a-team box and its suggestions: teams from the followed leagues matching what's typed,
    /// each with its logo and league, the teams already yours left out. A click on one adds it, and so
    /// does Return for the first; typed text on its own never becomes a team.
    /// </summary>
    /// <remarks>
    /// The suggestions are rows of the table, not a list floating over it: a floating list closed as the
    /// box lost focus to the click meant for it, and ran off the bottom of the window. The rows are all
    /// built now and shown or hidden in place, since the AppKit head never draws rows added to a page
    /// already on screen (see <see cref="Optional"/>).
    /// </remarks>
    void AddTeamPicker(TableSection section, SportsService sports, IReadOnlyList<SportsTeam> favourites)
    {
        // The leagues' team lists, fetched now so the first letters typed have something to search.
        _ = sports.PreloadTeamsAsync();

        var box = new Entry
        {
            AutomationId = "TeamPicker",
            BackgroundColor = Colors.Transparent,
            Placeholder = this.l.TeamPlaceholder,
            PlaceholderColor = Ui.Secondary,
            TextColor = Ui.Text,
            FontSize = 13,
            VerticalOptions = LayoutOptions.Center
        };
        section.Cells.Add(new CustomCell
        {
            UseFullSize = true,
            IsSelectable = false,
            CustomContent = new Grid
            {
                ColumnDefinitions = { new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star) },
                ColumnSpacing = 10,
                Padding = new Thickness(14, 8),
                Children =
                {
                    new Image { Source = Ui.SymbolSource("magnifyingglass", 16, Ui.Secondary), WidthRequest = 18, HeightRequest = 18, VerticalOptions = LayoutOptions.Center },
                    box.At(column: 1)
                }
            }
        });

        // Adds, never toggles, and only once per page: on the AppKit head the box sends Completed when it
        // loses focus to the click on a suggestion, so a click arrives as two picks, and a toggle undid
        // the first with the second.
        var picked = false;
        void Pick(SportsTeam team)
        {
            if (picked)
                return;
            picked = true;
            if (!sports.IsFavourite(team))
                sports.ToggleFavourite(team);
            this.page.RebuildPage();
        }

        var shown = new SportsTeam?[TeamSuggestions];
        var rows = new CommandCell[TeamSuggestions];
        var show = new Action<bool>[TeamSuggestions];
        for (var i = 0; i < TeamSuggestions; i++)
        {
            var index = i;
            rows[i] = new CommandCell
            {
                ShowArrow = false,
                IconSource = Ui.SymbolSource("plus.circle.fill", 16, Ui.Green),
                Command = new Command(() =>
                {
                    if (shown[index] is { } team)
                        Pick(team);
                })
            };
            show[i] = Optional(rows[i], false);
            section.Cells.Add(rows[i]);
        }

        var none = new LabelCell { IsSelectable = false, TitleColor = Ui.Secondary };
        var showNone = Optional(none, false);
        section.Cells.Add(none);

        var searches = 0;
        async void Search(string text)
        {
            var search = ++searches;
            // Searched for as trimmed, front and back: spaces alone search for nothing.
            text = text.Trim();
            var found = text.Length == 0 ? [] : await sports.SearchTeamsAsync(text);
            // Typing moved on while this one was out.
            if (search != searches)
                return;

            var teams = found.Where(t => favourites.All(f => f.Key != t.Key)).Take(TeamSuggestions).ToList();
            for (var i = 0; i < TeamSuggestions; i++)
            {
                var index = i;
                var team = index < teams.Count ? teams[index] : null;
                shown[index] = team;
                show[index](team != null);
                if (team != null)
                {
                    rows[index].Title = team.Name;
                    rows[index].Description = SportsLeague.Find(team.League)?.Name ?? "";
                    SetSuggestionLogo(sports, rows[index], team, () => shown[index]);
                }
            }
            none.Title = this.l.NoTeamCalledFormat(text);
            showNone(text.Length > 0 && teams.Count == 0);
        }

        var edits = 0;
        box.TextChanged += (_, e) =>
        {
            var edit = ++edits;
            var text = e.NewTextValue ?? "";
            this.page.Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(150), () =>
            {
                if (edit == edits)
                    Search(text);
            });
        };
        // Return adds the first suggestion - after a moment, because the same Completed also arrives when a
        // click on a suggestion takes the focus, and the team clicked must win over the first.
        box.Completed += (_, _) => this.page.Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(350), () =>
        {
            if (shown[0] is { } first)
                Pick(first);
        });
    }

    /// <summary>
    /// A suggestion's logo, set on its row when it arrives - unless typing has since put another team in
    /// that row, whose own logo is on its way.
    /// </summary>
    static async void SetSuggestionLogo(SportsService sports, CellBase row, SportsTeam team, Func<SportsTeam?> current)
    {
        var placeholder = Ui.SymbolSource("plus.circle.fill", 16, Ui.Green);
        if (team.Logo == null)
        {
            row.IconSource = placeholder;
            return;
        }
        if (sports.CachedLogo(team.Logo) is { } cached)
        {
            row.IconSource = SportsLogo.FromBytes(cached);
            return;
        }
        row.IconSource = placeholder;
        var bytes = await sports.LogoAsync(team.Logo);
        if (bytes != null && current()?.Key == team.Key)
            row.IconSource = SportsLogo.FromBytes(bytes);
    }
}
