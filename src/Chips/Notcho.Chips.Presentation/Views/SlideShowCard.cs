using Notcho.Platform;
using Notcho.Services;
using static Notcho.Chips.SettingsKit;
using TableSection = Shiny.Maui.Controls.Sections.TableSection;

namespace Notcho.Views;

/// <summary>
/// The Presentation tab's slide show card: the open deck (its first slide, name, slide count and what the renderer can't
/// draw) with Start, Full screen and Close, or the running show with End and Full screen; the screens it goes on; Open
/// deck… and the recent five. Opening isn't starting: Start is always its own press. Full screen and the screens are the
/// same choices as the phone's and Settings ▸ Deck's.
/// </summary>
/// <remarks>Built again whole with the tab when <see cref="PresenterShowService.DeckChanged"/> says so.</remarks>
sealed class SlideShowCard
{
    const double ThumbnailWidth = 160;

    // Not static only because its strings are looked up by this type.
    SlideShowCard()
    {
    }

    public static View Build(PresenterShowService shows, SlideShowCardLocalized l)
    {
        var body = new VerticalStackLayout { Spacing = 8 };
        body.Children.Add(Ui.Label(l.SlideShow, 15, bold: true));

        if (shows.Opening is { } opening)
            body.Children.Add(Ui.Caption(l.OpeningFormat(opening)));
        if (shows.Problem is { } problem)
            body.Children.Add(Wrapped(problem, Ui.Orange));

        if (shows.Loaded is { } deck)
        {
            body.Children.Add(DeckRow(shows, deck, l));
            // Where it goes, before Start and while it runs (the windows move at once).
            if (shows.Displays.Count > 0)
                body.Children.Add(ScreensRows(shows, l, SettingsKit.ChipAreaWidth - 70));
        }
        else if (shows.Opening == null)
            body.Children.Add(Wrapped(l.NoDeckYet, Ui.Secondary));

        // Open deck… and the recent decks; not while a show runs (one deck at a time).
        if (shows.Session == null)
            body.Children.Add(OpenRow(shows, l));

        return Ui.Card(body, background: Ui.Raised);
    }

    /// <summary>
    /// Which slide is showing, set again in place as the show moves while the card is on screen: the card is built again
    /// only when the deck changes, never for each slide.
    /// </summary>
    static Label ShowingCaption(PresenterShowService shows, SlideShowSession session, SlideShowCardLocalized l)
    {
        // Upper case as every caption is: Ui.Caption makes it so only for the text it starts with.
        var caption = Ui.Caption("", Ui.Green);
        void Update()
        {
            var (position, count) = session.Controller.Progress;
            caption.Text = l.ShowingFormat(position, count).ToUpperInvariant();
        }
        void OnChanged(object? sender, EventArgs e) => caption.Dispatcher.Dispatch(() =>
        {
            if (shows.Session == session)
                Update();
        });
        Update();
        caption.Loaded += (_, _) =>
        {
            shows.Changed += OnChanged;
            Update();
        };
        caption.Unloaded += (_, _) => shows.Changed -= OnChanged;
        return caption;
    }

    static View DeckRow(PresenterShowService shows, LoadedDeck deck, SlideShowCardLocalized l)
    {
        var picture = new Image { Aspect = Aspect.AspectFit, WidthRequest = ThumbnailWidth, HeightRequest = ThumbnailWidth * 9 / 16 };
        if (deck.First is { } first)
            picture.Source = ImageSource.FromStream(() => new MemoryStream(first));
        var frame = new Border { StrokeThickness = 0, BackgroundColor = Colors.Black, Content = picture, VerticalOptions = LayoutOptions.Start };

        var info = new VerticalStackLayout { Spacing = 3 };
        var title = Ui.Label(deck.Title, 14, bold: true);
        title.LineBreakMode = LineBreakMode.TailTruncation;
        info.Children.Add(title);
        info.Children.Add(Ui.Caption(deck.Count == 1 ? l.OneSlide : l.SlidesFormat(deck.Count)));
        if (deck.Unsupported.Count > 0)
            info.Children.Add(Wrapped(l.NotDrawnFormat(String.Join(", ", deck.Unsupported)), Ui.Orange));
        if (deck.MissingFonts.Count > 0)
            info.Children.Add(Wrapped(l.MissingFontsFormat(String.Join(", ", deck.MissingFonts)), Ui.Orange));

        var buttons = new HorizontalStackLayout { Spacing = 8, Margin = new Thickness(0, 6, 0, 0) };
        if (shows.Session is { } session)
        {
            info.Children.Add(ShowingCaption(shows, session, l));
            buttons.Children.Add(Ui.Chip(l.EndShow, shows.End, selected: true, tint: Ui.Red, symbol: "stop.fill", id: "SlideShowEnd"));
            buttons.Children.Add(FullScreenChip(shows, l));
        }
        else
        {
            buttons.Children.Add(Ui.Chip(l.Start, () => shows.Start(), selected: true, tint: Ui.Green, symbol: "play.fill", id: "SlideShowStart"));
            buttons.Children.Add(FullScreenChip(shows, l));
            buttons.Children.Add(Ui.Chip(l.Close, shows.Close, symbol: "xmark", id: "SlideShowClose"));
        }
        info.Children.Add(buttons);

        return new Grid
        {
            ColumnSpacing = 12,
            ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star)],
            Children = { frame.At(column: 0), info.At(column: 1) }
        };
    }

    /// <summary>
    /// Full screen (the room's case) or in a window (to share in a call): how Start presents, and during a show, where the
    /// slides are now. The phone's switch is the same one.
    /// </summary>
    static View FullScreenChip(PresenterShowService shows, SlideShowCardLocalized l)
        => Ui.Chip(shows.FullScreen ? l.FullScreen : l.InAWindow, () => shows.FullScreen = !shows.FullScreen, selected: shows.FullScreen, tint: Ui.Blue,
            symbol: shows.FullScreen ? "arrow.up.left.and.arrow.down.right" : "macwindow", id: "SlideShowFullScreen");

    static View OpenRow(PresenterShowService shows, SlideShowCardLocalized l)
    {
        var chips = new List<View> { Ui.Chip(l.OpenDeck, () => _ = shows.PickAsync(), symbol: "folder", id: "SlideShowOpen") };
        foreach (var path in shows.Recents.Where(p => !String.Equals(p, shows.Loaded?.Path, StringComparison.OrdinalIgnoreCase)))
        {
            var name = shows.RecentTitle(path);
            var open = Ui.Chip(name, () => _ = shows.OpenAsync(path), symbol: "doc.richtext");
            var forget = Ui.SymbolButton("xmark.circle.fill", () => shows.Forget(path), 13, Ui.Tertiary, l.Forget);
            chips.Add(new HorizontalStackLayout { Spacing = 2, Children = { open, forget.CenteredVertically() } });
        }
        return ChipRows(chips);
    }

    /// <summary>
    /// The Screens rows: the displays the slides play on (Automatic, or any of the connected displays, toggled), the
    /// presenter window's display (Automatic, one of them, or None), and where that puts the windows now. The notch's card
    /// and Settings ▸ Deck both show these.
    /// </summary>
    /// <param name="width">The room across for the chips.</param>
    /// <param name="changed">After a choice, for a page that isn't built again on <see cref="PresenterShowService.DeckChanged"/>.</param>
    static View ScreensRows(PresenterShowService shows, SlideShowCardLocalized l, double width, Action? changed = null)
    {
        View Chip(string text, Action tapped, bool selected, string? symbol = null) => SettingsKit.Chip(text, () =>
        {
            tapped();
            changed?.Invoke();
        }, selected, Ui.Blue, symbol);

        var displays = shows.Displays;
        var screens = shows.Screens;
        // A display picked and unplugged since isn't shown as picked; with none left picked, Automatic is.
        var slidesAutomatic = !screens.Slides.Any(id => displays.Any(d => d.Id == id));
        var presenterAutomatic = !screens.PresenterNone && displays.All(d => d.Id != screens.Presenter);

        var slides = new List<View> { Chip(l.Automatic, shows.SlidesAutomatic, slidesAutomatic) };
        slides.AddRange(displays.Select(d => Chip(Named(d, l), () => shows.ToggleSlides(d.Id), screens.Slides.Contains(d.Id), Symbol(d))));
        var presenter = new List<View> { Chip(l.Automatic, () => shows.PresenterOn(""), presenterAutomatic) };
        presenter.AddRange(displays.Select(d => Chip(Named(d, l), () => shows.PresenterOn(d.Id), screens.Presenter == d.Id, Symbol(d))));
        presenter.Add(Chip(l.NoPresenter, () => shows.PresenterOn(ShowScreens.NoPresenter), screens.PresenterNone, "xmark"));

        var rows = new VerticalStackLayout { Spacing = 6 };
        rows.Children.Add(Row(l.SlidesOn, ChipRows(slides, width)));
        rows.Children.Add(Row(l.PresenterWindow, ChipRows(presenter, width)));
        if (shows.Layout is { } layout)
        {
            var on = String.Join(", ", layout.Slides.Select(d => d.Name));
            var now = Ui.Label(layout.Presenter is { } p ? l.NowFormat(on, p.Name) : l.NowNoPresenterFormat(on), 11, color: Ui.Secondary);
            now.LineBreakMode = LineBreakMode.WordWrap;
            now.MaxLines = 2;
            rows.Children.Add(now);
        }
        return rows;
    }

    /// <summary>A heading over its chips.</summary>
    static View Row(string title, View chips)
        => new VerticalStackLayout { Spacing = 4, Children = { Ui.Label(title, 12, color: Ui.Secondary), chips } };

    /// <summary>A display as the system names it, with its size in points to tell two of a kind apart.</summary>
    static string Named(ShowDisplay display, SlideShowCardLocalized l)
        => l.DisplayFormat(display.Name, Math.Round(display.Frame.Width), Math.Round(display.Frame.Height));

    /// <summary>The built-in display a laptop; any other a display.</summary>
    static string Symbol(ShowDisplay display) => display.IsBuiltIn ? "laptopcomputer" : "display";

    /// <summary>
    /// The Slide show section of the tab's settings: the screens it goes on; then the phones' section: the notes on paired
    /// phones (on), decks from paired phones (off), and deleting the decks phones uploaded.
    /// </summary>
    /// <param name="rebuild">Builds the page again, to show a choice made.</param>
    public static IEnumerable<TableSection> Settings(PresenterShowService shows, SlideShowCardLocalized l, Action rebuild)
    {
        var section = Section(l.SlideShow, l.SettingsFooter);
        if (shows.Displays.Count > 0)
            section.Cells.Add(Captioned(l.Screens, ScreensRows(shows, l, ChipAreaWidth, rebuild)));
        yield return section;

        var phones = Section(l.Phones, l.PhonesFooterFormat(PresenterModule.MaxUpload / (1024 * 1024)));
        phones.Cells.Add(Switch(l.NotesOnPhones, "iphone", Ui.Green, shows.NotesOnPhones, on => shows.NotesOnPhones = on));
        phones.Cells.Add(Switch(l.DecksFromPhones, "square.and.arrow.up", Ui.Orange, shows.UploadsFromPhones, on => shows.UploadsFromPhones = on));
        if (shows.HasPhoneDecks)
            phones.Cells.Add(Button(l.DeletePhoneDecks, shows.DeletePhoneDecks));
        yield return phones;
    }

    static Label Wrapped(string text, Color color)
    {
        var label = Ui.Label(text, 12, color: color);
        label.MaxLines = 3;
        label.LineBreakMode = LineBreakMode.WordWrap;
        return label;
    }
}
