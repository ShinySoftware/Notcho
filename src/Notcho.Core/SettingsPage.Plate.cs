using Notcho.Services;
using Notcho.Views;
using CustomCell = Shiny.Maui.Controls.Cells.CustomCell;
using TableSection = Shiny.Maui.Controls.Sections.TableSection;

using Notcho.Chips;
using static Notcho.Chips.SettingsKit;

namespace Notcho;

/// <summary>
/// Settings ▸ Plate: the Notcho Plate, a bar of tiles along an edge of the screen. Turned on here, put on an edge, placed, given
/// a window mode, a size and a colour, and its tiles picked and put in order. Only where the platform has a plate.
/// </summary>
public sealed partial class SettingsPage
{
    /// <summary>Opens on Plate: from the plate's gear.</summary>
    internal static void StartOnPlate() => category = CorePages.Plate;

    /// <summary>The plate the sections below are for, by id: today's until another is picked or added.</summary>
    static string editingPlate = PlateSettings.FirstId;

    /// <summary>Settings ▸ Plate opens on this plate next: from an added plate's gear.</summary>
    internal static void EditPlate(string id) => editingPlate = id;

    void AddPlateSections(IList<TableSection> sections, AppSettings settings, NotchoPlates plates, Notches notches, IReadOnlyList<NotchItem> items)
    {
        var all = plates.All;
        var spec = all.FirstOrDefault(p => p.Id == editingPlate) ?? plates.First.Settings;
        sections.Add(this.PlateSection(settings, plates, spec, items));
        sections.Add(this.PlatePositionSection(spec, plates.First, all));
        sections.Add(this.PlateLookSection(spec, notches));
        sections.Add(this.FillSection(this.l.PlateColourTitle, this.l.PlateColourFooter, () => spec.Fill, fill => spec.Fill = fill));
        sections.Add(this.PlateTilesSection(spec, items));
    }

    /// <summary>Plate 1, Plate 2: today's plate is the first, an added one by the number in its id.</summary>
    string PlateName(IPlateSettings plate)
        => this.l.PlateNumberFormat(plate.Id == PlateSettings.FirstId ? "1" : plate.Id.Replace("plate-", "", StringComparison.Ordinal));

    TableSection PlateSection(AppSettings settings, NotchoPlates plates, IPlateSettings spec, IReadOnlyList<NotchItem> items)
    {
        var section = Section(this.l.PlateTitle, this.l.PlateFooter);
        // Which plate the rest of the page is for, with only one there's nothing to pick.
        var all = plates.All;
        if (all.Count > 1)
        {
            section.Cells.Add(ChoiceCell(this.l.PlatePick, "square.stack", Ui.Orange,
                all.Select(p => (p.Id, this.PlateName(p))).ToList(),
                spec.Id,
                id =>
                {
                    editingPlate = id;
                    this.Dispatcher.Dispatch(() => this.Rebuild());
                }));
        }
        section.Cells.Add(Switch(this.l.PlateOn, "dock.rectangle", Ui.Orange, spec.On, on => spec.On = on));
        section.Cells.Add(Button(this.l.PlateAdd, () =>
        {
            editingPlate = plates.Add();
            this.Dispatcher.Dispatch(() => this.Rebuild());
        }));
        if (spec.Id != PlateSettings.FirstId)
        {
            section.Cells.Add(Button(this.l.PlateRemoveFormat(this.PlateName(spec)), () =>
            {
                plates.Remove(spec.Id);
                editingPlate = PlateSettings.FirstId;
                this.Dispatcher.Dispatch(() => this.Rebuild());
            }));
        }
        // A plate along the top from before there was one with the notch: its tiles can go on that one instead.
        if (spec.Edge == PlateEdge.Top && spec.On)
        {
            section.Cells.Add(Button(this.l.PlateToTop, () =>
            {
                var widgets = settings.TopPlateWidgets.ToList();
                var adding = spec.Items
                    .Where(id => widgets.All(w => w.Id != id) && items.Any(i => i.Id == id && i.Widget(new PeekKit(() => { }, clickToOpen: true), WidgetSize.Small) != null))
                    .Select(id => new TopPlateWidgetSetting(true, id, WidgetSize.Small));
                settings.TopPlateWidgets = widgets.Concat(adding).ToList();
                spec.On = false;
                this.Dispatcher.Dispatch(() => this.Rebuild());
            }));
        }
        return section;
    }

    TableSection PlatePositionSection(IPlateSettings settings, NotchoPlate plate, IReadOnlyList<IPlateSettings> all)
    {
        var section = Section(this.l.PlatePositionTitle, this.l.PlatePositionFooter);
        // Above the Dock and revealed at the bottom say where the plate is only along the bottom: on another edge it's
        // docked, or revealed, at that edge.
        var bottom = settings.Edge == PlateEdge.Bottom;
        var aboveDock = !bottom ? this.l.PlateAtEdge : OperatingSystem.IsWindows() ? this.l.PlateAboveTaskbar : this.l.PlateAboveDock;
        var reveal = bottom ? this.l.PlateReveal : this.l.PlateRevealEdge;

        // The edge first, as it changes what the positions are called: the page is built again with their new names. Only the
        // edges free on its display, and the top only for a plate already there (the notch's plate has it).
        var names = new Dictionary<PlateEdge, string>
        {
            [PlateEdge.Bottom] = this.l.PlateEdgeBottom,
            [PlateEdge.Top] = this.l.PlateEdgeTop,
            [PlateEdge.Left] = this.l.PlateEdgeLeft,
            [PlateEdge.Right] = this.l.PlateEdgeRight
        };
        section.Cells.Add(ChoiceCell(this.l.PlateEdge, "rectangle.lefthalf.inset.filled", Ui.Blue,
            PlateSettings.FreeEdges(settings, all).Select(e => (e, names[e])).ToList(),
            settings.Edge,
            edge =>
            {
                if (edge == settings.Edge)
                    return;
                settings.Edge = edge;
                this.Dispatcher.Dispatch(() => this.Rebuild());
            }));

        var show = StepperCell(this.l.PlateShowDelay, "timer", Ui.Orange, settings.ShowDelay, 0, AppSettings.MaxPlateDelay, 50, "ms", v => settings.ShowDelay = v);
        var hide = StepperCell(this.l.PlateHideDelay, "timer", Ui.Orange, settings.HideDelay, 0, AppSettings.MaxPlateDelay, 50, "ms", v => settings.HideDelay = v);
        var showShow = Optional(show, settings.Position == PlatePosition.Reveal);
        var showHide = Optional(hide, settings.Position == PlatePosition.Reveal);

        // Keeping windows clear needs Accessibility on a Mac: said under the window modes, with a button that asks.
        var allow = Button(this.l.PlateAllowAccess, () =>
        {
            plate.AskToReserve();
            this.Dispatcher.DispatchDelayed(TimeSpan.FromSeconds(2), () => this.Rebuild());
        });
        bool NeedsAccess() => settings.WindowMode == PlateWindowMode.KeepClear && settings.Position == PlatePosition.AboveDock && !plate.CanReserve;
        var showAllow = Optional(allow, NeedsAccess());
        CustomCell? windows = null;
        void Follow()
        {
            showShow(settings.Position == PlatePosition.Reveal);
            showHide(settings.Position == PlatePosition.Reveal);
            showAllow(NeedsAccess());
            if (windows != null)
                windows.Description = NeedsAccess() ? this.l.PlateNeedsAccess : "";
        }

        section.Cells.Add(ChoiceCell(this.l.PlatePosition, "rectangle.bottomhalf.inset.filled", Ui.Blue,
            [(PlatePosition.AboveDock, aboveDock), (PlatePosition.Reveal, reveal), (PlatePosition.Floating, this.l.PlateFloating)],
            settings.Position,
            position =>
            {
                settings.Position = position;
                Follow();
            }));
        section.Cells.Add(show);
        section.Cells.Add(hide);
        windows = ChoiceCell(this.l.PlateWindows, "macwindow.on.rectangle", Ui.Teal,
            [(PlateWindowMode.KeepClear, this.l.PlateKeepClear), (PlateWindowMode.OnTop, this.l.PlateOnTop), (PlateWindowMode.Behind, this.l.PlateBehind)],
            settings.WindowMode,
            mode =>
            {
                settings.WindowMode = mode;
                Follow();
            });
        windows.Description = NeedsAccess() ? this.l.PlateNeedsAccess : "";
        section.Cells.Add(windows);
        section.Cells.Add(allow);
        section.Cells.Add(Switch(this.l.PlateHideFullScreen, "arrow.up.left.and.arrow.down.right", Ui.Purple, settings.HideInFullScreen, on => settings.HideInFullScreen = on));
        return section;
    }

    TableSection PlateLookSection(IPlateSettings settings, Notches notches)
    {
        var section = Section(this.l.PlateLookTitle, null);
        section.Cells.Add(ChoiceCell(this.l.PlateSize, "arrow.up.and.down.square", Ui.Indigo,
            [(PlateSize.Small, this.l.PlateSmall), (PlateSize.Medium, this.l.PlateMedium), (PlateSize.Large, this.l.PlateLarge)],
            settings.Size,
            size => settings.Size = size));
        section.Cells.Add(Switch(this.l.PlateTileBackgrounds, "square.on.square", Ui.Teal, settings.TileBackgrounds, on => settings.TileBackgrounds = on));

        // A display to pick only with more than one; the main display is the empty choice, so the plate follows
        // whichever display is main.
        var displays = notches.Displays;
        if (displays.Count > 1)
        {
            var choices = displays.Select(d => (d.IsPrimary ? "" : d.Id, d.IsPrimary ? this.l.PlateMainDisplay : d.Name)).ToList();
            var current = displays.Any(d => !d.IsPrimary && d.Id == settings.Display) ? settings.Display : "";
            section.Cells.Add(ChoiceCell(this.l.PlateDisplay, "display", Ui.Blue, choices, current, id => settings.Display = id));
        }
        return section;
    }

    /// <summary>
    /// Every tile in one list, those on the plate first in their order, then the rest. Like the Tabs list, each row is
    /// a slot, shown with whichever tile is in it now, so turning a tile on or moving it never adds or takes away a row.
    /// </summary>
    TableSection PlateTilesSection(IPlateSettings settings, IReadOnlyList<NotchItem> items)
    {
        var section = Section(this.l.PlateTilesTitle, this.l.PlateTilesFooter);
        var tiles = items.Where(i => i.PlateSettingsOrder != null && i.IsAvailable).OrderBy(i => i.PlateSettingsOrder).ToList();
        var rows = new List<PlateRow>();

        void Show()
        {
            var on = settings.Items.Distinct().Select(id => tiles.FirstOrDefault(t => t.Id == id)).OfType<NotchItem>().ToList();
            var placed = on.Select((item, index) => (Info: item, On: true, Index: index))
                .Concat(tiles.Where(t => !on.Contains(t)).Select(t => (Info: t, On: false, Index: 0)))
                .ToList();
            foreach (var (row, at) in rows.Zip(placed))
                row.Show(at.Info, at.On, at.Index, on.Count);
        }

        // A switch's own click is still being handled when this runs: the rows are shown again after it, so the clicked
        // switch isn't given another tile under AppKit's feet, and a toggle that changes nothing writes nothing.
        void Turn(NotchItem info, bool on)
        {
            var name = info.Id;
            if (settings.Items.Contains(name) != on)
            {
                var items = settings.Items.Where(i => i != name).ToList();
                if (on)
                    items.Add(name);
                settings.Items = items;
                this.Dispatcher.Dispatch(Show);
            }
        }

        void Move(NotchItem info, int by)
        {
            var order = settings.Items.Distinct().Where(id => tiles.Any(t => t.Id == id)).ToList();
            var at = order.IndexOf(info.Id);
            var to = at + by;
            if (at < 0 || to < 0 || to >= order.Count)
                return;
            (order[at], order[to]) = (order[to], order[at]);
            settings.Items = order;
            Show();
        }

        foreach (var slot in Enumerable.Range(0, tiles.Count))
        {
            var row = new PlateRow(this.l, slot, Turn, Move);
            rows.Add(row);
            section.Cells.Add(row.Cell);
        }
        Show();
        return section;
    }

    /// <summary>One slot in the Tiles list: built once, shown with whichever tile is in it now (see <see cref="TabRow"/>).</summary>
    sealed class PlateRow
    {
        readonly View up;
        readonly View down;
        readonly Switch on;
        readonly SettingsPageLocalized l;
        NotchItem? info;
        bool showing;

        public CustomCell Cell { get; }

        public PlateRow(SettingsPageLocalized l, int slot, Action<NotchItem, bool> turn, Action<NotchItem, int> move)
        {
            this.l = l;
            var tools = new HorizontalStackLayout { Spacing = 4, HorizontalOptions = LayoutOptions.End, VerticalOptions = LayoutOptions.Center };
            this.up = Ui.SymbolButton("chevron.up", () => this.Act(t => move(t, -1)), 12, Ui.Secondary, background: Ui.Separator);
            this.down = Ui.SymbolButton("chevron.down", () => this.Act(t => move(t, 1)), 12, Ui.Secondary, background: Ui.Separator);
            this.up.AutomationId = $"PlateRow{slot}-Up";
            this.down.AutomationId = $"PlateRow{slot}-Down";
            tools.Children.Add(this.up);
            tools.Children.Add(this.down);

            this.on = new Switch { AutomationId = $"PlateRow{slot}-On", OnColor = Ui.Orange, VerticalOptions = LayoutOptions.Center };
            this.on.Toggled += (_, e) =>
            {
                if (!this.showing)
                    this.Act(t => turn(t, e.Value));
            };
            tools.Children.Add(new ContentView { WidthRequest = WidgetSlotWidth, VerticalOptions = LayoutOptions.Center, Content = this.on });

            this.Cell = new CustomCell { AutomationId = $"PlateRow{slot}", Description = "", IsSelectable = false, CustomContent = tools };
            // As for switches (see NewSwitchCell): the row's own tap recognizer would take the switch's clicks.
            this.Cell.GestureRecognizers.Clear();
        }

        void Act(Action<NotchItem> action)
        {
            if (this.info is { } t)
                action(t);
        }

        public void Show(NotchItem info, bool on, int index, int count)
        {
            this.showing = true;
            this.info = info;
            this.Cell.Title = info.Name;
            this.Cell.IconSource = Ui.SymbolSource(info.Symbol, 16, info.Color);
            this.Cell.Description = info.PlateSettingsNote ?? "";
            this.up.IsVisible = on && index > 0;
            this.down.IsVisible = on && index < count - 1;
            SemanticProperties.SetDescription(this.up, this.l.PlateMoveUpFormat(info.Name));
            SemanticProperties.SetDescription(this.down, this.l.PlateMoveDownFormat(info.Name));
            this.on.IsToggled = on;
            SemanticProperties.SetDescription(this.on, this.l.PlateTileOnFormat(info.Name));
            this.showing = false;
        }
    }
}
