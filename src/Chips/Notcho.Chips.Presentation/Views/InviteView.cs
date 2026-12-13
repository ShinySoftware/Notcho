using Microsoft.Maui.Controls.Shapes;
using Notcho.Services;
using Shiny.Maui.Controls.Barcodes;

namespace Notcho.Views;

/// <summary>
/// The invite screen's content, covering a display: the open deck's title, a large code to scan, a line saying what it's
/// for, and the address under it as a big link to type, on the audience page's plate in Notcho's cheese and teal. Built
/// once and kept up to date: the address as the public link opens or closes, the title as decks open and close, and every
/// size from the window's height (a 1080-point-high display is what the fonts are set for).
/// </summary>
/// <remarks>Main thread. The room changes on any thread; the view catches up on its own dispatcher.</remarks>
sealed class InviteView : Grid
{
    static readonly InviteViewLocalized L = new(Strings.For<InviteView>());

    /// <summary>The audience page's plate, so the invite reads as Notcho's.</summary>
    static readonly Color Plate = Color.FromArgb("#140a05");

    static readonly Color Cheese = Color.FromArgb("#ffc93c");

    static readonly Color Teal = Color.FromArgb("#2ec4b6");

    readonly AudienceRoom room;
    readonly PresenterShowService shows;
    readonly QRCodeView code = new() { BackgroundColor = Colors.White };
    readonly Label title = Ui.Label("", 48, bold: true, color: Colors.White).Centered();
    readonly Label tagline = Ui.Label(L.Tagline, 34, bold: true, color: Teal).Centered();
    readonly Label address = Ui.Label("", 64, bold: true, color: Cheese).Centered();
    readonly Label waiting = Ui.Label(L.Waiting, 34, color: Ui.Secondary).Centered();
    readonly Border codeFrame;
    string? shownAddress;
    double scale = 1;
    int refreshing;

    /// <summary>The invite windows' title, for the system's window lists.</summary>
    public static string WindowTitle => L.WindowTitle;

    public InviteView(AudienceRoom room, PresenterShowService shows)
    {
        this.room = room;
        this.shows = shows;
        this.BackgroundColor = Plate;
        this.Padding = new Thickness(80, 60);

        this.title.LineBreakMode = LineBreakMode.TailTruncation;
        this.title.MaxLines = 1;
        this.tagline.LineBreakMode = LineBreakMode.WordWrap;
        this.address.LineBreakMode = LineBreakMode.CharacterWrap;
        this.address.MaxLines = 2;
        this.codeFrame = new Border
        {
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 28 },
            BackgroundColor = Colors.White,
            Padding = 28,
            HorizontalOptions = LayoutOptions.Center,
            Content = this.code
        };
        this.Children.Add(new VerticalStackLayout
        {
            Spacing = 26,
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center,
            Children = { this.title, this.codeFrame, this.tagline, this.address, this.waiting }
        });

        this.SizeChanged += (_, _) => this.Resize();
        this.Loaded += (_, _) =>
        {
            this.room.Changed += this.OnChanged;
            this.shows.DeckChanged += this.OnChanged;
            this.Refresh();
        };
        this.Unloaded += (_, _) =>
        {
            this.room.Changed -= this.OnChanged;
            this.shows.DeckChanged -= this.OnChanged;
        };
    }

    /// <summary>Catches up once for however many changes came while it waited (a room voting at once changes the room too).</summary>
    void OnChanged(object? sender, EventArgs e)
    {
        if (Interlocked.Exchange(ref this.refreshing, 1) == 1)
            return;
        this.Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(150), () =>
        {
            Interlocked.Exchange(ref this.refreshing, 0);
            this.Refresh();
        });
    }

    void Refresh()
    {
        var deck = this.shows.Loaded?.Title;
        this.title.Text = deck ?? "";
        this.title.IsVisible = !String.IsNullOrEmpty(deck);

        var join = this.room.Address;
        if (join != this.shownAddress)
        {
            this.shownAddress = join;
            this.code.Value = join ?? "";
            this.address.Text = AudienceOverlay.Short(join);
        }
        // Between the audience view starting and its address being known: no code to scan yet.
        var ready = !String.IsNullOrEmpty(join);
        this.codeFrame.IsVisible = ready;
        this.address.IsVisible = ready;
        this.tagline.IsVisible = ready;
        this.waiting.IsVisible = !ready;
    }

    /// <summary>Everything sized to the window: the code half its shorter side, the type to its height.</summary>
    void Resize()
    {
        if (this.Height <= 0 || this.Width <= 0)
            return;
        var next = Math.Clamp(this.Height / 1080, 0.4, 2.5);
        var side = Math.Min(this.Width, this.Height) * 0.45;
        this.code.Size = (int)side;
        this.code.WidthRequest = side;
        this.code.HeightRequest = side;
        this.title.MaximumWidthRequest = this.Width - 160;
        this.tagline.MaximumWidthRequest = this.Width - 160;
        this.address.MaximumWidthRequest = this.Width - 160;
        if (Math.Abs(next - this.scale) < 0.01)
            return;
        var by = next / this.scale;
        this.scale = next;
        foreach (var label in new[] { this.title, this.tagline, this.address, this.waiting })
            label.FontSize *= by;
    }
}
