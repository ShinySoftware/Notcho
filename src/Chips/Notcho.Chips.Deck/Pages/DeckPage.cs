using Microsoft.Maui.Controls.Shapes;
using Shiny.Controls.MotionIcons;
using Shiny.Maui.Controls;
using Notcho.Deck;
using Notcho.Platform;
using Notcho.Services;
using Notcho.Services.Deck;
using Notcho.Views;
using ButtonCell = Shiny.Maui.Controls.Cells.ButtonCell;
using CellBase = Shiny.Maui.Controls.Cells.CellBase;
using CustomCell = Shiny.Maui.Controls.Cells.CustomCell;
using EntryCell = Shiny.Maui.Controls.Cells.EntryCell;
using LabelCell = Shiny.Maui.Controls.Cells.LabelCell;
using TableSection = Shiny.Maui.Controls.Sections.TableSection;
using SwitchCell = Shiny.Maui.Controls.Cells.SwitchCell;
using Notcho.Chips;
using static Notcho.Chips.SettingsKit;

namespace Notcho.Pages;

/// <summary>
/// Settings ▸ Deck: the deck editor (the grid, with a key or dial picked and its faces edited under it),
/// Remote, the paired phones, and what other chips add here (<see cref="IDeckSettingsSource"/>: the slide show).
/// </summary>
public sealed partial class DeckPage : ChipSettingsPage
{
    public const string PageId = "Deck";

    readonly DeckService deck;
    readonly DeckRemote remote;
    readonly DeckSettings settings;
    readonly IFileDialogs dialogs;
    readonly IDeckLauncher launcher;
    readonly INotches notches;
    readonly DeckPageLocalized l;
    readonly IReadOnlyList<IDeckSettingsSource> sources;
    SettingsPageHost page = null!;
    // The grid on the page now: it listens to the deck, so it's let go when the page is rebuilt or put away rather than
    // left to its Unloaded, which the macOS head doesn't promise when content is swapped.
    DeckGridView? grid;
    LabelCell? playingCell;

    public DeckPage(DeckService deck, DeckRemote remote, DeckSettings settings, IFileDialogs dialogs, IDeckLauncher launcher, INotches notches, Notcho.Pages.DeckPageLocalized l, IEnumerable<IDeckSettingsSource> sources)
    {
        this.sources = sources.OrderBy(s => s.Order).ToList();
        this.deck = deck;
        this.remote = remote;
        this.settings = settings;
        this.dialogs = dialogs;
        this.launcher = launcher;
        this.notches = notches;
        this.l = l;
    }

    public override string Id => PageId;
    public override string Title => this.l.Deck;
    public override string Keywords => this.l.Keywords;
    public override string? Description => this.l.Description;
    public override SettingsGroup Group => SettingsGroup.Deck;
    public override bool ShowsInPanel => false;
    public override int Order => 10;

    public override void Build(IList<TableSection> sections, SettingsPageHost page)
    {
        this.page = page;
        this.playingCell = null;
        deckForm.Begin();
        this.AddDeckSections(sections, this.deck, this.remote, this.settings, this.dialogs, this.launcher);
    }

    public override void Appearing(SettingsPageHost page)
    {
        this.grid?.Listen(true);
        this.remote.Gamepads.PlayersChanged += this.OnPlayersChanged;
        // Anyone who joined or left while it was away.
        this.OnPlayersChanged(this, EventArgs.Empty);
    }

    public override void Disappearing()
    {
        this.grid?.Listen(false);
        this.remote.Gamepads.PlayersChanged -= this.OnPlayersChanged;
    }

    /// <summary>The editor's state, kept across rebuilds of the page.</summary>
    static string? deckFolderId;
    static DeckSlot? deckSelected;
    static KeyState deckFace = KeyState.Inactive;
    static string deckIconSearch = "";
    static bool deckMoving;
    static bool deckChoosingAction;
    /// <summary>Reset the deck was tapped once: the next tap resets it.</summary>
    static bool deckConfirmReset;
    /// <summary>
    /// The page's text boxes (labels, an action's settings, a step's pause, colours typed in, the port, the gamepad's
    /// keys): saved by the Save row under them or Return, never as they're typed. Fields are named by the key or dial.
    /// </summary>
    static readonly SettingsForm deckForm = new();

    /// <summary>
    /// The deck editor's room across, bezel included: a cell's whole inside on the Settings page it's built for (see
    /// <see cref="SettingsKit.PageWidth"/>), as it has no title or icon beside it.
    /// </summary>
    static double DeckEditorWidth => SettingsKit.CellContentWidth + 30;

    /// <summary>Opens on the deck with a slot picked (then open Settings at <see cref="PageId"/>): for automation in debug builds.</summary>
    public static void StartOnDeck(int? slot)
    {
        deckFolderId = null;
        deckSelected = slot is { } index ? new DeckSlot(DeckLayoutEditor.RootId, index) : null;
        deckFace = KeyState.Inactive;
    }
    const int IconColumns = 11;
    const int IconsShown = 60;

    void AddDeckSections(IList<TableSection> sections, DeckService deck, DeckRemote remote, DeckSettings settings, IFileDialogs dialogs, IDeckLauncher launcher)
    {
        var layout = deck.Layout;
        var folder = layout.Folder(deckFolderId) ?? layout.Root;
        deckFolderId = folder.Id;
        if (deckSelected is { } s && (s.FolderId != folder.Id || layout.Folder(s.FolderId) is null))
            deckSelected = null;

        sections.Add(this.DeckGridSection(deck, folder));
        if (deckSelected is { IsDial: false } keySlot)
            sections.Add(this.DeckKeySection(deck, settings, dialogs, launcher, keySlot));
        else if (deckSelected is { IsDial: true } dialSlot)
            sections.Add(this.DeckDialSection(deck, dialSlot));
        sections.Add(this.DeckRemoteSection(remote, settings));
        sections.Add(this.DeckInputSection(remote.Input, settings));
        if (remote.Gamepads.IsAvailable)
            sections.Add(this.DeckGamepadSection(remote, settings, launcher));
        // Only pages this computer can serve at all: a switch for one it can't would do nothing.
        var phonePages = remote.PhonePages.Where(m => m.IsShown).ToList();
        if (phonePages.Count > 0)
            sections.Add(this.DeckPhonePagesSection(remote, phonePages));
        // Other chips' settings that belong with the Deck: the slide show the Prompter page drives, and what phones may do.
        foreach (var source in this.sources.Where(x => x.IsShown))
            source.Build(sections, this.page);
        sections.Add(this.DeckPhonesSection(remote));
    }

    void SaveDeck(DeckService deck, DeckLayout layout, bool rebuild = true)
    {
        if (!ReferenceEquals(layout, deck.Layout))
            deck.Save(layout);
        if (rebuild)
            this.page.RebuildPage();
    }

    // ---------------------------------------------------------------------------------------------
    // The grid
    // ---------------------------------------------------------------------------------------------

    TableSection DeckGridSection(DeckService deck, DeckFolder folder)
    {
        var layout = deck.Layout;
        var section = Section(this.l.DeckTitle, this.l.DeckGridFooter);

        // In rows that fit the page: on a narrow window, in French or Spanish, one row ran off both ends of the cell.
        var choices = new List<View>();
        foreach (var size in Enum.GetValues<DeckGridSize>())
            choices.Add(Chip(DeckGrid.Name(size), () => this.ResizeDeck(deck, size, layout.DialCount), size == layout.GridSize));
        choices.Add(new ContentView { WidthRequest = 13, Content = new BoxView { WidthRequest = 1, HeightRequest = 18, Color = Ui.Separator, HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center } });
        foreach (var count in DeckGrid.DialCounts)
            choices.Add(Chip(count == 0 ? this.l.DeckNoDials : this.l.DeckDialsFormat(count), () => this.ResizeDeck(deck, layout.GridSize, count), count == layout.DialCount));
        var sizes = ChipRows(choices, DeckEditorWidth);

        var path = new HorizontalStackLayout { Spacing = 6, VerticalOptions = LayoutOptions.Center };
        if (!folder.IsRoot)
            path.Children.Add(Chip(this.l.DeckBack, () => this.OpenDeckFolder(folder.ParentId), symbol: "chevron.left"));
        path.Children.Add(Ui.Label(FolderPath(layout, folder), 13, bold: true));

        this.grid?.Dispose();
        var grid = new DeckGridView(deck, folder, DeckEditorWidth, DeckGridMode.Edit, deckSelected, slot => this.OnDeckSlotTapped(deck, slot));
        this.grid = grid;

        var tools = new List<View>();
        if (deckSelected is { IsDial: false } slot && DeckLayoutEditor.KeyAt(layout, slot) is { } key)
        {
            tools.Add(Chip(deckMoving ? this.l.DeckClickWhere : this.l.DeckMove, () => { deckMoving = !deckMoving; this.page.RebuildPage(); }, deckMoving, Ui.Blue, "arrow.left.and.right.square"));
            tools.Add(Chip("←", () => this.NudgeKey(deck, slot, -1)));
            tools.Add(Chip("→", () => this.NudgeKey(deck, slot, 1)));
            if (!folder.IsRoot)
                tools.Add(Chip(this.l.DeckUpLevel, () => this.SaveDeck(deck, DeckLayoutEditor.MoveUp(layout, slot))));
            if (key.ActionId == DeckActionIds.Folder)
                tools.Add(Chip(this.l.DeckOpenFolder, () => this.OpenDeckFolder(key.FolderId), symbol: "folder.fill"));
            foreach (var target in folder.Keys.OfType<DeckKey>().Where(k => k.ActionId == DeckActionIds.Folder && k.Id != key.Id && k.FolderId != null))
                tools.Add(Chip(target.Label is { } into ? this.l.DeckIntoFormat(into) : this.l.DeckIntoFolder, () => this.SaveDeck(deck, DeckLayoutEditor.MoveIntoFolder(layout, slot, target.FolderId!))));
        }
        else if (deckSelected is { IsDial: true } dialSlot && DeckLayoutEditor.DialAt(layout, dialSlot) != null)
        {
            tools.Add(Chip(deckMoving ? this.l.DeckClickWhere : this.l.DeckMove, () => { deckMoving = !deckMoving; this.page.RebuildPage(); }, deckMoving, Ui.Blue, "arrow.left.and.right.square"));
        }

        var body = new VerticalStackLayout { Spacing = 12, Padding = new Thickness(0, 8), WidthRequest = DeckEditorWidth, Children = { sizes, path, grid } };
        if (tools.Count > 0)
            body.Children.Add(ChipRows(tools, DeckEditorWidth));
        section.Cells.Add(new CustomCell { CustomContent = body, IsSelectable = false });

        // A second tap to reset, since it replaces every key; and the deck it replaced can be had back.
        var reset = Button(deckConfirmReset ? this.l.DeckResetConfirm : this.l.DeckReset, () =>
        {
            if (!deckConfirmReset)
            {
                deckConfirmReset = true;
                this.page.RebuildPage();
                return;
            }
            deckConfirmReset = false;
            deck.Reset();
            deckSelected = null;
            deckFolderId = null;
            this.page.RebuildPage();
        });
        reset.ButtonTextColor = Ui.Red;
        section.Cells.Add(reset);
        if (deckConfirmReset)
        {
            section.Cells.Add(Button(this.l.DeckResetKeep, () =>
            {
                deckConfirmReset = false;
                this.page.RebuildPage();
            }));
        }
        else if (deck.CanUndoReset)
        {
            section.Cells.Add(Button(this.l.DeckUndoReset, () =>
            {
                deck.UndoReset();
                deckSelected = null;
                deckFolderId = null;
                this.page.RebuildPage();
            }));
        }
        return section;
    }

    static string FolderPath(DeckLayout layout, DeckFolder folder)
    {
        var names = new List<string>();
        var current = folder;
        while (current is { IsRoot: false })
        {
            names.Insert(0, current.Name);
            current = layout.Folder(current.ParentId);
        }
        names.Insert(0, "Deck");
        return String.Join(" › ", names);
    }

    void OpenDeckFolder(string? folderId)
    {
        deckFolderId = folderId;
        deckSelected = null;
        deckMoving = false;
        this.page.RebuildPage();
    }

    void ResizeDeck(DeckService deck, DeckGridSize size, int dials)
    {
        deckSelected = null;
        this.SaveDeck(deck, DeckLayoutEditor.Resize(deck.Layout, size, dials));
    }

    void OnDeckSlotTapped(DeckService deck, DeckSlot slot)
    {
        if (deckMoving && deckSelected is { } from && from != slot)
        {
            deckMoving = false;
            var moved = DeckLayoutEditor.Move(deck.Layout, from, slot);
            deckSelected = ReferenceEquals(moved, deck.Layout) ? from : slot;
            this.SaveDeck(deck, moved);
            return;
        }

        deckMoving = false;
        deckChoosingAction = false;
        deckAddingStep = false;
        // The Back key isn't set up; it's drawn in every folder.
        var back = !slot.IsDial && slot.Index == 0 && deck.Layout.Folder(slot.FolderId) is { IsRoot: false };
        deckSelected = back || deckSelected == slot ? null : slot;
        deckFace = KeyState.Inactive;
        this.page.RebuildPage();
    }

    void NudgeKey(DeckService deck, DeckSlot slot, int by)
    {
        var folder = deck.Layout.Folder(slot.FolderId)!;
        var to = slot.Index + by;
        if (to < DeckLayoutEditor.FirstKeySlot(folder) || to >= folder.Keys.Count)
            return;
        deckSelected = slot with { Index = to };
        this.SaveDeck(deck, DeckLayoutEditor.Move(deck.Layout, slot, slot with { Index = to }));
    }

    // ---------------------------------------------------------------------------------------------
    // A key
    // ---------------------------------------------------------------------------------------------

    TableSection DeckKeySection(DeckService deck, DeckSettings settings, IFileDialogs dialogs, IDeckLauncher launcher, DeckSlot slot)
    {
        var key = DeckLayoutEditor.KeyAt(deck.Layout, slot);
        var action = key == null ? null : deck.Catalog.Action(key.ActionId);

        if (key == null || deckChoosingAction)
        {
            var empty = Section(key == null ? this.l.DeckEmptySlot : this.l.DeckChangeKey, this.l.DeckPickAction);
            empty.Cells.Add(new CustomCell { CustomContent = this.ActionPicker(deck, slot, key), IsSelectable = false });
            if (key != null)
                empty.Cells.Add(Button(this.l.DeckCancel, () => { deckChoosingAction = false; this.page.RebuildPage(); }));
            return empty;
        }

        var isFolder = key.ActionId == DeckActionIds.Folder;
        var section = Section(isFolder ? this.l.DeckFolder : action?.Name ?? this.l.DeckKey, isFolder
            ? this.l.DeckFolderFooter
            : action?.NeedsScripts == true ? this.l.DeckNeedsScriptsFormat(launcher.ScriptKind) : null);

        if (!isFolder)
            section.Cells.Add(new CustomCell
            {
                Title = this.l.DeckDoes,
                IsSelectable = false,
                CustomContent = new HorizontalStackLayout
                {
                    Spacing = 8,
                    HorizontalOptions = LayoutOptions.End,
                    Children = { Ui.Label(action?.Name ?? this.l.DeckUnknownAction, 13, color: Ui.Secondary), Chip(this.l.DeckChange, () => { deckChoosingAction = true; this.page.RebuildPage(); }) }
                }
            });

        section.Cells.Add(deckForm.Entry(key.Id + ".label", isFolder ? this.l.DeckName : this.l.DeckLabel, key.Label ?? "", this.l.DeckNone, text => deck.Save(DeckLayoutEditor.UpdateKey(deck.Layout, key.Id, k => k with { Label = text.Length == 0 ? null : text }))));
        deckForm.AddSaveRow(section, this.page.RebuildPage);
        if (isFolder && key.FolderId != null)
        {
            // The folder's own name follows the key's.
            section.Cells.Add(Button(this.l.DeckOpenThisFolder, () => this.OpenDeckFolder(key.FolderId)));
        }

        foreach (var parameter in action?.Parameters ?? [])
            section.Cells.Add(this.ParameterCell(deck, key, parameter, dialogs));
        deckForm.AddSaveRow(section, this.page.RebuildPage);
        if (key.ActionId == DeckActionIds.Multi)
            this.AddStepsEditor(section, deck, key, dialogs);

        if (!isFolder)
            section.Cells.Add(Switch(this.l.DeckAskFirst, "questionmark.circle", Ui.Orange, key.Confirm, on => deck.Save(DeckLayoutEditor.UpdateKey(deck.Layout, key.Id, k => k with { Confirm = on }))));

        var look = deck.LookOf(key);
        this.AddFaceEditor(section, deck, key.Id, look.Stateful,
            state => deck.FaceOf(key, state, state == KeyState.Active),
            state => key.Face(state),
            (state, face) => deck.Save(DeckLayoutEditor.UpdateKey(deck.Layout, key.Id, k => k.WithFace(state, face))),
            dialogs);

        var clear = Button(isFolder ? this.l.DeckRemoveFolder : this.l.DeckRemoveKey, () =>
        {
            deckSelected = null;
            this.SaveDeck(deck, DeckLayoutEditor.Clear(deck.Layout, slot));
        });
        clear.ButtonTextColor = Ui.Red;
        section.Cells.Add(clear);
        return section;
    }

    /// <summary>Every action as a chip, by group; picking one puts a new key in the slot (or changes the key there).</summary>
    View ActionPicker(DeckService deck, DeckSlot slot, DeckKey? existing)
    {
        var stack = new VerticalStackLayout { Spacing = 10, Padding = new Thickness(0, 8), WidthRequest = CellContentWidth };
        var groups = deck.Catalog.Actions.GroupBy(a => a.Group);
        foreach (var group in groups)
        {
            stack.Children.Add(Ui.Caption(group.Key, Ui.Secondary));
            stack.Children.Add(ChipRows(group.Select(action => Chip(action.Name, () => this.ChooseAction(deck, slot, existing, action), existing?.ActionId == action.Id, symbol: null))));
        }

        if (existing == null)
        {
            stack.Children.Add(Ui.Caption(this.l.DeckFolder, Ui.Secondary));
            stack.Children.Add(ChipRows([Chip(this.l.DeckFolder, () =>
            {
                this.SaveDeck(deck, DeckLayoutEditor.AddFolder(deck.Layout, slot, this.l.DeckFolder, out _));
            }, symbol: "folder.fill")]));
        }
        return stack;
    }

    void ChooseAction(DeckService deck, DeckSlot slot, DeckKey? existing, DeckAction action)
    {
        deckChoosingAction = false;
        var fresh = DeckDefaults.NewKey(action);
        // A key that changes action keeps where it is, its faces and whether it asks first.
        var key = existing == null ? fresh : fresh with { Id = existing.Id, Inactive = existing.Inactive with { Icon = null }, Active = existing.Active, Pressed = existing.Pressed, Confirm = existing.Confirm || action.NeedsScripts };
        this.SaveDeck(deck, DeckLayoutEditor.SetKey(deck.Layout, slot, key));
    }

    /// <summary>
    /// The room a custom cell gives its content on the Settings page being built (see <see cref="SettingsKit.PageWidth"/>).
    /// Content is made exactly this wide: the cell centres anything narrower, and has no setting to align it.
    /// </summary>
    static double CellContentWidth => SettingsKit.CellContentWidth;

    /// <summary>The room across a Settings cell for chips.</summary>
    static double ChipAreaWidth => SettingsKit.ChipAreaWidth;

    /// <summary>
    /// A chip for a Settings cell: filled darker than the cell (the notch's chips are the cell's own grey),
    /// and as wide as its text, so <see cref="ChipRows"/> can pack them.
    /// </summary>
    static View Chip(string text, Action tapped, bool selected = false, Color? tint = null, string? symbol = null)
    {
        var chip = Ui.Chip(text, tapped, selected, tint, symbol, Ui.Surface);
        chip.WidthRequest = Math.Ceiling(Ui.Platform.TextWidth(text, 12, bold: true)) + 24 + (symbol != null ? 16 : 0);
        return chip;
    }

    /// <summary>
    /// Chips in rows that fit across a cell, as many to a row as fit. Not a wrapping layout or a sideways
    /// scroller: on the AppKit head neither measures right, and an overfull row was centred with both ends cut off.
    /// </summary>
    static View ChipRows(IEnumerable<View> chips, double? width = null)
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
    static CustomCell Captioned(string caption, View content, string? note = null)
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

    CellBase ParameterCell(DeckService deck, DeckKey key, DeckParameter parameter, IFileDialogs dialogs)
        => this.ParameterCell($"{key.Id}.{parameter.Name}", parameter, key.Parameter(parameter.Name), dialogs, value =>
            deck.Save(DeckLayoutEditor.UpdateKey(deck.Layout, key.Id, k => k with { Parameters = WithParameter(k.Parameters, parameter.Name, value) })));

    static Dictionary<string, string> WithParameter(IReadOnlyDictionary<string, string> parameters, string name, string? value)
    {
        var changed = parameters.ToDictionary();
        if (String.IsNullOrWhiteSpace(value))
            changed.Remove(name);
        else
            changed[name] = value.Trim();
        return changed;
    }

    /// <param name="field">The parameter's field in <see cref="deckForm"/>, for what's typed (the key's or step's, and the parameter's name).</param>
    /// <param name="value">The parameter's value now; null when unset.</param>
    /// <param name="set">Saves a new value (null clears it).</param>
    CellBase ParameterCell(string field, DeckParameter parameter, string? value, IFileDialogs dialogs, Action<string?> set)
    {
        var current = value ?? "";
        switch (parameter.Kind)
        {
            case DeckParameterKind.File or DeckParameterKind.Script or DeckParameterKind.Sound:
                return new CustomCell
                {
                    Title = parameter.Title,
                    Description = current.Length > 0 ? current : this.l.DeckNoneChosen,
                    IsSelectable = false,
                    CustomContent = Chip(this.l.DeckChoose, async () =>
                    {
                        var title = parameter.Kind switch
                        {
                            DeckParameterKind.Script => this.l.DeckChooseScript,
                            DeckParameterKind.Sound => this.l.DeckChooseSound,
                            _ => this.l.DeckChooseAppOrFile
                        };
                        var path = await dialogs.PickAnyAsync(title);
                        if (path == null)
                            return;
                        set(path);
                        this.page.RebuildPage();
                    })
                };

            case DeckParameterKind.Tab:
                var tabs = this.notches.AvailableTabs.Where(t => t.Id != PageId).Select(t => Chip(t.Name, () =>
                {
                    set(t.Id);
                    this.page.RebuildPage();
                }, (value ?? parameter.Default) == t.Id));
                return Captioned(parameter.Title, ChipRows(tabs));

            case DeckParameterKind.Choice:
                // The action's options now (lights found, cities added); the default's value is stored as nothing.
                var picked = value ?? parameter.Default;
                var choices = parameter.Choices().Select(c => Chip(c.Title, () =>
                {
                    set(c.Value == parameter.Default ? null : c.Value);
                    this.page.RebuildPage();
                }, picked == c.Value));
                return Captioned(parameter.Title, ChipRows(choices));

            case DeckParameterKind.Colour:
                return this.ColourParameterCell(field, parameter, value, set);

            case DeckParameterKind.Number when parameter.Choices() is { Count: > 0 } picks:
                return this.NumberPicksCell(field, parameter, value, picks, set);

            default:
                var hint = parameter.Kind switch
                {
                    DeckParameterKind.Url => this.l.DeckUrlHint,
                    DeckParameterKind.Arguments => this.l.DeckArgumentsHint,
                    DeckParameterKind.Number => $"{parameter.Default} {parameter.Unit}",
                    _ => ""
                };
                var entry = deckForm.Entry(field, parameter.Unit == null ? parameter.Title : $"{parameter.Title} ({parameter.Unit})", current, hint, text => set(text));
                if (parameter.Kind == DeckParameterKind.Number)
                    entry.Keyboard = Keyboard.Numeric;
                return entry;
        }
    }

    /// <summary>
    /// A colour parameter: the action's swatches (its named colours), then a #RRGGBB box for any other, with the colour
    /// it's on now beside it. The default's value is stored as nothing, as a choice's is.
    /// </summary>
    CustomCell ColourParameterCell(string field, DeckParameter parameter, string? value, Action<string?> set)
    {
        var current = KeyFaces.NormalizeColor(value ?? parameter.Default);
        void Save(string colour)
        {
            set(String.Equals(colour, parameter.Default, StringComparison.OrdinalIgnoreCase) ? null : colour);
            this.page.RebuildPage();
        }

        var row = new HorizontalStackLayout { Spacing = 6, HorizontalOptions = LayoutOptions.Start };
        foreach (var swatch in parameter.Choices().Where(c => KeyFaces.NormalizeColor(c.Value) != null))
        {
            var colour = KeyFaces.NormalizeColor(swatch.Value)!;
            var chosen = colour == current;
            var dot = new Border
            {
                WidthRequest = 24,
                HeightRequest = 24,
                StrokeShape = new Ellipse(),
                StrokeThickness = chosen ? 2 : 1,
                Stroke = chosen ? Ui.Blue : Ui.Separator,
                BackgroundColor = Color.FromArgb(colour)
            };
            SemanticProperties.SetDescription(dot, swatch.Title);
            ToolTipProperties.SetText(dot, swatch.Title);
            dot.Pressable(() => Save(colour));
            row.Children.Add(dot);
        }

        var hex = this.HexBox(field, current, colour =>
        {
            if (KeyFaces.NormalizeColor(colour) is { } typed)
                set(String.Equals(typed, parameter.Default, StringComparison.OrdinalIgnoreCase) ? null : typed);
        });
        var preview = new Border
        {
            WidthRequest = 24,
            HeightRequest = 24,
            StrokeShape = new RoundRectangle { CornerRadius = 6 },
            StrokeThickness = 1,
            Stroke = Ui.Separator,
            BackgroundColor = current == null ? Colors.Transparent : Color.FromArgb(current),
            VerticalOptions = LayoutOptions.Center
        };
        var custom = new HorizontalStackLayout { Spacing = 8, HorizontalOptions = LayoutOptions.Start, Children = { preview, hex } };
        return Captioned(parameter.Title, new VerticalStackLayout { Spacing = 8, Children = { row, custom } });
    }

    /// <summary>
    /// A number with quick picks (a white's named warmths): a chip for each, then a box for any value in the range. The
    /// default's value is stored as nothing.
    /// </summary>
    CustomCell NumberPicksCell(string field, DeckParameter parameter, string? value, IReadOnlyList<DeckChoice> picks, Action<string?> set)
    {
        var current = value ?? parameter.Default;
        void Save(string number)
        {
            set(number == parameter.Default ? null : number);
            this.page.RebuildPage();
        }

        var chips = picks.Select(p => Chip(p.Title, () => Save(p.Value), p.Value == current));
        // Saved by the Save row under it or Return; a number that isn't one is left as it was.
        deckForm.Field(field, current, typed =>
        {
            if (typed.Length > 0 && Double.TryParse(typed, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out _))
                set(typed == parameter.Default ? null : typed);
        });
        var box = new Entry { Text = deckForm.Value(field, current), Placeholder = parameter.Default, WidthRequest = 84, FontSize = 12, TextColor = Ui.Text, PlaceholderColor = Ui.Tertiary, Keyboard = Keyboard.Numeric };
        box.TextChanged += (_, _) => deckForm.Typed(field, box.Text ?? "");
        box.Completed += (_, _) => deckForm.Returned(field);
        var typedRow = new HorizontalStackLayout { Spacing = 6, HorizontalOptions = LayoutOptions.Start, Children = { box } };
        if (parameter.Unit != null)
        {
            var unit = Ui.Label(parameter.Unit, 12, color: Ui.Secondary);
            unit.VerticalOptions = LayoutOptions.Center;
            typedRow.Children.Add(unit);
        }
        return Captioned(parameter.Title, new VerticalStackLayout { Spacing = 8, Children = { ChipRows(chips), typedRow } });
    }

    // ---------------------------------------------------------------------------------------------
    // Multi action steps
    // ---------------------------------------------------------------------------------------------

    /// <summary>Whether the action picker is open to add a step to the selected multi action key.</summary>
    static bool deckAddingStep;

    /// <summary>
    /// A multi action's steps, in order: each with its own settings, a pause after it, and buttons to move
    /// it up, down or out. Adding one opens the action picker.
    /// </summary>
    void AddStepsEditor(TableSection section, DeckService deck, DeckKey key, IFileDialogs dialogs)
    {
        void SaveSteps(IReadOnlyList<DeckStep> steps, bool rebuild)
        {
            deck.Save(DeckLayoutEditor.UpdateKey(deck.Layout, key.Id, k => k with { Steps = steps }));
            if (rebuild)
                this.page.RebuildPage();
        }

        IReadOnlyList<DeckStep> Replace(int index, DeckStep step)
        {
            var steps = deck.Layout.FindKey(key.Id) is { } at ? at.Folder.Keys[at.Slot]!.Steps.ToList() : key.Steps.ToList();
            steps[index] = step;
            return steps;
        }

        for (var i = 0; i < key.Steps.Count; i++)
        {
            var index = i;
            var step = key.Steps[i];
            var action = deck.Catalog.Action(step.ActionId);
            var tools = new HorizontalStackLayout { Spacing = 6, HorizontalOptions = LayoutOptions.End };
            if (index > 0)
                tools.Add(Chip("↑", () => SaveSteps(Swap(key.Steps, index, index - 1), true)));
            if (index < key.Steps.Count - 1)
                tools.Add(Chip("↓", () => SaveSteps(Swap(key.Steps, index, index + 1), true)));
            tools.Add(Chip(this.l.DeckRemove, () => SaveSteps(key.Steps.Where((_, n) => n != index).ToList(), true), tint: Ui.Red));
            section.Cells.Add(new CustomCell
            {
                Title = this.l.DeckStepTitleFormat(index + 1, action?.Name ?? step.ActionId),
                Description = action == null ? this.l.DeckNotInVersion : "",
                IsSelectable = false,
                CustomContent = tools
            });

            foreach (var parameter in action?.Parameters ?? [])
            {
                var name = parameter.Name;
                section.Cells.Add(this.ParameterCell($"{key.Id}.step{index}.{name}", parameter, step.Parameter(name), dialogs, value =>
                {
                    var latest = deck.Layout.FindKey(key.Id) is { } at ? at.Folder.Keys[at.Slot]!.Steps[index] : step;
                    SaveSteps(Replace(index, latest with { Parameters = WithParameter(latest.Parameters, name, value) }), false);
                }));
            }

            var delay = deckForm.Entry($"{key.Id}.step{index}.delay", this.l.DeckThenWait, step.DelayMs > 0 ? step.DelayMs.ToString(System.Globalization.CultureInfo.InvariantCulture) : "", "0", text =>
            {
                var ms = Int32.TryParse(text, out var n) ? Math.Clamp(n, 0, DeckCatalog.MaxStepDelayMs) : 0;
                var latest = deck.Layout.FindKey(key.Id) is { } at ? at.Folder.Keys[at.Slot]!.Steps[index] : step;
                SaveSteps(Replace(index, latest with { DelayMs = ms }), false);
            });
            delay.Keyboard = Keyboard.Numeric;
            section.Cells.Add(delay);
            deckForm.AddSaveRow(section, this.page.RebuildPage);
        }

        if (deckAddingStep)
        {
            var picker = new VerticalStackLayout { Spacing = 10, Padding = new Thickness(0, 8), WidthRequest = CellContentWidth };
            foreach (var group in deck.Catalog.Actions.Where(a => a.Id != DeckActionIds.Multi).GroupBy(a => a.Group))
            {
                picker.Children.Add(Ui.Caption(group.Key, Ui.Secondary));
                picker.Children.Add(ChipRows(group.Select(action => Chip(action.Name, () =>
                {
                    deckAddingStep = false;
                    var defaults = action.Parameters.Where(p => p.Default.Length > 0).ToDictionary(p => p.Name, p => p.Default);
                    SaveSteps([.. key.Steps, new DeckStep(action.Id, defaults)], true);
                }))));
            }
            section.Cells.Add(Captioned(this.l.DeckAddStep, picker));
            section.Cells.Add(Button(this.l.DeckCancel, () => { deckAddingStep = false; this.page.RebuildPage(); }));
        }
        else
        {
            section.Cells.Add(Button(key.Steps.Count == 0 ? this.l.DeckAddFirstStep : this.l.DeckAddStep, () => { deckAddingStep = true; this.page.RebuildPage(); }));
        }
    }

    static List<DeckStep> Swap(IReadOnlyList<DeckStep> steps, int a, int b)
    {
        var swapped = steps.ToList();
        (swapped[a], swapped[b]) = (swapped[b], swapped[a]);
        return swapped;
    }

    /// <summary>
    /// A #RRGGBB box in <see cref="deckForm"/>: what's typed is saved by the Save row under it or Return, and only if
    /// it's a colour.
    /// </summary>
    Entry HexBox(string field, string? current, Action<string> save)
    {
        deckForm.Field(field, current ?? "", save);
        var hex = new Entry { Text = deckForm.Value(field, current ?? ""), Placeholder = "#RRGGBB", WidthRequest = 84, FontSize = 12, TextColor = Ui.Text, PlaceholderColor = Ui.Tertiary };
        hex.TextChanged += (_, _) => deckForm.Typed(field, hex.Text ?? "");
        hex.Completed += (_, _) => deckForm.Returned(field);
        return hex;
    }

    // ---------------------------------------------------------------------------------------------
    // Faces
    // ---------------------------------------------------------------------------------------------

    /// <summary>
    /// The face switcher (Inactive / Active / Pressed) and, for the face picked, a preview, the icon, the
    /// icon colour and the background colour, each with a reset back to what it falls back to.
    /// </summary>
    /// <param name="owner">The key's or dial's id, naming its fields in <see cref="deckForm"/>.</param>
    void AddFaceEditor(TableSection section, DeckService deck, string owner, bool stateful, Func<KeyState, ResolvedFace> resolved, Func<KeyState, KeyFace> stored, Action<KeyState, KeyFace> save, IFileDialogs dialogs)
    {
        if (!stateful && deckFace == KeyState.Active)
            deckFace = KeyState.Inactive;
        var state = deckFace;
        var face = stored(state);

        void Save(KeyFace changed)
        {
            save(state, changed);
            this.page.RebuildPage();
        }

        var states = new HorizontalStackLayout { Spacing = 6 };
        foreach (var each in Enum.GetValues<KeyState>().Where(s => stateful || s != KeyState.Active))
            states.Children.Add(Chip(this.FaceName(each), () => { deckFace = each; this.page.RebuildPage(); }, each == state, Ui.Blue));
        var explain = state switch
        {
            KeyState.Active => this.l.DeckFaceActiveNote,
            KeyState.Pressed => this.l.DeckFacePressedNote,
            _ => this.l.DeckFaceRestingNote
        };
        var explanation = Ui.Label(explain, 11, color: Ui.Secondary);
        explanation.MaxLines = 3;
        explanation.LineBreakMode = LineBreakMode.WordWrap;

        // A row, not a grid with a star column: on the AppKit head that measured wide and pushed both right.
        var side = new VerticalStackLayout { Spacing = 8, VerticalOptions = LayoutOptions.Center, WidthRequest = ChipAreaWidth - DeckStyle.KeySize - 16, Children = { states, explanation } };
        var top = new HorizontalStackLayout
        {
            Spacing = 16,
            Padding = new Thickness(0, 8),
            WidthRequest = CellContentWidth,
            Children = { new DeckFacePreview(resolved(state), DeckStyle.KeySize), side }
        };
        section.Cells.Add(new CustomCell { CustomContent = top, IsSelectable = false });

        // Icon
        section.Cells.Add(this.IconPicker(face, Save, dialogs));

        // Colours
        // A colour typed and a label are saved by the Save row under them (the face as it is by then, so both can be).
        section.Cells.Add(this.ColorCell($"{owner}.{state}.icon", this.l.DeckIconColour, face.IconColor, color => Save(face with { IconColor = color }), color => save(state, stored(state) with { IconColor = color })));
        section.Cells.Add(this.ColorCell($"{owner}.{state}.background", this.l.DeckBackground, face.BackgroundColor, color => Save(face with { BackgroundColor = color }), color => save(state, stored(state) with { BackgroundColor = color })));

        if (state != KeyState.Inactive)
            section.Cells.Add(deckForm.Entry($"{owner}.{state}.label", state == KeyState.Active ? this.l.DeckLabelWhileOn : this.l.DeckLabelWhilePressed, face.Label ?? "", this.l.DeckSameAsKey, text =>
            {
                save(state, stored(state) with { Label = text.Length == 0 ? null : text });
            }));
        deckForm.AddSaveRow(section, this.page.RebuildPage);

        section.Cells.Add(Button(this.l.DeckSameLook, () =>
        {
            var current = stored(state);
            foreach (var other in Enum.GetValues<KeyState>().Where(s => s != state && (stateful || s != KeyState.Active)))
                save(other, current with { Label = other == KeyState.Inactive ? stored(KeyState.Inactive).Label : current.Label });
            this.page.RebuildPage();
        }));
    }

    string FaceName(KeyState state) => state switch
    {
        KeyState.Active => this.l.DeckFaceActive,
        KeyState.Pressed => this.l.DeckFacePressed,
        _ => this.l.DeckFaceInactive
    };

    CustomCell IconPicker(KeyFace face, Action<KeyFace> save, IFileDialogs dialogs)
    {
        var search = new Entry { Text = deckIconSearch, Placeholder = this.l.DeckSearchIcons, WidthRequest = 220, FontSize = 13, TextColor = Ui.Text, PlaceholderColor = Ui.Tertiary };
        var token = 0;
        search.TextChanged += (_, e) =>
        {
            var mine = ++token;
            this.page.Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(400), () =>
            {
                if (mine != token)
                    return;
                deckIconSearch = e.NewTextValue ?? "";
                this.page.RebuildPage();
            });
        };

        var actions = new HorizontalStackLayout
        {
            Spacing = 6,
            HorizontalOptions = LayoutOptions.Start,
            Children =
            {
                search,
                Chip(this.l.DeckDefault, () => save(face with { Icon = null, Image = null }), face.Icon == null && face.Image == null),
                Chip(face.Image != null ? this.l.DeckChangePicture : this.l.DeckPicture, async () =>
                {
                    var path = await dialogs.PickAnyAsync(this.l.DeckChoosePicture);
                    if (path != null)
                        save(face with { Image = path, Icon = null });
                }, face.Image != null, symbol: "photo")
            }
        };

        var query = deckIconSearch.Trim();
        var names = MotionIconLibrary.Names
            .Where(n => query.Length == 0 || n.Contains(query, StringComparison.OrdinalIgnoreCase))
            .OrderBy(n => n, StringComparer.Ordinal)
            .Take(IconsShown)
            .ToList();
        var grid = new Grid { ColumnSpacing = 4, RowSpacing = 4, HorizontalOptions = LayoutOptions.Start };
        for (var c = 0; c < IconColumns; c++)
            grid.ColumnDefinitions.Add(new ColumnDefinition(34));
        for (var r = 0; r < (names.Count + IconColumns - 1) / IconColumns; r++)
            grid.RowDefinitions.Add(new RowDefinition(34));
        for (var i = 0; i < names.Count; i++)
        {
            var name = names[i];
            var chosen = face.Icon == name;
            var cell = new Border
            {
                StrokeShape = new RoundRectangle { CornerRadius = 8 },
                StrokeThickness = chosen ? 2 : 0,
                Stroke = Ui.Blue,
                BackgroundColor = chosen ? Ui.Separator : Ui.Surface,
                Padding = 7,
                Content = new MotionIconView { Icon = name, Color = Ui.Text, InputTransparent = true }
            };
            SemanticProperties.SetDescription(cell, name);
            cell.Pressable(() => save(face with { Icon = name, Image = null }));
            grid.Children.Add(cell.At(row: i / IconColumns, column: i % IconColumns));
        }

        var body = new VerticalStackLayout { Spacing = 8, Padding = new Thickness(0, 6), Children = { actions } };
        if (face.Image != null)
            body.Children.Add(Ui.Label(face.Image, 11, color: Ui.Secondary));
        body.Children.Add(names.Count == 0 ? Ui.Label(this.l.DeckNoIcons, 12, color: Ui.Secondary) : grid);
        var total = MotionIconLibrary.Names.Count(n => query.Length == 0 || n.Contains(query, StringComparison.OrdinalIgnoreCase));
        if (total > names.Count)
            body.Children.Add(Ui.Label(this.l.DeckIconsShownFormat(names.Count, total), 11, color: Ui.Secondary));
        return Captioned(this.l.DeckIcon, body);
    }

    /// <summary>
    /// Preset swatches and Default (which goes back to what the colour falls back to), each saved with
    /// <paramref name="save"/> at once; and a #RRGGBB box in <see cref="deckForm"/> as <paramref name="field"/>, saved with
    /// <paramref name="typed"/> by the Save row after it.
    /// </summary>
    CustomCell ColorCell(string field, string title, string? color, Action<string?> save, Action<string> typed)
    {
        var row = new HorizontalStackLayout { Spacing = 5, HorizontalOptions = LayoutOptions.Start };
        foreach (var swatch in DeckStyle.Swatches)
        {
            var chosen = String.Equals(swatch, color, StringComparison.OrdinalIgnoreCase);
            var dot = new Border
            {
                WidthRequest = 22,
                HeightRequest = 22,
                StrokeShape = new Ellipse(),
                StrokeThickness = chosen ? 2 : 1,
                Stroke = chosen ? Ui.Blue : Ui.Separator,
                BackgroundColor = Color.FromArgb(swatch)
            };
            SemanticProperties.SetDescription(dot, swatch);
            var value = swatch;
            dot.Pressable(() => save(value));
            row.Children.Add(dot);
        }

        var hex = this.HexBox(field, color, text =>
        {
            if (KeyFaces.NormalizeColor(text) is { } normalized)
                typed(normalized);
        });
        var custom = new HorizontalStackLayout { Spacing = 6, HorizontalOptions = LayoutOptions.Start, Children = { hex, Chip(this.l.DeckDefault, () => save(null), color == null) } };
        return Captioned(title, new VerticalStackLayout { Spacing = 8, Children = { row, custom } });
    }

    // ---------------------------------------------------------------------------------------------
    // A dial
    // ---------------------------------------------------------------------------------------------

    TableSection DeckDialSection(DeckService deck, DeckSlot slot)
    {
        var dial = DeckLayoutEditor.DialAt(deck.Layout, slot);
        var action = dial == null ? null : deck.Catalog.Dial(dial.ActionId);

        if (dial == null || deckChoosingAction)
        {
            var empty = Section(dial == null ? this.l.DeckEmptyDial : this.l.DeckChangeDial, this.l.DeckDialAbout);
            var chips = deck.Catalog.Dials.Select(d => Chip(d.Name, () =>
            {
                deckChoosingAction = false;
                var fresh = DeckDefaults.NewDial(d);
                this.SaveDeck(deck, DeckLayoutEditor.SetDial(deck.Layout, slot, dial == null ? fresh : fresh with { Id = dial.Id, Inactive = dial.Inactive with { Icon = null }, Active = dial.Active, Pressed = dial.Pressed, TrackColor = dial.TrackColor }));
            }, dial?.ActionId == d.Id));
            empty.Cells.Add(new CustomCell { CustomContent = new VerticalStackLayout { Padding = new Thickness(0, 8), WidthRequest = CellContentWidth, Children = { ChipRows(chips) } }, IsSelectable = false });
            if (dial != null)
                empty.Cells.Add(Button(this.l.DeckCancel, () => { deckChoosingAction = false; this.page.RebuildPage(); }));
            return empty;
        }

        var relative = action?.IsRelative == true;
        var section = Section(action?.Name ?? this.l.DeckDial, relative ? this.l.DeckWheelFooter : this.l.DeckDialFooter);
        section.Cells.Add(new CustomCell
        {
            Title = this.l.DeckControls,
            IsSelectable = false,
            CustomContent = new HorizontalStackLayout
            {
                Spacing = 8,
                HorizontalOptions = LayoutOptions.End,
                Children = { Ui.Label(action?.Name ?? this.l.DeckUnknown, 13, color: Ui.Secondary), Chip(this.l.DeckChange, () => { deckChoosingAction = true; this.page.RebuildPage(); }) }
            }
        });
        section.Cells.Add(deckForm.Entry(dial.Id + ".label", this.l.DeckLabel, dial.Label ?? "", action?.Name ?? "", text => deck.Save(DeckLayoutEditor.UpdateDial(deck.Layout, dial.Id, d => d with { Label = text.Length == 0 ? null : text }))));
        var step = deckForm.Entry(dial.Id + ".step", this.l.DeckStepSize, dial.Step?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "", DeckCatalog.Text(action?.DefaultStep ?? 1), text =>
        {
            double? value = Double.TryParse(text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var n) && n > 0 ? n : null;
            deck.Save(DeckLayoutEditor.UpdateDial(deck.Layout, dial.Id, d => d with { Step = value }));
        });
        step.Keyboard = Keyboard.Numeric;
        section.Cells.Add(step);
        deckForm.AddSaveRow(section, this.page.RebuildPage);

        // What a press does.
        var press = dial.PressActionId;
        var presses = new List<View>
        {
            Chip(this.l.DeckItsOwn, () => this.SaveDeck(deck, DeckLayoutEditor.UpdateDial(deck.Layout, dial.Id, d => d with { PressActionId = null })), press == null),
            Chip(this.l.DeckNothing, () => this.SaveDeck(deck, DeckLayoutEditor.UpdateDial(deck.Layout, dial.Id, d => d with { PressActionId = DeckActionIds.None })), press == DeckActionIds.None)
        };
        presses.AddRange(deck.Catalog.Actions.Where(a => a.Parameters.Count == 0 && !a.NeedsScripts).Select(a => Chip(a.Name, () =>
            this.SaveDeck(deck, DeckLayoutEditor.UpdateDial(deck.Layout, dial.Id, d => d with { PressActionId = a.Id })), press == a.Id)));
        section.Cells.Add(Captioned(this.l.DeckWhenPressed, ChipRows(presses)));

        section.Cells.Add(this.ColorCell(dial.Id + ".track", relative ? this.l.DeckWheelColour : this.l.DeckSliderColour, dial.TrackColor,
            color => this.SaveDeck(deck, DeckLayoutEditor.UpdateDial(deck.Layout, dial.Id, d => d with { TrackColor = color })),
            color => deck.Save(DeckLayoutEditor.UpdateDial(deck.Layout, dial.Id, d => d with { TrackColor = color }))));
        deckForm.AddSaveRow(section, this.page.RebuildPage);

        this.AddFaceEditor(section, deck, dial.Id, deck.LookOf(dial).Stateful,
            state => deck.FaceOf(dial, state, state == KeyState.Active),
            state => dial.Face(state),
            (state, face) => deck.Save(DeckLayoutEditor.UpdateDial(deck.Layout, dial.Id, d => d.WithFace(state, face))),
            new NoPictures());

        var clear = Button(this.l.DeckRemoveDial, () =>
        {
            deckSelected = null;
            this.SaveDeck(deck, DeckLayoutEditor.Clear(deck.Layout, slot));
        });
        clear.ButtonTextColor = Ui.Red;
        section.Cells.Add(clear);
        return section;
    }

    /// <summary>Dials draw icons only; their picture picker does nothing.</summary>
    sealed class NoPictures : IFileDialogs
    {
        public Task<string?> SaveAsync(string title, string suggestedName) => Task.FromResult<string?>(null);

        public Task<string?> OpenAsync(string title) => Task.FromResult<string?>(null);

        public Task<string?> PickAnyAsync(string title) => Task.FromResult<string?>(null);

        public Task<string?> PickFolderAsync(string title) => Task.FromResult<string?>(null);
    }

    // ---------------------------------------------------------------------------------------------
    // Remote and devices
    // ---------------------------------------------------------------------------------------------

    TableSection DeckRemoteSection(DeckRemote remote, DeckSettings settings)
    {
        var footer = this.l.DeckRemoteFooter;
        if (settings.DeckUseHttps)
            footer += "\n\n" + this.l.DeckRemoteHttpsFooter;
        var section = Section(this.l.DeckRemote, footer);

        var status = remote.IsOn
            ? remote.Url is { } url ? this.l.DeckRemoteOnAtFormat(url.TrimEnd('/'), remote.LocalUrl?.TrimEnd('/') ?? "") : this.l.DeckRemoteNoNetwork
            : remote.Error ?? this.l.DeckOff;
        section.Cells.Add(Switch(this.l.DeckRemote, "dot.radiowaves.up.forward", Ui.Green, remote.IsOn, on =>
        {
            _ = on ? remote.TurnOnAsync() : remote.TurnOffAsync();
        }));
        section.Cells.Add(new LabelCell { Title = this.l.DeckStatus, ValueText = status, IsSelectable = false });
        section.Cells.Add(Switch(this.l.DeckRemoteAtLaunch, "power", Ui.Green, settings.DeckRemoteAtLaunch, on => settings.DeckRemoteAtLaunch = on));
        var nearby = Switch(this.l.DeckNearby, "laptopcomputer", Ui.Blue, settings.DeckNearby, on => settings.DeckNearby = on);
        nearby.Description = this.l.DeckNearbyNote;
        section.Cells.Add(nearby);

        var offAfter = new List<View>();
        foreach (var minutes in new[] { 15d, 60, 240, 0 })
            offAfter.Add(Chip(minutes == 0 ? this.l.DeckNever : minutes >= 60 ? this.l.DeckHoursFormat((minutes / 60).ToString("0")) : this.l.DeckMinutesFormat(minutes.ToString("0")), () => { settings.DeckRemoteAutoOff = minutes; this.page.RebuildPage(); }, settings.DeckRemoteAutoOff == minutes));
        section.Cells.Add(Captioned(this.l.DeckAutoOff, ChipRows(offAfter)));

        var port = deckForm.Entry("port", this.l.DeckPort, ((int)settings.DeckPort).ToString(System.Globalization.CultureInfo.InvariantCulture), DeckSettings.DefaultDeckPort.ToString(System.Globalization.CultureInfo.InvariantCulture), text =>
        {
            if (Int32.TryParse(text, out var value))
                settings.DeckPort = value;
        });
        port.Keyboard = Keyboard.Numeric;
        port.Description = this.l.DeckPortNote;
        section.Cells.Add(port);
        deckForm.AddSaveRow(section, this.page.RebuildPage);

        var https = Switch(this.l.DeckUseHttps, "lock.fill", Ui.Blue, settings.DeckUseHttps, on =>
        {
            settings.DeckUseHttps = on;
            this.page.Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(600), () => this.page.RebuildPage());
        });
        https.Description = this.l.DeckHttpsNote;
        section.Cells.Add(https);
        if (settings.DeckUseHttps && remote.CertificateFingerprint is { } fingerprint)
        {
            var certificate = new LabelCell { Title = this.l.DeckCertificate, ValueText = fingerprint[..23] + "…", IsSelectable = false };
            certificate.Description = remote.CertificateUrl is { } download
                ? this.l.DeckCertificateGetFormat(download)
                : this.l.DeckCertificateTurnOn;
            section.Cells.Add(certificate);
            section.Cells.Add(Button(this.l.DeckNewCertificate, () => _ = remote.NewCertificateAsync().ContinueWith(_ => this.page.Dispatcher.Dispatch(() => this.page.RebuildPage()))));
        }

        var scripts = Switch(this.l.DeckAllowScripts, "terminal.fill", Ui.Red, settings.DeckScriptsEnabled, on => settings.DeckScriptsEnabled = on);
        scripts.Description = this.l.DeckAllowScriptsNote;
        section.Cells.Add(scripts);
        return section;
    }

    /// <summary>Pairing and the paired phones are in Settings ▸ Paired Devices (Web pairing, for every feature's phone page): a way there.</summary>
    TableSection DeckPhonesSection(DeckRemote remote)
    {
        var section = Section(this.l.DeckPairedPhones, this.l.DeckPhonesElsewhere);
        var count = remote.Devices.Count;
        section.Cells.Add(Button(count == 0 ? this.l.DeckPairAPhone : this.l.DeckPhonesFormat(count), () => this.page.ShowPage(PhonesPage.PageId)));
        return section;
    }

    // ---------------------------------------------------------------------------------------------
    // Mouse and keyboard, and presentation mode
    // ---------------------------------------------------------------------------------------------

    TableSection DeckInputSection(DeckInput input, DeckSettings settings)
    {
        var footer = input.IsAvailable
            ? this.l.DeckInputFooter
            : this.l.DeckInputUnavailable;
        var section = Section(this.l.DeckMouseKeyboard, footer);
        if (!input.IsAvailable)
            return section;

        input.CheckTrust();
        var enabled = Switch(this.l.DeckLetPhones, "keyboard", Ui.Orange, settings.DeckInputEnabled, on => settings.DeckInputEnabled = on);
        section.Cells.Add(enabled);
        if (input.TrustLocation is { } location)
        {
            var permission = new LabelCell
            {
                Title = this.l.DeckPermission,
                ValueText = input.IsTrusted ? this.l.DeckAllowed : this.l.DeckNotAllowed,
                Description = input.IsTrusted ? "" : this.l.DeckTrustNoteFormat(location),
                IsSelectable = false
            };
            section.Cells.Add(permission);
            if (!input.IsTrusted)
                section.Cells.Add(Button(this.l.DeckAllowNotcho, () =>
                {
                    input.RequestTrust();
                    this.page.Dispatcher.DispatchDelayed(TimeSpan.FromSeconds(3), () => this.page.RebuildPage());
                }));
        }
        return section;
    }
}
