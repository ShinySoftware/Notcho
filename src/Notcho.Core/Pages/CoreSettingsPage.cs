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
/// One of Notcho's own pages of Settings (<see cref="CorePages"/>): what isn't any one feature's. Built like a feature's,
/// so the open notch shows it in its panel, and the Settings window (Windows and Linux) in its pane.
/// </summary>
/// <remarks>
/// Rows of the table that edit in place: the picker and number cells open a dialog, and dialogs don't paint on the AppKit
/// head.
/// </remarks>
sealed partial class CoreSettingsPage : ChipSettingsPage
{
    /// <summary>What the last backup or restore did, said under the Backup section's buttons.</summary>
    static string? backupStatus;
    /// <summary>The password typed for the next backup or restore; forgotten once it's been used.</summary>
    static string? backupPassword;

    readonly string id;
    readonly IServiceProvider services;
    readonly SettingsPageLocalized l;
    readonly AppSettings settings;
    readonly UpdateService updates;
    readonly Notches notches;
    readonly NotchoPlate plate;
    readonly ChipRegistry chips;
    readonly ILauncher launcher;
    /// <summary>The keys Notcho can watch from other apps, for the menu's shortcut; null on a head without them.</summary>
    readonly IGlobalKey? globalKey;
    /// <summary>The release the Update section was built for, so only a different one builds the page again.</summary>
    string? shownUpdate;
    /// <summary>What an automatic update was waiting on when the page was built, so a change says so.</summary>
    string? shownWaiting;
    /// <summary>Where the page shows; set as it's built.</summary>
    SettingsPageHost host = null!;

    /// <param name="id">One of <see cref="CorePages"/>; anything else is General, where an old link to About goes.</param>
    public CoreSettingsPage(string id, IServiceProvider services)
    {
        this.id = Known(id);
        this.services = services;
        this.l = services.GetRequiredService<SettingsPageLocalized>();
        this.settings = services.GetRequiredService<AppSettings>();
        this.updates = services.GetRequiredService<UpdateService>();
        this.notches = services.GetRequiredService<Notches>();
        this.plate = services.GetRequiredService<NotchoPlate>();
        this.chips = services.GetRequiredService<ChipRegistry>();
        this.launcher = services.GetRequiredService<ILauncher>();
        this.globalKey = services.GetServices<IGlobalKey>().FirstOrDefault();
    }

    /// <summary>The page to show for one of Notcho's ids: General for About, which is part of General now, and for one that isn't a page.</summary>
    static string Known(string id) => id is CorePages.Notch or CorePages.Tabs or CorePages.Plate or CorePages.Licenses or CorePages.More ? id : CorePages.General;

    public override string Id => this.id;

    public override string Title => this.id switch
    {
        CorePages.Notch => this.l.Notch,
        CorePages.Tabs => this.l.Tabs,
        CorePages.Plate => this.l.CategoryPlate,
        CorePages.Licenses => this.l.Licenses,
        CorePages.More => this.l.More,
        _ => this.l.General
    };

    /// <summary>The search finds these through <see cref="CorePages.AskPages"/> instead.</summary>
    public override string Keywords => "";

    /// <summary>The plate's only where the head has one.</summary>
    public override bool IsShown => this.id != CorePages.Plate || this.plate.IsSupported;

    public override void Build(IList<TableSection> sections, SettingsPageHost page)
    {
        this.host = page;
        this.shownUpdate = this.updates.Available?.Version;
        this.shownWaiting = this.updates.WaitingOn;
        switch (this.id)
        {
            case CorePages.Notch:
                // Only with a choice to make: a second display connected.
                if (this.DisplaysSection(this.settings, this.notches) is { } displays)
                    sections.Add(displays);
                // Only where there's a display to move it on: one without a camera notch.
                if (this.PositionSection(this.settings, this.notches) is { } position)
                    sections.Add(position);
                sections.Add(this.NotchSection(this.settings));
                foreach (var quick in this.QuickToolsSections())
                    sections.Add(quick);
                sections.Add(this.FillSection(this.settings, closed: true));
                sections.Add(this.FillSection(this.settings, closed: false));
                sections.Add(this.StandInSection(this.settings));
                sections.Add(this.PeekSection(this.settings, this.chips.Items()));
                break;
            case CorePages.Tabs:
                sections.Add(this.TabsSection(this.settings, this.notches.AvailableTabs, this.services.GetRequiredService<DesktopWidgets>().IsSupported, this.services.GetRequiredService<TabFactory>()));
                break;
            case CorePages.Plate:
                this.AddPlateSections(sections, this.settings, this.plate, this.notches, this.chips.Items());
                break;
            case CorePages.Licenses:
                this.AddLicenseSections(sections);
                break;
            case CorePages.More:
                this.AddMoreSections(sections);
                break;
            default:
                this.AddGeneralSections(sections);
                break;
        }
    }

    void AddGeneralSections(IList<TableSection> sections)
    {
        var shell = this.services.GetRequiredService<IPlatformShell>();
        var tours = this.services.GetRequiredService<TourService>();
        // A pending update comes first.
        if (this.UpdateSection(this.updates, this.settings) is { } update)
            sections.Add(update);
        sections.Add(this.GeneralSection(this.services.GetRequiredService<IAppStartupInstaller>(), shell));
        sections.Add(this.LanguageSection(this.settings));
        // Those a chip shows on its own page (the calendar's, the contacts') are there instead.
        var shown = this.chips.SettingsPages().Where(p => p.IsShown).Select(p => p.Id).ToList();
        if (this.chips.PermissionsOn(null, shown).Where(p => p.IsSupported).ToList() is { Count: > 0 } permissions)
            sections.Add(PermissionsSection(permissions, this.l.PermissionsFooter, this.host.RebuildPage));
        sections.Add(this.BackupSection(this.services.GetRequiredService<SettingsBackup>(), this.services.GetRequiredService<IFileDialogs>(), this.services.GetRequiredService<TimeProvider>()));
        if (tours.IsSupported && tours.All.Count > 0)
            sections.Add(this.ToursSection(tours));
        sections.Add(this.AboutSection(shell, this.updates, this.settings));
    }

    public override void Appearing(SettingsPageHost page)
    {
        if (this.id == CorePages.General)
        {
            this.updates.Changed += this.OnUpdatesChanged;
            // Found while the page was away.
            this.OnUpdatesChanged(this, EventArgs.Empty);
        }
        else if (this.id == CorePages.Notch)
            this.notches.DisplaysChanged += this.OnDisplaysChanged;
    }

    public override void Disappearing()
    {
        this.updates.Changed -= this.OnUpdatesChanged;
        this.notches.DisplaysChanged -= this.OnDisplaysChanged;
    }

    /// <summary>A display plugged in or out: the Displays section lists what's connected now.</summary>
    void OnDisplaysChanged(object? sender, EventArgs e) => this.host.Dispatcher.Dispatch(this.host.RebuildPage);

    void OnUpdatesChanged(object? sender, EventArgs e)
    {
        if (this.updates.Available?.Version != this.shownUpdate || this.updates.WaitingOn != this.shownWaiting)
            this.host.Dispatcher.Dispatch(this.host.RebuildPage);
    }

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
        section.Cells.Add(ChoiceCell(this.l.PanelBar, "magnifyingglass", Ui.Blue, [(false, this.l.PanelBarTop), (true, this.l.PanelBarBottom)], settings.PanelBarAtBottom, v => settings.PanelBarAtBottom = v));
        var motion = ChoiceCell(this.l.NotchMotion, "drop.fill", Ui.Teal, [(AppSettings.NotchMotionSlide, this.l.NotchMotionSlide), (AppSettings.NotchMotionPour, this.l.NotchMotionPour)],
            settings.NotchMotion == AppSettings.NotchMotionPour ? AppSettings.NotchMotionPour : AppSettings.NotchMotionSlide, v => settings.NotchMotion = v);
        section.Cells.Add(motion);
        var menu = Switch(this.l.MenuButton, "square.grid.3x3", Ui.Yellow, settings.NotchMenuButton, v => settings.NotchMenuButton = v);
        menu.Description = this.l.MenuButtonNote;
        section.Cells.Add(menu);
        if (this.globalKey is { CanWatchShortcuts: true } keys)
        {
            var mac = OperatingSystem.IsMacOS();
            List<(string Value, string Text)> choices = [("", this.l.MenuKeyNone)];
            choices.AddRange(AppSettings.NotchMenuKeyChoices.Select(k => (k, KeyShortcuts.Parse(k) is { } shortcut ? KeyShortcuts.Label(shortcut, mac) : k)));
            section.Cells.Add(ChoiceCell(this.l.MenuKey, "keyboard", Ui.Purple, choices, settings.NotchMenuKey, value =>
            {
                settings.NotchMenuKey = value;
                // The system has to let Notcho see keys pressed in other apps first.
                if (value != "" && !keys.IsTrusted)
                    keys.RequestTrust();
            }));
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
    /// The quick tools other features offer (a screenshot, a pen), a section for each feature's, each tool put under every
    /// tab, on the closed notch, both or neither. None when no feature here offers one.
    /// </summary>
    IEnumerable<TableSection> QuickToolsSections()
    {
        var quick = this.services.GetRequiredService<QuickToolsService>();
        List<(QuickToolPlace Value, string Text)> choices =
        [
            (QuickToolPlace.Off, this.l.QuickToolOff),
            (QuickToolPlace.Bar, this.l.QuickToolBar),
            (QuickToolPlace.Notch, this.l.QuickToolNotch),
            (QuickToolPlace.Bar | QuickToolPlace.Notch, this.l.QuickToolBoth)
        ];
        var all = quick.All;
        for (var i = 0; i < all.Count; i++)
        {
            var (source, tools) = all[i];
            // The footer once, under the last.
            var footer = i < all.Count - 1 ? null : this.settings.ClickToOpen ? this.l.QuickToolsFooter : this.l.QuickToolsHoverFooter;
            var section = Section(this.l.QuickToolsTitleFormat(source.Name), footer);
            foreach (var tool in tools)
            {
                var id = tool.Id;
                section.Cells.Add(ChoiceCell(tool.Name, tool.Symbol, tool.Tint, choices, quick.PlaceOf(id), place => quick.SetPlace(id, place)));
            }
            yield return section;
        }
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
        var showFrom = Optional(fromCell, fill.Kind is not (NotchFillKind.Black or NotchFillKind.Paper));
        var showTo = Optional(toCell, fill.Kind == NotchFillKind.Gradient);
        void ShowRows(NotchFill shown)
        {
            fromCell.Title = shown.Kind switch { NotchFillKind.Gradient => this.l.FillTop, NotchFillKind.Glass or NotchFillKind.LiquidGlass or NotchFillKind.Clear or NotchFillKind.Smoke => this.l.FillTint, _ => this.l.FillColour };
            showFromColor(shown.From);
            showToColor(shown.To);
            showFrom(shown.Kind is not (NotchFillKind.Black or NotchFillKind.Paper));
            showTo(shown.Kind == NotchFillKind.Gradient);
        }
        ShowRows(fill);

        section.Cells.Add(ChoiceCell(this.l.FillStyle, "paintbrush.fill", Ui.Pink,
            [(NotchFillKind.Black, this.l.FillBlack), (NotchFillKind.Color, this.l.FillColour), (NotchFillKind.Gradient, this.l.FillGradient), .. (canFrost ? [(NotchFillKind.Glass, this.l.FillFrostedGlass)] : Array.Empty<(NotchFillKind, string)>()), .. (canLiquid ? [(NotchFillKind.LiquidGlass, this.l.FillLiquidGlass)] : Array.Empty<(NotchFillKind, string)>()),
                // Clear needs a blur to be seen through; Smoke and Paper are painted on every head (see NotchFill.For).
                .. (canFrost ? [(NotchFillKind.Clear, this.l.FillClear)] : Array.Empty<(NotchFillKind, string)>()), (NotchFillKind.Smoke, this.l.FillSmoke), (NotchFillKind.Paper, this.l.FillPaper)],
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
        : from.Kind is NotchFillKind.Clear or NotchFillKind.Smoke or NotchFillKind.Paper && kind is not (NotchFillKind.Clear or NotchFillKind.Smoke or NotchFillKind.Paper)
        // Out of the looks, as if from black: their tints are their own.
        ? Switched(NotchFill.Black, kind)
        : (from.Kind, kind) switch
    {
        // The looks start from their own tint.
        (_, NotchFillKind.Clear) => NotchFill.SeeThrough,
        (_, NotchFillKind.Smoke) => NotchFill.Smoked,
        (_, NotchFillKind.Paper) => NotchFill.PaperFill,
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

        // A part (Units of Calculator) is a favourite only as its host is, so it has a row here only for its widget, last.
        var leads = tabs.Where(t => t.PartOf == null).ToList();
        var parts = widgetsSupported ? tabs.Where(t => t.PartOf != null).ToList() : [];

        void Show()
        {
            var strip = NotchTabInfo.Leads(settings.StripTabs, tabs).Where(n => leads.Any(t => t.Id == n)).ToList();
            var placed = strip.Select((n, i) => (Tab: leads.First(t => t.Id == n), Place: TabPlace.Strip, Index: i))
                .Concat(leads.Where(t => !strip.Contains(t.Id)).Select(t => (Tab: t, Place: TabPlace.All, Index: 0)))
                .Concat(parts.Select(t => (Tab: t, Place: TabPlace.Part, Index: 0)))
                .ToList();
            foreach (var (row, at) in rows.Zip(placed))
                row.Show(at.Tab, at.Place, at.Index, strip.Count, settings.DesktopWidgets.Contains(at.Tab.Id));
            section.Title = this.l.TabsCountFormat(strip.Count).ToUpper();
        }

        void Place(NotchTabInfo t, TabPlace place)
        {
            var name = t.Id;
            var nowStrip = NotchTabInfo.Leads(settings.StripTabs, tabs).Where(n => n != name).ToList();
            if (place == TabPlace.Strip)
                nowStrip.Add(name);
            settings.StripTabs = nowStrip;
            Show();
        }

        void Move(NotchTabInfo t, int by)
        {
            var order = NotchTabInfo.Leads(settings.StripTabs, tabs).ToList();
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

        foreach (var slot in Enumerable.Range(0, leads.Count + parts.Count))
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
        readonly HorizontalStackLayout track;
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
            foreach (var (choice, text) in new[] { (TabPlace.Strip, l.OnTheStrip), (TabPlace.All, l.InItsGroup) })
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
            this.track = track;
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
        public void Show(NotchTabInfo tab, TabPlace place, int index, int stripCount, bool isWidget)
        {
            this.showing = true;
            this.tab = tab;
            this.Cell.Title = tab.Name;
            this.Cell.IconSource = Ui.SymbolSource(tab.Symbol, 16, Ui.Teal);

            this.track.IsVisible = place != TabPlace.Part;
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
        All,
        /// <summary>A part of another tab: only its widget switch.</summary>
        Part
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
            this.host.RebuildPage();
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
            this.host.RebuildPage();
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
        // Where the head doesn't install (Windows, Linux), the button opens the release's download in the browser.
        var install = Button(updates.OpensDownload ? this.l.DownloadInBrowser : this.l.InstallAndRestart, () => { });
        install.Command = new Command(async () =>
        {
            if (updates.OpensDownload)
            {
                try
                {
                    await updates.InstallAsync(new Progress<double>(_ => { }));
                }
                catch (Exception ex)
                {
                    version.Description = this.l.InstallFailedFormat(ex.Message);
                }
                return;
            }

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
        if (updates.WaitingOn != null || (!updates.OpensDownload && settings.UpdateAutomatically && updates.Available?.Version != settings.SkippedUpdate))
            return this.l.UpdateInstallsByItself;
        return this.l.YouHaveFormat(updates.CurrentVersion);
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

            // Turning it on doesn't install at once: the update waits a minute, then for nothing to be going on. Not where
            // a release is downloaded in the browser, which nothing does by itself.
            if (!updates.OpensDownload)
            {
                var automatic = Switch(this.l.UpdateAutomatically, "arrow.triangle.2.circlepath", Ui.Green, settings.UpdateAutomatically, on =>
                {
                    settings.UpdateAutomatically = on;
                    updates.ConsiderAutoInstall();
                });
                automatic.Description = this.l.UpdateAutomaticallyNote;
                section.Cells.Add(automatic);
            }
        }
        // The feedback chip's page, by its id (Core never references a chip), where this build has it.
        if (this.services.GetRequiredService<ChipRegistry>().SettingsPages().Any(p => p.IsShown && p.Id == FeedbackPageId))
        {
            section.Cells.Add(new CommandCell
            {
                Title = this.l.SendFeedback,
                IconSource = Ui.SymbolSource("bubble.left.and.bubble.right.fill", 16, Ui.Blue),
                AutomationId = "SendFeedback",
                Command = new Command(() => this.host.ShowPage(FeedbackPageId))
            });
        }
        section.Cells.Add(new CommandCell
        {
            Title = this.l.NotchoWebsite,
            ValueText = "shinysoftware.github.io/Notcho",
            IconSource = Ui.SymbolSource("globe", 16, Ui.Orange),
            Command = new Command(() => _ = this.launcher.OpenAsync("https://shinysoftware.github.io/Notcho/"))
        });
        section.Cells.Add(new CommandCell
        {
            Title = this.l.StarOnGitHub,
            ValueText = "github.com/ShinySoftware/Notcho",
            IconSource = Ui.SymbolSource("star.fill", 16, Ui.Yellow),
            Command = new Command(() => _ = this.launcher.OpenAsync("https://github.com/ShinySoftware/Notcho"))
        });
        section.Cells.Add(new CommandCell
        {
            Title = "ShinySoft Technologies",
            ValueText = "shinysoft.biz",
            IconSource = Ui.SymbolSource("sparkles", 16, Ui.Yellow),
            Command = new Command(() => _ = this.launcher.OpenAsync("https://shinysoft.biz"))
        });
        section.Cells.Add(new CommandCell
        {
            Title = "Shiny .NET",
            ValueText = "shinylib.net",
            IconSource = Ui.SymbolSource("shippingbox.fill", 16, Ui.Purple),
            Command = new Command(() => _ = this.launcher.OpenAsync("https://www.shinylib.net"))
        });
        section.Cells.Add(new CommandCell
        {
            Title = this.l.Licenses,
            Description = this.l.LicensesRowNote,
            IconSource = Ui.SymbolSource("doc.text", 16, Ui.Green),
            AutomationId = "OpenSourceLicenses",
            Command = new Command(() => this.host.ShowPage(CorePages.Licenses))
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
}

