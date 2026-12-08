using Notcho.Services;
using static Notcho.Chips.SettingsKit;
using TableSection = Shiny.Maui.Controls.Sections.TableSection;

namespace Notcho.Views;

/// <summary>
/// The Presentation tab's slide show card: the open deck (its first slide, name, slide count and what the renderer can't
/// draw) with Start, Full screen and Close, or the running show with End and Full screen; Open deck… and the recent five.
/// Opening isn't starting: Start is always its own press. Full screen is the same switch as the phone's.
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
            body.Children.Add(DeckRow(shows, deck, l));
        else if (shows.Opening == null)
            body.Children.Add(Wrapped(l.NoDeckYet, Ui.Secondary));

        // Open deck… and the recent decks; not while a show runs (one deck at a time).
        if (shows.Session == null)
            body.Children.Add(OpenRow(shows, l));

        return Ui.Card(body, background: Ui.Raised);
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

        var buttons = new HorizontalStackLayout { Spacing = 8, Margin = new Thickness(0, 6, 0, 0) };
        if (shows.Session is { } session)
        {
            var (position, count) = session.Controller.Progress;
            info.Children.Add(Ui.Caption(l.ShowingFormat(position, count), Ui.Green));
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
    /// The Slide show section of the tab's settings: which display the slides go on; then the phones' section: the notes
    /// on paired phones (on), decks from paired phones (off), and deleting the decks phones uploaded.
    /// </summary>
    public static IEnumerable<TableSection> Settings(PresenterShowService shows, SlideShowCardLocalized l)
    {
        var section = Section(l.SlideShow, l.SettingsFooter);
        var displays = shows.Displays;
        var choices = displays.Select(d => (d.Id, d.Name)).Prepend(("", l.Automatic)).ToList();
        var chosen = displays.Any(d => d.Id == shows.DisplayId) ? shows.DisplayId : "";
        section.Cells.Add(ChoiceCell(l.SlidesOn, "display", Ui.Blue, choices, chosen, id => shows.DisplayId = id));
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
