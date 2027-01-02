using Notcho.Services;

namespace Notcho.Views;

/// <summary>
/// Window sets in a side (<c>windowsets</c>): each set a row that opens it, and Save what's open under them. Naming and the rest
/// are in Settings ▸ Window sets, as a side can't be typed in.
/// </summary>
sealed class WindowSetsShelf : ISideShelf
{
    readonly WindowSetsService sets;
    readonly INotches notches;
    readonly WindowSetsShelfLocalized l;
    bool open;

    public WindowSetsShelf(WindowSetsService sets, INotches notches, WindowSetsShelfLocalized l)
    {
        this.sets = sets;
        this.notches = notches;
        this.l = l;
        sets.Changed += (_, _) =>
        {
            if (this.open)
                this.Changed?.Invoke(this, EventArgs.Empty);
        };
    }

    public string Id => "windowsets";

    public string Name => this.l.WindowSets;

    public string Symbol => "rectangle.3.group";

    public bool IsAvailable => this.sets.IsSupported;

    public int Order => 40;

    public event EventHandler? Changed;

    public View Create(SideShelfContext context)
    {
        this.open = true;
        var rows = new VerticalStackLayout { Spacing = 6, WidthRequest = context.Width };
        if (!this.sets.IsTrusted)
        {
            rows.Children.Add(Ui.Label(this.l.NeedsAccess, 12, color: Ui.Secondary));
            rows.Children.Add(Ui.Chip(this.l.Allow, () => this.sets.RequestTrust(), tint: Ui.Blue).Named("windowsets.allow"));
            return rows;
        }
        var saved = this.sets.Sets;
        if (saved.Count == 0)
            rows.Children.Add(Ui.Label(this.l.Nothing, 12, color: Ui.Secondary));
        foreach (var set in saved)
        {
            var name = set.Name;
            var line = new Grid
            {
                ColumnSpacing = 8,
                Padding = new Thickness(8, 6),
                ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
                Children =
                {
                    Ui.Symbol("rectangle.3.group", 14, Ui.Teal).At(column: 0),
                    Ui.Label(name, 13).At(column: 1),
                    Ui.Label(this.l.WindowsFormat(set.Windows.Count), 11, color: Ui.Tertiary).At(column: 2)
                }
            };
            var row = new Border { StrokeThickness = 0, BackgroundColor = Ui.Raised, StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 8 }, Content = line };
            rows.Children.Add(row.Pressable(() =>
            {
                context.Close();
                _ = this.sets.OpenAsync(name, "side");
            }).Named("windowsets.open"));
        }
        rows.Children.Add(Ui.Chip(this.l.SaveOpen, () => this.sets.Save(WindowSetRules.NextName(this.sets.Sets, n => this.l.SetFormat(n))), tint: Ui.Teal).Named("windowsets.save"));
        rows.Children.Add(Ui.Chip(this.l.Manage, () =>
        {
            context.Close();
            this.notches.OpenSettings(Notcho.Pages.WindowSetsPage.PageId);
        }, tint: Ui.Secondary).Named("windowsets.manage"));
        return new ScrollView { Content = rows, VerticalScrollBarVisibility = ScrollBarVisibility.Never, HeightRequest = context.Height };
    }

    public void Closed() => this.open = false;
}
