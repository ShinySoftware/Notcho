using System.Globalization;
using Microsoft.Maui.Controls.Shapes;
using Notcho.Chips;
using Notcho.Platform;
using Notcho.Views;

namespace Notcho.Services;

/// <summary>
/// Quick edits: with files picked in the Finder or Explorer, a key (the action <c>quickedits.offer</c>, bound in Settings)
/// shows what can be done to them at the pointer: everything files dragged over the notch can be handed to (the tray, the
/// Converter, sharing, presenting, the Assistant...: <see cref="INotches.DropTargets"/>, so no chip is known) and a picture's
/// text copied where the head reads it. A press hands them on as a drop would. The little window is the side notches'
/// (<see cref="ISideWindows"/>), which never takes the keyboard; it folds once the pointer leaves it, or if it's never
/// reached.
/// </summary>
public sealed class QuickEditsService
{
    public const string OfferId = "quickedits.offer";
    static readonly TimeSpan Every = TimeSpan.FromMilliseconds(100);
    static readonly TimeSpan LeaveAfter = TimeSpan.FromMilliseconds(400);
    static readonly TimeSpan NeverReached = TimeSpan.FromSeconds(6);
    const double Width = 300;
    const double Padding = 10;
    const double RowHeight = 40;
    const double HeaderHeight = 24;

    readonly IFileSelection? selection;
    readonly ISideWindows? windows;
    readonly IScreenCapture? capture;
    readonly INotches notches;
    readonly IClipboard clipboard;
    readonly IDispatcher dispatcher;
    readonly QuickEditsServiceLocalized l;
    readonly TimeProvider time;
    IDispatcherTimer? timer;
    Window? window;
    ContentPage? page;
    Rect? shown;
    bool reached;
    DateTimeOffset shownAt;
    DateTimeOffset? leftAt;

    public QuickEditsService(
        IEnumerable<IFileSelection> selection,
        IEnumerable<ISideWindows> windows,
        IEnumerable<IScreenCapture> capture,
        INotches notches,
        IClipboard clipboard,
        IDispatcher dispatcher,
        QuickEditsServiceLocalized l,
        TimeProvider? time = null)
    {
        this.selection = selection.FirstOrDefault();
        this.windows = windows.FirstOrDefault();
        this.capture = capture.FirstOrDefault();
        this.notches = notches;
        this.clipboard = clipboard;
        this.dispatcher = dispatcher;
        this.l = l;
        this.time = time ?? TimeProvider.System;
    }

    /// <summary>The head says what's picked in its file manager, and has a window to offer edits in.</summary>
    public bool IsSupported => this.selection != null && this.windows != null;

    /// <summary>The file manager's name on this head.</summary>
    public string FileManager => this.selection?.FileManager ?? "";

    /// <summary>One thing that can be done to the files picked.</summary>
    internal sealed record Offer(string Id, string Symbol, Color Tint, string Title, string Detail, Func<Task> Run);

    /// <summary>Asks the file manager what's picked, and offers what can be done to it at the pointer.</summary>
    public async Task OfferAsync(string from, CancellationToken cancellationToken = default)
    {
        if (this.selection == null || this.windows == null)
            return;
        var picked = await this.selection.PickedAsync(cancellationToken).ConfigureAwait(false);
        var paths = QuickEditRules.Usable(picked, p => File.Exists(p) || Directory.Exists(p));
        await this.dispatcher.DispatchAsync(() =>
        {
            var offers = paths.Count == 0 ? [] : this.Offers(paths);
            this.Show(paths, offers);
            Usage.Action("quickedits.offer", ("from", from), ("files", paths.Count.ToString(CultureInfo.InvariantCulture)), ("offers", offers.Count.ToString(CultureInfo.InvariantCulture)));
        }).ConfigureAwait(false);
    }

    /// <summary>What's offered for these paths: the copy of a picture's text first, then every drop target that wants them.</summary>
    internal IReadOnlyList<Offer> Offers(IReadOnlyList<string> paths)
    {
        var offers = new List<Offer>();
        if (this.capture is { } reader && QuickEditRules.CopiesText(paths, reader.ReadsFileText))
            offers.Add(new Offer("text", "text.viewfinder", Ui.Teal, this.l.CopyText, this.l.CopyTextDetail, () => this.CopyTextAsync(reader, paths[0])));
        foreach (var target in this.notches.DropTargets.Where(t => t.Offers(paths)))
            offers.Add(new Offer(target.Id, target.Symbol, target.Tint, target.Title, target.Detail, () => DoneAsync(() => this.notches.Drop(target, paths))));
        return offers.Take(QuickEditRules.MostOffers).ToList();
    }

    static Task DoneAsync(Action action)
    {
        action();
        return Task.CompletedTask;
    }

    async Task CopyTextAsync(IScreenCapture reader, string path)
    {
        var text = await reader.RecogniseFileTextAsync(path, CancellationToken.None).ConfigureAwait(false);
        if (text.Length > 0)
            await this.clipboard.SetTextAsync(text).ConfigureAwait(false);
    }

    void Show(IReadOnlyList<string> paths, IReadOnlyList<Offer> offers)
    {
        if (this.windows == null)
            return;
        var rows = Math.Max(1, offers.Count);
        var height = Padding * 2 + HeaderHeight + rows * RowHeight;
        var pointer = this.windows.PointerPosition;
        var displays = this.windows.Displays().Select(d => d.Usable).ToList();
        var display = HoverRules.DisplayOf(displays, new Rect(pointer.X, pointer.Y, 1, 1));
        var frame = HoverRules.Inside(new Rect(pointer.X + 8, pointer.Y + 8, Width, height), display);
        var stack = new VerticalStackLayout { Spacing = 0 };
        var title = Ui.Label(paths.Count == 0 ? this.l.NothingPickedFormat(this.FileManager) : QuickEditRules.Picked(paths, n => this.l.ItemsFormat(n.ToString(CultureInfo.CurrentCulture))), 13, bold: paths.Count > 0);
        title.LineBreakMode = LineBreakMode.TailTruncation;
        title.HeightRequest = HeaderHeight;
        stack.Add(title);
        if (paths.Count > 0 && offers.Count == 0)
            stack.Add(Ui.Label(this.l.NothingToDo, 12, color: Ui.Secondary));
        foreach (var offer in offers)
            stack.Add(this.Row(offer));
        var card = new Border
        {
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = OperatingSystem.IsWindows() ? 8 : 12 },
            Padding = new Thickness(Padding),
            WidthRequest = frame.Width,
            HeightRequest = frame.Height,
            Content = stack
        };
        Ui.Paint(card, Ui.OpenFill);
        this.shown = frame;
        this.reached = false;
        this.leftAt = null;
        this.shownAt = this.time.GetUtcNow();
        this.Watch();
        if (this.window == null || this.page == null)
        {
            this.page = new ContentPage { BackgroundColor = Colors.Transparent, Padding = 0, SafeAreaEdges = SafeAreaEdges.None, Content = card };
            var made = new Window(this.page) { Title = "Notcho Quick Edits", Width = frame.Width, Height = frame.Height };
            made.HandlerChanged += (_, _) =>
            {
                if (made.Handler?.PlatformView == null || made != this.window)
                    return;
                this.windows.Configure(made);
                this.Place();
            };
            this.window = made;
            Application.Current?.OpenWindow(made);
            return;
        }
        this.page.Content = card;
        ((IView)this.page).InvalidateMeasure();
        this.Place();
    }

    View Row(Offer offer)
    {
        var symbol = Ui.Symbol(offer.Symbol, 15, offer.Tint);
        symbol.VerticalOptions = LayoutOptions.Center;
        var name = Ui.Label(offer.Title, 12, bold: true);
        name.LineBreakMode = LineBreakMode.TailTruncation;
        var detail = Ui.Label(offer.Detail, 11, color: Ui.Secondary);
        detail.LineBreakMode = LineBreakMode.TailTruncation;
        var words = new VerticalStackLayout { Spacing = 0, VerticalOptions = LayoutOptions.Center, Children = { name, detail } };
        var row = new Border
        {
            StrokeThickness = 0,
            BackgroundColor = Colors.Transparent,
            StrokeShape = new RoundRectangle { CornerRadius = 6 },
            HeightRequest = RowHeight,
            Padding = new Thickness(6, 0),
            Content = new Grid
            {
                ColumnSpacing = 10,
                ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star)],
                Children = { symbol.At(column: 0), words.At(column: 1) }
            }
        }.Pressable(() =>
        {
            this.Hide();
            Usage.Action("quickedits.do", ("offer", offer.Id));
            _ = offer.Run();
        });
        Breadcrumbs.Named(row, "quickedits." + offer.Id);
        return row;
    }

    void Watch()
    {
        if (this.timer == null)
        {
            this.timer = this.dispatcher.CreateTimer();
            this.timer.Interval = Every;
            this.timer.Tick += (_, _) => this.Look();
        }
        if (!this.timer.IsRunning)
            this.timer.Start();
    }

    /// <summary>Folds once the pointer has been on the window and left it, or if it never gets there.</summary>
    void Look()
    {
        if (this.shown is not { } frame || this.windows == null)
        {
            this.timer?.Stop();
            return;
        }
        var now = this.time.GetUtcNow();
        if (frame.Contains(this.windows.PointerPosition))
        {
            this.reached = true;
            this.leftAt = null;
            return;
        }
        if (!this.reached)
        {
            if (now - this.shownAt >= NeverReached)
                this.Hide();
            return;
        }
        this.leftAt ??= now;
        if (now - this.leftAt.Value >= LeaveAfter)
            this.Hide();
    }

    void Place()
    {
        if (this.window?.Handler?.PlatformView == null || this.windows == null)
            return;
        if (this.shown is not { } frame)
        {
            this.windows.SetVisible(this.window, false);
            return;
        }
        this.windows.SetFrame(this.window, frame);
        this.windows.SetVisible(this.window, true);
    }

    void Hide()
    {
        this.shown = null;
        this.timer?.Stop();
        this.Place();
    }
}
