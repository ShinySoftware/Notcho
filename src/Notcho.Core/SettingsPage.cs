using System.Globalization;
using Shiny;
using Notcho.Platform;
using Notcho.Services;
using Notcho.Views;
using Notcho.Chips;
using static Notcho.Chips.SettingsKit;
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
    /// <summary>The category showing; kept across rebuilds, so a change in it doesn't jump to another.</summary>
    static string category = CorePages.General;
    /// <summary>What the last backup or restore did, said under the Backup section's buttons.</summary>
    static string? backupStatus;
    /// <summary>The password typed for the next backup or restore; forgotten once it's been used.</summary>
    static string? backupPassword;
    /// <summary>Where the page being replaced was scrolled to, for the fresh one to carry on from; null once used.</summary>
    static double? keptScroll;
    /// <summary>What's typed in the search, kept while its results are looked through (each one opens a fresh page).</summary>
    static string searchQuery = "";
    /// <summary>The result last opened, by name: the one marked among results opening the same page (Tabs).</summary>
    static string? searchPicked;
    /// <summary>Where the sidebar was scrolled to on the page being replaced, for the fresh one to carry on from.</summary>
    static double? keptSidebarScroll;
    /// <summary>The page's width when last laid out: what the next page is built for, before it has a width of its own.</summary>
    static double shownWidth;

    readonly UpdateService updates;
    readonly Notches notches;
    /// <summary>The page's strings, in the language Notcho shows.</summary>
    readonly SettingsPageLocalized l;
    /// <summary>The platform has a plate (not Linux): Settings ▸ Plate is offered.</summary>
    readonly bool plateAvailable;
    /// <summary>Every running chip's page, in order, made fresh with this page.</summary>
    readonly IReadOnlyList<ChipSettingsPage> chipPages;

    /// <summary>The ids of the chips' pages showing: where a permission that asks for its chip's page can go.</summary>
    IReadOnlyCollection<string> ShownPageIds => this.chipPages.Select(p => p.Id).ToList();
    /// <summary>Each chip page's symbol in the sidebar and over the page, by page id: its own, or its chip's tab's.</summary>
    readonly IReadOnlyDictionary<string, string> pageSymbols;
    /// <summary>The chip page showing, if a chip's page is: told when Settings shows and hides.</summary>
    ChipSettingsPage? chipPage;
    /// <summary>Chip pages drawn on one of Settings' own pages (see <see cref="ChipSettingsPage.FoldsInto"/>), not listed.</summary>
    readonly IReadOnlyList<ChipSettingsPage> foldedPages;
    /// <summary>Those drawn on the page showing, told when it appears and goes as a chip's own page is.</summary>
    readonly List<ChipSettingsPage> shownFolded = [];
    /// <summary>Where each folded page's id leads: the page it's drawn on.</summary>
    static Dictionary<string, string> foldedInto = [];
    readonly SettingsPageHost host;
    /// <summary>The release the Update section was built for, so only a different one rebuilds the page.</summary>
    readonly string? shownUpdate;
    /// <summary>What an automatic update was waiting on when the page was built, so a change rebuilds it to say so.</summary>
    readonly string? shownWaiting;
    /// <summary>The page's table, under the header: what Rebuild reads the scroll position from.</summary>
    TableView table = default!;
    /// <summary>The header, table and toast on the right of the sidebar: all that changes when another page is picked.</summary>
    View pane = default!;
    /// <summary>
    /// The grid of the sidebar and the pane, which the pane is swapped in (see <see cref="SwapPane"/>). Kept rather than read
    /// from Content: the page's content can be wrapped in another grid once it's shown, and a pane added to that covered
    /// the whole window, sidebar and all.
    /// </summary>
    readonly Grid root;
    /// <summary>Builds the pane for the category showing (see <see cref="SwapPane"/>).</summary>
    readonly Func<View> buildPane;
    /// <summary>The pages Settings shows have changed since the sidebar was built, so it's out of date.</summary>
    readonly Func<bool> pagesChanged;
    /// <summary>A pane has been built: the next one makes its chip page fresh, as a page built from nothing does.</summary>
    bool paneBuilt;
    /// <summary>Everything the search can find, in the order results show.</summary>
    readonly IReadOnlyList<SettingsSearchEntry> searchEntries;
    /// <summary>Each chip page's sidebar group, by page id.</summary>
    readonly IReadOnlyDictionary<string, SettingsGroup> pageGroups;
    /// <summary>The window width the page was built for (see <see cref="OnSizeChanged"/>).</summary>
    double builtWidth;
    /// <summary>Counts resizes, so only the last of a drag builds the page again.</summary>
    int resizes;
    /// <summary>The sidebar's scroller: what Rebuild reads the sidebar's scroll position from.</summary>
    ScrollView? sidebarScroll;

    public SettingsPage(AppSettings settings, Notches notch, IPlatformShell shell, IAppStartupInstaller startup, UpdateService updates, IFileDialogs dialogs, DesktopWidgets widgets, TabFactory tabs, TimeProvider time, NotchoPlate plate, ChipRegistry chips, SettingsBackup backup, TourService tours, IServiceProvider services, Notcho.SettingsPageLocalized l)
    {
        this.l = l;
        // The page has the top plate where only that's there (Linux).
        this.plateAvailable = plate.IsSupported || services.GetService<ITopPlateWindows>() != null;
        this.updates = updates;
        this.notches = notch;
        var shown = chips.SettingsPages().Where(p => p.IsShown).ToList();
        // A page that's part of the plate goes on its page, where there's one.
        this.foldedPages = shown.Where(p => p.FoldsInto == CorePages.Plate && this.plateAvailable).ToList();
        this.chipPages = shown.Except(this.foldedPages).ToList();
        foldedInto = this.foldedPages.ToDictionary(p => p.Id, p => p.FoldsInto!);
        // Asked to open on one before this was known (the first Settings): its page, now that it is.
        category = Page(category);
        this.pageSymbols = this.chipPages.ToDictionary(p => p.Id, p => SymbolOf(chips, p));
        this.pageGroups = this.chipPages.ToDictionary(p => p.Id, p => p.Group);
        this.searchEntries = this.SearchEntries(chips, services);
        this.host = new SettingsPageHost(keep => this.Rebuild(keep), this.ShowCategory, this.Dispatcher, this) { ShowToast = this.ShowToast };
        this.shownUpdate = updates.Available?.Version;
        this.shownWaiting = updates.WaitingOn;
        this.Title = "Notcho";
        this.BackgroundColor = Ui.Surface;

        // The sidebar lists the pages shown when it was built: Settings opened as Notcho starts can be built before every
        // chip's page is (none of them, at times), which only a whole page built again puts right.
        var listed = shown.Select(p => p.Id).ToList();
        this.pagesChanged = () => !chips.SettingsPages().Where(p => p.IsShown).Select(p => p.Id).SequenceEqual(listed);
        this.buildPane = () => this.Pane(settings, notch, shell, startup, updates, dialogs, widgets, tabs, time, plate, chips, backup, tours, services);
        this.pane = this.buildPane();

        // The sidebar on the left, scrolling on its own; the page's header and its table beside it, the table the page's
        // one scroller.
        var sidebar = this.Sidebar(updates.Available != null);
        this.Content = this.root = new Grid
        {
            ColumnDefinitions = [new ColumnDefinition(SettingsLayout.SidebarWidth), new ColumnDefinition(1), new ColumnDefinition(GridLength.Star)],
            Children =
            {
                sidebar.At(column: 0),
                new BoxView { Color = SettingsLook.SidebarEdge, WidthRequest = 1 }.At(column: 1),
                this.pane.At(column: 2)
            }
        };
        this.SizeChanged += (_, _) => this.OnSizeChanged();
    }

    /// <summary>
    /// The pane for the category showing: its header, its table of sections laid out for the window's width, and the
    /// toast over them. Built with the page, and again on its own where the pane is swapped in place (see
    /// <see cref="SwapPane"/>).
    /// </summary>
    View Pane(AppSettings settings, Notches notch, IPlatformShell shell, IAppStartupInstaller startup, UpdateService updates, IFileDialogs dialogs, DesktopWidgets widgets, TabFactory tabs, TimeProvider time, NotchoPlate plate, ChipRegistry chips, SettingsBackup backup, TourService tours, IServiceProvider services)
    {
        this.chipPage = null;
        this.shownFolded.Clear();
        var table = this.table = NewTable();

        // Only the chosen page's sections, laid out for the width the window has now (see SettingsKit.PageWidth): a
        // resize that changes it builds the page again (see OnSizeChanged).
        var width = shownWidth > 0 ? shownWidth : SettingsLayout.Restore(settings.SettingsWindowSize).Width;
        this.builtWidth = width;
        var sections = table.Root.Sections;
        using (SettingsKit.LayoutFor(SettingsLayout.PageWidth(width)))
        {
            switch (category)
            {
                // About is part of General now (its version, links and credits at the end), so an unknown page (an old
                // "About", or a feature page that's gone) shows General.
                case CorePages.General:
                default:
                    // A pending update comes first.
                    if (this.UpdateSection(updates, settings) is { } update)
                        sections.Add(update);
                    sections.Add(this.GeneralSection(startup, shell));
                    sections.Add(this.LanguageSection(settings));
                    // Those a chip shows on its own page (the calendar's, the contacts') are there instead.
                    if (chips.PermissionsOn(null, this.ShownPageIds).Where(p => p.IsSupported).ToList() is { Count: > 0 } permissions)
                        sections.Add(PermissionsSection(permissions, this.l.PermissionsFooter, () => this.Rebuild()));
                    sections.Add(this.BackupSection(backup, dialogs, time));
                    if (tours.IsSupported && tours.All.Count > 0)
                        sections.Add(this.ToursSection(tours));
                    sections.Add(this.AboutSection(shell, updates, settings));
                    break;
                case CorePages.Notch:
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
                    sections.Add(this.PeekSection(settings, chips.Items()));
                    break;
                case CorePages.Tabs:
                    sections.Add(this.TabsSection(settings, notch.AvailableTabs, widgets.IsSupported, tabs));
                    break;
                case CorePages.Plate when this.plateAvailable:
                    if (services.GetService<ITopPlateWindows>() != null)
                        this.AddTopPlateSections(sections, services, settings, notch, chips.Items());
                    // What's part of the plate (Menu Bar) between the top plate's sections and the other plates'.
                    foreach (var folded in this.foldedPages)
                    {
                        var part = this.paneBuilt ? (ChipSettingsPage)services.GetRequiredService(folded.GetType()) : folded;
                        this.shownFolded.Add(part);
                        if (chips.PermissionsOn(part.Id, this.ShownPageIds).Where(p => p.IsSupported).ToList() is { Count: > 0 } partAsks)
                            sections.Add(PermissionsSection(partAsks, null, () => this.Rebuild()));
                        part.Build(sections, this.host);
                    }
                    if (plate.IsSupported)
                        this.AddPlateSections(sections, settings, services.GetRequiredService<NotchoPlates>(), notch, chips.Items());
                    break;
                case CorePages.Licenses:
                    this.AddLicenseSections(sections);
                    break;
                case var id when this.chipPages.FirstOrDefault(p => p.Id == id) is { } listed:
                    // Made fresh for each pane, as a chip page is for each page built: a second Build on the same
                    // instance isn't something a chip's page expects.
                    var page = this.paneBuilt ? (ChipSettingsPage)services.GetRequiredService(listed.GetType()) : listed;
                    this.chipPage = page;
                    // What the chip needs the system to allow, first, when it asks to be shown with the chip.
                    if (chips.PermissionsOn(page.Id, this.ShownPageIds).Where(p => p.IsSupported).ToList() is { Count: > 0 } own)
                        sections.Add(PermissionsSection(own, null, () => this.Rebuild()));
                    page.Build(sections, this.host);
                    break;
            }
        }

        this.paneBuilt = true;
        var header = this.PageHeader();
        var pane = new Grid
        {
            BackgroundColor = Ui.Surface,
            RowDefinitions = [new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Star)],
            Children = { header, table.At(row: 1), this.toast.At(row: 1) }
        };

        // The inset goes inside the scroller, not around it: the rows scroll right to the pane's edges, and the scroll
        // bar runs down the window's own edge. The header keeps the same inset, so its title lines up with the rows; a
        // wide window centres both at their widest.
        if (table.Content is ScrollView { Content: Layout rows } scroll)
        {
            scroll.SizeChanged += (_, _) =>
            {
                var side = SettingsLayout.SideInset(scroll.Width);
                rows.Padding = new Thickness(side, 4, side, 36);
                header.Padding = new Thickness(side + 2, 26, side, 18);
                // At least as tall as the scroller: AppKit pins content shorter than its scroller to the bottom, which
                // left a short page (Code) halfway down the window under an empty gap.
                rows.MinimumHeightRequest = scroll.Height;
            };
        }

        // The table renders its rows on the dispatcher, after the page has loaded (the window is made
        // hidden at startup). The AppKit head sizes the scroller from the first layout and doesn't grow it
        // when the rows arrive, so everything past the first few sections was cut off. Measuring again
        // once they're in, table and page both, fixes the scroll height. The header too: measured while the
        // window was still being laid out, its text wrapped as if the window were narrow, and the header kept
        // that height, leaving a gap above the table.
        table.ModelChanged += (_, _) => this.Dispatcher.Dispatch(() =>
        {
            SettingsLook.RoundSections(table);
            ((IView)header).InvalidateMeasure();
            ((IView)table).InvalidateMeasure();
            ((IView)this).InvalidateMeasure();
            // A page built again (see Rebuild) stays where the old one was, once its rows are in, but never past its own
            // end: a shorter page (Speech to Text going from Whisper's models to Apple's one row) left there showed nothing.
            if (keptScroll is { } y && table.Content is ScrollView scroller)
            {
                keptScroll = null;
                this.Dispatcher.Dispatch(() => _ = scroller.ScrollToAsync(0, Math.Min(y, FurthestScroll(scroller)), false));
            }
        });
        return pane;
    }

    /// <summary>
    /// The page's table, in Settings' look: rounded cards of rows on the pane's grey, small spaced capitals over each,
    /// and footers in a grey that can be read rather than squinted at.
    /// </summary>
    static TableView NewTable() => new()
    {
        BackgroundColor = Ui.Surface,
        CellBackgroundColor = Ui.Raised,
        CellSelectedColor = Ui.Separator,
        CellTitleColor = Ui.Text,
        CellTitleFontSize = 13,
        CellDescriptionColor = Ui.Secondary,
        CellDescriptionFontSize = 11,
        CellValueTextColor = Ui.Secondary,
        CellHintTextColor = Ui.Secondary,
        CellAccentColor = Ui.Blue,
        CellIconSize = 18,
        CellPadding = new Thickness(14, 10),
        HeaderBackgroundColor = Ui.Surface,
        FooterBackgroundColor = Ui.Surface,
        HeaderTextColor = SettingsLook.SectionHeading,
        HeaderFontSize = 11,
        HeaderFontAttributes = FontAttributes.Bold,
        HeaderCharacterSpacing = 0.8,
        HeaderPadding = new Thickness(14, 0, 14, 8),
        FooterTextColor = SettingsLook.Footer,
        FooterFontSize = 11.5,
        FooterPadding = new Thickness(14, 8, 14, 0),
        SeparatorColor = SettingsLook.RowSeparator,
        // A whole point: half of one fell between pixels and every other line went missing.
        SeparatorHeight = 1,
        // Edge to edge: an indented line showed the pane's grey in its indent, a notch in the card.
        SeparatorPadding = 0,
        SectionSeparatorHeight = 30,
        SectionSeparatorColor = Ui.Surface
    };

    /// <summary>
    /// The window was resized: once it settles, a page whose rows would now be a different width is built again for it,
    /// so content made to <see cref="SettingsKit.PageWidth"/> fits (the AppKit head can't resize what's on screen in
    /// place). A resize past the rows' widest changes nothing, and isn't built again.
    /// </summary>
    void OnSizeChanged()
    {
        if (this.Width <= 0)
            return;
        shownWidth = this.Width;
        if (Math.Abs(SettingsLayout.RowsWidth(this.Width) - SettingsLayout.RowsWidth(this.builtWidth)) < RebuildAfterResize)
            return;
        var mine = ++this.resizes;
        this.Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(350), () =>
        {
            if (mine == this.resizes && this.Window != null)
                this.Rebuild(paneOnly: true);
        });
    }

    /// <summary>How much wider or narrower the rows must get before the page is built again for them.</summary>
    const double RebuildAfterResize = 12;

    /// <summary>
    /// How far a scroller can scroll: its rows' height, measured now as they're laid out at its width, less its own. The
    /// AppKit head scrolls to whatever it's asked, past the end too, so a kept position is held to this.
    /// </summary>
    static double FurthestScroll(ScrollView scroller)
    {
        if (scroller.Content is not IView rows || scroller.Width <= 0 || scroller.Height <= 0)
            return 0;
        var height = rows.Measure(scroller.Width, double.PositiveInfinity).Height;
        return Math.Max(0, height - scroller.Height);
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
            foreach (var info in HostTabs.MusicButtons)
            {
                var name = info.Id;
                section.Cells.Add(Switch(this.l.ClosedNotchButtonFormat(info.Name), info.Symbol, Ui.Red, settings.PeekMusicButtons.Contains(name), on =>
                {
                    var buttons = settings.PeekMusicButtons.Where(b => b != name).ToList();
                    if (on)
                        buttons.Add(name);
                    settings.PeekMusicButtons = buttons;
                }));
            }
        }
        section.Cells.Add(Switch(this.l.NotchSounds, "speaker.wave.2.fill", Ui.Purple, settings.NotchSounds, v => settings.NotchSounds = v));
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
            },
            liquid: true);

    /// <summary>
    /// A fill's section (see the one above), for any surface: the notch closed or open, or the plate. Liquid Glass is
    /// offered only where <paramref name="liquid"/> says (the notch, closed and open; not yet the plate) and the head has it.
    /// </summary>
    TableSection FillSection(string title, string footer, Func<NotchFill> current, Action<NotchFill> save, bool liquid = false)
    {
        NotchFill Current() => current();
        void Save(NotchFill fill) => save(fill);

        // Frosted glass is only offered where the head really blurs behind the window: elsewhere it would be
        // a see-through tint, which reads badly over a busy desktop.
        var canFrost = Ui.Platform.CanFrost;
        var canLiquid = liquid && Ui.Platform.CanLiquidGlass;
        var glass = (canFrost ? " " + this.l.FrostedGlassFooter : "") + (canLiquid ? " " + this.l.LiquidGlassFooter : "");
        var section = Section(title, footer + glass);
        var fill = Current();
        // Liquid Glass saved where it isn't offered (settings brought over from a newer Mac) is black, as it's painted.
        if (fill.IsLiquidGlass && !canLiquid)
            Save(fill = NotchFill.Black);
        // Glass saved where it isn't offered (settings brought over from a Mac) becomes its tint, as a colour.
        if (fill.IsGlass && !canFrost)
            Save(fill = fill.From == Colors.Black ? NotchFill.Black : new NotchFill(NotchFillKind.Color, fill.From, fill.From));
        var (fromCell, showFromColor) = this.ColorCell(this.l.FillColour, fill.From, c => Save(Current() with { From = c }));
        var (toCell, showToColor) = this.ColorCell(this.l.FillBottom, fill.To, c => Save(Current() with { To = c }));
        var showFrom = Optional(fromCell, fill.Kind != NotchFillKind.Black);
        var showTo = Optional(toCell, fill.Kind == NotchFillKind.Gradient);
        void ShowRows(NotchFill shown)
        {
            fromCell.Title = shown.Kind switch { NotchFillKind.Gradient => this.l.FillTop, NotchFillKind.Glass or NotchFillKind.LiquidGlass => this.l.FillTint, _ => this.l.FillColour };
            showFromColor(shown.From);
            showToColor(shown.To);
            showFrom(shown.Kind != NotchFillKind.Black);
            showTo(shown.Kind == NotchFillKind.Gradient);
        }
        ShowRows(fill);

        section.Cells.Add(ChoiceCell(this.l.FillStyle, "paintbrush.fill", Ui.Pink,
            [(NotchFillKind.Black, this.l.FillBlack), (NotchFillKind.Color, this.l.FillColour), (NotchFillKind.Gradient, this.l.FillGradient), .. (canFrost ? [(NotchFillKind.Glass, this.l.FillFrostedGlass)] : Array.Empty<(NotchFillKind, string)>()), .. (canLiquid ? [(NotchFillKind.LiquidGlass, this.l.FillLiquidGlass)] : Array.Empty<(NotchFillKind, string)>())],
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
    static NotchFill Switched(NotchFill from, NotchFillKind kind) => from.IsLiquidGlass
        // Out of Liquid Glass, its tint carries on as the frosted glass's would.
        ? Switched(@from with { Kind = NotchFillKind.Glass }, kind)
        : (from.Kind, kind) switch
    {
        (_, NotchFillKind.Black) => NotchFill.Black,
        // Liquid Glass keeps a glass's tint, and starts from none (black) otherwise.
        (NotchFillKind.Glass, NotchFillKind.LiquidGlass) => new NotchFill(kind, from.From, from.From),
        (_, NotchFillKind.LiquidGlass) => new NotchFill(kind, Colors.Black, Colors.Black),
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

    (CustomCell Cell, Action<Color> Show) ColorCell(string title, Color value, Action<Color> changed)
        => SettingsKit.ColorCell(title, value, changed, this.l.HexColourHint);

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
    TableSection PeekSection(AppSettings settings, IReadOnlyList<NotchItem> items)
    {
        var section = Section(this.l.PeekTitle, this.l.PeekFooter);
        foreach (var item in items.Where(i => i.PeekSettingsOrder != null && i.IsAvailable).OrderBy(i => i.PeekSettingsOrder))
        {
            var name = item.Id;
            var cell = Switch(item.Name, item.Symbol, item.Color, settings.PeekItems.Contains(name), on =>
            {
                var turnedOn = settings.PeekItems.Where(i => i != name).ToList();
                if (on)
                    turnedOn.Add(name);
                settings.PeekItems = turnedOn;
            });
            if (item.PeekSettingsNote is { } note)
                cell.Description = note;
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
    TableSection TabsSection(AppSettings settings, IReadOnlyList<NotchTabInfo> tabs, bool widgetsSupported, TabFactory factory)
    {
        var section = Section(this.l.Tabs, this.TabsFooter(widgetsSupported));
        var rows = new List<TabRow>();
        // Ahead of the slots, so it's never one of them.
        section.Cells.Add(Switch(this.l.StripAlongBottom, "dock.rectangle", Ui.Blue, settings.TabStripAtBottom, bottom => settings.TabStripAtBottom = bottom));
        // The widget switches' column says what it is: a switch at the end of a row says nothing on its own.
        if (widgetsSupported)
        {
            var heading = Ui.Label(this.l.TabsWidgetColumn, 11, bold: true, color: Ui.Secondary);
            heading.HorizontalOptions = LayoutOptions.End;
            heading.VerticalOptions = LayoutOptions.Center;
            var head = new CustomCell { AutomationId = "TabRowsHeading", Description = "", IsSelectable = false, CustomContent = heading };
            head.GestureRecognizers.Clear();
            section.Cells.Add(head);
        }

        void Show()
        {
            var strip = settings.StripTabs.Where(n => tabs.Any(t => t.Id == n)).ToList();
            var full = strip.Count >= AppSettings.MaxStripTabs;
            var placed = strip.Select((n, i) => (Tab: tabs.First(t => t.Id == n), Place: TabPlace.Strip, Index: i))
                .Concat(tabs.Where(t => !strip.Contains(t.Id)).Select(t => (Tab: t, Place: TabPlace.All, Index: 0)))
                .ToList();
            foreach (var (row, at) in rows.Zip(placed))
                row.Show(at.Tab, at.Place, at.Index, strip.Count, full, settings.DesktopWidgets.Contains(at.Tab.Id));
            section.Title = this.l.TabsCountFormat(strip.Count, AppSettings.MaxStripTabs).ToUpper();
        }

        void Place(NotchTabInfo t, TabPlace place)
        {
            var name = t.Id;
            var nowStrip = settings.StripTabs.Where(n => n != name).ToList();
            if (place == TabPlace.Strip)
                nowStrip.Add(name);
            settings.StripTabs = nowStrip;
            Show();
        }

        void Move(NotchTabInfo t, int by)
        {
            var order = settings.StripTabs.ToList();
            var at = order.IndexOf(t.Id);
            var to = at + by;
            if (at < 0 || to < 0 || to >= order.Count)
                return;
            (order[at], order[to]) = (order[to], order[at]);
            settings.StripTabs = order;
            Show();
        }

        void Widget(NotchTabInfo t, bool on)
        {
            var name = t.Id;
            var widgets = settings.DesktopWidgets.Where(w => w != name).ToList();
            if (on)
                widgets.Add(name);
            settings.DesktopWidgets = widgets;
        }

        foreach (var slot in Enumerable.Range(0, tabs.Count))
        {
            var row = new TabRow(this.l, slot, widgetsSupported, factory.CanBeWidget, Place, Move, Widget);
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
        readonly Func<string, bool> canBeWidget;
        NotchTabInfo? tab;
        bool showing;

        public CustomCell Cell { get; }

        public TabRow(SettingsPageLocalized l, int slot, bool widgetsSupported, Func<string, bool> canBeWidget, Action<NotchTabInfo, TabPlace> place, Action<NotchTabInfo, int> move, Action<NotchTabInfo, bool> widget)
        {
            this.l = l;
            this.canBeWidget = canBeWidget;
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
            foreach (var (choice, text) in new[] { (TabPlace.Strip, l.OnTheStrip), (TabPlace.All, HostTabs.AllTabs.Name) })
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
                this.widget.IsVisible = this.canBeWidget(tab.Id);
                this.widget.IsToggled = isWidget;
                SemanticProperties.SetDescription(this.widget, this.l.TabOnDesktopFormat(tab.Name));
                ToolTipProperties.SetText(this.widget, this.l.TabWidgetTipFormat(tab.Name));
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

    /// <summary>
    /// Back up your settings to a file wherever you choose, and restore from one. A restore checks the
    /// whole file first (see <see cref="AppSettings.Verify"/>), and changes nothing unless it all passes.
    /// </summary>
    TableSection BackupSection(Chips.SettingsBackup backup, IFileDialogs dialogs, TimeProvider time)
    {
        var section = Section(this.l.BackupTitle, this.l.BackupFooter);

        // Seals your tokens, keys and identities into a backup, and opens them on a restore. Empty leaves them out.
        var password = new Entry
        {
            IsPassword = true,
            Text = backupPassword,
            BackgroundColor = Colors.Transparent,
            Placeholder = this.l.BackupPasswordPlaceholder,
            PlaceholderColor = Ui.Secondary,
            TextColor = Ui.Text,
            FontSize = 13,
            WidthRequest = 240,
            HorizontalOptions = LayoutOptions.End,
            VerticalOptions = LayoutOptions.Center
        };
        password.TextChanged += (_, e) => backupPassword = e.NewTextValue;
        section.Cells.Add(new CustomCell
        {
            Title = this.l.BackupPassword,
            Description = this.l.BackupPasswordNote,
            IconSource = Ui.SymbolSource("key.fill", 16, Ui.Yellow),
            IsSelectable = false,
            CustomContent = password
        });

        section.Cells.Add(Button(this.l.BackUpToFile, async () =>
        {
            var now = time.GetLocalNow();
            var path = await dialogs.SaveAsync(this.l.BackUpDialogTitle, $"Notcho Settings {now:yyyy-MM-dd}.json");
            if (path == null)
                return;
            try
            {
                var secret = backupPassword;
                var tokens = backup.SecretCount;
                await File.WriteAllTextAsync(path, await backup.ExportAsync(now, secret));
                var saved = this.l.BackedUpToFormat(Path.GetFileName(path));
                backupStatus = tokens == 0 ? saved
                    : String.IsNullOrEmpty(secret) ? $"{saved} {this.l.BackupSecretsLeftOutFormat(tokens)}"
                    : $"{saved} {this.l.BackupSecretsSealedFormat(tokens)}";
                backupPassword = null;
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
            var result = await RestoreAsync(backup, path, backupPassword, this.l);
            backupStatus = result.Text;
            if (result.Restored)
                backupPassword = null;
            this.Rebuild();
        }));

        if (backupStatus != null)
            section.Cells.Add(new LabelCell { Title = backupStatus, IsSelectable = false, TitleColor = Ui.Secondary });
        return section;
    }

    /// <summary>What a restore did, in words, and whether it restored anything.</summary>
    internal sealed record RestoreResult(string Text, bool Restored);

    /// <summary>
    /// Verifies the file, and only then restores it. What happened, to show under the buttons: Settings' Restore and the
    /// setup window's say the same.
    /// </summary>
    internal static async Task<RestoreResult> RestoreAsync(Chips.SettingsBackup backup, string path, string? password, Notcho.SettingsPageLocalized l)
    {
        var name = Path.GetFileName(path);
        try
        {
            var size = new FileInfo(path).Length;
            if (size > Chips.SettingsBackup.MaxBackupBytes)
                return new(l.RestoreTooBigFormat(name), false);
            var contents = backup.Verify(await File.ReadAllTextAsync(path), password);
            var count = await backup.RestoreAsync(contents);
            var restored = contents.Created is { } created
                ? l.RestoredDatedFormat(count, name, created.LocalDateTime.ToString("g"))
                : l.RestoredFormat(count, name);
            if (contents.Secrets.Count > 0)
                restored = $"{restored} {l.RestoredSecretsFormat(contents.Secrets.Count)}";
            if (contents.SecretsLeftOut)
                restored = $"{restored} {l.RestoreSecretsLeftOut}";
            return new(contents.Unknown > 0 ? $"{restored} {l.RestoreSkippedFormat(contents.Unknown)}" : restored, true);
        }
        catch (FormatException ex)
        {
            return new(l.RestoreFailedFormat(name, ex.Message), false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new(l.RestoreReadFailedFormat(name, ex.Message), false);
        }
    }

    /// <summary>Every tour, Notcho's and the chips', each with Show to run it again.</summary>
    TableSection ToursSection(TourService tours)
    {
        var section = Section(this.l.ToursTitle, this.l.ToursFooter);
        section.Cells.Add(Switch(this.l.ToursAutomatic, "sparkles", Ui.Purple, tours.Automatic, on => tours.Automatic = on));
        foreach (var tour in tours.All)
        {
            var show = new Button { Text = this.l.ShowTour, FontSize = 12, Padding = new Thickness(10, 2), VerticalOptions = LayoutOptions.Center };
            show.Clicked += (_, _) => _ = tours.RunAsync(tour);
            section.Cells.Add(new CustomCell
            {
                Title = tours.TitleOf(tour),
                IconSource = Ui.SymbolSource("sparkles", 16, Ui.Purple),
                IsSelectable = false,
                CustomContent = show
            });
        }
        return section;
    }

    /// <summary>
    /// A newer release, whenever there is one - "Don't show again" only stops the window asking. The
    /// install runs here too, its progress in the version row; a failure stays there to read.
    /// </summary>
    TableSection? UpdateSection(UpdateService updates, AppSettings settings)
    {
        if (updates.Available is not { } release)
            return null;

        var section = Section(this.l.UpdateTitle, null);
        var version = new LabelCell
        {
            Title = this.l.UpdateAvailableFormat(release.DisplayVersion),
            Description = this.UpdateStatus(updates, settings),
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

    /// <summary>
    /// Under the release's version: installing by itself now, waiting for something to end before it does, about to, or
    /// (installed by hand) the version running.
    /// </summary>
    string UpdateStatus(UpdateService updates, AppSettings settings)
    {
        if (updates.IsInstalling)
            return this.l.Installing;
        if (updates.WaitingOn is { Length: > 0 } reason)
            return this.l.UpdateWaitingFormat(reason);
        if (updates.WaitingOn != null || (settings.UpdateAutomatically && updates.Available?.Version != settings.SkippedUpdate))
            return this.l.UpdateInstallsByItself;
        return this.l.YouHaveFormat(updates.CurrentVersion);
    }

    // ---------------------------------------------------------------------------------------------
    // Toasts
    // ---------------------------------------------------------------------------------------------

    /// <summary>How long a toast stays up.</summary>
    static readonly TimeSpan ToastFor = TimeSpan.FromSeconds(4);

    /// <summary>
    /// The toast showing, and until when: kept here rather than on a page, because the page is made afresh to show a change
    /// and a toast is often raised just as that happens. Each new page shows what's left of it.
    /// </summary>
    static (string Text, SettingsToastKind Kind, DateTimeOffset Until, int Id)? toastShowing;
    static int toastIds;

    /// <summary>The toast at the foot of the pane, over the rows: drawn only while there's one to show, and never in the mouse's way.</summary>
    readonly Border toast = new()
    {
        IsVisible = false,
        Opacity = 0,
        InputTransparent = true,
        HorizontalOptions = LayoutOptions.Center,
        VerticalOptions = LayoutOptions.End,
        Margin = new Thickness(24, 0, 24, 22),
        Padding = new Thickness(14, 10),
        StrokeThickness = 1,
        Stroke = Ui.Separator,
        StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 12 },
        BackgroundColor = Ui.Raised,
        Shadow = new Shadow { Brush = Colors.Black, Opacity = 0.35f, Radius = 14, Offset = new Point(0, 4) }
    };

    /// <summary>The Settings page on screen now, if any: what a toast raised from outside a page (a DevFlow action) shows on.</summary>
    static SettingsPage? onScreen;

    /// <summary>Shows a toast in the Settings window, if it's open: for DevFlow, to see one without a pairing to fail.</summary>
    internal static bool Toast(string text, SettingsToastKind kind)
    {
        if (onScreen is not { } page)
            return false;
        page.ShowToast(text, kind);
        return true;
    }

    /// <summary>Picks a page in the Settings window, if it's open, just as a click in its sidebar does: for DevFlow.</summary>
    internal static bool Pick(string id)
    {
        if (onScreen is not { } page)
            return false;
        page.ShowCategory(id);
        return true;
    }

    void ShowToast(string text, SettingsToastKind kind)
    {
        var id = ++toastIds;
        toastShowing = (text, kind, DateTimeOffset.UtcNow + ToastFor, id);
        this.DrawToast(fadeIn: true);
    }

    /// <summary>The toast showing now, if any, for what's left of its time; then gone, unless a newer one has taken its place.</summary>
    void DrawToast(bool fadeIn)
    {
        if (toastShowing is not { } shown || shown.Until <= DateTimeOffset.UtcNow)
            return;
        var (symbol, tint) = shown.Kind switch
        {
            SettingsToastKind.Success => ("checkmark.circle.fill", Ui.Green),
            SettingsToastKind.Error => ("xmark.circle.fill", Ui.Red),
            _ => ("info.circle.fill", Ui.Blue)
        };
        var label = Ui.Label(shown.Text, 13, color: Ui.Text);
        label.LineBreakMode = LineBreakMode.WordWrap;
        label.MaxLines = 3;
        label.VerticalOptions = LayoutOptions.Center;
        this.toast.Content = new HorizontalStackLayout
        {
            Spacing = 10,
            Children = { Ui.Symbol(symbol, 16, tint).CenteredVertically(), label }
        };
        this.toast.IsVisible = true;
        if (fadeIn)
            _ = this.toast.FadeToAsync(1, 160);
        else
            this.toast.Opacity = 1;
        var left = shown.Until - DateTimeOffset.UtcNow;
        this.Dispatcher.DispatchDelayed(left, async () =>
        {
            if (toastShowing?.Id != shown.Id)
                return;
            toastShowing = null;
            await this.toast.FadeToAsync(0, 200);
            this.toast.IsVisible = false;
        });
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        onScreen = this;
        // A toast raised as the page before this one was being replaced: what's left of it.
        this.DrawToast(fadeIn: false);
        this.updates.Changed += this.OnUpdatesChanged;
        this.notches.DisplaysChanged += this.OnDisplaysChanged;
        this.ChipPagesAppearing();
        // Found while the page was away.
        this.OnUpdatesChanged(this, EventArgs.Empty);
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        if (onScreen == this)
            onScreen = null;
        this.updates.Changed -= this.OnUpdatesChanged;
        this.notches.DisplaysChanged -= this.OnDisplaysChanged;
        this.ChipPagesDisappearing();
    }

    /// <summary>The chip's page showing, and any drawn on Settings' own page showing, are told it's on screen.</summary>
    void ChipPagesAppearing()
    {
        this.chipPage?.Appearing(this.host);
        foreach (var part in this.shownFolded)
            part.Appearing(this.host);
    }

    void ChipPagesDisappearing()
    {
        this.chipPage?.Disappearing();
        foreach (var part in this.shownFolded)
            part.Disappearing();
    }

    /// <summary>A display plugged in or out: the Displays section lists what's connected now.</summary>
    void OnDisplaysChanged(object? sender, EventArgs e)
    {
        if (category == CorePages.Notch)
            this.Dispatcher.Dispatch(() => this.Rebuild());
    }

    void OnUpdatesChanged(object? sender, EventArgs e)
    {
        if (this.updates.Available?.Version != this.shownUpdate || this.updates.WaitingOn != this.shownWaiting)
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
    /// <summary>The feedback chip's Settings page (Notcho.Feedback's FeedbackPage.PageId), which About opens.</summary>
    const string FeedbackPageId = "Feedback";

    TableSection AboutSection(IPlatformShell shell, UpdateService updates, AppSettings settings)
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

            // Previews: betas offered as updates too. Turning it on or off looks again at once, so a preview shows up (or
            // goes) without waiting for the hourly check.
            var previews = Switch(this.l.UpdatePreviews, "sparkles", Ui.Purple, settings.UpdatePreviews, on =>
            {
                settings.UpdatePreviews = on;
                _ = updates.CheckAsync();
            });
            previews.Description = this.l.UpdatePreviewsNote;
            section.Cells.Add(previews);

            // Turning it on doesn't install at once: the update waits a minute, then for nothing to be going on.
            var automatic = Switch(this.l.UpdateAutomatically, "arrow.triangle.2.circlepath", Ui.Green, settings.UpdateAutomatically, on =>
            {
                settings.UpdateAutomatically = on;
                updates.ConsiderAutoInstall();
            });
            automatic.Description = this.l.UpdateAutomaticallyNote;
            section.Cells.Add(automatic);
        }
        // The feedback chip's page, by its id (Core never references a chip), where this build has it.
        if (this.chipPages.Any(p => p.Id == FeedbackPageId))
        {
            section.Cells.Add(new CommandCell
            {
                Title = this.l.SendFeedback,
                IconSource = Ui.SymbolSource("bubble.left.and.bubble.right.fill", 16, Ui.Blue),
                AutomationId = "SendFeedback",
                Command = new Command(() => this.ShowCategory(FeedbackPageId))
            });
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
        section.Cells.Add(new CommandCell
        {
            Title = this.l.Licenses,
            Description = this.l.LicensesRowNote,
            IconSource = Ui.SymbolSource("doc.text", 16, Ui.Green),
            AutomationId = "OpenSourceLicenses",
            Command = new Command(() => this.ShowCategory(CorePages.Licenses))
        });
        return section;
    }

    /// <summary>
    /// Quitting, near the top of General - the first thing Settings shows. With no Dock or menu-bar icon, Settings is
    /// the only way out, so it shouldn't be hidden at the end with the version and credits.
    /// </summary>
    ButtonCell QuitButton(IPlatformShell shell)
    {
        var quit = Button(this.l.QuitNotcho, shell.Quit);
        quit.ButtonTextColor = Ui.Red;
        return quit;
    }

    // ---------------------------------------------------------------------------------------------
    // Search
    // ---------------------------------------------------------------------------------------------

    /// <summary>
    /// Everything the search finds: Settings' own pages and every chip's, by title and keywords, then every tab this
    /// platform can show, by name and keywords, opening its chip's page, or Tabs (where it's turned on) for one without.
    /// Capture and Mirror have no page of their own, so they're found through their tabs.
    /// </summary>
    IReadOnlyList<SettingsSearchEntry> SearchEntries(ChipRegistry chips, IServiceProvider services)
    {
        var pages = this.CategoryInfo()
            .Append((Category: CorePages.Licenses, Name: this.l.Licenses))
            .Select(c => new SettingsSearchEntry(c.Name, c.Category, this.KeywordsOf(c.Category)));
        var tabs = chips.Tabs
            .Where(t => t.Options.IsAvailable(services))
            .Select(t => new SettingsSearchEntry(t.Options.Name(services), this.PageOf(chips, t.ChipId), t.Options.Keywords(services)));
        return SettingsSearch.Merge(pages.Concat(tabs));
    }

    /// <summary>The words a Settings page is found by, besides its title.</summary>
    string KeywordsOf(string page) => page switch
    {
        CorePages.General => this.l.GeneralKeywords + ", " + this.l.AboutKeywords,
        CorePages.Notch => this.l.NotchKeywords,
        CorePages.Tabs => this.l.TabsKeywords,
        // With the words, and names, of what's part of it.
        CorePages.Plate => String.Join(", ", this.foldedPages.SelectMany(p => new[] { p.Title, p.Keywords }).Prepend(this.l.PlateKeywords).Where(w => w.Length > 0)),
        CorePages.Licenses => this.l.LicensesKeywords,
        _ => this.chipPages.FirstOrDefault(p => p.Id == page)?.Keywords ?? ""
    };

    /// <summary>The page a chip's tab opens from the search: the chip's own page, or Tabs where it has none.</summary>
    string PageOf(ChipRegistry chips, string chipId)
    {
        var types = chips.Running.Where(c => c.Id == chipId).SelectMany(c => c.SettingsPages).ToList();
        return this.chipPages.FirstOrDefault(p => types.Contains(p.GetType()))?.Id
            ?? this.foldedPages.FirstOrDefault(p => types.Contains(p.GetType()))?.FoldsInto
            ?? CorePages.Tabs;
    }

    /// <summary>Opens a result's page, keeping the search so the other results are still there to look through.</summary>
    void OpenResult(SettingsSearchEntry entry)
    {
        searchPicked = entry.Name;
        category = Page(entry.Page);
        Viewed();
        this.Rebuild(keepScroll: false, paneOnly: true);
    }

    /// <summary>
    /// A chip page's symbol: its own, or the tab of the same id (a chip's page is named for its tab), or else its own
    /// chip's first tab, or a gear.
    /// </summary>
    static string SymbolOf(ChipRegistry chips, ChipSettingsPage page)
        => page.Symbol
            ?? chips.Tab(page.Id)?.Options.Symbol
            ?? chips.Running.FirstOrDefault(c => c.SettingsPages.Contains(page.GetType()))?.Tabs.FirstOrDefault()?.Options.Symbol
            ?? "gearshape.fill";

    /// <summary>Every category: Settings' own pages, then each feature's.</summary>
    IEnumerable<(string Category, string Name)> CategoryInfo() => this.CorePageInfo().Concat(this.FeaturePageInfo());

    /// <summary>
    /// Settings' own pages, always first and in this order: General (with what was About at its end), Notch, Tabs, and the
    /// Plate where the head has one. They're Notcho's, not a feature's, so no chip can push them about.
    /// </summary>
    IEnumerable<(string Category, string Name)> CorePageInfo() => new (string Category, string Name)[]
    {
        (CorePages.General, this.l.General),
        (CorePages.Notch, this.l.Notch),
        (CorePages.Tabs, this.l.Tabs),
        (CorePages.Plate, this.l.CategoryPlate)
    }.Where(c => c.Category != CorePages.Plate || this.plateAvailable);

    /// <summary>The features' pages under their sidebar groups, in the order the sidebar lists them (see <see cref="SettingsLayout.Groups"/>).</summary>
    IReadOnlyList<(SettingsGroup Group, IReadOnlyList<SettingsSidebarPage> Pages)> FeatureGroups()
        => SettingsLayout.Groups(this.chipPages.Select(p => new SettingsSidebarPage(p.Id, p.Title, p.Group)), CultureInfo.CurrentUICulture);

    /// <summary>Each feature's page, in the sidebar's order.</summary>
    IEnumerable<(string Category, string Name)> FeaturePageInfo()
        => this.FeatureGroups().SelectMany(g => g.Pages).Select(p => (p.Id, p.Title));

    /// <summary>The next Settings page opens on a category: for automation in debug builds.</summary>
    internal static void StartOn(string next) => category = Page(next);

    /// <summary>The page to show for an id: General for About, which is part of General now; any other as it is.</summary>
    internal static string Page(string id) => id == CorePages.About ? CorePages.General : foldedInto.GetValueOrDefault(id, id);

    /// <summary>Shows another category: a fresh page, from the top.</summary>
    void ShowCategory(string next)
    {
        next = Page(next);
        if (next == category)
            return;
        category = next;
        Viewed();
        this.Rebuild(keepScroll: false, paneOnly: true);
    }

    /// <summary>Says which page Settings shows, for usage: when it opens, and when another page is picked.</summary>
    internal static void Viewed() => Usage.Screen($"settings/{category}");

    /// <param name="keepScroll">The fresh page carries on from where this one was scrolled to.</param>
    /// <param name="paneOnly">
    /// Only the pane can have changed (another page picked, the window resized), never the sidebar: where the head allows
    /// it (see <see cref="SwapsPaneInPlace"/>), only the pane is built again.
    /// </param>
    void Rebuild(bool keepScroll = true, bool paneOnly = false)
    {
        // The fresh page reads from settings, so an edit still in its debounce (a script) goes there first.
        this.chipPage?.Flush();
        foreach (var part in this.shownFolded)
            part.Flush();
        keptScroll = null;
        if (keepScroll && this.table.Content is ScrollView scroller)
            keptScroll = scroller.ScrollY;
        if (paneOnly && SwapsPaneInPlace && this.Window != null && !this.pagesChanged())
        {
            this.SwapPane();
            return;
        }
        keptSidebarScroll = this.sidebarScroll?.ScrollY;
        if (this.Window is { } window && IPlatformApplication.Current?.Services.GetService<SettingsPage>() is { } fresh)
            window.Page = fresh;
    }

    /// <summary>
    /// The pane is built again in place, rather than the whole window, on Windows and macOS: a fresh page meant the
    /// sidebar's rows (every page and every search result, each a rounded border, a tile and its symbol) made, decoded and
    /// laid out again on every click, which was slow on Windows and blinked the whole window on a Mac. The AppKit head
    /// never realises rows added to a table already on screen, but a pane is a whole new table, which it does; GTK is untried.
    /// </summary>
    static readonly bool SwapsPaneInPlace = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS();

    /// <summary>The longest an old pane covers the new one, should the new one's rows never say they're in.</summary>
    static readonly TimeSpan LongestCover = TimeSpan.FromMilliseconds(400);

    /// <summary>Takes away the old pane still covering the new one, while there is one (see <see cref="SwapPane"/>).</summary>
    Action? uncover;

    /// <summary>
    /// Puts a freshly built pane where the old one was, tells the chip pages it's going from and to, and marks the page
    /// showing in the sidebar. The table only draws its rows a moment after it's on screen, so the old pane stays over the
    /// new one until they're in: the rows change at once, rather than by way of an empty pane.
    /// </summary>
    void SwapPane()
    {
        this.ChipPagesDisappearing();
        // The toast is the page's, not the pane's: it moves to the new one (a view with a parent can't be added again).
        (this.toast.Parent as Layout)?.Remove(this.toast);
        var old = this.pane;
        this.pane = this.buildPane();
        // Picked again before the last swap was done: only the pane on top is needed to cover this one.
        this.uncover?.Invoke();
        old.InputTransparent = true;
        var uncovered = false;
        void Uncover()
        {
            if (uncovered)
                return;
            uncovered = true;
            this.uncover = null;
            this.root.Remove(old);
        }
        this.uncover = Uncover;
        // After the dispatches the pane makes itself once its rows are in: rounding, measuring and scrolling them.
        this.table.ModelChanged += (_, _) => this.Dispatcher.Dispatch(() => this.Dispatcher.Dispatch(() => this.Dispatcher.Dispatch(Uncover)));
        this.Dispatcher.DispatchDelayed(LongestCover, Uncover);
        this.root.Insert(0, this.pane.At(column: 2));
        this.ChipPagesAppearing();
        this.sidebarMarked?.Invoke();
    }
}

/// <summary>Settings' own pages, first in the sidebar. Chips' pages go by their own ids.</summary>
static class CorePages
{
    public const string General = "General";
    public const string Notch = "Notch";
    public const string Tabs = "Tabs";
    public const string Plate = "Plate";
    /// <summary>No page of its own any more (it's the end of General), kept so an old link to it opens General.</summary>
    public const string About = "About";
    /// <summary>
    /// Open source licenses: opened from the end of General rather than listed in the sidebar, which marks General while
    /// it shows (see <see cref="SettingsPage.SidebarPage"/>).
    /// </summary>
    public const string Licenses = "Licenses";
}
