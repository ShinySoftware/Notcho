using System.Globalization;
using Microsoft.Maui.Controls.Shapes;
using Notcho.Services;

namespace Notcho.Views;

/// <summary>
/// The side's Landed shelf: every screenshot and recording, kept ones at the top, then by day, newest first. A row opens
/// its file; its buttons keep it, copy it, show it in the file manager and move it to the Trash (asking once first).
/// </summary>
sealed class LandedShelf : ISideShelf
{
    public const string ShelfId = "landed";

    readonly LandedService landed;
    readonly LandedShelfLocalized l;

    public LandedShelf(LandedService landed, LandedShelfLocalized l)
    {
        this.landed = landed;
        this.l = l;
        landed.Changed += (_, _) => this.Changed?.Invoke(this, EventArgs.Empty);
    }

    public string Id => ShelfId;

    public string Name => this.l.Landed;

    public string Symbol => "photo.stack";

    public bool IsAvailable => this.landed.IsAvailable;

    public int Order => 10;

    public event EventHandler? Changed;

    public View Create(SideShelfContext context)
    {
        // Read again each time the side slides out (and made again only if what's there changed); what's there now shows
        // until the read is back.
        this.landed.Refresh();
        context.Hold(this.landed.TrashAsked != null);
        return new LandedView(this.landed, context, this.l);
    }

    /// <summary>A Trash button's question doesn't outlast the side.</summary>
    public void Closed() => this.landed.ForgetAsk();
}

/// <summary>The Landed shelf's list, made for the side's width.</summary>
sealed class LandedView : ScrollView
{
    const double ThumbWidth = 64;
    const double ThumbHeight = 44;

    readonly LandedService landed;
    readonly SideShelfContext context;
    readonly LandedShelfLocalized l;

    public LandedView(LandedService landed, SideShelfContext context, LandedShelfLocalized l)
    {
        this.landed = landed;
        this.context = context;
        this.l = l;
        this.WidthRequest = context.Width;
        this.HeightRequest = context.Height;

        var list = new VerticalStackLayout { Spacing = 4 };
        var groups = landed.Groups;
        if (landed.Problem is { } problem)
            list.Children.Add(Ui.Label(l.CouldntTrashFormat(problem), 11, color: Ui.Orange));
        if (groups.Count == 0)
            list.Children.Add(Ui.Card(Ui.Label(landed.HasRead ? l.Nothing : l.Reading, 12, color: Ui.Secondary).Centered(), new Thickness(12, 18)));
        foreach (var group in groups)
        {
            var heading = Ui.Caption(this.Heading(group));
            heading.Margin = new Thickness(2, list.Children.Count == 0 ? 0 : 8, 0, 2);
            list.Children.Add(heading);
            foreach (var file in group.Files)
                list.Children.Add(this.Row(file));
        }
        this.Content = list;
    }

    string Heading(LandedGroup group) => group.Day switch
    {
        LandedDay.Kept => this.l.Kept,
        LandedDay.Today => this.l.Today,
        LandedDay.Yesterday => this.l.Yesterday,
        _ => group.Date?.ToString("dddd d MMMM", CultureInfo.CurrentCulture) ?? ""
    };

    View Row(LandedFile file)
    {
        var picture = new Image { Aspect = Aspect.AspectFill, WidthRequest = ThumbWidth, HeightRequest = ThumbHeight };
        var thumb = new Border
        {
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 6 },
            BackgroundColor = Ui.Surface,
            WidthRequest = ThumbWidth,
            HeightRequest = ThumbHeight,
            VerticalOptions = LayoutOptions.Center,
            Content = new Grid { Children = { Centred(Ui.Symbol(file.Kind == CaptureKind.Screenshot ? "photo" : "film", 14, Ui.Tertiary)), picture } }
        };
        // The picture fills in once it's made: set in place, nothing added after the row is on screen.
        _ = this.FillAsync(picture, file);

        var name = Ui.Label(file.Name, 12, bold: true);
        name.LineBreakMode = LineBreakMode.MiddleTruncation;
        name.MaxLines = 1;
        var at = TimeZoneInfo.ConvertTime(file.At, TimeZoneInfo.Local);
        var detail = Ui.Label(at.ToString("t", CultureInfo.CurrentCulture) + " · " + this.KindName(file.Kind), 10, color: Ui.Secondary);
        var lines = new VerticalStackLayout { Spacing = 1, VerticalOptions = LayoutOptions.Center, Children = { name, detail } };

        var kept = this.landed.IsKept(file);
        var asking = this.landed.TrashAsked == file.Path;
        var buttons = new HorizontalStackLayout
        {
            Spacing = 0,
            VerticalOptions = LayoutOptions.Center,
            Children =
            {
                Ui.SymbolButton(kept ? "pin.fill" : "pin", () => this.landed.ToggleKept(file), 11, kept ? Ui.Yellow : Ui.Tertiary, kept ? this.l.LetGo : this.l.Keep).Named("landed.keep"),
                Ui.SymbolButton("doc.on.doc", () => this.landed.Copy(file), 11, Ui.Secondary, this.l.Copy).Named("landed.copy"),
                Ui.SymbolButton("folder", () => this.landed.Reveal(file), 11, Ui.Secondary, this.l.ShowInFormat(this.landed.FileManagerName)).Named("landed.reveal")
            }
        };
        if (this.landed.CanTrash && !kept)
        {
            buttons.Children.Add(asking
                ? Ui.Chip(this.l.MoveToTrash, () => this.Trash(file), selected: true, tint: Ui.Red).Named("landed.trash")
                : Ui.SymbolButton("trash", () => this.Trash(file), 11, Ui.Tertiary, this.l.MoveToTrash).Named("landed.trash"));
        }

        // The picture and the name open the file; the buttons beside them are apart, so a press on one never opens it too.
        var open = new Border
        {
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 8 },
            BackgroundColor = Colors.Transparent,
            Padding = new Thickness(4),
            AutomationId = "Landed " + file.Name,
            Content = new Grid
            {
                ColumnSpacing = 8,
                ColumnDefinitions = [new ColumnDefinition(ThumbWidth), new ColumnDefinition(GridLength.Star)],
                Children = { thumb.At(column: 0), lines.At(column: 1) }
            }
        };
        SemanticProperties.SetDescription(open, file.Name);
        open.Pressable(() =>
        {
            this.landed.Open(file);
            this.context.Close();
        }).Named("landed.row");
        return new Grid
        {
            ColumnSpacing = 4,
            ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
            Children = { open.At(column: 0), buttons.At(column: 1) }
        };
    }

    void Trash(LandedFile file)
    {
        // Asking holds the side out until the second press, or the pointer's return and leaving.
        _ = this.landed.TrashAsync(file);
    }

    string KindName(CaptureKind kind) => kind switch
    {
        CaptureKind.Screenshot => this.l.Screenshot,
        CaptureKind.Gif => "GIF",
        _ => this.l.Recording
    };

    async Task FillAsync(Image picture, LandedFile file)
    {
        var png = await this.landed.ThumbnailAsync(file);
        if (png != null)
            picture.Source = TabParts.FromBytes(png);
    }

    static View Centred(View view)
    {
        view.HorizontalOptions = LayoutOptions.Center;
        view.VerticalOptions = LayoutOptions.Center;
        return view;
    }
}
