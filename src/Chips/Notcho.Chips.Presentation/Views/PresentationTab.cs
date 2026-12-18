using Notcho.Chips;
using Notcho.Services;
using static Notcho.Chips.SettingsKit;
using TableSection = Shiny.Maui.Controls.Sections.TableSection;
using TableView = Shiny.Maui.Controls.TableView;

namespace Notcho.Views;

/// <summary>
/// The Presentation tab: presentation mode's switch and what this run did, over its modes (see
/// <see cref="PresentModesSection"/>) and what the one picked does when it starts and puts back when it stops: a row (or
/// a section) from every chip with a step. It's also started and stopped from the Deck
/// tab's Present button, the Teleprompter's and Keep Awake's, and the deck's Presentation mode key. Over the rows, the
/// slide show's and the audience view's cards where the head can show slides, and live captions' card where it can show
/// captions (<see cref="CaptionsCard"/>).
/// </summary>
/// <remarks>Built again whole whenever presentation mode or a step's rows change, as a Settings page is.</remarks>
sealed class PresentationTab : Grid
{
    /// <summary>
    /// How tall the rows are until the panel is dragged taller, scrolling past it. Set rather than measured: a table built
    /// again in place of one on screen measures as nothing on the AppKit head (its scroller has no size yet), and the rows
    /// vanished. There are always more rows than fit. Shorter under the slide show and audience cards, so the whole tab
    /// fits the panel on a smaller display rather than running off its bottom.
    /// </summary>
    const double RowsHeight = 420;
    const double RowsHeightUnderCards = 260;

    /// <summary>The most the rows grow by when they can't be measured yet: past it they scroll.</summary>
    const double MostExtra = 900;

    public PresentationTab(PresentationService presentation, PresenterShowService shows, IDispatcher dispatcher, Action rebuild, PresentationTabLocalized l, SlideShowCardLocalized cardStrings,
        AudienceService audience, PollEntry polls, PollLibrary library, Action editPolls, AudienceCardLocalized audienceStrings,
        CaptionsService captions, DesktopSettings settings, Action openSettings, CaptionsCardLocalized captionStrings, InviteScreens? invite = null)
    {
        this.RowSpacing = 10;
        this.RowDefinitions = [new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Star)];

        var on = presentation.IsOn;
        // The mode's name too, once there's more than one to start.
        var named = presentation.Modes.Count > 1;
        var title = Ui.Label(on
            ? named ? l.PresentPresentingFormat(presentation.ModeName) : l.PresentPresenting
            : named ? l.PresentModeSwitchFormat(presentation.ModeName) : l.PresentModeSwitch, 15, bold: true);
        var summary = Ui.Caption(presentation.Summary);
        // Two lines at most, ending in an ellipsis when every step doesn't fit: word wrapped and cut at two lines, the list
        // stopped mid-sentence ("opens the slide keys and") as if that were all it did.
        summary.LineBreakMode = LineBreakMode.TailTruncation;
        summary.MaxLines = 2;
        var toggle = Ui.Chip(on ? l.PresentPresenting : l.PresentModeSwitch, presentation.Toggle, selected: on, tint: Ui.Orange,
            symbol: on ? "stop.fill" : "play.rectangle.fill", id: "PresentationToggle");
        toggle.VerticalOptions = LayoutOptions.Center;
        this.Children.Add(new Grid
        {
            ColumnSpacing = 12,
            ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
            Children =
            {
                new VerticalStackLayout { Spacing = 2, VerticalOptions = LayoutOptions.Center, Children = { title, summary } }.At(column: 0),
                toggle.At(column: 1)
            }
        }.At(row: 0));

        // What this run did and couldn't do, while it's on.
        var report = new VerticalStackLayout { Spacing = 4 };
        if (on && presentation.Done.Count > 0)
            report.Children.Add(Line($"{l.PresentDone}: {String.Join(" · ", presentation.Done)}", Ui.Secondary));
        foreach (var problem in on ? presentation.Problems : [])
            report.Children.Add(Line($"{l.PresentCouldnt}: {problem}", Ui.Orange));
        if (report.Children.Count > 0)
            this.Children.Add(report.At(row: 1));

        // The slide show, and the audience view that follows it on people's phones: only where the head can show one.
        // Live captions under them, wherever the head can show those.
        var cards = new VerticalStackLayout { Spacing = 10 };
        if (shows.CanPresent)
        {
            cards.Children.Add(SlideShowCard.Build(shows, cardStrings));
            cards.Children.Add(AudienceCard.Build(audience, polls, library, editPolls, audienceStrings, invite));
        }
        if (captions.IsSupported)
            cards.Children.Add(CaptionsCard.Build(captions, settings, rebuild, openSettings, captionStrings));
        if (cards.Children.Count > 0)
            this.Children.Add(cards.At(row: 2));

        var table = new TableView
        {
            BackgroundColor = Colors.Transparent,
            CellBackgroundColor = Ui.Raised,
            CellSelectedColor = Ui.Separator,
            CellTitleColor = Ui.Text,
            CellDescriptionColor = Ui.Secondary,
            CellValueTextColor = Ui.Secondary,
            CellHintTextColor = Ui.Secondary,
            CellAccentColor = Ui.Blue,
            CellIconSize = 18,
            HeaderBackgroundColor = Colors.Transparent,
            FooterBackgroundColor = Colors.Transparent,
            HeaderTextColor = Ui.Secondary,
            HeaderFontSize = 12,
            FooterTextColor = Ui.Tertiary,
            FooterFontSize = 11,
            SeparatorColor = Ui.Separator,
            SectionSeparatorHeight = 14,
            SectionSeparatorColor = Colors.Transparent
        };
        var rowsHeight = cards.Children.Count > 0 ? RowsHeightUnderCards : RowsHeight;
        table.HeightRequest = rowsHeight;
        // Dragging the panel's handle shows more of the rows, up to all of them, as the list tabs do.
        GrowingList.Attach(this, () => RowsExtra(table, rowsHeight), extra =>
        {
            table.HeightRequest = rowsHeight + extra;
            return extra;
        });
        var sections = table.Root.Sections;
        sections.Add(PresentModesSection.Build(presentation, l, rebuild));
        var whenItStarts = Section(l.PresentWhenItStarts, on ? l.PresentNextTime : null);
        sections.Add(whenItStarts);
        var steps = new PresentationSettings(presentation.Running ?? presentation.Selected, on, whenItStarts, sections, rebuild, dispatcher);
        foreach (var step in presentation.Steps.OrderBy(s => s.SettingsOrder))
            step.BuildSettings(steps);

        // The AppKit head measures the rows before they're realised, as nothing, and the scroller's content kept the
        // table's own height: everything past the first screen couldn't be scrolled to. Measured again once the rows
        // are in, as Settings does.
        table.ModelChanged += (_, _) => dispatcher.Dispatch(() =>
        {
            if (table.Content is ScrollView scroller)
            {
                ((IView)scroller).InvalidateMeasure();
                if (scroller.Content is IView content)
                    content.InvalidateMeasure();
            }
            ((IView)table).InvalidateMeasure();
            ((IView)this).InvalidateMeasure();
        });
        this.Children.Add(table.At(row: 3));
    }

    /// <summary>How much of the rows doesn't show at their own height; a guess until they've been laid out.</summary>
    static double RowsExtra(TableView table, double rowsHeight)
    {
        var content = table.Content is ScrollView { Content: View rows } ? rows : null;
        var width = table.Width > 0 ? table.Width : Ui.ContentWidth;
        var full = content?.Measure(width, Double.PositiveInfinity).Height ?? 0;
        return full > 0 ? Math.Ceiling(full - rowsHeight) : MostExtra;
    }

    static Label Line(string text, Color color)
    {
        var label = Ui.Label(text, 12, color: color);
        label.MaxLines = 3;
        label.LineBreakMode = LineBreakMode.WordWrap;
        return label;
    }
}
