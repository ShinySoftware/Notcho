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

sealed class StocksPage : ChipSettingsPage
{
    readonly ILauncher launcher;
    readonly StocksService stocks;
    readonly StocksPageLocalized l;
    readonly StocksSettings settings;
    SettingsPageHost page = null!;

    public StocksPage(StocksService stocks, StocksSettings settings, Notcho.Pages.StocksPageLocalized l, ILauncher launcher)
    {
        this.launcher = launcher;
        this.settings = settings;
        this.stocks = stocks;
        this.l = l;
    }

    public override string Id => "Stocks";
    public override string Title => this.l.Stocks;
    public override string Keywords => this.l.Keywords;
    public override string? Description => this.l.Description;
    public override SettingsGroup Group => SettingsGroup.Glance;
    public override int Order => 100;

    public override void Build(IList<TableSection> sections, SettingsPageHost page)
    {
        this.page = page;
        sections.Add(this.StocksSection(this.stocks));
        sections.Add(this.TodaySection());
    }

    /// <summary>How far a symbol has to move to be on Today, or never.</summary>
    TableSection TodaySection()
    {
        var section = Section(this.l.TodaySection, this.l.TodayFooter);
        var culture = System.Globalization.CultureInfo.CurrentCulture;
        IReadOnlyList<(double Value, string Text)> moves = [(0, this.l.TodayNever), .. new[] { 1d, 2, 3, 5 }.Select(m => (m, $"{m.ToString("0", culture)}%"))];
        section.Cells.Add(ChoiceCell(this.l.TodayMove, "chart.line.uptrend.xyaxis", Ui.Green, moves, this.settings.StocksTodayMove, v => this.settings.StocksTodayMove = v));
        return section;
    }
    // Kept across rebuilds, like the RSS box: what the box last typed, and why it couldn't be added.
    static string stockText = "";
    static string? stockError;
    // A symbol being looked up: Return pressed again meanwhile doesn't look it up (and add it) twice.
    static bool adding;

    TableSection StocksSection(StocksService stocks)
    {
        var symbols = stocks.Symbols;
        var section = Section(this.l.FeedStocks, this.l.FeedStocksFooter);

        for (var i = 0; i < symbols.Count; i++)
        {
            var symbol = symbols[i];
            var buttons = new HorizontalStackLayout { Spacing = 4, VerticalOptions = LayoutOptions.Center };
            if (i > 0)
                buttons.Children.Add(Ui.SymbolButton("chevron.up", () => { stocks.Move(symbol, 1); this.page.RebuildPage(); }, 12, Ui.Secondary, this.l.FeedMoveUp, Ui.Separator));
            if (i < symbols.Count - 1)
                buttons.Children.Add(Ui.SymbolButton("chevron.down", () => { stocks.Move(symbol, -1); this.page.RebuildPage(); }, 12, Ui.Secondary, this.l.FeedMoveDown, Ui.Separator));
            buttons.Children.Add(this.RemoveButton(() => stocks.Remove(symbol)));

            section.Cells.Add(new CustomCell
            {
                Title = symbol,
                Description = stocks.Get(symbol)?.Name ?? "",
                IconSource = Ui.SymbolSource("chart.line.uptrend.xyaxis", 16, Ui.Green),
                IsSelectable = false,
                CustomContent = buttons
            });
        }

        var add = new EntryCell { Title = this.l.FeedAddSymbol, Placeholder = this.l.FeedSymbolPlaceholder, ValueText = stockText, IconSource = Ui.SymbolSource("plus.circle.fill", 16, Ui.Green) };
        SettingsForm.FitPlaceholder(add, this.l.FeedSymbolPlaceholder);
        async void Add()
        {
            if (adding)
                return;
            stockText = add.ValueText ?? "";
            if (stockText.Trim().Length == 0)
                return;
            adding = true;
            add.Description = this.l.FeedLookingUp;
            try
            {
                stockError = await stocks.AddAsync(stockText);
            }
            finally
            {
                adding = false;
            }
            if (stockError == null)
                stockText = "";
            this.page.RebuildPage();
        }
        add.Completed += (_, _) => Add();
        section.Cells.Add(add);

        if (stockError != null)
            section.Cells.Add(new LabelCell { Title = stockError, IsSelectable = false, TitleColor = Ui.Orange });
        section.Cells.Add(Link(this.l.FeedYahooLookup, this.l.FeedYahooLookupNote, "https://finance.yahoo.com/lookup"));
        return section;
    }

    Button RemoveButton(Action remove)
    {
        var button = new Button { Text = this.l.FeedRemove, FontSize = 12, Padding = new Thickness(10, 2), VerticalOptions = LayoutOptions.Center };
        button.Clicked += (_, _) =>
        {
            remove();
            this.page.RebuildPage();
        };
        return button;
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
