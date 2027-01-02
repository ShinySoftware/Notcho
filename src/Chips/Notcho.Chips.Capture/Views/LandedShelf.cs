using System.Globalization;
using Microsoft.Maui.Controls.Shapes;
using Notcho.Platform;
using Notcho.Services;

namespace Notcho.Views;

/// <summary>
/// The side's Landed shelf: every screenshot and recording (and what landed in Downloads, when asked for), kept ones at the
/// top, then by day, newest first. A row opens its file; its buttons keep it, copy it, show it in the file manager and move
/// it to the Trash (asking once first). With the keyboard (a click on the side, or the side opened by a key), the arrows
/// pick a row, Return opens it, Space shows it big, Primary+C copies it, Primary+Backspace asks for the Trash, and typing
/// finds a file by name.
/// </summary>
sealed class LandedShelf : ISideShelf
{
    public const string ShelfId = "landed";

    readonly LandedService landed;
    readonly LandedShelfLocalized l;
    Action? close;

    readonly IDispatcher dispatcher;

    readonly IFileDragOut? dragOut;

    public LandedShelf(LandedService landed, IDispatcher dispatcher, IEnumerable<IFileDragOut> dragOut, LandedShelfLocalized l)
    {
        this.landed = landed;
        this.dispatcher = dispatcher;
        this.dragOut = dragOut.FirstOrDefault();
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
        this.close = context.Close;
        context.Hold(this.landed.TrashAsked != null);
        return new LandedView(this.landed, context, this.dragOut, this.l);
    }

    /// <summary>A Trash button's question, the selection and the words being found don't outlast the side.</summary>
    public void Closed()
    {
        this.landed.ForgetAsk();
        this.landed.ForgetKeys();
    }

    public bool TakesKeys => true;

    /// <summary>A key on the shelf; Return opens the file and folds the side away, as a press on its row does.</summary>
    public bool Key(string name)
    {
        var action = this.landed.Key(name);
        // Heard inside a head's keyboard hook, maybe: the side folds on the main thread's next turn.
        if (action == LandedKeyAction.Open && this.close is { } close)
            this.dispatcher.Dispatch(close);
        return action != LandedKeyAction.None;
    }
}

/// <summary>The Landed shelf's list, made for the side's width.</summary>
sealed class LandedView : ScrollView
{
    const double ThumbWidth = 64;
    const double ThumbHeight = 44;
    const double PreviewHeight = 200;

    /// <summary>How far a row is dragged before it's a drag of its file out, not a press.</summary>
    const double DragAfter = 6;

    readonly LandedService landed;
    readonly SideShelfContext context;
    readonly IFileDragOut? dragOut;
    readonly LandedShelfLocalized l;

    public LandedView(LandedService landed, SideShelfContext context, IFileDragOut? dragOut, LandedShelfLocalized l)
    {
        this.landed = landed;
        this.context = context;
        this.dragOut = dragOut;
        this.l = l;
        this.WidthRequest = context.Width;
        this.HeightRequest = context.Height;

        var list = new VerticalStackLayout { Spacing = 4 };
        var groups = landed.Groups;
        if (landed.Problem is { } problem)
            list.Children.Add(Ui.Label(l.CouldntTrashFormat(problem), 11, color: Ui.Orange));
        if (landed.Finding.Length > 0)
        {
            var finding = Ui.Label(l.FindingFormat(landed.Finding), 11, color: Ui.Secondary);
            finding.Margin = new Thickness(2, 0, 0, 2);
            list.Children.Add(finding);
        }
        var selected = landed.Shown.FirstOrDefault(f => f.Path == landed.Selected);
        if (landed.Previewing && selected != null)
            list.Children.Add(this.Preview(selected));
        if (groups.Count == 0)
            list.Children.Add(Ui.Card(Ui.Label(landed.Finding.Length > 0 ? l.NothingFound : landed.HasRead ? l.Nothing : l.Reading, 12, color: Ui.Secondary).Centered(), new Thickness(12, 18)));
        foreach (var group in groups)
        {
            var heading = Ui.Caption(this.Heading(group));
            heading.Margin = new Thickness(2, list.Children.Count == 0 ? 0 : 8, 0, 2);
            list.Children.Add(heading);
            foreach (var file in group.Files)
                list.Children.Add(this.Row(file));
        }
        this.Content = list;
        // The row the keys picked is scrolled to once the list is laid out; the shelf is made again for each key.
        if (this.selectedRow is { } row)
            this.Loaded += async (_, _) => await this.ScrollToAsync(row, ScrollToPosition.MakeVisible, false);
    }

    View? selectedRow;

    /// <summary>The selected file big, over the list: the picture itself, a movie's first frame, or a download's symbol.</summary>
    View Preview(LandedFile file)
    {
        var picture = new Image { Aspect = Aspect.AspectFit, HeightRequest = PreviewHeight };
        if (file.Kind == CaptureKind.Screenshot && file.HasPicture)
            picture.Source = ImageSource.FromFile(file.Path);
        else
            _ = this.FillAsync(picture, file);
        var frame = new Border
        {
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 8 },
            BackgroundColor = Ui.Surface,
            HeightRequest = PreviewHeight,
            Margin = new Thickness(0, 0, 0, 6),
            Content = new Grid { Children = { Centred(Ui.Symbol(this.SymbolOf(file), 28, Ui.Tertiary)), picture } }
        };
        SemanticProperties.SetDescription(frame, file.Name);
        return frame;
    }

    string SymbolOf(LandedFile file) => file.Downloaded && !file.HasPicture ? "arrow.down.circle" : file.Kind == CaptureKind.Screenshot ? "photo" : "film";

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
            Content = new Grid { Children = { Centred(Ui.Symbol(this.SymbolOf(file), 14, Ui.Tertiary)), picture } }
        };
        // The picture fills in once it's made: set in place, nothing added after the row is on screen.
        _ = this.FillAsync(picture, file);

        var name = Ui.Label(file.Name, 12, bold: true);
        name.LineBreakMode = LineBreakMode.MiddleTruncation;
        name.MaxLines = 1;
        var at = TimeZoneInfo.ConvertTime(file.At, TimeZoneInfo.Local);
        var detail = Ui.Label(at.ToString("t", CultureInfo.CurrentCulture) + " · " + (file.Downloaded ? this.l.Download : this.KindName(file.Kind)), 10, color: Ui.Secondary);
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
        var isSelected = this.landed.Selected == file.Path;
        var open = new Border
        {
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 8 },
            // The row the keys picked, lit as the panel's list lights its open tab.
            BackgroundColor = isSelected ? Ui.Blue.WithAlpha(0.28f) : Colors.Transparent,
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
        if (this.dragOut is { } drag)
            this.DragsOut(open, file, drag);
        var row = new Grid
        {
            ColumnSpacing = 4,
            ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
            Children = { open.At(column: 0), buttons.At(column: 1) }
        };
        if (isSelected)
            this.selectedRow = row;
        return row;
    }

    /// <summary>
    /// A row dragged past <see cref="DragAfter"/> drags its file out into whatever it's let go on (an app, a folder, the
    /// desktop), as a file manager's does. The side folds away behind it as the pointer leaves, out of the way of where
    /// it's going; the drag is the system's and goes on.
    /// </summary>
    void DragsOut(View row, LandedFile file, IFileDragOut drag)
    {
        var started = false;
        var pan = new PanGestureRecognizer();
        pan.PanUpdated += (_, e) =>
        {
            if (e.StatusType is GestureStatus.Started or GestureStatus.Completed or GestureStatus.Canceled)
            {
                started = false;
                return;
            }
            if (started || Math.Sqrt(e.TotalX * e.TotalX + e.TotalY * e.TotalY) < DragAfter)
                return;
            started = true;
            var dragging = drag.Start(row, [file.Path]);
            Usage.Action("landed.drag", ("kind", file.Downloaded ? "download" : file.Kind.ToString()), ("started", dragging ? "true" : "false"));
        };
        row.GestureRecognizers.Add(pan);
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
