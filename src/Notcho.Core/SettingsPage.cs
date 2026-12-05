using Notcho.Chips.Weather; // SPIKE: host reaching into a chip
using Shiny;
using Notcho.Platform;
using Notcho.Services;
using Notcho.Services.Deck;
using Notcho.Views;
using ButtonCell = Shiny.Maui.Controls.Cells.ButtonCell;
using CommandCell = Shiny.Maui.Controls.Cells.CommandCell;
using CellBase = Shiny.Maui.Controls.Cells.CellBase;
using CustomCell = Shiny.Maui.Controls.Cells.CustomCell;
using EntryCell = Shiny.Maui.Controls.Cells.EntryCell;
using LabelCell = Shiny.Maui.Controls.Cells.LabelCell;
using RadioCell = Shiny.Maui.Controls.Cells.RadioCell;
using SwitchCell = Shiny.Maui.Controls.Cells.SwitchCell;
using TableSection = Shiny.Maui.Controls.Sections.TableSection;
using Slider = Shiny.Maui.Controls.Slider;
using TableView = Shiny.Maui.Controls.TableView;

namespace Notcho;

/// <summary>
/// The one ordinary window: things that need typing (the teleprompter script) or a decision you make once.
/// The notch window can never take keyboard focus, so text entry lives here.
/// </summary>
/// <remarks>
/// A grouped <see cref="TableView"/>, one section per area, styled with the notch's own dark palette.
/// Only cells that edit in place: the picker and number cells open a dialog, and dialogs don't paint on
/// the AppKit head.
/// </remarks>
[Transient]
public sealed partial class SettingsPage : ContentPage
{
    // Kept across rebuilds of the page (see Rebuild): the AppKit head never realises rows added to a page
    // that is already on screen, so a changed list is a fresh page, and the search must survive that.
    static string searchText = "";
    static IReadOnlyList<WeatherPlace> searchResults = [];
    /// <summary>The category showing; kept across rebuilds, so a change in it doesn't jump to another.</summary>
    static SettingsCategory category = SettingsCategory.General;
    /// <summary>What the RSS box last typed, and why it couldn't be added; null when it was.</summary>
    static string rssText = "";
    static string? rssError;
    /// <summary>What the last backup or restore did, said under the Backup section's buttons.</summary>
    static string? backupStatus;
    /// <summary>Where the page being replaced was scrolled to, for the fresh one to carry on from; null once used.</summary>
    static double? keptScroll;

    /// <summary>Saves a script edit still waiting on its debounce.</summary>
    Action? flushScript;

    readonly UpdateService updates;
    readonly Notches notches;
    /// <summary>The page's strings, in the language Notcho shows.</summary>
    readonly SettingsPageLocalized l;
    /// <summary>This head can receive mirrored screens: only then is there an AirPlay category.</summary>
    readonly bool airPlayAvailable;
    /// <summary>The platform has a plate (not Linux): Settings ▸ Plate is offered.</summary>
    readonly bool plateAvailable;
    /// <summary>The platform can dictate into other apps (not Linux): Settings ▸ Dictation is offered.</summary>
    readonly bool dictationAvailable;
    /// <summary>The platform can capture the screen, so the plate's screen recording tile is offered.</summary>
    readonly bool captureAvailable;
    readonly SpeechToText speech;
    /// <summary>The release the Update section was built for, so only a different one rebuilds the page.</summary>
    readonly string? shownUpdate;
    /// <summary>The page's table, under the header: what Rebuild reads the scroll position from.</summary>
    readonly TableView table;

    public SettingsPage(AppSettings settings, CalendarService calendar, WeatherService weather, Notcho.Chips.Weather.WeatherSettings weatherSettings, SportsService sports, NewsService news, RssService rss, SocialService social, CodeService code, StocksService stocks, ContactsService contacts, Secrets secrets, Notches notch, IPlatformShell shell, IAppStartupInstaller startup, UpdateService updates, TeleprompterService prompter, CalculatorService calculator, IFileDialogs dialogs, DesktopWidgets widgets, DeckService deck, DeckRemote remote, IDeckLauncher launcher, TimeProvider time, PresentationService presentation, SpeechToText speech, AirPlayService receiver, PostService post, NotchoPlate plate, VoiceTypingService dictation, DropService drop, Chips.SettingsBackup backup, Notcho.SettingsPageLocalized l)
    {
        this.l = l;
        this.airPlayAvailable = receiver.IsAvailable;
        this.plateAvailable = plate.IsSupported;
        this.dictationAvailable = dictation.IsSupported;
        this.captureAvailable = notch.AvailableTabs.Any(t => t.Tab == NotchTab.Capture);
        this.updates = updates;
        this.speech = speech;
        this.notches = notch;
        this.shownUpdate = updates.Available?.Version;
        this.Title = "Notcho";
        this.BackgroundColor = Ui.Surface;

        var table = this.table = new TableView
        {
            BackgroundColor = Ui.Surface,
            CellBackgroundColor = Ui.Raised,
            CellSelectedColor = Ui.Separator,
            CellTitleColor = Ui.Text,
            CellDescriptionColor = Ui.Secondary,
            CellValueTextColor = Ui.Secondary,
            CellHintTextColor = Ui.Secondary,
            CellAccentColor = Ui.Blue,
            CellIconSize = 18,
            HeaderBackgroundColor = Ui.Surface,
            FooterBackgroundColor = Ui.Surface,
            HeaderTextColor = Ui.Secondary,
            HeaderFontSize = 12,
            FooterTextColor = Ui.Tertiary,
            FooterFontSize = 11,
            SeparatorColor = Ui.Separator,
            SectionSeparatorHeight = 18,
            SectionSeparatorColor = Ui.Surface
        };

        // The inset goes inside the scroller, not around it: the rows scroll right to the window's edges
        // (and under its title bar), and the scroll bar runs down the window's own edge. The table has no
        // inset of its own, so it goes on the stack of rows it scrolls.
        if (table.Content is ScrollView { Content: Layout rows } scroll)
        {
            rows.Padding = new Thickness(16, 0, 16, 16);
            // At least as tall as the scroller: AppKit pins content shorter than its scroller to the bottom,
            // which left a short category (Code, About) halfway down the window under an empty gap.
            scroll.SizeChanged += (_, _) => rows.MinimumHeightRequest = scroll.Height;
        }

        // Only the chosen category's sections: the whole lot made one very long page.
        var sections = table.Root.Sections;
        switch (category)
        {
            case SettingsCategory.General:
                // A pending update comes first.
                if (this.UpdateSection(updates) is { } update)
                    sections.Add(update);
                sections.Add(this.GeneralSection(startup, shell));
                sections.Add(this.LanguageSection(settings));
                if (calendar.IsSupported || contacts.IsSupported)
                    sections.Add(this.PermissionsSection(calendar, contacts));
                sections.Add(this.BackupSection(backup, dialogs, time));
                break;
            case SettingsCategory.Notch:
                // Only with a choice to make: a second display connected.
                if (this.DisplaysSection(settings, notch) is { } displays)
                    sections.Add(displays);
                // Only where there's a display to move it on: one without a camera notch.
                if (this.PositionSection(settings, notch) is { } position)
                    sections.Add(position);
                sections.Add(this.NotchSection(settings));
                sections.Add(this.FillSection(settings, closed: true));
                sections.Add(this.FillSection(settings, closed: false));
                sections.Add(this.StandInSection(settings));
                sections.Add(this.PeekSection(settings, notch.AvailableTabs.Any(t => t.Tab == NotchTab.Capture)));
                break;
            case SettingsCategory.Tabs:
                sections.Add(this.TabsSection(settings, notch.AvailableTabs, widgets.IsSupported));
                break;
            case SettingsCategory.Dictation when dictation.IsSupported:
                this.AddDictationSections(sections, settings, dictation, speech);
                break;
            case SettingsCategory.Plate when plate.IsSupported:
                this.AddPlateSections(sections, settings, plate, notch);
                break;
            case SettingsCategory.Teleprompter:
                sections.Add(this.TeleprompterSection(settings, prompter));
                break;
            case SettingsCategory.Calculator:
                sections.Add(this.CalculatorSection(settings, calculator));
                break;
            case SettingsCategory.KeepAwake:
                sections.Add(this.KeepAwakeSection(settings));
                break;
            case SettingsCategory.Weather:
                // Nothing to ask for where the platform can't locate: the places are the whole story.
                if (!weather.IsLocationUnavailable)
                    sections.Add(this.WeatherSection(weatherSettings, weather));
                sections.Add(this.TemperatureSection(weatherSettings, weather));
                sections.Add(this.PlacesSection(weatherSettings, weather));
                break;
            case SettingsCategory.Sports:
                // Teams first, so the team box is near the top of the window (see TeamsSection).
                sections.Add(this.TeamsSection(sports));
                sections.Add(this.LeaguesSection(sports));
                break;
            case SettingsCategory.News:
                sections.Add(this.NewsNetworksSection(settings, news));
                sections.Add(this.NewsCategoriesSection(settings, news));
                sections.Add(this.RssSection(rss));
                break;
            case SettingsCategory.Social:
                sections.Add(this.SocialAccountsSection(social));
                sections.Add(this.XTokenSection(social, secrets));
                break;
            case SettingsCategory.Code:
                sections.Add(this.CodeAccountsSection(code));
                sections.Add(this.CodeTokensSection(code));
                break;
            case SettingsCategory.Stocks:
                sections.Add(this.StocksSection(stocks));
                break;
            case SettingsCategory.Deck:
                this.AddDeckSections(sections, deck, remote, settings, dialogs, launcher, presentation);
                break;
            case SettingsCategory.Translation:
                sections.Add(this.TranslationSection(secrets));
                break;
            case SettingsCategory.Post:
                // The form first, so it's in view however long the list, and after clicking Edit.
                sections.Add(this.PostPersonSection(post));
                sections.Add(this.PostPeopleSection(post));
                break;
            case SettingsCategory.Speech:
                this.AddSpeechSections(sections, speech, settings);
                break;
            case SettingsCategory.Presentation:
                this.AddPresentationSections(sections, presentation, settings, deck, remote);
                break;
            case SettingsCategory.Drop when drop.IsSupported:
                sections.Add(this.DropSection(settings, drop, dialogs));
                sections.Add(this.DropTrustedSection(drop));
                break;
            case SettingsCategory.AirPlay:
                sections.Add(this.AirPlaySection(settings, receiver));
                sections.Add(this.AirPlayRecordingSection(settings));
                break;
            default:
                sections.Add(this.AboutSection(shell, updates));
                break;
        }

        // The header stays put; the table under it is the page's one scroller.
        var header = this.Header(updates.Available != null);
        this.Content = new Grid
        {
            RowDefinitions = [new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Star)],
            Children =
            {
                header,
                table.At(row: 1)
            }
        };
        // The table renders its rows on the dispatcher, after the page has loaded (the window is made
        // hidden at startup). The AppKit head sizes the scroller from the first layout and doesn't grow it
        // when the rows arrive, so everything past the first few sections was cut off. Measuring again
        // once they're in, table and page both, fixes the scroll height. The header too: measured while the
        // window was still being laid out, its text wrapped as if the window were narrow, and the header kept
        // that height, leaving a gap above the table.
        table.ModelChanged += (_, _) => this.Dispatcher.Dispatch(() =>
        {
            ((IView)header).InvalidateMeasure();
            ((IView)table).InvalidateMeasure();
            ((IView)this).InvalidateMeasure();
            // A page built again (see Rebuild) stays where the old one was, once its rows are in.
            if (keptScroll is { } y && table.Content is ScrollView scroller)
            {
                keptScroll = null;
                this.Dispatcher.Dispatch(() => _ = scroller.ScrollToAsync(0, y, false));
            }
        });
    }

    // ---------------------------------------------------------------------------------------------
    // Sections
    // ---------------------------------------------------------------------------------------------

    /// <summary>
    /// A switch for each connected display, with more than one: the notch can be on any of them, and on
    /// more than one at once. Null with only one display. The last one on can't be turned off.
    /// </summary>
    TableSection? DisplaysSection(AppSettings settings, Notches notches)
    {
        var displays = notches.Displays;
        if (displays.Count < 2)
            return null;

        var section = Section(this.l.DisplaysTitle, this.l.DisplaysFooter);
        foreach (var display in displays)
        {
            var on = Notches.Chosen(displays, settings.NotchDisplays).Any(d => d.Id == display.Id);
            var cell = NewSwitchCell(display.Name, Ui.SymbolSource(display.HasHardwareNotch ? "laptopcomputer" : "display", 16, Ui.Blue), on);
            if (display.IsPrimary)
                cell.Description = this.l.MainDisplay;
            cell.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName != SwitchCell.OnProperty.PropertyName)
                    return;

                var current = notches.Displays;
                var chosen = Notches.Chosen(current, settings.NotchDisplays).Select(d => d.Id).Where(id => id != display.Id).ToList();
                if (cell.On)
                {
                    chosen.Add(display.Id);
                }
                else if (chosen.Count == 0)
                {
                    // After the click: set now, AppKit finishes the click after and leaves it drawn off.
                    cell.Dispatcher.Dispatch(() => cell.On = true);
                    return;
                }

                // Picked displays that aren't plugged in now stay picked, for when they are again.
                var unplugged = settings.NotchDisplays.Where(id => current.All(d => d.Id != id));
                settings.NotchDisplays = unplugged.Concat(chosen).ToList();
            };
            section.Cells.Add(cell);
        }
        return section;
    }

    /// <summary>
    /// Lock or unlock where the notch sits, and put it back in the middle. Null when every display has a
    /// camera notch, which the notch always stays around.
    /// </summary>
    TableSection? PositionSection(AppSettings settings, Notches notches)
    {
        var displays = notches.Displays;
        if (displays.Count > 0 && displays.All(d => d.HasHardwareNotch))
            return null;

        var section = Section(this.l.PositionTitle, this.l.PositionFooter);
        section.Cells.Add(Switch(this.l.LockPosition, "lock.fill", Ui.Orange, settings.NotchPositionLocked, locked => settings.NotchPositionLocked = locked));
        section.Cells.Add(new CommandCell
        {
            Title = this.l.MoveBackToMiddle,
            IconSource = Ui.SymbolSource("arrow.left.and.right", 16, Ui.Blue),
            Command = new Command(() => settings.NotchPositions = [])
        });
        return section;
    }

    TableSection NotchSection(AppSettings settings)
    {
        var section = Section(this.l.Notch, this.l.NotchFooter);

        var sliders = new List<Slider>();
        // All three sliders are always there, the ones the lock doesn't want hidden (see Optional).
        var both = SliderCell(this.l.WidthEachSide, "arrow.left.and.right.square", Ui.Teal, settings.NotchLeftWidth, AppSettings.MaxNotchWingWidth, sliders, v =>
        {
            settings.NotchLeftWidth = v;
            settings.NotchRightWidth = v;
        });
        var left = SliderCell(this.l.LeftOfCamera, "arrow.left.square", Ui.Teal, settings.NotchLeftWidth, AppSettings.MaxNotchWingWidth, sliders, v => settings.NotchLeftWidth = v);
        var right = SliderCell(this.l.RightOfCamera, "arrow.right.square", Ui.Teal, settings.NotchRightWidth, AppSettings.MaxNotchWingWidth, sliders, v => settings.NotchRightWidth = v);
        var (bothSlider, leftSlider, rightSlider) = (sliders[0], sliders[1], sliders[2]);
        var showBoth = Optional(both, settings.NotchWidthsLocked);
        var showLeft = Optional(left, !settings.NotchWidthsLocked);
        var showRight = Optional(right, !settings.NotchWidthsLocked);

        section.Cells.Add(Switch(this.l.SameWidthBothSides, "arrow.left.and.right", Ui.Blue, settings.NotchWidthsLocked, locked =>
        {
            // Locking evens the sides at the left's width; unlocking starts both from where they are.
            if (locked)
                settings.NotchRightWidth = settings.NotchLeftWidth;
            settings.NotchWidthsLocked = locked;
            bothSlider.Value = settings.NotchLeftWidth;
            leftSlider.Value = settings.NotchLeftWidth;
            rightSlider.Value = settings.NotchRightWidth;
            showBoth(locked);
            showLeft(!locked);
            showRight(!locked);
        }));
        section.Cells.Add(both);
        section.Cells.Add(left);
        section.Cells.Add(right);

        var heights = new List<Slider>();
        section.Cells.Add(SliderCell(this.l.ExtraHeight, "arrow.up.and.down.square", Ui.Indigo, settings.NotchExtraHeight, AppSettings.MaxNotchExtraHeight, heights, v => settings.NotchExtraHeight = v));

        section.Cells.Add(Button(this.l.ResetSize, () =>
        {
            foreach (var slider in sliders)
                slider.Value = AppSettings.DefaultNotchWingWidth;
            foreach (var slider in heights)
                slider.Value = 0;
        }));

        // Clicking opens it at once; only hovering waits.
        var hover = StepperCell(this.l.HoverToOpen, "timer", Ui.Orange, settings.HoverOpenDelay, 0, AppSettings.MaxHoverOpenDelay, 50, "ms", v => settings.HoverOpenDelay = v);
        var showHover = Optional(hover, !settings.ClickToOpen);
        section.Cells.Add(Switch(this.l.ClickToOpen, "cursorarrow.click", Ui.Blue, settings.ClickToOpen, v =>
        {
            settings.ClickToOpen = v;
            showHover(!v);
        }));
        section.Cells.Add(hover);
        // Buttons on the closed notch only work when hovering doesn't open it first.
        if (settings.ClickToOpen)
        {
            foreach (var info in PeekMusicButtonInfo.All)
            {
                var name = info.Button.ToString();
                section.Cells.Add(Switch(this.l.ClosedNotchButtonFormat(info.Name), info.Symbol, Ui.Red, settings.PeekMusicButtons.Contains(name), on =>
                {
                    var buttons = settings.PeekMusicButtons.Where(b => b != name).ToList();
                    if (on)
                        buttons.Add(name);
                    settings.PeekMusicButtons = buttons;
                }));
            }
        }
        section.Cells.Add(Switch(this.l.ShowNewSong, "music.note", Ui.Red, settings.ShowTrackChanges, v => settings.ShowTrackChanges = v));
        section.Cells.Add(Switch(this.l.ShowVolumeChanges, "speaker.wave.2.fill", Ui.Pink, settings.ShowVolumeHud, v => settings.ShowVolumeHud = v));
        section.Cells.Add(Switch(this.l.ShowBrightnessChanges, "sun.max.fill", Ui.Yellow, settings.ShowBrightnessHud, v => settings.ShowBrightnessHud = v));
        section.Cells.Add(Switch(this.l.VolumeSlider, "speaker.wave.2.fill", Ui.Teal, settings.ShowVolumeSlider, v => settings.ShowVolumeSlider = v));
        section.Cells.Add(Switch(this.l.BrightnessSlider, "sun.max.fill", Ui.Orange, settings.ShowBrightnessSlider, v => settings.ShowBrightnessSlider = v));
        return section;
    }

    /// <summary>
    /// What the closed notch, or the open panel, is painted with: black (the closed notch's default), one colour,
    /// a gradient from top to bottom, or frosted glass (the open panel's default). Picking another kind shows its colour rows, in place; a
    /// colour changes in place too, and the notch repaints as it's picked.
    /// </summary>
    TableSection FillSection(AppSettings settings, bool closed)
        => this.FillSection(
            closed ? this.l.ClosedColourTitle : this.l.OpenColourTitle,
            closed ? this.l.ClosedColourFooter : this.l.OpenColourFooter,
            () => closed ? settings.ClosedNotchFill : settings.OpenNotchFill,
            fill =>
            {
                if (closed)
                    settings.ClosedNotchFill = fill;
                else
                    settings.OpenNotchFill = fill;
            });

    /// <summary>A fill's section (see the one above), for any surface: the notch closed or open, or the plate.</summary>
    TableSection FillSection(string title, string footer, Func<NotchFill> current, Action<NotchFill> save)
    {
        NotchFill Current() => current();
        void Save(NotchFill fill) => save(fill);

        // Frosted glass is only offered where the head really blurs behind the window: elsewhere it would be
        // a see-through tint, which reads badly over a busy desktop.
        var canFrost = Ui.Platform.CanFrost;
        var glass = canFrost ? " " + this.l.FrostedGlassFooter : "";
        var section = Section(title, footer + glass);
        var fill = Current();
        // Glass saved where it isn't offered (settings brought over from a Mac) becomes its tint, as a colour.
        if (fill.IsGlass && !canFrost)
            Save(fill = fill.From == Colors.Black ? NotchFill.Black : new NotchFill(NotchFillKind.Color, fill.From, fill.From));
        var (fromCell, showFromColor) = this.ColorCell(this.l.FillColour, fill.From, c => Save(Current() with { From = c }));
        var (toCell, showToColor) = this.ColorCell(this.l.FillBottom, fill.To, c => Save(Current() with { To = c }));
        var showFrom = Optional(fromCell, fill.Kind != NotchFillKind.Black);
        var showTo = Optional(toCell, fill.Kind == NotchFillKind.Gradient);
        void ShowRows(NotchFill shown)
        {
            fromCell.Title = shown.Kind switch { NotchFillKind.Gradient => this.l.FillTop, NotchFillKind.Glass => this.l.FillTint, _ => this.l.FillColour };
            showFromColor(shown.From);
            showToColor(shown.To);
            showFrom(shown.Kind != NotchFillKind.Black);
            showTo(shown.Kind == NotchFillKind.Gradient);
        }
        ShowRows(fill);

        section.Cells.Add(ChoiceCell(this.l.FillStyle, "paintbrush.fill", Ui.Pink,
            [(NotchFillKind.Black, this.l.FillBlack), (NotchFillKind.Color, this.l.FillColour), (NotchFillKind.Gradient, this.l.FillGradient), .. (canFrost ? [(NotchFillKind.Glass, this.l.FillFrostedGlass)] : Array.Empty<(NotchFillKind, string)>())],
            fill.Kind,
            kind =>
            {
                var now = Current();
                if (kind == now.Kind)
                    return;
                var switched = Switched(now, kind);
                Save(switched);
                ShowRows(switched);
            }));
        section.Cells.Add(fromCell);
        section.Cells.Add(toCell);
        return section;
    }

    static readonly Color FirstColor = NotchFill.Swatches.First(s => s.Name == "Turquoise").Color;

    /// <summary>
    /// A fill changed to another kind, keeping what colours it can. From black it starts on a colour, and a
    /// new gradient starts from black at the top, so it blends into the camera's cut-out.
    /// </summary>
    static NotchFill Switched(NotchFill from, NotchFillKind kind) => (from.Kind, kind) switch
    {
        (_, NotchFillKind.Black) => NotchFill.Black,
        // Glass starts as a dark tint, the closest to the black notch it replaces; from a colour it keeps it.
        (NotchFillKind.Black, NotchFillKind.Glass) => new NotchFill(kind, Colors.Black, Colors.Black),
        (_, NotchFillKind.Glass) => new NotchFill(kind, from.Kind == NotchFillKind.Gradient ? from.To : from.From, from.To),
        (NotchFillKind.Glass, NotchFillKind.Color) when from.From == Colors.Black => new NotchFill(kind, FirstColor, FirstColor),
        (NotchFillKind.Glass, NotchFillKind.Color) => new NotchFill(kind, from.From, from.From),
        (NotchFillKind.Black, NotchFillKind.Color) => new NotchFill(kind, FirstColor, FirstColor),
        (NotchFillKind.Black, NotchFillKind.Gradient) => new NotchFill(kind, Colors.Black, FirstColor),
        // A gradient that starts from black keeps its other colour.
        (NotchFillKind.Gradient, NotchFillKind.Color) => new NotchFill(kind, from.From == Colors.Black ? from.To : from.From, from.To),
        _ => new NotchFill(kind, Colors.Black, from.From)
    };

    /// <summary>
    /// The swatches, and the colour as hex for any other: typing a valid one picks it. The ring marks the
    /// swatch matching the colour, when one does. Also returns a way to show another colour without picking it.
    /// </summary>
    (CustomCell Cell, Action<Color> Show) ColorCell(string title, Color value, Action<Color> changed)
    {
        const double Size = 20;
        var swatches = new List<(Color Color, Border View)>();
        var hex = new Entry
        {
            Text = value.ToArgbHex(),
            WidthRequest = 84,
            FontSize = 12,
            TextColor = Ui.Text,
            VerticalOptions = LayoutOptions.Center
        };

        void Mark(Color picked) => swatches.ForEach(s => s.View.Stroke = Same(s.Color, picked) ? Ui.Text : Ui.Separator);
        void Pick(Color picked)
        {
            Mark(picked);
            changed(picked);
        }

        var grid = new Grid { ColumnSpacing = 6, RowSpacing = 6, VerticalOptions = LayoutOptions.Center };
        foreach (var (swatch, i) in NotchFill.Swatches.Select((s, i) => (s, i)))
        {
            var view = new Border
            {
                WidthRequest = Size,
                HeightRequest = Size,
                BackgroundColor = swatch.Color,
                StrokeThickness = 2,
                StrokeShape = new Microsoft.Maui.Controls.Shapes.Ellipse(),
                AutomationId = swatch.Name
            }.Pressable(() =>
            {
                hex.Text = swatch.Color.ToArgbHex();
                Pick(swatch.Color);
            });
            swatches.Add((swatch.Color, view));
            grid.Children.Add(view.At(row: i / 6, column: i % 6));
        }
        grid.ColumnDefinitions = [.. Enumerable.Range(0, 6).Select(_ => new ColumnDefinition(Size))];
        grid.RowDefinitions = [new RowDefinition(Size), new RowDefinition(Size)];
        Mark(value);

        hex.Completed += (_, _) =>
        {
            if (NotchFill.TryColor(hex.Text, out var typed))
                Pick(typed);
        };

        var cell = new CustomCell
        {
            Title = title,
            IconSource = Ui.SymbolSource("paintpalette.fill", 16, Ui.Orange),
            Description = this.l.HexColourHint,
            IsSelectable = false,
            CustomContent = new HorizontalStackLayout { Spacing = 12, HorizontalOptions = LayoutOptions.End, Children = { grid, hex } }
        };
        // As for switches (see NewSwitchCell): the row's own tap recognizer would take the swatches' clicks.
        cell.GestureRecognizers.Clear();
        return (cell, shown =>
        {
            hex.Text = shown.ToArgbHex();
            Mark(shown);
        });
    }

    /// <summary>
    /// One of a few choices, as a row of pills. Not RadioCells: a picked RadioCell also sets its value on the
    /// whole table, which unticks the radios of every other group - two radio sections on one page undo
    /// each other (and with the same values, picking one picked the other too).
    /// </summary>
    static CustomCell ChoiceCell<T>(string title, string symbol, Color tint, IReadOnlyList<(T Value, string Text)> choices, T value, Action<T> picked)
    {
        var pills = new List<(T Value, Border View, Label Text)>();
        void Mark(T chosen) => pills.ForEach(p =>
        {
            var on = EqualityComparer<T>.Default.Equals(p.Value, chosen);
            p.View.BackgroundColor = on ? Ui.Blue : Ui.Separator;
            p.Text.TextColor = on ? Ui.Text : Ui.Secondary;
        });

        var row = new HorizontalStackLayout { Spacing = 6, HorizontalOptions = LayoutOptions.End, VerticalOptions = LayoutOptions.Center };
        foreach (var (choice, text) in choices)
        {
            var label = new Label { Text = text, FontSize = 12, FontAttributes = FontAttributes.Bold, VerticalOptions = LayoutOptions.Center };
            var pill = new Border
            {
                Padding = new Thickness(10, 4),
                StrokeThickness = 0,
                StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 10 },
                Content = label,
                AutomationId = text
            };
            pill.GestureRecognizers.Add(new TapGestureRecognizer
            {
                Command = new Command(() =>
                {
                    Mark(choice);
                    picked(choice);
                })
            });
            pills.Add((choice, pill, label));
            row.Children.Add(pill);
        }
        Mark(value);

        var cell = new CustomCell
        {
            Title = title,
            IconSource = Ui.SymbolSource(symbol, 16, tint),
            IsSelectable = false,
            CustomContent = row
        };
        // As for switches (see NewSwitchCell): the row's own tap recognizer would take the pills' clicks.
        cell.GestureRecognizers.Clear();
        return cell;
    }

    static bool Same(Color a, Color b) => a.ToArgbHex() == b.ToArgbHex();

    /// <summary>
    /// The closed notch on a display without a camera notch. Its sliders show the change on the notch as
    /// they move, but only there: around a real camera they change nothing.
    /// </summary>
    TableSection StandInSection(AppSettings settings)
    {
        var section = Section(this.l.StandInTitle, this.l.StandInFooter);
        section.Cells.Add(SliderCell(this.l.Height, "arrow.up.and.down.square", Ui.Purple, settings.StandInCameraHeight, AppSettings.MaxStandInCameraHeight, [], v => settings.StandInCameraHeight = v, AppSettings.MinStandInCameraHeight));
        section.Cells.Add(SliderCell(this.l.NarrowestWidth, "arrow.left.and.right.square", Ui.Indigo, settings.StandInMinWidth, AppSettings.MaxStandInNotchWidth, [], v => settings.StandInMinWidth = v, AppSettings.MinStandInNotchWidth));
        return section;
    }

    /// <summary>
    /// A switch for everything the closed notch can show. Nothing needs the page rebuilt: the notch picks
    /// each change up as it's made.
    /// </summary>
    /// <param name="hasCapture">There's a Capture tab, so a screen recording can be shown.</param>
    TableSection PeekSection(AppSettings settings, bool hasCapture)
    {
        var section = Section(this.l.PeekTitle, this.l.PeekFooter);
        foreach (var info in PeekItemInfo.All.Where(i => hasCapture || i.Item != PeekItem.ScreenRecording))
        {
            var name = info.Item.ToString();
            var cell = Switch(info.Name, info.Symbol, info.Color, settings.PeekItems.Contains(name), on =>
            {
                var items = settings.PeekItems.Where(i => i != name).ToList();
                if (on)
                    items.Add(name);
                settings.PeekItems = items;
            });
            cell.Description = info.Item switch
            {
                PeekItem.Sports => this.l.PeekSportsNote,
                PeekItem.Builds => this.l.PeekBuildsNote,
                PeekItem.Inbox => this.l.PeekInboxNote,
                PeekItem.Stock => this.l.PeekStockNote,
                PeekItem.Battery => this.l.PeekBatteryNote,
                PeekItem.Share => this.l.PeekShareNote,
                _ => cell.Description
            };
            section.Cells.Add(cell);
        }

        var opensTheirTab = Switch(this.l.IconsOpenTabs, "cursorarrow.click", Ui.Blue, settings.PeekIconsOpenTheirTab, on => settings.PeekIconsOpenTheirTab = on);
        opensTheirTab.Description = this.l.IconsOpenTabsNote;
        section.Cells.Add(opensTheirTab);
        return section;
    }

    /// <summary>
    /// Every tab in one list: the strip's favourites first, in the order they show, then those in All tabs.
    /// Each row says where its tab goes (on the strip or in All tabs: a tab can't be turned off) and, where
    /// the platform has desktop widgets, has a switch to put it on the desktop as well.
    /// </summary>
    /// <remarks>
    /// There's always a row per tab, so a change of place or order never adds or takes away a row: each row
    /// is a slot, and a change shows the tabs in their new slots, in place. Building the page again for it
    /// flickered the whole window.
    /// </remarks>
    TableSection TabsSection(AppSettings settings, IReadOnlyList<NotchTabInfo> tabs, bool widgetsSupported)
    {
        var section = Section(this.l.Tabs, this.TabsFooter(widgetsSupported));
        var rows = new List<TabRow>();
        // Ahead of the slots, so it's never one of them.
        section.Cells.Add(Switch(this.l.StripAlongBottom, "dock.rectangle", Ui.Blue, settings.TabStripAtBottom, bottom => settings.TabStripAtBottom = bottom));

        void Show()
        {
            var strip = settings.StripTabs.Where(n => tabs.Any(t => t.Tab.ToString() == n)).ToList();
            var full = strip.Count >= AppSettings.MaxStripTabs;
            var placed = strip.Select((n, i) => (Tab: tabs.First(t => t.Tab.ToString() == n), Place: TabPlace.Strip, Index: i))
                .Concat(tabs.Where(t => !strip.Contains(t.Tab.ToString())).Select(t => (Tab: t, Place: TabPlace.All, Index: 0)))
                .ToList();
            foreach (var (row, at) in rows.Zip(placed))
                row.Show(at.Tab, at.Place, at.Index, strip.Count, full, settings.DesktopWidgets.Contains(at.Tab.Tab.ToString()));
            section.Title = this.l.TabsCountFormat(strip.Count, AppSettings.MaxStripTabs).ToUpper();
        }

        void Place(NotchTabInfo t, TabPlace place)
        {
            var name = t.Tab.ToString();
            var nowStrip = settings.StripTabs.Where(n => n != name).ToList();
            if (place == TabPlace.Strip)
                nowStrip.Add(name);
            settings.StripTabs = nowStrip;
            Show();
        }

        void Move(NotchTabInfo t, int by)
        {
            var order = settings.StripTabs.ToList();
            var at = order.IndexOf(t.Tab.ToString());
            var to = at + by;
            if (at < 0 || to < 0 || to >= order.Count)
                return;
            (order[at], order[to]) = (order[to], order[at]);
            settings.StripTabs = order;
            Show();
        }

        void Widget(NotchTabInfo t, bool on)
        {
            var name = t.Tab.ToString();
            var widgets = settings.DesktopWidgets.Where(w => w != name).ToList();
            if (on)
                widgets.Add(name);
            settings.DesktopWidgets = widgets;
        }

        foreach (var slot in Enumerable.Range(0, tabs.Count))
        {
            var row = new TabRow(this.l, slot, widgetsSupported, Place, Move, Widget);
            rows.Add(row);
            section.Cells.Add(row.Cell);
        }
        Show();
        return section;
    }

    string TabsFooter(bool widgetsSupported)
        => this.l.TabsFooter + (widgetsSupported ? " " + this.l.TabsWidgetFooter : "");

    /// <summary>
    /// One slot in the Tabs list: built once, with every control it can need, and shown with whichever tab is
    /// in that slot now. Only colours, text and visibility change, so the table never has a new row to realise.
    /// </summary>
    /// <remarks>
    /// AutomationIds name the slot ("TabRow3-Strip"), not the tab: a view's AutomationId can only be set once.
    /// </remarks>
    sealed class TabRow
    {
        readonly View up;
        readonly View down;
        readonly List<(TabPlace Place, Border Segment, Border Fill, Label Text)> segments = [];
        readonly Switch? widget;
        readonly SettingsPageLocalized l;
        NotchTabInfo? tab;
        bool showing;

        public CustomCell Cell { get; }

        public TabRow(SettingsPageLocalized l, int slot, bool widgetsSupported, Action<NotchTabInfo, TabPlace> place, Action<NotchTabInfo, int> move, Action<NotchTabInfo, bool> widget)
        {
            this.l = l;
            var tools = new HorizontalStackLayout { Spacing = 4, HorizontalOptions = LayoutOptions.End, VerticalOptions = LayoutOptions.Center };
            this.up = Ui.SymbolButton("chevron.up", () => this.Act(t => move(t, -1)), 12, Ui.Secondary, background: Ui.Separator);
            this.down = Ui.SymbolButton("chevron.down", () => this.Act(t => move(t, 1)), 12, Ui.Secondary, background: Ui.Separator);
            this.up.AutomationId = $"TabRow{slot}-Up";
            this.down.AutomationId = $"TabRow{slot}-Down";
            tools.Children.Add(this.up);
            tools.Children.Add(this.down);

            // One segmented control, as in the design: the choice made filled blue, the others
            // quiet. The fill is a Border inside the pressable one: hovering colours the outer, which would
            // otherwise put back the colour the segment had when it was made.
            var track = new HorizontalStackLayout { Spacing = 2, VerticalOptions = LayoutOptions.Center };
            foreach (var (choice, text) in new[] { (TabPlace.Strip, l.OnTheStrip), (TabPlace.All, NotchTabInfo.AllTabs.Name) })
            {
                var label = Ui.Label(text, 12, bold: true, color: Ui.Secondary).Centered();
                label.VerticalOptions = LayoutOptions.Center;
                var fill = new Border
                {
                    StrokeThickness = 0,
                    StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 6 },
                    BackgroundColor = Colors.Transparent,
                    HeightRequest = 26,
                    Padding = new Thickness(11, 0),
                    Content = label
                };
                var segment = new Border
                {
                    AutomationId = $"TabRow{slot}-{choice}",
                    StrokeThickness = 0,
                    StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 6 },
                    BackgroundColor = Colors.Transparent,
                    Content = fill
                }.Pressable(() => this.Act(t => place(t, choice)));
                this.segments.Add((choice, segment, fill, label));
                track.Children.Add(segment);
            }
            // Rounded by a clip rather than a Border round it: a Border here threw the table's layout off.
            track.BackgroundColor = Ui.Surface;
            track.Padding = new Thickness(2);
            track.SizeChanged += (_, _) => track.Clip = new Microsoft.Maui.Controls.Shapes.RoundRectangleGeometry(new CornerRadius(8), new Rect(0, 0, track.Width, track.Height));
            tools.Children.Add(track);

            // The desktop widget switch, in room kept on every row, so every row's controls line up.
            if (widgetsSupported)
            {
                this.widget = new Switch { AutomationId = $"TabRow{slot}-Widget", OnColor = Ui.Teal, HorizontalOptions = LayoutOptions.End, VerticalOptions = LayoutOptions.Center };
                this.widget.Toggled += (_, e) =>
                {
                    if (!this.showing)
                        this.Act(t => widget(t, e.Value));
                };
                tools.Children.Add(new ContentView { WidthRequest = WidgetSlotWidth, VerticalOptions = LayoutOptions.Center, Content = this.widget });
            }

            this.Cell = new CustomCell { AutomationId = $"TabRow{slot}", Description = "", IsSelectable = false, CustomContent = tools };
            // As for switches (see NewSwitchCell): the row's own tap recognizer would take the widget switch's clicks.
            this.Cell.GestureRecognizers.Clear();
        }

        void Act(Action<NotchTabInfo> action)
        {
            if (this.tab is { } t)
                action(t);
        }

        /// <param name="index">Where it is on the strip, when it's there.</param>
        /// <param name="stripCount">How many tabs are on the strip.</param>
        /// <param name="full">The strip has no room for another.</param>
        public void Show(NotchTabInfo tab, TabPlace place, int index, int stripCount, bool full, bool isWidget)
        {
            this.showing = true;
            this.tab = tab;
            this.Cell.Title = tab.Name;
            this.Cell.IconSource = Ui.SymbolSource(tab.Symbol, 16, Ui.Teal);

            this.up.IsVisible = place == TabPlace.Strip && index > 0;
            this.down.IsVisible = place == TabPlace.Strip && index < stripCount - 1;
            SemanticProperties.SetDescription(this.up, this.l.MoveTabLeftFormat(tab.Name));
            SemanticProperties.SetDescription(this.down, this.l.MoveTabRightFormat(tab.Name));

            foreach (var (choice, segment, fill, text) in this.segments)
            {
                var chosen = choice == place;
                SemanticProperties.SetDescription(segment, this.l.TabPlaceChoiceFormat(tab.Name, text.Text));
                fill.BackgroundColor = chosen ? Ui.Blue : Colors.Transparent;
                text.TextColor = chosen ? Ui.Text : Ui.Secondary;
                // The strip's full: nothing more goes on it until something comes off.
                var blocked = choice == TabPlace.Strip && place != TabPlace.Strip && full;
                segment.Opacity = blocked ? 0.35 : 1;
                segment.InputTransparent = blocked;
            }

            if (this.widget != null)
            {
                this.widget.IsVisible = TabFactory.CanBeWidget(tab.Tab);
                this.widget.IsToggled = isWidget;
                SemanticProperties.SetDescription(this.widget, this.l.TabOnDesktopFormat(tab.Name));
            }
            this.showing = false;
        }
    }

    /// <summary>The room at the end of each tab row for its desktop widget switch, kept on rows without one too.</summary>
    const double WidgetSlotWidth = 56;

    enum TabPlace
    {
        Strip,
        All
    }

    TableSection TeleprompterSection(AppSettings settings, TeleprompterService prompter)
    {
        var section = Section(TabName(NotchTab.Prompter), this.l.TeleprompterFooter);

        var script = new Editor
        {
            Text = settings.TeleprompterScript,
            HeightRequest = 200,
            FontSize = 14,
            TextColor = Ui.Text,
            BackgroundColor = Ui.Surface,
            AutoSize = EditorAutoSizeOption.Disabled
        };
        // Saved once typing pauses, not per keystroke: each save rebuilds an open teleprompter. Leaving the
        // editor saves straight away, so closing the window can't lose the last few keys.
        var scriptEdits = 0;
        var saved = settings.TeleprompterScript;
        void SaveScript()
        {
            if (script.Text is { } text && text != saved)
                settings.TeleprompterScript = saved = text;
        }
        this.flushScript = SaveScript;
        script.TextChanged += (_, _) =>
        {
            var edit = ++scriptEdits;
            this.Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(500), () =>
            {
                if (edit == scriptEdits)
                    SaveScript();
            });
        };
        script.Unfocused += (_, _) =>
        {
            scriptEdits++;
            SaveScript();
        };

        section.Cells.Add(new CustomCell { UseFullSize = true, IsSelectable = false, CustomContent = new ContentView { Padding = new Thickness(12, 10), Content = script } });
        section.Cells.Add(StepperCell(this.l.TextSize, "textformat.size", Ui.Orange, settings.TeleprompterFontSize, 12, 48, 2, "pt", v => settings.TeleprompterFontSize = v));
        section.Cells.Add(StepperCell(this.l.Speed, "speedometer", Ui.Green, settings.TeleprompterSpeed, 5, 200, 4, "pt/s", v => settings.TeleprompterSpeed = v));
        section.Cells.Add(StepperCell(this.l.Width, "arrow.left.and.right.square", Ui.Teal, settings.TeleprompterWidth, AppSettings.MinTeleprompterWidth, AppSettings.MaxTeleprompterWidth, 40, "pt", v => settings.TeleprompterWidth = v));
        section.Cells.Add(StepperCell(this.l.Height, "arrow.up.and.down.square", Ui.Indigo, settings.TeleprompterHeight, AppSettings.MinTeleprompterHeight, AppSettings.MaxTeleprompterHeight, 20, "pt", v => settings.TeleprompterHeight = v));
        // Only where there's a recognizer to follow with (Linux has no OS speech engine).
        if (prompter.CanListen)
            section.Cells.Add(Switch(this.l.FollowVoice, "mic.fill", Ui.Red, settings.TeleprompterFollowVoice, v => settings.TeleprompterFollowVoice = v));
        return section;
    }

    TableSection CalculatorSection(AppSettings settings, CalculatorService calculator)
    {
        var section = Section(TabName(NotchTab.Calculator), this.l.CalculatorFooter);
        section.Cells.Add(Switch(this.l.GroupThousands, "textformat.123", Ui.Orange, settings.CalculatorGroupDigits, v => settings.CalculatorGroupDigits = v));
        section.Cells.Add(Switch(this.l.ShowHistory, "clock.arrow.circlepath", Ui.Teal, settings.CalculatorShowTape, v => settings.CalculatorShowTape = v));
        section.Cells.Add(Switch(this.l.CopyOnEquals, "doc.on.doc", Ui.Blue, settings.CalculatorCopyOnEquals, v => settings.CalculatorCopyOnEquals = v));
        section.Cells.Add(Button(this.l.ClearHistory, calculator.ClearTape));
        return section;
    }

    TableSection TranslationSection(Secrets secrets)
    {
        var section = Section(TabName(NotchTab.Translation), this.l.TranslationFooter);
        this.AddTokenCells(section, "DeepL", this.l.DeepLKey, secrets.DeepLKey != null, key => secrets.DeepLKey = key);
        section.Cells.Add(Link(this.l.GetDeepLKey, this.l.GetDeepLKeyNote, "https://www.deepl.com/pro-api"));
        return section;
    }

    TableSection KeepAwakeSection(AppSettings settings)
    {
        var section = Section(TabName(NotchTab.Awake), this.l.KeepAwakeFooter);
        section.Cells.Add(Switch(this.l.KeepScreenOn, "display", Ui.Yellow, settings.AwakeKeepDisplayOn, v => settings.AwakeKeepDisplayOn = v));
        section.Cells.Add(Switch(this.l.AwakeOnLaunch, "power", Ui.Green, settings.AwakeOnLaunch, v => settings.AwakeOnLaunch = v));
        section.Cells.Add(Switch(this.l.AwakeCup, "cup.and.saucer.fill", Ui.Yellow, settings.AwakeShowInPeek, v => settings.AwakeShowInPeek = v));
        return section;
    }

    TableSection WeatherSection(Notcho.Chips.Weather.WeatherSettings settings, WeatherService weather)
    {
        // On Windows and Linux your location's name comes from OpenStreetMap, whose terms ask for this wherever
        // it's shown. The Mac names it with Apple's geocoder.
        var section = Section(TabName(NotchTab.Weather), OperatingSystem.IsMacOS() ? null : this.l.WeatherAttributionFormat(Shiny.Locations.NominatimOptions.Attribution));

        var allow = Button(this.l.AllowLocation, weather.RequestLocationAccess);
        var showAllow = Optional(allow, false);
        SwitchCell? here = null;
        // The location access note and button that go with the switch.
        void ShowAccess(bool on)
        {
            here!.Description = on && weather.IsLocationDenied ? this.l.LocationOff : "";
            showAllow(on && !weather.IsLocationDenied && !weather.IsLocationAuthorized);
        }
        here = Switch(this.l.WeatherHere, "location.fill", Ui.Blue, settings.WeatherUseCurrentLocation, v =>
        {
            settings.WeatherUseCurrentLocation = v;
            if (v)
                weather.RequestLocationAccess();
            _ = weather.RefreshAsync(force: true);
            ShowAccess(v);
        });
        ShowAccess(settings.WeatherUseCurrentLocation);
        section.Cells.Add(here);
        section.Cells.Add(allow);
        return section;
    }

    TableSection TemperatureSection(Notcho.Chips.Weather.WeatherSettings settings, WeatherService weather)
    {
        var section = Section(this.l.TemperatureTitle, this.l.TemperatureFooter);
        foreach (var (key, text) in new[] { ("auto", this.l.TemperatureAuto), ("c", this.l.Celsius), ("f", this.l.Fahrenheit) })
            section.Cells.Add(new RadioCell { Title = text, Value = key });

        RadioCell.SetSelectedValue(section, settings.TemperatureUnit);
        section.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == RadioCell.SelectedValueProperty.PropertyName && RadioCell.GetSelectedValue(section) is string key && key != settings.TemperatureUnit)
                weather.SetUnit(key);
        };
        return section;
    }

    TableSection PlacesSection(Notcho.Chips.Weather.WeatherSettings settings, WeatherService weather)
    {
        var places = settings.WeatherPlaces;
        var section = Section(this.l.PlacesTitle, places.Count == 0 ? this.l.NoPlaces : this.l.PlacesFooter);

        foreach (var place in places)
        {
            var remove = new Button { Text = "Remove", FontSize = 12, Padding = new Thickness(10, 2), VerticalOptions = LayoutOptions.Center };
            remove.Clicked += (_, _) =>
            {
                weather.Remove(place);
                this.Rebuild();
            };
            section.Cells.Add(new CustomCell { Title = place.Name, IconSource = Ui.SymbolSource("mappin.circle.fill", 16, Ui.Red), IsSelectable = false, CustomContent = remove });
        }

        var search = new EntryCell { Title = this.l.AddCity, Placeholder = this.l.AddCityPlaceholder, ValueText = searchText, IconSource = Ui.SymbolSource("magnifyingglass", 16, Ui.Secondary) };
        async void Search()
        {
            searchText = search.ValueText ?? "";
            if (searchText.Trim().Length == 0)
                return;
            searchResults = await weather.SearchAsync(searchText);
            if (searchResults.Count == 0)
                searchResults = [new WeatherPlace("", 0, 0)]; // a "nothing found" marker
            this.Rebuild();
        }
        search.Completed += (_, _) => Search();
        section.Cells.Add(search);

        foreach (var result in searchResults)
        {
            if (result.Name.Length == 0)
            {
                section.Cells.Add(new LabelCell { Title = this.l.NothingFoundFormat(searchText), IsSelectable = false, TitleColor = Ui.Secondary });
                continue;
            }

            section.Cells.Add(new CommandCell
            {
                Title = result.Name,
                IconSource = Ui.SymbolSource("plus.circle.fill", 16, Ui.Green),
                ShowArrow = false,
                Command = new Command(() =>
                {
                    weather.Add(result);
                    searchText = "";
                    searchResults = [];
                    this.Rebuild();
                })
            });
        }
        return section;
    }

    TableSection LeaguesSection(SportsService sports)
    {
        var section = Section(this.l.LeaguesTitle, this.l.LeaguesFooter);
        var followed = sports.Leagues.Select(l => l.Key).ToHashSet();
        foreach (var league in SportsLeague.All)
        {
            var key = league.Key;
            var cell = Switch(league.Name, "sportscourt.fill", Ui.Green, followed.Contains(key), on => sports.SetLeagueFollowed(key, on));
            SetLogoIcon(sports, league.Logo, cell);
            section.Cells.Add(cell);
        }
        return section;
    }

    /// <summary>
    /// A league's or team's logo on its row: straight away when it's loaded, otherwise set on the row in
    /// place when it arrives, so the page isn't built again once per logo. The row's own symbol stays if
    /// it can't be had.
    /// </summary>
    static async void SetLogoIcon(SportsService sports, string? url, CellBase cell)
    {
        if (url == null)
            return;
        var cached = sports.CachedLogo(url);
        if (cached != null)
        {
            cell.IconSource = SportsLogo.FromBytes(cached);
            return;
        }
        var bytes = await sports.LogoAsync(url);
        if (bytes != null)
            cell.IconSource = SportsLogo.FromBytes(bytes);
    }

    /// <summary>
    /// Your teams, then a box that suggests teams from the followed leagues as you type. A team is only
    /// ever added by picking a suggestion, so what's typed can't become a team ESPN doesn't know.
    /// </summary>
    TableSection TeamsSection(SportsService sports)
    {
        var favourites = sports.Favourites;
        var section = Section(this.l.MyTeams, favourites.Count == 0 ? this.l.NoTeams : this.l.TeamsFooter);

        // The box first, above the teams: its suggestions open below it and don't flip up when the window
        // runs out, so it has to sit high in the window however many teams there are.
        this.AddTeamPicker(section, sports, favourites);

        foreach (var team in favourites)
        {
            var remove = new Button { Text = "Remove", FontSize = 12, Padding = new Thickness(10, 2), VerticalOptions = LayoutOptions.Center };
            remove.Clicked += (_, _) =>
            {
                sports.ToggleFavourite(team);
                this.Rebuild();
            };
            var cell = new CustomCell { Title = team.Name, Description = SportsLeague.Find(team.League)?.Name ?? "", IconSource = Ui.SymbolSource("star.fill", 16, Ui.Yellow), IsSelectable = false, CustomContent = remove };
            SetLogoIcon(sports, team.Logo, cell);
            section.Cells.Add(cell);
        }
        return section;
    }

    /// <summary>Suggestion rows under the team box: enough to find a team, few enough to stay in view.</summary>
    const int TeamSuggestions = 6;

    /// <summary>
    /// The add-a-team box and its suggestions: teams from the followed leagues matching what's typed,
    /// each with its logo and league, the teams already yours left out. A click on one adds it, and so
    /// does Return for the first; typed text on its own never becomes a team.
    /// </summary>
    /// <remarks>
    /// The suggestions are rows of the table, not a list floating over it: a floating list closed as the
    /// box lost focus to the click meant for it, and ran off the bottom of the window. The rows are all
    /// built now and shown or hidden in place, since the AppKit head never draws rows added to a page
    /// already on screen (see <see cref="Optional"/>).
    /// </remarks>
    void AddTeamPicker(TableSection section, SportsService sports, IReadOnlyList<SportsTeam> favourites)
    {
        // The leagues' team lists, fetched now so the first letters typed have something to search.
        _ = sports.PreloadTeamsAsync();

        var box = new Entry
        {
            AutomationId = "TeamPicker",
            BackgroundColor = Colors.Transparent,
            Placeholder = this.l.TeamPlaceholder,
            PlaceholderColor = Ui.Secondary,
            TextColor = Ui.Text,
            FontSize = 13,
            VerticalOptions = LayoutOptions.Center
        };
        section.Cells.Add(new CustomCell
        {
            UseFullSize = true,
            IsSelectable = false,
            CustomContent = new Grid
            {
                ColumnDefinitions = { new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star) },
                ColumnSpacing = 10,
                Padding = new Thickness(14, 8),
                Children =
                {
                    new Image { Source = Ui.SymbolSource("magnifyingglass", 16, Ui.Secondary), WidthRequest = 18, HeightRequest = 18, VerticalOptions = LayoutOptions.Center },
                    box.At(column: 1)
                }
            }
        });

        // Adds, never toggles, and only once per page: on the AppKit head the box sends Completed when it
        // loses focus to the click on a suggestion, so a click arrives as two picks, and a toggle undid
        // the first with the second.
        var picked = false;
        void Pick(SportsTeam team)
        {
            if (picked)
                return;
            picked = true;
            if (!sports.IsFavourite(team))
                sports.ToggleFavourite(team);
            this.Rebuild();
        }

        var shown = new SportsTeam?[TeamSuggestions];
        var rows = new CommandCell[TeamSuggestions];
        var show = new Action<bool>[TeamSuggestions];
        for (var i = 0; i < TeamSuggestions; i++)
        {
            var index = i;
            rows[i] = new CommandCell
            {
                ShowArrow = false,
                IconSource = Ui.SymbolSource("plus.circle.fill", 16, Ui.Green),
                Command = new Command(() =>
                {
                    if (shown[index] is { } team)
                        Pick(team);
                })
            };
            show[i] = Optional(rows[i], false);
            section.Cells.Add(rows[i]);
        }

        var none = new LabelCell { IsSelectable = false, TitleColor = Ui.Secondary };
        var showNone = Optional(none, false);
        section.Cells.Add(none);

        var searches = 0;
        async void Search(string text)
        {
            var search = ++searches;
            var found = text.Trim().Length == 0 ? [] : await sports.SearchTeamsAsync(text);
            // Typing moved on while this one was out.
            if (search != searches)
                return;

            var teams = found.Where(t => favourites.All(f => f.Key != t.Key)).Take(TeamSuggestions).ToList();
            for (var i = 0; i < TeamSuggestions; i++)
            {
                var index = i;
                var team = index < teams.Count ? teams[index] : null;
                shown[index] = team;
                show[index](team != null);
                if (team != null)
                {
                    rows[index].Title = team.Name;
                    rows[index].Description = SportsLeague.Find(team.League)?.Name ?? "";
                    SetSuggestionLogo(sports, rows[index], team, () => shown[index]);
                }
            }
            none.Title = this.l.NoTeamCalledFormat(text.Trim());
            showNone(text.Trim().Length > 0 && teams.Count == 0);
        }

        var edits = 0;
        box.TextChanged += (_, e) =>
        {
            var edit = ++edits;
            var text = e.NewTextValue ?? "";
            this.Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(150), () =>
            {
                if (edit == edits)
                    Search(text);
            });
        };
        // Return adds the first suggestion - after a moment, because the same Completed also arrives when a
        // click on a suggestion takes the focus, and the team clicked must win over the first.
        box.Completed += (_, _) => this.Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(350), () =>
        {
            if (shown[0] is { } first)
                Pick(first);
        });
    }

    /// <summary>
    /// A suggestion's logo, set on its row when it arrives - unless typing has since put another team in
    /// that row, whose own logo is on its way.
    /// </summary>
    static async void SetSuggestionLogo(SportsService sports, CellBase row, SportsTeam team, Func<SportsTeam?> current)
    {
        var placeholder = Ui.SymbolSource("plus.circle.fill", 16, Ui.Green);
        if (team.Logo == null)
        {
            row.IconSource = placeholder;
            return;
        }
        if (sports.CachedLogo(team.Logo) is { } cached)
        {
            row.IconSource = SportsLogo.FromBytes(cached);
            return;
        }
        row.IconSource = placeholder;
        var bytes = await sports.LogoAsync(team.Logo);
        if (bytes != null && current()?.Key == team.Key)
            row.IconSource = SportsLogo.FromBytes(bytes);
    }

    TableSection NewsNetworksSection(AppSettings settings, NewsService news)
    {
        var section = Section(this.l.NewsNetworksTitle, this.l.NewsNetworksFooter);
        var chosen = settings.NewsNetworks;
        foreach (var network in NewsNetwork.All)
        {
            var key = network.Key;
            var color = Color.FromArgb(network.Color);
            var tint = color.GetLuminosity() < 0.5f ? color.WithLuminosity(0.6f) : color;
            var cell = Switch(network.Name, "newspaper.fill", tint, chosen.Contains(key), on => news.SetNetwork(key, on));
            var covers = String.Join(", ", NewsCategory.All.Where(c => network.Feeds.ContainsKey(c.Key)).Select(c => c.Name));
            cell.Description = network.Note == null ? covers : $"{covers}. {network.Note}";
            section.Cells.Add(cell);
        }
        return section;
    }

    TableSection NewsCategoriesSection(AppSettings settings, NewsService news)
    {
        var section = Section(this.l.NewsCategoriesTitle, this.l.NewsCategoriesFooter);
        var chosen = settings.NewsCategories;
        foreach (var newsCategory in NewsCategory.All)
        {
            var key = newsCategory.Key;
            section.Cells.Add(Switch(newsCategory.Name, "list.bullet", Ui.Red, chosen.Contains(key), on => news.SetCategory(key, on)));
        }
        return section;
    }

    /// <summary>The RSS tab's feeds, each removable, and a box to add another by its address or its site's.</summary>
    TableSection RssSection(RssService rss)
    {
        var feeds = rss.Feeds;
        var section = Section(this.l.RssTitle, feeds.Count == 0 ? this.l.NoRssFeeds : this.l.RssFooter);

        foreach (var feed in feeds)
        {
            var remove = new Button { Text = "Remove", FontSize = 12, Padding = new Thickness(10, 2), VerticalOptions = LayoutOptions.Center };
            remove.Clicked += (_, _) =>
            {
                rss.Remove(feed.Url);
                this.Rebuild();
            };
            var host = Uri.TryCreate(feed.Url, UriKind.Absolute, out var uri) ? uri.Host : feed.Url;
            section.Cells.Add(new CustomCell { Title = feed.Title, Description = host, IconSource = Ui.SymbolSource("dot.radiowaves.up.forward", 16, Ui.Orange), IsSelectable = false, CustomContent = remove });
        }

        var add = new EntryCell { Title = this.l.AddRssFeed, Placeholder = this.l.RssPlaceholder, ValueText = rssText, IconSource = Ui.SymbolSource("link", 16, Ui.Secondary) };
        async void Add()
        {
            rssText = add.ValueText ?? "";
            if (rssText.Trim().Length == 0)
                return;
            add.Description = this.l.LookingForRss;
            rssError = await rss.AddAsync(rssText);
            if (rssError == null)
                rssText = "";
            this.Rebuild();
        }
        add.Completed += (_, _) => Add();
        section.Cells.Add(add);

        if (rssError != null)
            section.Cells.Add(new LabelCell { Title = rssError, IsSelectable = false, TitleColor = Ui.Orange });
        return section;
    }

    /// <summary>
    /// Back up your settings to a file wherever you choose, and restore from one. A restore checks the
    /// whole file first (see <see cref="AppSettings.Verify"/>), and changes nothing unless it all passes.
    /// </summary>
    TableSection BackupSection(Chips.SettingsBackup backup, IFileDialogs dialogs, TimeProvider time)
    {
        var section = Section(this.l.BackupTitle, this.l.BackupFooter);

        section.Cells.Add(Button(this.l.BackUpToFile, async () =>
        {
            var now = time.GetLocalNow();
            var path = await dialogs.SaveAsync(this.l.BackUpDialogTitle, $"Notcho Settings {now:yyyy-MM-dd}.json");
            if (path == null)
                return;
            try
            {
                await File.WriteAllTextAsync(path, await backup.ExportAsync(now));
                backupStatus = this.l.BackedUpToFormat(Path.GetFileName(path));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                backupStatus = this.l.BackupSaveFailedFormat(ex.Message);
            }
            this.Rebuild();
        }));

        section.Cells.Add(Button(this.l.RestoreFromFile, async () =>
        {
            var path = await dialogs.OpenAsync(this.l.RestoreDialogTitle);
            if (path == null)
                return;
            backupStatus = await this.RestoreAsync(backup, path);
            this.Rebuild();
        }));

        if (backupStatus != null)
            section.Cells.Add(new LabelCell { Title = backupStatus, IsSelectable = false, TitleColor = Ui.Secondary });
        return section;
    }

    /// <summary>Verifies the file, and only then restores it. What happened, to show under the buttons.</summary>
    async Task<string> RestoreAsync(Chips.SettingsBackup backup, string path)
    {
        var name = Path.GetFileName(path);
        try
        {
            if (new FileInfo(path).Length > Chips.SettingsBackup.MaxBackupBytes)
                return this.l.RestoreTooBigFormat(name);
            var contents = backup.Verify(await File.ReadAllTextAsync(path));
            var count = await backup.RestoreAsync(contents);
            var restored = contents.Created is { } created
                ? this.l.RestoredDatedFormat(count, name, created.LocalDateTime.ToString("g"))
                : this.l.RestoredFormat(count, name);
            return contents.Unknown > 0 ? $"{restored} {this.l.RestoreSkippedFormat(contents.Unknown)}" : restored;
        }
        catch (FormatException ex)
        {
            return this.l.RestoreFailedFormat(name, ex.Message);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return this.l.RestoreReadFailedFormat(name, ex.Message);
        }
    }

    TableSection PermissionsSection(CalendarService calendar, ContactsService contacts)
    {
        var section = Section(this.l.PermissionsTitle, this.l.PermissionsFooter);

        if (calendar.IsSupported)
        {
            section.Cells.Add(new LabelCell
            {
                Title = TabName(NotchTab.Calendar),
                IconSource = Ui.SymbolSource("calendar", 16, Ui.Red),
                IsSelectable = false,
                ValueText = calendar.IsAuthorized ? this.l.Allowed : calendar.IsDenied ? this.l.TurnedOff : this.l.NotAskedYet,
                Description = calendar.IsDenied ? this.l.AllowInPrivacy : ""
            });

            if (!calendar.IsAuthorized && !calendar.IsDenied)
            {
                section.Cells.Add(Button(this.l.AllowCalendar, async () =>
                {
                    await calendar.RequestAccessAsync();
                    this.Rebuild();
                }));
            }
        }

        if (contacts.IsSupported)
        {
            section.Cells.Add(new LabelCell
            {
                Title = TabName(NotchTab.Contacts),
                IconSource = Ui.SymbolSource("person.crop.circle", 16, Ui.Blue),
                IsSelectable = false,
                ValueText = contacts.IsAuthorized ? this.l.Allowed : contacts.IsDenied ? this.l.TurnedOff : this.l.NotAskedYet,
                Description = contacts.IsDenied ? this.l.AllowInPrivacy : ""
            });

            if (!contacts.IsAuthorized && !contacts.IsDenied)
            {
                section.Cells.Add(Button(this.l.AllowContacts, async () =>
                {
                    await contacts.RequestAccessAsync();
                    this.Rebuild();
                }));
            }
        }
        return section;
    }

    /// <summary>
    /// A newer release, whenever there is one - "Don't show again" only stops the window asking. The
    /// install runs here too, its progress in the version row; a failure stays there to read.
    /// </summary>
    TableSection? UpdateSection(UpdateService updates)
    {
        if (updates.Available is not { } release)
            return null;

        var section = Section(this.l.UpdateTitle, null);
        var version = new LabelCell
        {
            Title = this.l.UpdateAvailableFormat(release.DisplayVersion),
            Description = this.l.YouHaveFormat(updates.CurrentVersion),
            IconSource = Ui.SymbolSource("arrow.down.circle.fill", 16, Ui.Blue),
            IsSelectable = false
        };
        var install = Button(this.l.InstallAndRestart, () => { });
        install.Command = new Command(async () =>
        {
            install.IsEnabled = false;
            version.Description = this.l.Downloading;
            try
            {
                await updates.InstallAsync(new Progress<double>(p =>
                    version.Description = p >= 1 ? this.l.Installing : this.l.DownloadingPercentFormat(p.ToString("P0"))));
            }
            catch (Exception ex)
            {
                version.Description = this.l.InstallFailedFormat(ex.Message);
                install.IsEnabled = true;
            }
        });
        install.IsEnabled = !updates.IsInstalling;

        section.Cells.Add(version);
        section.Cells.Add(new CommandCell
        {
            Title = this.l.ReleaseNotes,
            IconSource = Ui.SymbolSource("doc.text", 16, Ui.Secondary),
            Command = new Command(() => updates.ShowRelease?.Invoke(release))
        });
        section.Cells.Add(install);
        return section;
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        this.updates.Changed += this.OnUpdatesChanged;
        this.notches.DisplaysChanged += this.OnDisplaysChanged;
        this.speech.Changed += this.OnSpeechChanged;
        // Found while the page was away.
        this.OnUpdatesChanged(this, EventArgs.Empty);
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        this.updates.Changed -= this.OnUpdatesChanged;
        this.notches.DisplaysChanged -= this.OnDisplaysChanged;
        this.speech.Changed -= this.OnSpeechChanged;
    }

    /// <summary>
    /// A model picked, a download started, paused, finished or failed, or the engine changed: Speech to Text's
    /// rows get the buttons for where each model is now. The numbers in between are drawn in place.
    /// </summary>
    void OnSpeechChanged(object? sender, EventArgs e)
    {
        if (category == SettingsCategory.Speech)
            this.Dispatcher.Dispatch(() => this.Rebuild());
    }

    /// <summary>A display plugged in or out: the Displays section lists what's connected now.</summary>
    void OnDisplaysChanged(object? sender, EventArgs e)
    {
        if (category == SettingsCategory.Notch)
            this.Dispatcher.Dispatch(() => this.Rebuild());
    }

    void OnUpdatesChanged(object? sender, EventArgs e)
    {
        if (this.updates.Available?.Version != this.shownUpdate)
            this.Dispatcher.Dispatch(() => this.Rebuild());
    }

    /// <summary>
    /// The launch-at-login switch. It shows what macOS actually decided, not what was asked: the first
    /// registration usually needs approving in System Settings, and the user can turn the login item off
    /// there at any time. So the state is read fresh each time the page is built, never cached.
    /// </summary>
    TableSection GeneralSection(IAppStartupInstaller startup, IPlatformShell shell)
    {
        var section = Section(this.l.General, null);
        if (!startup.IsSupported)
        {
            section.Cells.Add(new LabelCell { Title = this.l.OpenAtLogin, Description = this.l.NotAvailable, IsSelectable = false });
            section.Cells.Add(this.QuitButton(shell));
            return section;
        }

        var syncing = false;
        var login = NewSwitchCell(this.l.OpenWhenLogIn, Ui.SymbolSource("power", 16, Ui.Green), false);
        var openSettings = Button(this.l.OpenLoginItems, async () => await startup.OpenSettings());

        void Show(AppStartupState state)
        {
            syncing = true;
            login.On = state is AppStartupState.Enabled or AppStartupState.RequiresApproval;
            syncing = false;

            login.Description = state switch
            {
                AppStartupState.RequiresApproval => this.l.LoginAlmostFormat(shell.LoginItemsLocation),
                AppStartupState.DisabledByUser => this.l.LoginTurnedOffFormat(shell.LoginItemsLocation),
                AppStartupState.DisabledByPolicy => this.l.LoginPolicy,
                _ => ""
            };
            openSettings.IsEnabled = state is AppStartupState.RequiresApproval or AppStartupState.DisabledByUser;
        }

        login.PropertyChanged += async (_, e) =>
        {
            if (syncing || e.PropertyName != SwitchCell.OnProperty.PropertyName)
                return;

            try
            {
                Show(login.On ? await startup.Register() : await startup.Unregister());
            }
            catch (Exception ex)
            {
                login.Description = this.l.LoginFailedFormat(ex.Message);
            }
        };

        // Always present (the AppKit head won't add it later); enabled only when it has something to do.
        openSettings.IsEnabled = false;
        _ = Load();
        async Task Load() => Show(await startup.GetState());

        section.Cells.Add(login);
        section.Cells.Add(openSettings);
        section.Cells.Add(this.QuitButton(shell));
        return section;
    }

    /// <summary>
    /// The language Notcho shows itself in: the system's, or one picked here. Read as Notcho starts (see
    /// <see cref="AppLanguage"/>), so a change shows the next time it opens.
    /// </summary>
    TableSection LanguageSection(AppSettings settings)
    {
        var section = Section(this.l.Language, this.l.LanguageFooter);
        var choices = AppLanguage.Supported.Prepend(("", this.l.LanguageSystem)).ToList();
        section.Cells.Add(ChoiceCell(this.l.Language, "globe", Ui.Blue, choices, settings.Language, code => settings.Language = code));
        return section;
    }

    /// <summary>
    /// Check for Updates says how it went in the version row. A newer release rebuilds the page (see
    /// <see cref="OnUpdatesChanged"/>) with the Update section at the top.
    /// </summary>
    TableSection AboutSection(IPlatformShell shell, UpdateService updates)
    {
        var section = Section(this.l.About, this.l.AboutFooter);
        var version = new LabelCell { Title = this.l.Version, ValueText = updates.CurrentVersion, Description = "", IconSource = Ui.SymbolSource("info.circle.fill", 16, Ui.Secondary), IsSelectable = false };
        section.Cells.Add(version);
        if (updates.IsSupported)
        {
            var check = Button(this.l.CheckForUpdates, () => { });
            check.Command = new Command(async () =>
            {
                check.IsEnabled = false;
                version.Description = this.l.Checking;
                var reached = await updates.CheckAsync();
                version.Description = !reached
                    ? this.l.CouldntReachGitHub
                    : updates.Available is { } release
                        ? this.l.UpdateAvailableSeeTopFormat(release.DisplayVersion)
                        : this.l.UpToDate;
                check.IsEnabled = true;
            });
            section.Cells.Add(check);
        }
        section.Cells.Add(new CommandCell
        {
            Title = this.l.NotchoWebsite,
            ValueText = "shinysoftware.github.io/Notcho",
            IconSource = Ui.SymbolSource("globe", 16, Ui.Orange),
            Command = new Command(() => _ = Launcher.OpenAsync("https://shinysoftware.github.io/Notcho/"))
        });
        section.Cells.Add(new CommandCell
        {
            Title = this.l.StarOnGitHub,
            ValueText = "github.com/ShinySoftware/Notcho",
            IconSource = Ui.SymbolSource("star.fill", 16, Ui.Yellow),
            Command = new Command(() => _ = Launcher.OpenAsync("https://github.com/ShinySoftware/Notcho"))
        });
        section.Cells.Add(new CommandCell
        {
            Title = "ShinySoft Technologies",
            ValueText = "shinysoft.biz",
            IconSource = Ui.SymbolSource("sparkles", 16, Ui.Yellow),
            Command = new Command(() => _ = Launcher.OpenAsync("https://shinysoft.biz"))
        });
        section.Cells.Add(new CommandCell
        {
            Title = "Shiny .NET",
            ValueText = "shinylib.net",
            IconSource = Ui.SymbolSource("shippingbox.fill", 16, Ui.Purple),
            Command = new Command(() => _ = Launcher.OpenAsync("https://www.shinylib.net"))
        });
        return section;
    }

    /// <summary>
    /// Quitting, in General - the first thing Settings shows. With no Dock or menu-bar icon, Settings is
    /// the only way out, so it shouldn't be hidden at the end of About.
    /// </summary>
    ButtonCell QuitButton(IPlatformShell shell)
    {
        var quit = Button(this.l.QuitNotcho, shell.Quit);
        quit.ButtonTextColor = Ui.Red;
        return quit;
    }

    // ---------------------------------------------------------------------------------------------
    // Cells
    // ---------------------------------------------------------------------------------------------

    /// <summary>
    /// The app's icon, for the top of the page: embedded in Core rather than taken from the head, so every
    /// platform has it (the Mac's app icon is an asset catalog, not an image a view can show).
    /// </summary>
    static ImageSource AppIcon() => ImageSource.FromStream(() => typeof(SettingsPage).Assembly.GetManifestResourceStream("Notcho.AppIcon.png")!);

    /// <summary>The icon beside the name and slogan, then a line on getting about, then the first section's heading.</summary>
    /// <summary>
    /// The logo and name, and a chip per category under them. Outside the table, so it stays at the top
    /// while the category's settings scroll beneath it.
    /// </summary>
    /// <param name="updatePending">General gets a dot while a new version waits there.</param>
    View Header(bool updatePending)
    {
        var top = new Grid
        {
            ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star)],
            ColumnSpacing = 12
        };
        top.Children.Add(new Image { Source = AppIcon(), WidthRequest = 56, HeightRequest = 56, VerticalOptions = LayoutOptions.Center }.At(column: 0));
        top.Children.Add(new VerticalStackLayout
        {
            Spacing = 2,
            VerticalOptions = LayoutOptions.Center,
            Children =
            {
                new Label { Text = "Notcho", FontSize = 24, FontAttributes = FontAttributes.Bold, TextColor = Ui.Text },
                new Label { Text = "Notcho Notcho Man! We got all the fixins.", FontSize = 12, FontAttributes = FontAttributes.Bold | FontAttributes.Italic, TextColor = Ui.Orange }
            }
        }.At(column: 1));

        // Two rows of chips: fourteen words don't fit across the window, and a sideways scroller measured short
        // on the AppKit head (see below).
        var chips = new VerticalStackLayout { Spacing = 6 };
        foreach (var line in this.CategoryInfo().Where(c => (c.Category != SettingsCategory.AirPlay || this.airPlayAvailable) && (c.Category != SettingsCategory.Plate || this.plateAvailable) && (c.Category != SettingsCategory.Dictation || this.dictationAvailable)).Chunk(CategoriesPerRow))
        {
            var row = new HorizontalStackLayout { Spacing = 6 };
            foreach (var info in line)
            {
                var next = info.Category;
                var name = next == SettingsCategory.General && updatePending ? info.Name + " •" : info.Name;
                // Its AutomationId is its text (see Ui.Chip), which UI tests find it by.
                row.Children.Add(Ui.Chip(name, () => this.ShowCategory(next), next == category));
            }
            chips.Children.Add(row);
        }

        return new VerticalStackLayout
        {
            Spacing = 14,
            Padding = new Thickness(20, 18, 20, 10),
            BackgroundColor = Ui.Surface,
            Children =
            {
                top,
                // Plain rows, not a sideways scroller: on the AppKit head that measured short and the
                // table drew over the chips.
                chips,
                new BoxView { HeightRequest = 1, Color = Ui.Separator, Margin = new Thickness(-20, 2, -20, 0) }
            }
        };
    }

    /// <summary>The category chips, in order: named as their tab is, where there's a tab of the same name.</summary>
    (SettingsCategory Category, string Name)[] CategoryInfo() =>
    [
        (SettingsCategory.General, this.l.General),
        (SettingsCategory.Notch, this.l.Notch),
        (SettingsCategory.Tabs, this.l.Tabs),
        (SettingsCategory.Plate, this.l.CategoryPlate),
        (SettingsCategory.Deck, TabName(NotchTab.Deck)),
        (SettingsCategory.Teleprompter, TabName(NotchTab.Prompter)),
        (SettingsCategory.Calculator, TabName(NotchTab.Calculator)),
        (SettingsCategory.KeepAwake, TabName(NotchTab.Awake)),
        (SettingsCategory.Weather, TabName(NotchTab.Weather)),
        (SettingsCategory.Sports, TabName(NotchTab.Sports)),
        (SettingsCategory.News, TabName(NotchTab.News)),
        (SettingsCategory.Social, TabName(NotchTab.Social)),
        (SettingsCategory.Code, TabName(NotchTab.Code)),
        (SettingsCategory.Stocks, TabName(NotchTab.Stocks)),
        (SettingsCategory.Translation, TabName(NotchTab.Translation)),
        (SettingsCategory.Post, TabName(NotchTab.Post)),
        (SettingsCategory.Speech, this.l.CategorySpeech),
        (SettingsCategory.Dictation, this.l.CategoryDictation),
        (SettingsCategory.Presentation, this.l.CategoryPresentation),
        (SettingsCategory.AirPlay, this.l.CategoryAirPlay),
        (SettingsCategory.Drop, this.l.CategoryDrop),
        (SettingsCategory.About, this.l.About)
    ];

    /// <summary>A tab's name, in the language Notcho shows, for the sections and chips named after it.</summary>
    static string TabName(NotchTab tab) => NotchTabInfo.All.First(t => t.Tab == tab).Name;

    /// <summary>Category chips in a row under the header; the rest go on the row after.</summary>
    const int CategoriesPerRow = 7;

    /// <summary>How wide the Settings window opens.</summary>
    public const double WindowWidth = 720;

    static TableSection Section(string title, string? footer)
    {
        var section = new TableSection(title.ToUpper());
        if (footer != null)
            section.FooterText = footer;
        return section;
    }

    /// <summary>
    /// A switch row that only the switch toggles. Every cell carries a tap recognizer, and on the AppKit head
    /// that is a click recognizer that takes the mouse-down from the switch inside it - and with the row
    /// not selectable, does nothing with it, so clicking the switch did nothing at all.
    /// </summary>
    static SwitchCell NewSwitchCell(string title, ImageSource icon, bool on)
    {
        var cell = new SwitchCell { Title = title, On = on, IconSource = icon, IsSelectable = false };
        cell.GestureRecognizers.Clear();
        return cell;
    }

    static SwitchCell Switch(string title, string symbol, Color tint, bool value, Action<bool> changed)
    {
        var cell = NewSwitchCell(title, Ui.SymbolSource(symbol, 16, tint), value);
        cell.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == SwitchCell.OnProperty.PropertyName)
                changed(cell.On);
        };
        return cell;
    }

    /// <summary>
    /// A row that comes and goes, shown and hidden in place with the returned action - not by building the
    /// page again, which flashed the whole window and lost its scroll position. The AppKit head never
    /// realises a row first shown on a page that's already on screen, so every such row is drawn, and only
    /// then hidden if it isn't wanted; a row the table has drawn hides and shows itself.
    /// </summary>
    static Action<bool> Optional(CellBase cell, bool visible)
    {
        var wanted = visible;
        var drawn = false;
        cell.HandlerChanged += (_, _) =>
        {
            if (drawn || cell.Handler == null)
                return;
            drawn = true;
            cell.Dispatcher.Dispatch(() => cell.IsVisible = wanted);
        };
        return show =>
        {
            wanted = show;
            if (drawn)
                cell.IsVisible = show;
        };
    }

    static ButtonCell Button(string title, Action tapped)
        => new() { Title = title, ButtonTextColor = Ui.Blue, Command = new Command(tapped) };

    /// <summary>Whole points only, and only on a change: every save re-renders the notch, and a drag sends many.</summary>
    static CustomCell SliderCell(string title, string symbol, Color tint, double value, double max, List<Slider> sliders, Action<double> changed, double min = 0)
    {
        var shown = new Label { Text = $"{value:0} pt", TextColor = Ui.Secondary, FontSize = 12, WidthRequest = 44, HorizontalTextAlignment = TextAlignment.End, VerticalOptions = LayoutOptions.Center };
        var slider = Ui.Slider(min, max, value, 1, tint, Ui.Purple);
        slider.WidthRequest = 220;
        var last = Math.Round(value);
        slider.ValueChangedEvent += (_, v) =>
        {
            var rounded = Math.Round(v);
            if (rounded == last)
                return;
            last = rounded;
            shown.Text = $"{rounded:0} pt";
            changed(rounded);
        };
        sliders.Add(slider);

        return new CustomCell
        {
            Title = title,
            IconSource = Ui.SymbolSource(symbol, 16, tint),
            IsSelectable = false,
            CustomContent = new HorizontalStackLayout { Spacing = 8, HorizontalOptions = LayoutOptions.End, Children = { slider, shown } }
        };
    }

    static CustomCell StepperCell(string title, string symbol, Color tint, double value, double min, double max, double step, string unit, Action<double> changed)
    {
        var shown = new Label { Text = $"{value:0} {unit}", TextColor = Ui.Secondary, FontSize = 12, VerticalOptions = LayoutOptions.Center };
        var stepper = new Stepper { Minimum = min, Maximum = max, Increment = step, Value = value, VerticalOptions = LayoutOptions.Center };
        stepper.ValueChanged += (_, e) =>
        {
            shown.Text = $"{e.NewValue:0} {unit}";
            changed(e.NewValue);
        };

        return new CustomCell
        {
            Title = title,
            IconSource = Ui.SymbolSource(symbol, 16, tint),
            IsSelectable = false,
            CustomContent = new HorizontalStackLayout { Spacing = 10, HorizontalOptions = LayoutOptions.End, Children = { shown, stepper } }
        };
    }

    /// <summary>The next Settings page opens on a category: for automation in debug builds.</summary>
    internal static void StartOn(SettingsCategory next) => category = next;

    /// <summary>Shows another category: a fresh page, from the top.</summary>
    void ShowCategory(SettingsCategory next)
    {
        if (next == category)
            return;
        category = next;
        this.Rebuild(keepScroll: false);
    }

    /// <param name="keepScroll">The fresh page carries on from where this one was scrolled to.</param>
    void Rebuild(bool keepScroll = true)
    {
        // The fresh page reads the script from settings, so an edit still in its debounce goes there first.
        this.flushScript?.Invoke();
        keptScroll = null;
        if (keepScroll && this.table.Content is ScrollView scroller)
            keptScroll = scroller.ScrollY;
        if (this.Window is { } window && IPlatformApplication.Current?.Services.GetService<SettingsPage>() is { } fresh)
            window.Page = fresh;
    }
}

/// <summary>The groups Settings is split into, a chip each under the header.</summary>
enum SettingsCategory
{
    General,
    Notch,
    Tabs,
    Deck,
    Teleprompter,
    Calculator,
    KeepAwake,
    Weather,
    Sports,
    News,
    Social,
    Code,
    Stocks,
    About,
    Translation,
    Speech,
    Presentation,
    AirPlay,
    Drop,
    Post,
    Plate,
    Dictation
}
