using Notcho.Chips;
using Notcho.Services;
using Notcho.Views;
using static Notcho.Chips.SettingsKit;
using CustomCell = Shiny.Maui.Controls.Cells.CustomCell;
using CommandCell = Shiny.Maui.Controls.Cells.CommandCell;
using TableSection = Shiny.Maui.Controls.Sections.TableSection;

namespace Notcho.Pages;

/// <summary>
/// Currency in Settings: what's converted from, the currencies it's converted into in their order (moved or taken off
/// here, added from the chips under them), and where the rates come from. No boxes to type in, so it shows in the panel
/// everywhere.
/// </summary>
sealed class CurrencyPage : ChipSettingsPage
{
    readonly ILauncher launcher;
    readonly CurrencyService currency;
    readonly CurrencyPageLocalized l;
    readonly CurrencySettings settings;
    SettingsPageHost page = null!;

    public CurrencyPage(CurrencyService currency, CurrencySettings settings, CurrencyPageLocalized l, ILauncher launcher)
    {
        this.launcher = launcher;
        this.currency = currency;
        this.settings = settings;
        this.l = l;
    }

    public override string Id => CurrencyService.TabId;
    public override string Title => this.l.Title;
    public override string Keywords => this.l.Keywords;
    public override string? Description => this.l.Description;
    public override SettingsGroup Group => SettingsGroup.Tools;
    public override string? Symbol => "dollarsign.circle";
    public override int Order => 30;
    public override bool ShowsInPanel => true;

    public override void Build(IList<TableSection> sections, SettingsPageHost page)
    {
        this.page = page;
        sections.Add(this.FromSection());
        sections.Add(this.ListSection());
        sections.Add(this.TodaySection());
        sections.Add(this.SourceSection());
    }

    /// <summary>The currency the amount is in, as a chip for each.</summary>
    TableSection FromSection()
    {
        var section = Section(this.l.FromTitle, this.l.FromFooter);
        var chips = CurrencyCodes.All.Select(c => Chip(c.Code, () =>
        {
            this.currency.ConvertFrom(c.Code);
            this.page.RebuildPage();
        }, c.Code == this.currency.From, Ui.Teal));
        section.Cells.Add(Captioned(this.l.ConvertFrom, ChipRows(chips), CurrencyCodes.NameOf(this.currency.From)));
        return section;
    }

    /// <summary>The listed currencies in order, each moved or taken off; the rest as chips to add.</summary>
    TableSection ListSection()
    {
        var section = Section(this.l.ListTitle, this.l.ListFooter);
        var listed = this.currency.Listed;
        foreach (var (code, i) in listed.Select((c, i) => (c, i)))
        {
            var buttons = new HorizontalStackLayout { Spacing = 4, VerticalOptions = LayoutOptions.Center };
            if (i > 0)
                buttons.Children.Add(Ui.SymbolButton("chevron.up", () => { this.currency.Move(code, 1); this.page.RebuildPage(); }, 12, Ui.Secondary, this.l.MoveUp, Ui.Separator));
            if (i < listed.Count - 1)
                buttons.Children.Add(Ui.SymbolButton("chevron.down", () => { this.currency.Move(code, -1); this.page.RebuildPage(); }, 12, Ui.Secondary, this.l.MoveDown, Ui.Separator));
            buttons.Children.Add(Ui.SymbolButton("xmark.circle.fill", () => { this.currency.Toggle(code); this.page.RebuildPage(); }, 12, Ui.Secondary, this.l.Remove, Ui.Separator));
            section.Cells.Add(new CustomCell
            {
                Title = code,
                Description = CurrencyCodes.NameOf(code),
                IconSource = Ui.SymbolSource("dollarsign.circle", 16, Ui.Teal),
                IsSelectable = false,
                CustomContent = buttons
            });
        }

        var others = CurrencyCodes.All
            .Where(c => c.Code != this.currency.From && !listed.Contains(c.Code))
            .Select(c => Chip(c.Code, () =>
            {
                this.currency.Toggle(c.Code);
                this.page.RebuildPage();
            }, symbol: "plus"));
        section.Cells.Add(Captioned(this.l.Add, ChipRows(others)));
        return section;
    }

    /// <summary>Where the rates come from, with a link to each.</summary>
    /// <summary>Whether Today shows the computer's own currency against the US dollar.</summary>
    TableSection TodaySection()
    {
        var home = CurrencyCodes.Home();
        var dollar = home == CurrencyToday.Dollar;
        var section = Section(this.l.TodayTitle, dollar ? this.l.TodayFooterDollar : this.l.TodayFooterFormat(CurrencyCodes.NameOf(home)));
        if (!dollar)
            section.Cells.Add(Switch(this.l.TodayOn, "sun.horizon.fill", Ui.Orange, this.settings.CurrencyOnToday, v => this.settings.CurrencyOnToday = v));
        return section;
    }

    TableSection SourceSection()
    {
        var section = Section(this.l.SourceTitle, this.l.SourceFooter);
        section.Cells.Add(Link(this.l.Yahoo, this.l.YahooNote, "https://finance.yahoo.com/markets/currencies/"));
        section.Cells.Add(Link(this.l.Ecb, this.l.EcbNote, "https://www.ecb.europa.eu/stats/policy_and_exchange_rates/euro_reference_exchange_rates/html/index.en.html"));
        return section;
    }

    CommandCell Link(string title, string description, string url)
        => new()
        {
            Title = title,
            Description = description,
            IconSource = Ui.SymbolSource("arrow.up.right", 16, Ui.Blue),
            Command = new Command(() => TabParts.Open(this.launcher, url))
        };
}
