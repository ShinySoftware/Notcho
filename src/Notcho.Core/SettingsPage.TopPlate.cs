using Notcho.Chips;
using Notcho.Platform;
using Notcho.Services;
using Notcho.Views;
using static Notcho.Chips.SettingsKit;
using CustomCell = Shiny.Maui.Controls.Cells.CustomCell;
using TableSection = Shiny.Maui.Controls.Sections.TableSection;

namespace Notcho;

/// <summary>
/// The top of Settings ▸ Plate, where the platform can put a plate beside the notch: how wide it is on each display the
/// notch is on, how it's drawn, and which widgets go either side of the notch and how big.
/// </summary>
public sealed partial class SettingsPage
{
    /// <summary>Wide, as a stop along the way to the whole width.</summary>
    const double WideShare = 0.6;

    void AddTopPlateSections(IList<TableSection> sections, IServiceProvider services, AppSettings settings, Notches notches, IReadOnlyList<NotchItem> items)
    {
        var displays = Notches.Chosen(notches.Displays, settings.NotchDisplays);
        if (services.GetService<PlateMenuBar>() is { IsSupported: true } menuBar)
            sections.Add(this.MenuBarSection(settings, menuBar, displays, items));
        var section = Section(this.l.TopPlateTitle, this.l.TopPlateFooter);
        foreach (var display in displays)
        {
            this.AddWidth(section, settings, display.Id, displays.Count > 1 ? display.Name : this.l.TopPlateWidth);
            section.Cells.Add(ChoiceCell(this.l.TopPlateStyleTitle, "rectangle.split.2x1", Ui.Indigo,
                [(TopPlateStyle.Solid, this.l.TopPlateSolid), (TopPlateStyle.Islands, this.l.TopPlateIslands)],
                settings.TopPlateStyle(display.Id),
                style => settings.SetTopPlateStyle(display.Id, style)));
        }
        // What a plate this wide covers can be put back on it: offered, never added by itself.
        var missing = items.Where(i => i.StandsInAt != null && i.IsAvailable && settings.TopPlateWidgets.All(w => w.Id != i.Id)).ToList();
        if (missing.Count > 0 && displays.Any(d => settings.TopPlateWidth(d.Id) >= 1))
        {
            section.Cells.Add(Button(this.l.TopPlatePutBackFormat(String.Join(", ", missing.Select(i => i.Name))), () =>
            {
                var added = missing.Select(i => new TopPlateWidgetSetting(!i.IsPinnedWhenLarge, i.Id, i.StandsInAt!.Value));
                settings.TopPlateWidgets = [.. settings.TopPlateWidgets, .. added];
                this.Dispatcher.Dispatch(() => this.Rebuild());
            }));
        }
        if (services.GetServices<IGlobalKey>().Any(k => k.CanWatchShortcuts))
        {
            List<(string Value, string Text)> keys = [("", this.l.TopPlateNoKey)];
            keys.AddRange(AppSettings.TopPlateAsideKeys.Select(k => (k, KeyShortcuts.Parse(k) is { } shortcut ? KeyShortcuts.Label(shortcut, OperatingSystem.IsMacOS()) : k)));
            var current = settings.TopPlateAsideKey;
            section.Cells.Add(ChoiceCell(this.l.TopPlateAside, "keyboard", Ui.Purple, keys, keys.Any(k => k.Value == current) ? current : "", key => settings.TopPlateAsideKey = key));
        }
        sections.Add(section);
        sections.Add(this.TopPlateWidgetsSection(settings, items));
    }

    /// <summary>
    /// The plate as the menu bar (a Mac): one switch that sets it up (the whole width, solid, the menus and status items on
    /// it) and has macOS hide its own, and while it's on, whether windows are kept clear of it. Why it couldn't, under them.
    /// </summary>
    TableSection MenuBarSection(AppSettings settings, PlateMenuBar menuBar, IReadOnlyList<Shiny.Maui.Controls.Desktop.Notch.NotchDisplay> displays, IReadOnlyList<NotchItem> items)
    {
        var footer = menuBar.Problem is { } problem ? $"{this.l.TopPlateMenuBarFooter}\n\n{problem}" : this.l.TopPlateMenuBarFooter;
        var section = Section(this.l.TopPlateMenuBarTitle, footer);
        section.Cells.Add(Switch(this.l.TopPlateIsMenuBar, "menubar.rectangle", Ui.Teal, settings.TopPlateIsMenuBar, on =>
        {
            if (on == settings.TopPlateIsMenuBar)
                return;
            if (on)
                menuBar.TakeOver(displays.Select(d => d.Id), items);
            else
                settings.TopPlateIsMenuBar = false;
            this.Dispatcher.Dispatch(() => this.Rebuild());
        }));
        if (settings.TopPlateIsMenuBar)
        {
            var clear = Switch(this.l.TopPlateKeepClear, "macwindow", Ui.Blue, settings.TopPlateKeepsWindowsClear, on => settings.TopPlateKeepsWindowsClear = on);
            clear.Description = this.l.TopPlateKeepClearNote;
            section.Cells.Add(clear);
        }
        return section;
    }

    /// <summary>The stops, and a slider for anywhere between them. The stops are built again to follow the slider.</summary>
    void AddWidth(TableSection section, AppSettings settings, string displayId, string title)
    {
        var share = settings.TopPlateWidth(displayId);
        var slider = Ui.Slider(0, 100, share * 100, 1, Ui.Orange, Ui.Purple);
        slider.WidthRequest = 220;
        var shown = new Label { Text = $"{share * 100:0}%", TextColor = Ui.Secondary, FontSize = 12, WidthRequest = 44, HorizontalTextAlignment = TextAlignment.End, VerticalOptions = LayoutOptions.Center };
        // Less than a twentieth is too little for a widget: it's just the notch.
        var last = Math.Round(share * 100);
        slider.ValueChangedEvent += (_, v) =>
        {
            var percent = Math.Round(v) < 5 ? 0 : Math.Round(v);
            if (percent == last)
                return;
            last = percent;
            shown.Text = $"{percent:0}%";
            settings.SetTopPlateWidth(displayId, percent / 100);
        };

        section.Cells.Add(ChoiceCell(title, "arrow.left.and.right.square", Ui.Orange,
            [(0d, this.l.TopPlateJustNotch), (WideShare, this.l.TopPlateWide), (1d, this.l.TopPlateFull)],
            share,
            picked =>
            {
                settings.SetTopPlateWidth(displayId, picked);
                this.Dispatcher.Dispatch(() => this.Rebuild());
            }));
        section.Cells.Add(new CustomCell
        {
            Title = this.l.TopPlateHowFar,
            IconSource = Ui.SymbolSource("arrow.left.and.right", 16, Ui.Teal),
            IsSelectable = false,
            CustomContent = new HorizontalStackLayout { Spacing = 8, HorizontalOptions = LayoutOptions.End, Children = { slider, shown } }
        });
    }

    /// <summary>
    /// Every widget in one list: the left side's from the notch outwards, the right side's, then those that aren't on the
    /// plate. Each row is a slot, shown with whichever widget is in it now, as the Tiles list is.
    /// </summary>
    TableSection TopPlateWidgetsSection(AppSettings settings, IReadOnlyList<NotchItem> items)
    {
        var section = Section(this.l.TopPlateWidgetsTitle, this.l.TopPlateWidgetsFooter);
        var offered = items.Where(i => i.TopPlateOrder != null && i.IsAvailable).OrderBy(i => i.TopPlateOrder).ToList();
        var rows = new List<TopPlateRow>();

        // Left first, each side in its own order: what moving up and down goes by.
        List<TopPlateWidgetSetting> Placed() => settings.TopPlateWidgets.Where(w => offered.Any(i => i.Id == w.Id)).OrderBy(w => w.Right).ToList();

        void Show()
        {
            var placed = Placed();
            var on = placed.Select(w => (Item: offered.First(i => i.Id == w.Id), Setting: (TopPlateWidgetSetting?)w));
            var off = offered.Where(i => placed.All(w => w.Id != i.Id)).Select(i => (Item: i, Setting: (TopPlateWidgetSetting?)null));
            foreach (var (row, at) in rows.Zip(on.Concat(off)))
            {
                var side = placed.Where(w => w.Right == at.Setting?.Right).ToList();
                var index = at.Setting == null ? -1 : side.IndexOf(at.Setting);
                row.Show(at.Item, at.Setting, index > 0, index >= 0 && index < side.Count - 1);
            }
        }

        void Save(List<TopPlateWidgetSetting> widgets)
        {
            settings.TopPlateWidgets = widgets;
            // After the click that asked: a switch isn't given another widget while it's still handling it.
            this.Dispatcher.Dispatch(Show);
        }

        void Turn(NotchItem item, bool on)
        {
            var widgets = Placed();
            if (widgets.Any(w => w.Id == item.Id) == on)
                return;
            if (on)
                widgets.Add(new TopPlateWidgetSetting(widgets.Count(w => w.Right) <= widgets.Count(w => !w.Right), item.Id, WidgetSize.Small));
            else
                widgets.RemoveAll(w => w.Id == item.Id);
            Save(widgets);
        }

        void Change(NotchItem item, Func<TopPlateWidgetSetting, TopPlateWidgetSetting> change)
            => Save(Placed().Select(w => w.Id == item.Id ? change(w) : w).ToList());

        void Move(NotchItem item, int by)
        {
            var widgets = Placed();
            var at = widgets.FindIndex(w => w.Id == item.Id);
            var to = at + by;
            if (at < 0 || to < 0 || to >= widgets.Count || widgets[to].Right != widgets[at].Right)
                return;
            (widgets[at], widgets[to]) = (widgets[to], widgets[at]);
            Save(widgets);
        }

        foreach (var slot in Enumerable.Range(0, offered.Count))
        {
            var row = new TopPlateRow(this.l, slot, Turn, Move, Change);
            rows.Add(row);
            section.Cells.Add(row.Cell);
        }
        Show();
        return section;
    }

    /// <summary>One slot in the list of widgets: its side, its size, its place among that side's, and whether it's on.</summary>
    sealed class TopPlateRow
    {
        readonly SettingsPageLocalized l;
        readonly Label side = PillText();
        readonly Label size = PillText();
        readonly Border sideButton;
        readonly Border sizeButton;
        readonly View up;
        readonly View down;
        readonly Switch on;
        NotchItem? item;
        bool showing;

        public CustomCell Cell { get; }

        public TopPlateRow(SettingsPageLocalized l, int slot, Action<NotchItem, bool> turn, Action<NotchItem, int> move, Action<NotchItem, Func<TopPlateWidgetSetting, TopPlateWidgetSetting>> change)
        {
            this.l = l;
            this.sideButton = Pill(this.side, $"TopPlateRow{slot}-Side", () => this.Act(i => change(i, w => w with { Right = !w.Right })));
            this.sizeButton = Pill(this.size, $"TopPlateRow{slot}-Size", () => this.Act(i => change(i, w => w with { Size = w.Size == WidgetSize.Large ? WidgetSize.Small : w.Size + 1 })));
            this.up = Ui.SymbolButton("chevron.up", () => this.Act(i => move(i, -1)), 12, Ui.Secondary, background: Ui.Separator);
            this.down = Ui.SymbolButton("chevron.down", () => this.Act(i => move(i, 1)), 12, Ui.Secondary, background: Ui.Separator);
            this.up.AutomationId = $"TopPlateRow{slot}-Up";
            this.down.AutomationId = $"TopPlateRow{slot}-Down";
            this.on = new Switch { AutomationId = $"TopPlateRow{slot}-On", OnColor = Ui.Orange, VerticalOptions = LayoutOptions.Center };
            this.on.Toggled += (_, e) =>
            {
                if (!this.showing)
                    this.Act(i => turn(i, e.Value));
            };

            var tools = new HorizontalStackLayout
            {
                Spacing = 4,
                HorizontalOptions = LayoutOptions.End,
                VerticalOptions = LayoutOptions.Center,
                Children = { this.up, this.down, this.sideButton, this.sizeButton, new ContentView { WidthRequest = WidgetSlotWidth, VerticalOptions = LayoutOptions.Center, Content = this.on } }
            };
            this.Cell = new CustomCell { AutomationId = $"TopPlateRow{slot}", Description = "", IsSelectable = false, CustomContent = tools };
            // As for switches (see NewSwitchCell): the row's own tap recognizer would take the switch's clicks.
            this.Cell.GestureRecognizers.Clear();
        }

        static Label PillText() => Ui.Label("", 12, bold: true).Centered();

        static Border Pill(Label text, string id, Action tapped)
        {
            var pill = new Border
            {
                StrokeThickness = 0,
                StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 8 },
                BackgroundColor = Ui.Separator,
                Padding = new Thickness(9, 4),
                VerticalOptions = LayoutOptions.Center,
                AutomationId = id,
                Content = text
            };
            return pill.Pressable(tapped);
        }

        void Act(Action<NotchItem> action)
        {
            if (this.item is { } i)
                action(i);
        }

        public void Show(NotchItem info, TopPlateWidgetSetting? setting, bool canUp, bool canDown)
        {
            this.showing = true;
            this.item = info;
            this.Cell.Title = info.Name;
            this.Cell.IconSource = Ui.SymbolSource(info.Symbol, 16, info.Color);
            this.up.IsVisible = canUp;
            this.down.IsVisible = canDown;
            this.sideButton.IsVisible = setting != null;
            this.sizeButton.IsVisible = setting != null;
            this.side.Text = setting?.Right == true ? this.l.TopPlateRight : this.l.TopPlateLeft;
            this.size.Text = setting?.Size switch
            {
                WidgetSize.Large => this.l.TopPlateLarge,
                WidgetSize.Medium => this.l.TopPlateMedium,
                _ => this.l.TopPlateSmall
            };
            SemanticProperties.SetDescription(this.up, this.l.PlateMoveUpFormat(info.Name));
            SemanticProperties.SetDescription(this.down, this.l.PlateMoveDownFormat(info.Name));
            SemanticProperties.SetDescription(this.sideButton, this.l.TopPlateSideFormat(info.Name));
            SemanticProperties.SetDescription(this.sizeButton, this.l.TopPlateSizeFormat(info.Name));
            this.on.IsToggled = setting != null;
            SemanticProperties.SetDescription(this.on, this.l.PlateTileOnFormat(info.Name));
            this.showing = false;
        }
    }
}
