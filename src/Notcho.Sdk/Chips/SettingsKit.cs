using Notcho.Services;
using Notcho.Views;
using ButtonCell = Shiny.Maui.Controls.Cells.ButtonCell;
using CellBase = Shiny.Maui.Controls.Cells.CellBase;
using CustomCell = Shiny.Maui.Controls.Cells.CustomCell;
using EntryCell = Shiny.Maui.Controls.Cells.EntryCell;
using LabelCell = Shiny.Maui.Controls.Cells.LabelCell;
using SwitchCell = Shiny.Maui.Controls.Cells.SwitchCell;
using TableSection = Shiny.Maui.Controls.Sections.TableSection;
using Slider = Shiny.Maui.Controls.Slider;

namespace Notcho.Chips;

/// <summary>
/// A chip's page in Settings: a row in the sidebar, under its group, and the sections it shows beside it. Built again whole whenever it changes
/// (the AppKit head never realises rows added to a page already on screen), so anything a page must keep across
/// rebuilds (a search being typed) it keeps in static fields. Registered with <see cref="ChipBuilder.SettingsPage{T}"/>.
/// </summary>
public abstract class ChipSettingsPage
{
    /// <summary>The page's id: what Settings opens on (from a tab's "Add ... in Settings").</summary>
    public abstract string Id { get; }

    /// <summary>Its chip under Settings' header: named as its tab is, where there's a tab of the same name.</summary>
    public abstract string Title { get; }

    /// <summary>
    /// Other words Settings' search finds the page by, in the language Notcho shows: comma separated, each a word or a
    /// phrase (what the page sets, as people would say it). Its title is always searched too.
    /// </summary>
    public virtual string Keywords => "";

    /// <summary>
    /// One line under the page's title in Settings, in the language Notcho shows, saying what the page is for. Null shows
    /// the title alone.
    /// </summary>
    public virtual string? Description => null;

    /// <summary>
    /// Where the page is listed in Settings' sidebar: the user guide's groups, so a feature is found in the same place in
    /// both. A page that says nothing goes under Other, after every group.
    /// </summary>
    public virtual SettingsGroup Group => SettingsGroup.Other;

    /// <summary>
    /// Its place among the chips' pages where order matters (the search); Settings' sidebar lists each group's pages by
    /// name.
    /// </summary>
    public virtual int Order => 100;

    /// <summary>
    /// Its SF Symbol in Settings' sidebar and over the page. Null takes its chip's tab's; a page whose chip has no tab
    /// names one (with a Segoe glyph in the Windows head's SymbolGlyphs).
    /// </summary>
    public virtual string? Symbol => null;

    /// <summary>Whether the page is offered at all (Dictation only where the platform can dictate).</summary>
    public virtual bool IsShown => true;

    /// <summary>
    /// The gear in the open notch shows the page there, in its tab's place, rather than opening Settings on it. Where the
    /// panel can't take the keyboard (Linux on Wayland itself, which gives an app no way to hand the keyboard back) that's
    /// only a page that says true, having no text boxes; the others open the Settings window. On a Mac, on Windows and on
    /// Linux under X11 there's no window: every page shows in the panel.
    /// </summary>
    public virtual bool ShowsInPanel => Ui.Platform.CanTypeInPanel;

    /// <summary>Adds the page's sections.</summary>
    public abstract void Build(IList<TableSection> sections, SettingsPageHost page);

    /// <summary>The page is about to be built again: save anything still waiting (a script edit in its debounce).</summary>
    public virtual void Flush() { }

    /// <summary>Settings is showing this page: listen for what changes it.</summary>
    public virtual void Appearing(SettingsPageHost page) { }

    /// <summary>Settings closed or moved to another page: stop listening.</summary>
    public virtual void Disappearing() { }
}

/// <summary>
/// The groups of Settings' sidebar, in the order they're listed: the user guide's, so Settings and the guide file each
/// feature in the same place. A chip's page picks one with <see cref="ChipSettingsPage.Group"/>.
/// </summary>
public enum SettingsGroup
{
    /// <summary>Presentation mode, Draw and the Teleprompter.</summary>
    Presenting,
    /// <summary>NotchoDeck, pairing phones, and the lights its keys and dials control.</summary>
    Deck,
    /// <summary>What your computers do together: pairing, the clipboard, snippets, Drop.</summary>
    Computers,
    /// <summary>Capture, window snapping, cleaning, AirPlay, the menu bar.</summary>
    Screen,
    /// <summary>Dictation, speech to text, translation.</summary>
    Voice,
    /// <summary>What the notch shows: weather, calendar, clocks, timers, scores, stocks, news.</summary>
    Glance,
    /// <summary>Everything else that's a tool: the calculator, posting, code, contacts.</summary>
    Tools,
    /// <summary>A page that names no group: listed after all the others.</summary>
    Other
}

/// <summary>The Settings window, as a chip's page sees it.</summary>
/// <param name="Rebuild">Builds the page again, staying where it was scrolled to (false: from the top).</param>
/// <param name="ShowPage">Moves to another page, by its id.</param>
/// <param name="Dispatcher">The window's dispatcher, for a rebuild after something settles.</param>
public sealed record SettingsPageHost(Action<bool> Rebuild, Action<string> ShowPage, IDispatcher Dispatcher, Page Page)
{
    public void RebuildPage() => this.Rebuild(true);

    /// <summary>
    /// The section the page being built starts scrolled to, rather than its top: set in <see cref="ChipSettingsPage.Build"/>
    /// by a page opened for one part of it (the polls, from the audience card).
    /// </summary>
    public TableSection? StartAt { get; set; }

    /// <summary>What shows a toast in Settings' window (see <see cref="Toast"/>); set by Settings.</summary>
    public Action<string, SettingsToastKind>? ShowToast { get; init; }

    /// <summary>
    /// A short message at the foot of Settings' window, gone again after a few seconds: how something the person started
    /// turned out (a computer paired, a code that was wrong). It outlives the page being built again, so it can be shown
    /// just before or after a <see cref="RebuildPage"/>.
    /// </summary>
    public void Toast(string text, SettingsToastKind kind = SettingsToastKind.Info) => this.ShowToast?.Invoke(text, kind);
}

/// <summary>How a Settings toast looks: a plain note, something that worked (green tick), or something that didn't (red).</summary>
public enum SettingsToastKind
{
    Info,
    Success,
    Error
}

/// <summary>
/// The rows Settings is made of, shared by Settings' own pages and every chip's, so they look and behave alike.
/// Use with <c>using static Notcho.Chips.SettingsKit;</c>.
/// </summary>
public static class SettingsKit
{
    /// <summary>The kit's own words (a permission's rows), looked up by <see cref="ChipSettingsPage"/>, as a static class can't be.</summary>
    static readonly ChipSettingsPageLocalized L = new(Strings.For<ChipSettingsPage>());

    /// <summary>
    /// The width Settings' rows are laid out for whenever nothing says otherwise. Settings' own window is sized by the person,
    /// and the notch's panel has <see cref="PanelWidth"/>.
    /// </summary>
    public const double WindowWidth = 720;

    /// <summary>
    /// What <see cref="PageWidth"/> is for rows in the notch's panel, as wide as a tab: a page of settings there, or a tab made
    /// of Settings' rows (Presentation), which lays them out for this itself (<see cref="LayoutFor"/>).
    /// </summary>
    public const double PanelWidth = Notcho.Views.Ui.ContentWidth + 50;

    /// <summary>
    /// The width the rows being built are laid out for, counted as a whole window was when Settings had one fixed width
    /// (the widths below take its insets off): set from the page's column while Settings builds a page, and
    /// <see cref="WindowWidth"/> otherwise. Settings builds a page again when its window is resized, so content made to
    /// this width always fits.
    /// </summary>
    public static double PageWidth { get; private set; } = WindowWidth;

    /// <summary>
    /// The room across a Settings cell for content beside its title: the page, less the table's insets, the cell's
    /// padding and its icon.
    /// </summary>
    public static double CellContentWidth => PageWidth - 110;

    /// <summary>The room across a Settings cell for chips.</summary>
    public static double ChipAreaWidth => CellContentWidth - 10;

    /// <summary>
    /// Lays rows out for a page <paramref name="width"/> wide until the returned scope is disposed: Settings wraps each
    /// page's build in one. Rows are only ever built on the UI thread, one page at a time, so a plain static is enough.
    /// </summary>
    public static IDisposable LayoutFor(double width)
    {
        var before = PageWidth;
        PageWidth = Math.Max(width, 320);
        return new WidthScope(before);
    }

    /// <summary>Puts the width back as it was before a page's build.</summary>
    sealed class WidthScope(double before) : IDisposable
    {
        public void Dispose() => PageWidth = before;
    }

    public static TableSection Section(string title, string? footer)
    {
        var section = new TableSection(title.ToUpper());
        if (footer != null)
            section.FooterText = footer;
        return section;
    }

    /// <summary>
    /// A switch row that only the switch toggles. Every cell carries a tap recognizer, and on the AppKit head that is a
    /// click recognizer that takes the mouse-down from the switch inside it - and with the row not selectable, does
    /// nothing with it, so clicking the switch did nothing at all.
    /// </summary>
    public static SwitchCell NewSwitchCell(string title, ImageSource icon, bool on)
    {
        var cell = new SwitchCell { Title = title, On = on, IconSource = icon, IsSelectable = false };
        cell.GestureRecognizers.Clear();
        return cell;
    }

    public static SwitchCell Switch(string title, string symbol, Color tint, bool value, Action<bool> changed)
    {
        var cell = NewSwitchCell(title, Ui.SymbolSource(symbol, 16, tint), value);
        cell.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != SwitchCell.OnProperty.PropertyName)
                return;
            Breadcrumbs.Toggled(cell, cell.On, symbol);
            changed(cell.On);
        };
        return cell;
    }

    /// <summary>
    /// A row that comes and goes, shown and hidden in place with the returned action - not by building the page again,
    /// which flashed the whole window and lost its scroll position. The AppKit head never realises a row first shown on
    /// a page that's already on screen, so every such row is drawn, and only then hidden if it isn't wanted; a row the
    /// table has drawn hides and shows itself.
    /// </summary>
    public static Action<bool> Optional(CellBase cell, bool visible)
    {
        var wanted = visible;
        var drawn = false;
        cell.HandlerChanged += (_, _) =>
        {
            if (drawn || cell.Handler == null)
                return;
            drawn = true;
            cell.Dispatcher.Dispatch(() =>
            {
                cell.IsVisible = wanted;
                if (!wanted)
                    Relayout(cell);
            });
        };
        return show =>
        {
            wanted = show;
            if (drawn && cell.IsVisible != show)
            {
                cell.IsVisible = show;
                Relayout(cell);
            }
        };
    }

    // The scrollers waiting to be measured again, so a hundred rows changing at once measure once.
    static readonly HashSet<ScrollView> relayouts = [];

    /// <summary>
    /// Has everything round a row (or a view inside one) that came or went measured again, up to the page's scroller: AppKit kept the rows'
    /// height as it was, so rows hidden left their room behind them, inside their card and as empty page at the end.
    /// </summary>
    static IEnumerable<Element> Ancestors(Element cell)
    {
        for (var parent = cell.Parent; parent != null; parent = parent.Parent)
            yield return parent;
    }

    public static void Relayout(Element cell)
    {
        var scroller = Ancestors(cell).OfType<ScrollView>().FirstOrDefault();
        if (scroller == null || !relayouts.Add(scroller))
            return;
        scroller.Dispatcher.Dispatch(() =>
        {
            relayouts.Remove(scroller);
            foreach (var view in Ancestors(cell).TakeWhile(e => e != scroller).OfType<IView>())
                view.InvalidateMeasure();
            if (scroller.Content is IView content)
                content.InvalidateMeasure();
            ((IView)scroller).InvalidateMeasure();
        });
    }

    public static ButtonCell Button(string title, Action tapped)
    {
        var cell = new ButtonCell { Title = title, ButtonTextColor = Ui.Blue };
        cell.Command = new Command(() =>
        {
            Breadcrumbs.Pressed(cell);
            tapped();
        });
        return cell;
    }

    /// <summary>Whole points only, and only on a change: every save re-renders the notch, and a drag sends many.</summary>
    public static CustomCell SliderCell(string title, string symbol, Color tint, double value, double max, List<Slider> sliders, Action<double> changed, double min = 0)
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
            Breadcrumbs.Set(slider, rounded, symbol);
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

    public static CustomCell StepperCell(string title, string symbol, Color tint, double value, double min, double max, double step, string unit, Action<double> changed)
    {
        var shown = new Label { Text = $"{value:0} {unit}", TextColor = Ui.Secondary, FontSize = 12, VerticalOptions = LayoutOptions.Center };
        var stepper = new Stepper { Minimum = min, Maximum = max, Increment = step, Value = value, VerticalOptions = LayoutOptions.Center };
        stepper.ValueChanged += (_, e) =>
        {
            shown.Text = $"{e.NewValue:0} {unit}";
            Breadcrumbs.Set(stepper, e.NewValue, symbol);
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

    /// <summary>
    /// One of a few choices, as a row of pills. Not RadioCells: a picked RadioCell also sets its value on the whole
    /// table, which unticks the radios of every other group - two radio sections on one page undo each other (and with
    /// the same values, picking one picked the other too).
    /// </summary>
    public static CustomCell ChoiceCell<T>(string title, string symbol, Color tint, IReadOnlyList<(T Value, string Text)> choices, T value, Action<T> picked)
    {
        var widths = choices.Select(c => Math.Ceiling(Ui.Platform.TextWidth(c.Text, 12, true)) + 22).ToList();
        var needed = ChoiceTitleRoom + Math.Ceiling(Ui.Platform.TextWidth(title, 15, false)) + widths.Sum() + 6 * (widths.Count - 1);
        if (needed > CellContentWidth)
            return WrappedChoiceCell(title, ChoicePills(choices, value, picked), widths);

        var cell = new CustomCell
        {
            Title = title,
            IconSource = Ui.SymbolSource(symbol, 16, tint),
            IsSelectable = false,
            CustomContent = ChoicePills(choices, value, picked)
        };
        // As for switches (see NewSwitchCell): the row's own tap recognizer would take the pills' clicks.
        cell.GestureRecognizers.Clear();
        return cell;
    }

    /// <summary>What a choice row's icon, the gaps and the cell's own padding take beside its title and pills.</summary>
    const double ChoiceTitleRoom = 64;

    /// <summary>
    /// A <see cref="ChoiceCell{T}"/> whose pills don't fit beside its title (microphones, displays and other names that
    /// come from the computer): the title over them and the pills in rows across the cell. In one row they were wider than
    /// the cell, which pushed the title out and cut off the first pill.
    /// </summary>
    static CustomCell WrappedChoiceCell(string title, HorizontalStackLayout pills, IReadOnlyList<double> widths)
    {
        // Each pill keeps its own width (its text on one line); the rows are packed from the measured widths, with room
        // to spare, since a pill drawn narrower than its text wrapped it onto two lines.
        var views = pills.Children.OfType<View>().ToList();
        pills.Children.Clear();
        var rows = new VerticalStackLayout { Spacing = 6, HorizontalOptions = LayoutOptions.Start };
        HorizontalStackLayout? row = null;
        var used = 0d;
        for (var i = 0; i < views.Count; i++)
        {
            var width = widths[i] * 1.15;
            if (row == null || used + 6 + width > ChipAreaWidth)
            {
                row = new HorizontalStackLayout { Spacing = 6, HorizontalOptions = LayoutOptions.Start };
                rows.Children.Add(row);
                used = -6;
            }
            row.Children.Add(views[i]);
            used += 6 + width;
        }
        var cell = Captioned(title, rows);
        // As for switches (see NewSwitchCell): the row's own tap recognizer would take the pills' clicks.
        cell.GestureRecognizers.Clear();
        return cell;
    }

    /// <summary>The pills of a <see cref="ChoiceCell{T}"/> on their own, for a form that lays out its own rows.</summary>
    public static HorizontalStackLayout ChoicePills<T>(IReadOnlyList<(T Value, string Text)> choices, T value, Action<T> picked)
    {
        var pills = new List<(T Value, Border View, Label Text)>();
        void Mark(T chosen) => pills.ForEach(p =>
        {
            var on = EqualityComparer<T>.Default.Equals(p.Value, chosen);
            p.View.BackgroundColor = on ? Ui.Blue : Ui.Separator;
            p.Text.TextColor = on ? Ui.Text : Ui.Secondary;
        });

        var row = new HorizontalStackLayout { Spacing = 6, HorizontalOptions = LayoutOptions.End, VerticalOptions = LayoutOptions.Center };
        foreach (var (index, (choice, text)) in choices.Index())
        {
            var label = new Label { Text = text, FontSize = 12, FontAttributes = FontAttributes.Bold, VerticalOptions = LayoutOptions.Center, LineBreakMode = LineBreakMode.NoWrap };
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
                    // By its place: a choice's words may be the person's (a calendar's name).
                    Breadcrumbs.Picked(pill, index);
                    picked(choice);
                })
            });
            pills.Add((choice, pill, label));
            row.Children.Add(pill);
        }
        Mark(value);
        return row;
    }

    /// <summary>
    /// Swatches, and the colour as hex for any other: typing a valid one picks it. The ring marks the swatch matching the
    /// colour, when one does. Also returns a way to show another colour without picking it. The notch's swatches unless
    /// others are given (six to a row).
    /// </summary>
    public static (CustomCell Cell, Action<Color> Show) ColorCell(string title, Color value, Action<Color> changed, string hint, IReadOnlyList<(string Name, Color Color)>? swatches = null)
    {
        const double Size = 20;
        const int PerRow = 6;
        var offered = swatches ?? Services.NotchFill.Swatches.Select(s => (s.Name, s.Color)).ToList();
        var views = new List<(Color Color, Border View)>();
        var hex = new Entry
        {
            Text = value.ToArgbHex(),
            WidthRequest = 84,
            FontSize = 12,
            TextColor = Ui.Text,
            VerticalOptions = LayoutOptions.Center
        };

        void Mark(Color picked) => views.ForEach(s => s.View.Stroke = Same(s.Color, picked) ? Ui.Text : Ui.Separator);
        void Pick(Color picked)
        {
            Mark(picked);
            changed(picked);
        }

        var grid = new Grid { ColumnSpacing = 6, RowSpacing = 6, VerticalOptions = LayoutOptions.Center };
        foreach (var (swatch, i) in offered.Select((s, i) => (s, i)))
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
            views.Add((swatch.Color, view));
            grid.Children.Add(view.At(row: i / PerRow, column: i % PerRow));
        }
        grid.ColumnDefinitions = [.. Enumerable.Range(0, PerRow).Select(_ => new ColumnDefinition(Size))];
        grid.RowDefinitions = [.. Enumerable.Range(0, (offered.Count + PerRow - 1) / PerRow).Select(_ => new RowDefinition(Size))];
        Mark(value);

        hex.Completed += (_, _) =>
        {
            if (Services.NotchFill.TryColor(hex.Text, out var typed))
                Pick(typed);
        };

        var cell = new CustomCell
        {
            Title = title,
            IconSource = Ui.SymbolSource("paintpalette.fill", 16, Ui.Orange),
            Description = hint,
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
    /// A chip for a Settings cell: filled darker than the cell (the notch's chips are the cell's own grey), and as wide
    /// as its text, so <see cref="ChipRows"/> can pack them.
    /// </summary>
    public static View Chip(string text, Action tapped, bool selected = false, Color? tint = null, string? symbol = null)
    {
        var chip = Ui.Chip(text, tapped, selected, tint, symbol, Ui.Surface);
        chip.WidthRequest = Math.Ceiling(Ui.Platform.TextWidth(text, 12, bold: true)) + 24 + (symbol != null ? 16 : 0);
        return chip;
    }

    /// <summary>
    /// Chips in rows that fit across a cell, as many to a row as fit. Not a wrapping layout or a sideways scroller: on
    /// the AppKit head neither measures right, and an overfull row was centred with both ends cut off.
    /// </summary>
    /// <param name="width">The room across: <see cref="ChipAreaWidth"/> unless given.</param>
    public static View ChipRows(IEnumerable<View> chips, double? width = null)
    {
        const double spacing = 6;
        var room = width ?? ChipAreaWidth;
        var rows = new VerticalStackLayout { Spacing = spacing, HorizontalOptions = LayoutOptions.Start };
        HorizontalStackLayout? row = null;
        var used = 0d;
        foreach (var chip in chips)
        {
            var chipWidth = chip.WidthRequest > 0 ? chip.WidthRequest : 80;
            if (row == null || used + spacing + chipWidth > room)
            {
                row = new HorizontalStackLayout { Spacing = spacing, HorizontalOptions = LayoutOptions.Start };
                rows.Children.Add(row);
                used = -spacing;
            }
            row.Children.Add(chip);
            used += spacing + chipWidth;
        }
        return rows;
    }

    /// <summary>A cell with a heading over its content, which then has the cell's whole width (a title beside it leaves little).</summary>
    public static CustomCell Captioned(string caption, View content, string? note = null)
    {
        // Filling the cell: a custom cell right-aligns content narrower than itself.
        var stack = new VerticalStackLayout { Spacing = 8, Padding = new Thickness(0, 8), WidthRequest = CellContentWidth, Children = { Ui.Label(caption, 14) } };
        if (note != null)
        {
            var label = Ui.Label(note, 11, color: Ui.Secondary);
            label.MaxLines = 4;
            label.LineBreakMode = LineBreakMode.WordWrap;
            stack.Children.Add(label);
        }
        stack.Children.Add(content);
        return new CustomCell { CustomContent = stack, IsSelectable = false };
    }

    /// <summary>
    /// A small coloured caption over a rounded text box, for a compact form of several boxes in one custom cell with a
    /// button that adds or saves (never Return: on the AppKit head a box sends Completed when it loses focus too). Given <paramref name="link"/>, the box has a button at its end
    /// that opens where what's typed leads (shown only while it leads somewhere: a profile, to check a handle), and the returned action shows or hides
    /// it again when something else it reads changes. The button opens through <paramref name="launcher"/>, the head's, and is
    /// there only with one.
    /// </summary>
    public static (View View, Entry Entry, Action Relink) FormField(string caption, Color tint, string value, string placeholder, string id, Func<string, string?>? link = null, string? linkHint = null, ILauncher? launcher = null)
    {
        var entry = new Entry
        {
            AutomationId = id,
            Text = value,
            Placeholder = placeholder,
            FontSize = 13,
            TextColor = Ui.Text,
            PlaceholderColor = Ui.Tertiary,
            BackgroundColor = Colors.Transparent,
            VerticalOptions = LayoutOptions.Center
        };
        var inside = new Grid
        {
            ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
            ColumnSpacing = 4,
            Children = { entry }
        };
        var relink = () => { };
        if (link != null && launcher != null)
        {
            var open = Ui.SymbolButton("arrow.up.right", () =>
            {
                if (link(entry.Text ?? "") is { } url)
                    TabParts.Open(launcher, url);
            }, 11, tint, linkHint, padding: new Thickness(4), id: id + "-open");
            if (linkHint != null)
                ToolTipProperties.SetText(open, linkHint);
            relink = () => open.IsVisible = link(entry.Text ?? "") != null;
            entry.TextChanged += (_, _) => relink();
            relink();
            inside.Children.Add(open.At(column: 1));
        }
        var box = new Border
        {
            StrokeThickness = 0,
            StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 8 },
            BackgroundColor = Ui.Surface,
            Padding = new Thickness(8, 0, 4, 0),
            HeightRequest = 30,
            Content = inside
        };
        var label = Ui.Label(caption, 11, bold: true, color: tint);
        return (new VerticalStackLayout { Spacing = 4, Children = { label, box } }, entry, relink);
    }

    public static bool Same(Color a, Color b) => a.ToArgbHex() == b.ToArgbHex();

    /// <summary>
    /// What chips need the system to allow, under Permissions: a row each saying whether it is, and a button to ask where
    /// it hasn't been asked yet. The same on General as at the top of a chip's own page (see
    /// <see cref="IChipPermission.OnChipPage"/>). Only permissions the platform has (<see cref="IChipPermission.IsSupported"/>).
    /// </summary>
    /// <param name="asked">Once the system has answered: the page is built again to show it.</param>
    public static TableSection PermissionsSection(IEnumerable<IChipPermission> permissions, string? footer, Action asked)
    {
        var section = Section(L.PermissionsTitle, footer);
        foreach (var permission in permissions.Where(p => p.IsSupported))
            AddPermission(section, permission, asked);
        return section;
    }

    /// <summary>One permission's row, and its button to ask while it hasn't been asked.</summary>
    static void AddPermission(TableSection section, IChipPermission permission, Action asked)
    {
        section.Cells.Add(new LabelCell
        {
            Title = permission.Name,
            IconSource = Ui.SymbolSource(permission.Symbol, 16, permission.Tint),
            IsSelectable = false,
            ValueText = permission.IsAuthorized ? L.Allowed : permission.IsDenied ? L.TurnedOff : L.NotAskedYet,
            Description = permission.IsDenied ? L.AllowInPrivacy : ""
        });

        if (!permission.IsAuthorized && !permission.IsDenied)
        {
            section.Cells.Add(Button(permission.AskTitle, async () =>
            {
                await permission.RequestAsync();
                asked();
            }));
        }
    }
}
