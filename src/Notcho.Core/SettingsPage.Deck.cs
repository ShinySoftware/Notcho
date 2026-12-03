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

namespace Notcho;

/// <summary>
/// Settings ▸ Deck: the deck editor (the grid, with a key or dial picked and its faces edited under it),
/// Remote, and the paired phones.
/// </summary>
public sealed partial class SettingsPage
{
    /// <summary>The editor's state, kept across rebuilds of the page.</summary>
    static string? deckFolderId;
    static DeckSlot? deckSelected;
    static KeyState deckFace = KeyState.Inactive;
    static string deckIconSearch = "";
    static bool deckMoving;
    static bool deckChoosingAction;

    const double DeckEditorWidth = WindowWidth;

    /// <summary>Opens on the deck with a slot picked: for automation in debug builds.</summary>
    internal static void StartOnDeck(int? slot)
    {
        category = SettingsCategory.Deck;
        deckFolderId = null;
        deckSelected = slot is { } index ? new DeckSlot(DeckLayoutEditor.RootId, index) : null;
        deckFace = KeyState.Inactive;
    }
    const int IconColumns = 11;
    const int IconsShown = 60;

    void AddDeckSections(IList<TableSection> sections, DeckService deck, DeckRemote remote, AppSettings settings, IFileDialogs dialogs, IDeckLauncher launcher, PresentationService presentation)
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
        if (remote.Devices.Count > 0)
            sections.Add(this.DeckDevicesSection(remote));
        sections.Add(this.PresentationSection(deck, settings, presentation));
    }

    void SaveDeck(DeckService deck, DeckLayout layout, bool rebuild = true)
    {
        if (!ReferenceEquals(layout, deck.Layout))
            deck.Save(layout);
        if (rebuild)
            this.Rebuild();
    }

    // ---------------------------------------------------------------------------------------------
    // The grid
    // ---------------------------------------------------------------------------------------------

    TableSection DeckGridSection(DeckService deck, DeckFolder folder)
    {
        var layout = deck.Layout;
        var section = Section("Deck", "Click a key or dial to set it up. Drag a key to move it, or pick one and use Move. The same deck shows in the notch's Deck tab and on paired phones.");

        var sizes = new HorizontalStackLayout { Spacing = 6 };
        foreach (var size in Enum.GetValues<DeckGridSize>())
            sizes.Children.Add(Chip(DeckGrid.Name(size), () => this.ResizeDeck(deck, size, layout.DialCount), size == layout.GridSize));
        sizes.Children.Add(new BoxView { WidthRequest = 1, HeightRequest = 18, Color = Ui.Separator, Margin = new Thickness(6, 0) });
        foreach (var count in DeckGrid.DialCounts)
            sizes.Children.Add(Chip(count == 0 ? "No dials" : $"{count} dials", () => this.ResizeDeck(deck, layout.GridSize, count), count == layout.DialCount));

        var path = new HorizontalStackLayout { Spacing = 6, VerticalOptions = LayoutOptions.Center };
        if (!folder.IsRoot)
            path.Children.Add(Chip("Back", () => this.OpenDeckFolder(folder.ParentId), symbol: "chevron.left"));
        path.Children.Add(Ui.Label(FolderPath(layout, folder), 13, bold: true));

        var grid = new DeckGridView(deck, folder, DeckEditorWidth, DeckGridMode.Edit, deckSelected, slot => this.OnDeckSlotTapped(deck, slot));

        var tools = new List<View>();
        if (deckSelected is { IsDial: false } slot && DeckLayoutEditor.KeyAt(layout, slot) is { } key)
        {
            tools.Add(Chip(deckMoving ? "Click where it goes…" : "Move", () => { deckMoving = !deckMoving; this.Rebuild(); }, deckMoving, Ui.Blue, "arrow.left.and.right.square"));
            tools.Add(Chip("←", () => this.NudgeKey(deck, slot, -1)));
            tools.Add(Chip("→", () => this.NudgeKey(deck, slot, 1)));
            if (!folder.IsRoot)
                tools.Add(Chip("Up a level", () => this.SaveDeck(deck, DeckLayoutEditor.MoveUp(layout, slot))));
            if (key.ActionId == DeckActionIds.Folder)
                tools.Add(Chip("Open folder", () => this.OpenDeckFolder(key.FolderId), symbol: "folder.fill"));
            foreach (var target in folder.Keys.OfType<DeckKey>().Where(k => k.ActionId == DeckActionIds.Folder && k.Id != key.Id && k.FolderId != null))
                tools.Add(Chip($"Into {target.Label ?? "folder"}", () => this.SaveDeck(deck, DeckLayoutEditor.MoveIntoFolder(layout, slot, target.FolderId!))));
        }
        else if (deckSelected is { IsDial: true } dialSlot && DeckLayoutEditor.DialAt(layout, dialSlot) != null)
        {
            tools.Add(Chip(deckMoving ? "Click where it goes…" : "Move", () => { deckMoving = !deckMoving; this.Rebuild(); }, deckMoving, Ui.Blue, "arrow.left.and.right.square"));
        }

        var body = new VerticalStackLayout { Spacing = 12, Padding = new Thickness(0, 8), Children = { sizes, path, grid } };
        if (tools.Count > 0)
            body.Children.Add(ChipRows(tools, DeckEditorWidth));
        section.Cells.Add(new CustomCell { CustomContent = body, IsSelectable = false });

        var reset = Button("Reset the deck", () =>
        {
            deck.Reset();
            deckSelected = null;
            deckFolderId = null;
            this.Rebuild();
        });
        reset.ButtonTextColor = Ui.Red;
        section.Cells.Add(reset);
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
        this.Rebuild();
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
        this.Rebuild();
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

    TableSection DeckKeySection(DeckService deck, AppSettings settings, IFileDialogs dialogs, IDeckLauncher launcher, DeckSlot slot)
    {
        var key = DeckLayoutEditor.KeyAt(deck.Layout, slot);
        var action = key == null ? null : deck.Catalog.Action(key.ActionId);

        if (key == null || deckChoosingAction)
        {
            var empty = Section(key == null ? "Empty slot" : "Change what this key does", "Pick what the key does. You can change its icon and colours after.");
            empty.Cells.Add(new CustomCell { CustomContent = this.ActionPicker(deck, slot, key), IsSelectable = false });
            if (key != null)
                empty.Cells.Add(Button("Cancel", () => { deckChoosingAction = false; this.Rebuild(); }));
            return empty;
        }

        var isFolder = key.ActionId == DeckActionIds.Folder;
        var section = Section(isFolder ? "Folder" : action?.Name ?? "Key", isFolder
            ? "A folder opens another page of keys. Its first key is always Back."
            : action?.NeedsScripts == true ? $"Runs only while scripts and Shortcuts are turned on below. Scripts run with {launcher.ScriptKind}." : null);

        if (!isFolder)
            section.Cells.Add(new CustomCell
            {
                Title = "Does",
                IsSelectable = false,
                CustomContent = new HorizontalStackLayout
                {
                    Spacing = 8,
                    HorizontalOptions = LayoutOptions.End,
                    Children = { Ui.Label(action?.Name ?? "Unknown action", 13, color: Ui.Secondary), Chip("Change", () => { deckChoosingAction = true; this.Rebuild(); }) }
                }
            });

        section.Cells.Add(this.DebouncedEntry(isFolder ? "Name" : "Label", key.Label ?? "", "None", text => deck.Save(DeckLayoutEditor.UpdateKey(deck.Layout, key.Id, k => k with { Label = text.Length == 0 ? null : text }))));
        if (isFolder && key.FolderId != null)
        {
            // The folder's own name follows the key's.
            section.Cells.Add(Button("Open this folder", () => this.OpenDeckFolder(key.FolderId)));
        }

        foreach (var parameter in action?.Parameters ?? [])
            section.Cells.Add(this.ParameterCell(deck, key, parameter, dialogs));
        if (key.ActionId == DeckActionIds.Multi)
            this.AddStepsEditor(section, deck, key, dialogs);

        if (!isFolder)
            section.Cells.Add(Switch("Ask before running", "questionmark.circle", Ui.Orange, key.Confirm, on => deck.Save(DeckLayoutEditor.UpdateKey(deck.Layout, key.Id, k => k with { Confirm = on }))));

        var look = deck.LookOf(key);
        this.AddFaceEditor(section, deck, look.Stateful,
            state => deck.FaceOf(key, state, state == KeyState.Active),
            state => key.Face(state),
            (state, face) => deck.Save(DeckLayoutEditor.UpdateKey(deck.Layout, key.Id, k => k.WithFace(state, face))),
            dialogs);

        var clear = Button(isFolder ? "Remove this folder and everything in it" : "Remove this key", () =>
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
            stack.Children.Add(Ui.Caption("Folder", Ui.Secondary));
            stack.Children.Add(ChipRows([Chip("Folder", () =>
            {
                this.SaveDeck(deck, DeckLayoutEditor.AddFolder(deck.Layout, slot, "Folder", out _));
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
    /// The room a custom cell gives its content in the Settings window (<see cref="WindowWidth"/> wide). Content is made exactly
    /// this wide: the cell centres anything narrower, and has no setting to align it.
    /// </summary>
    const double CellContentWidth = WindowWidth - 110;

    /// <summary>The room across a Settings cell for chips.</summary>
    const double ChipAreaWidth = CellContentWidth - 10;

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
    static View ChipRows(IEnumerable<View> chips, double width = ChipAreaWidth)
    {
        const double spacing = 6;
        var rows = new VerticalStackLayout { Spacing = spacing, HorizontalOptions = LayoutOptions.Start };
        HorizontalStackLayout? row = null;
        var used = 0d;
        foreach (var chip in chips)
        {
            var chipWidth = chip.WidthRequest > 0 ? chip.WidthRequest : 80;
            if (row == null || used + spacing + chipWidth > width)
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
        => this.ParameterCell(parameter, key.Parameter(parameter.Name), dialogs, value =>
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

    /// <param name="value">The parameter's value now; null when unset.</param>
    /// <param name="set">Saves a new value (null clears it).</param>
    CellBase ParameterCell(DeckParameter parameter, string? value, IFileDialogs dialogs, Action<string?> set)
    {
        var current = value ?? "";
        switch (parameter.Kind)
        {
            case DeckParameterKind.File or DeckParameterKind.Script:
                return new CustomCell
                {
                    Title = parameter.Title,
                    Description = current.Length > 0 ? current : "None chosen",
                    IsSelectable = false,
                    CustomContent = Chip("Choose…", async () =>
                    {
                        var path = await dialogs.PickAnyAsync(parameter.Kind == DeckParameterKind.Script ? "Choose a script" : "Choose an app or file");
                        if (path == null)
                            return;
                        set(path);
                        this.Rebuild();
                    })
                };

            case DeckParameterKind.Tab:
                var tabs = NotchTabInfo.All.Where(t => t.Tab != NotchTab.Deck).Select(t => Chip(t.Name, () =>
                {
                    set(t.Tab.ToString());
                    this.Rebuild();
                }, (value ?? parameter.Default) == t.Tab.ToString()));
                return Captioned(parameter.Title, ChipRows(tabs));

            default:
                var hint = parameter.Kind switch
                {
                    DeckParameterKind.Url => "e.g. github.com",
                    DeckParameterKind.Arguments => "Separated by spaces; quote one with spaces in it",
                    DeckParameterKind.Number => $"{parameter.Default} {parameter.Unit}",
                    _ => ""
                };
                var entry = this.DebouncedEntry(parameter.Unit == null ? parameter.Title : $"{parameter.Title} ({parameter.Unit})", current, hint, text => set(text));
                if (parameter.Kind == DeckParameterKind.Number)
                    entry.Keyboard = Keyboard.Numeric;
                return entry;
        }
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
                this.Rebuild();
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
            tools.Add(Chip("Remove", () => SaveSteps(key.Steps.Where((_, n) => n != index).ToList(), true), tint: Ui.Red));
            section.Cells.Add(new CustomCell
            {
                Title = $"Step {index + 1}: {action?.Name ?? step.ActionId}",
                Description = action == null ? "Not in this version of Notcho" : "",
                IsSelectable = false,
                CustomContent = tools
            });

            foreach (var parameter in action?.Parameters ?? [])
            {
                var name = parameter.Name;
                section.Cells.Add(this.ParameterCell(parameter, step.Parameter(name), dialogs, value =>
                {
                    var latest = deck.Layout.FindKey(key.Id) is { } at ? at.Folder.Keys[at.Slot]!.Steps[index] : step;
                    SaveSteps(Replace(index, latest with { Parameters = WithParameter(latest.Parameters, name, value) }), false);
                }));
            }

            var delay = this.DebouncedEntry("Then wait (ms)", step.DelayMs > 0 ? step.DelayMs.ToString(System.Globalization.CultureInfo.InvariantCulture) : "", "0", text =>
            {
                var ms = Int32.TryParse(text, out var n) ? Math.Clamp(n, 0, DeckCatalog.MaxStepDelayMs) : 0;
                var latest = deck.Layout.FindKey(key.Id) is { } at ? at.Folder.Keys[at.Slot]!.Steps[index] : step;
                SaveSteps(Replace(index, latest with { DelayMs = ms }), false);
            });
            delay.Keyboard = Keyboard.Numeric;
            section.Cells.Add(delay);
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
            section.Cells.Add(Captioned("Add a step", picker));
            section.Cells.Add(Button("Cancel", () => { deckAddingStep = false; this.Rebuild(); }));
        }
        else
        {
            section.Cells.Add(Button(key.Steps.Count == 0 ? "Add the first step" : "Add a step", () => { deckAddingStep = true; this.Rebuild(); }));
        }
    }

    static List<DeckStep> Swap(IReadOnlyList<DeckStep> steps, int a, int b)
    {
        var swapped = steps.ToList();
        (swapped[a], swapped[b]) = (swapped[b], swapped[a]);
        return swapped;
    }

    /// <summary>A text box that saves a moment after typing stops (and when Return is pressed), without rebuilding the page.</summary>
    EntryCell DebouncedEntry(string title, string value, string placeholder, Action<string> save)
    {
        var entry = new EntryCell { Title = title, ValueText = value, Placeholder = placeholder };
        var token = 0;
        var saved = value;
        void Commit()
        {
            var text = (entry.ValueText ?? "").Trim();
            if (text == saved)
                return;
            saved = text;
            save(text);
        }
        entry.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != EntryCell.ValueTextProperty.PropertyName)
                return;
            var mine = ++token;
            this.Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(700), () =>
            {
                if (mine == token)
                    Commit();
            });
        };
        entry.Completed += (_, _) => Commit();
        return entry;
    }

    // ---------------------------------------------------------------------------------------------
    // Faces
    // ---------------------------------------------------------------------------------------------

    /// <summary>
    /// The face switcher (Inactive / Active / Pressed) and, for the face picked, a preview, the icon, the
    /// icon colour and the background colour, each with a reset back to what it falls back to.
    /// </summary>
    void AddFaceEditor(TableSection section, DeckService deck, bool stateful, Func<KeyState, ResolvedFace> resolved, Func<KeyState, KeyFace> stored, Action<KeyState, KeyFace> save, IFileDialogs dialogs)
    {
        if (!stateful && deckFace == KeyState.Active)
            deckFace = KeyState.Inactive;
        var state = deckFace;
        var face = stored(state);

        void Save(KeyFace changed)
        {
            save(state, changed);
            this.Rebuild();
        }

        var states = new HorizontalStackLayout { Spacing = 6 };
        foreach (var each in Enum.GetValues<KeyState>().Where(s => stateful || s != KeyState.Active))
            states.Children.Add(Chip(each.ToString(), () => { deckFace = each; this.Rebuild(); }, each == state, Ui.Blue));
        var explain = state switch
        {
            KeyState.Active => "While it's on: playing, muted, running. Unset, it takes the Inactive look with the action's \"on\" icon and colour.",
            KeyState.Pressed => "While it's held down and running. Unset, it takes the look it was pressed from, a little lighter.",
            _ => "Its resting look."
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
        section.Cells.Add(this.ColorCell("Icon colour", face.IconColor, color => Save(face with { IconColor = color })));
        section.Cells.Add(this.ColorCell("Background", face.BackgroundColor, color => Save(face with { BackgroundColor = color })));

        if (state != KeyState.Inactive)
            section.Cells.Add(this.DebouncedEntry("Label while " + (state == KeyState.Active ? "on" : "pressed"), face.Label ?? "", "Same as the key's", text =>
            {
                save(state, stored(state) with { Label = text.Length == 0 ? null : text });
            }));

        section.Cells.Add(Button("Use this look for every state", () =>
        {
            var current = stored(state);
            foreach (var other in Enum.GetValues<KeyState>().Where(s => s != state && (stateful || s != KeyState.Active)))
                save(other, current with { Label = other == KeyState.Inactive ? stored(KeyState.Inactive).Label : current.Label });
            this.Rebuild();
        }));
    }

    CustomCell IconPicker(KeyFace face, Action<KeyFace> save, IFileDialogs dialogs)
    {
        var search = new Entry { Text = deckIconSearch, Placeholder = "Search icons", WidthRequest = 220, FontSize = 13, TextColor = Ui.Text, PlaceholderColor = Ui.Tertiary };
        var token = 0;
        search.TextChanged += (_, e) =>
        {
            var mine = ++token;
            this.Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(400), () =>
            {
                if (mine != token)
                    return;
                deckIconSearch = e.NewTextValue ?? "";
                this.Rebuild();
            });
        };

        var actions = new HorizontalStackLayout
        {
            Spacing = 6,
            HorizontalOptions = LayoutOptions.Start,
            Children =
            {
                search,
                Chip("Default", () => save(face with { Icon = null, Image = null }), face.Icon == null && face.Image == null),
                Chip(face.Image != null ? "Change picture…" : "Picture…", async () =>
                {
                    var path = await dialogs.PickAnyAsync("Choose a picture, or an app to use its icon");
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
        body.Children.Add(names.Count == 0 ? Ui.Label("No icons match.", 12, color: Ui.Secondary) : grid);
        var total = MotionIconLibrary.Names.Count(n => query.Length == 0 || n.Contains(query, StringComparison.OrdinalIgnoreCase));
        if (total > names.Count)
            body.Children.Add(Ui.Label($"{names.Count} of {total} shown. Search to find the rest.", 11, color: Ui.Secondary));
        return Captioned("Icon", body);
    }

    /// <summary>Preset swatches, a #RRGGBB box and Default, which goes back to what the colour falls back to.</summary>
    CustomCell ColorCell(string title, string? color, Action<string?> save)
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

        var hex = new Entry { Text = color ?? "", Placeholder = "#RRGGBB", WidthRequest = 84, FontSize = 12, TextColor = Ui.Text, PlaceholderColor = Ui.Tertiary };
        hex.Completed += (_, _) =>
        {
            if (KeyFaces.NormalizeColor(hex.Text) is { } normalized)
                save(normalized);
        };
        var custom = new HorizontalStackLayout { Spacing = 6, HorizontalOptions = LayoutOptions.Start, Children = { hex, Chip("Default", () => save(null), color == null) } };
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
            var empty = Section(dial == null ? "Empty dial" : "Change what this dial controls", "A dial turns a value up and down, and runs something when it's pressed.");
            var chips = deck.Catalog.Dials.Select(d => Chip(d.Name, () =>
            {
                deckChoosingAction = false;
                var fresh = DeckDefaults.NewDial(d);
                this.SaveDeck(deck, DeckLayoutEditor.SetDial(deck.Layout, slot, dial == null ? fresh : fresh with { Id = dial.Id, Inactive = dial.Inactive with { Icon = null }, Active = dial.Active, Pressed = dial.Pressed, TrackColor = dial.TrackColor }));
            }, dial?.ActionId == d.Id));
            empty.Cells.Add(new CustomCell { CustomContent = new VerticalStackLayout { Padding = new Thickness(0, 8), WidthRequest = CellContentWidth, Children = { ChipRows(chips) } }, IsSelectable = false });
            if (dial != null)
                empty.Cells.Add(Button("Cancel", () => { deckChoosingAction = false; this.Rebuild(); }));
            return empty;
        }

        var section = Section(action?.Name ?? "Dial", "Drag its slider, or swipe across it on a phone. Pressing it runs its press.");
        section.Cells.Add(new CustomCell
        {
            Title = "Controls",
            IsSelectable = false,
            CustomContent = new HorizontalStackLayout
            {
                Spacing = 8,
                HorizontalOptions = LayoutOptions.End,
                Children = { Ui.Label(action?.Name ?? "Unknown", 13, color: Ui.Secondary), Chip("Change", () => { deckChoosingAction = true; this.Rebuild(); }) }
            }
        });
        section.Cells.Add(this.DebouncedEntry("Label", dial.Label ?? "", action?.Name ?? "", text => deck.Save(DeckLayoutEditor.UpdateDial(deck.Layout, dial.Id, d => d with { Label = text.Length == 0 ? null : text }))));
        var step = this.DebouncedEntry("Step", dial.Step?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "", DeckCatalog.Text(action?.DefaultStep ?? 1), text =>
        {
            double? value = Double.TryParse(text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var n) && n > 0 ? n : null;
            deck.Save(DeckLayoutEditor.UpdateDial(deck.Layout, dial.Id, d => d with { Step = value }));
        });
        step.Keyboard = Keyboard.Numeric;
        section.Cells.Add(step);

        // What a press does.
        var press = dial.PressActionId;
        var presses = new List<View>
        {
            Chip("Its own", () => this.SaveDeck(deck, DeckLayoutEditor.UpdateDial(deck.Layout, dial.Id, d => d with { PressActionId = null })), press == null),
            Chip("Nothing", () => this.SaveDeck(deck, DeckLayoutEditor.UpdateDial(deck.Layout, dial.Id, d => d with { PressActionId = DeckActionIds.None })), press == DeckActionIds.None)
        };
        presses.AddRange(deck.Catalog.Actions.Where(a => a.Parameters.Count == 0 && !a.NeedsScripts).Select(a => Chip(a.Name, () =>
            this.SaveDeck(deck, DeckLayoutEditor.UpdateDial(deck.Layout, dial.Id, d => d with { PressActionId = a.Id })), press == a.Id)));
        section.Cells.Add(Captioned("When pressed", ChipRows(presses)));

        section.Cells.Add(this.ColorCell("Slider colour", dial.TrackColor, color => this.SaveDeck(deck, DeckLayoutEditor.UpdateDial(deck.Layout, dial.Id, d => d with { TrackColor = color }))));

        this.AddFaceEditor(section, deck, deck.LookOf(dial).Stateful,
            state => deck.FaceOf(dial, state, state == KeyState.Active),
            state => dial.Face(state),
            (state, face) => deck.Save(DeckLayoutEditor.UpdateDial(deck.Layout, dial.Id, d => d.WithFace(state, face))),
            new NoPictures());

        var clear = Button("Remove this dial", () =>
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

    TableSection DeckRemoteSection(DeckRemote remote, AppSettings settings)
    {
        var footer = "Remote serves the deck to phones on this computer's local network. They pair once with the code shown in the notch's Deck tab. Only the keys on your deck can be pressed; a phone can't send anything else to run.";
        if (settings.DeckUseHttps)
            footer += "\n\nTrusting the certificate on an iPhone: open the certificate's address in Safari and allow the download, install it in Settings ▸ Profile Downloaded, then turn it on in Settings ▸ General ▸ About ▸ Certificate Trust Settings. On Android: download it, then Settings ▸ Security ▸ Encryption & credentials ▸ Install a certificate ▸ CA certificate. A new certificate (or a new address for this computer) needs trusting again; the .local address keeps working when the address changes.";
        var section = Section("Remote", footer);

        var status = remote.IsOn
            ? remote.Url is { } url ? $"On at {url.TrimEnd('/')} (or {remote.LocalUrl?.TrimEnd('/')})" : "On, but there's no local network"
            : remote.Error ?? "Off";
        section.Cells.Add(Switch("Remote", "dot.radiowaves.up.forward", Ui.Green, remote.IsOn, on =>
        {
            _ = on ? remote.TurnOnAsync() : remote.TurnOffAsync();
        }));
        section.Cells.Add(new LabelCell { Title = "Status", ValueText = status, IsSelectable = false });
        section.Cells.Add(Switch("Turn Remote on when Notcho starts", "power", Ui.Green, settings.DeckRemoteAtLaunch, on => settings.DeckRemoteAtLaunch = on));
        section.Cells.Add(Switch("Ask before a new phone pairs", "hand.raised.fill", Ui.Orange, settings.DeckAskBeforePairing, on => settings.DeckAskBeforePairing = on));

        var offAfter = new List<View>();
        foreach (var minutes in new[] { 15d, 60, 240, 0 })
            offAfter.Add(Chip(minutes == 0 ? "Never" : minutes >= 60 ? $"{minutes / 60:0} h" : $"{minutes:0} min", () => { settings.DeckRemoteAutoOff = minutes; this.Rebuild(); }, settings.DeckRemoteAutoOff == minutes));
        section.Cells.Add(Captioned("Turn off with no phone connected after", ChipRows(offAfter)));

        var port = this.DebouncedEntry("Port", ((int)settings.DeckPort).ToString(System.Globalization.CultureInfo.InvariantCulture), AppSettings.DefaultDeckPort.ToString(System.Globalization.CultureInfo.InvariantCulture), text =>
        {
            if (Int32.TryParse(text, out var value))
                settings.DeckPort = value;
        });
        port.Keyboard = Keyboard.Numeric;
        port.Description = "Used the next time Remote turns on. Taken by something else, Remote picks another.";
        section.Cells.Add(port);

        var https = Switch("Use HTTPS", "lock.fill", Ui.Blue, settings.DeckUseHttps, on =>
        {
            settings.DeckUseHttps = on;
            this.Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(600), () => this.Rebuild());
        });
        https.Description = "Encrypts the deck on the network with a certificate of this computer's own. Each phone warns about it until you trust it there; plain HTTP works without that step.";
        section.Cells.Add(https);
        if (settings.DeckUseHttps && remote.CertificateFingerprint is { } fingerprint)
        {
            var certificate = new LabelCell { Title = "Certificate", ValueText = fingerprint[..23] + "…", IsSelectable = false };
            certificate.Description = remote.CertificateUrl is { } download
                ? $"Get it on a phone from {download}. Check the fingerprint starts the same."
                : "Turn Remote on to get it on a phone.";
            section.Cells.Add(certificate);
            section.Cells.Add(Button("Make a new certificate", () => _ = remote.NewCertificateAsync().ContinueWith(_ => this.Dispatcher.Dispatch(() => this.Rebuild()))));
        }

        var scripts = Switch("Allow scripts and Shortcuts", "terminal.fill", Ui.Red, settings.DeckScriptsEnabled, on => settings.DeckScriptsEnabled = on);
        scripts.Description = "Keys that run a script or a Shortcut only work while this is on. It's never turned on by restoring a backup.";
        section.Cells.Add(scripts);
        return section;
    }

    TableSection DeckDevicesSection(DeckRemote remote)
    {
        var section = Section("Paired phones", "Removing a phone stops its deck working until it pairs again.");
        var connected = remote.ConnectedDeviceIds;
        foreach (var device in remote.Devices.OrderByDescending(d => d.LastSeen))
        {
            var cell = new CustomCell
            {
                Title = device.Name,
                Description = (connected.Contains(device.Id) ? "Connected now · " : $"Last used {device.LastSeen.ToLocalTime():g} · ") + $"paired {device.PairedAt.ToLocalTime():d}",
                IsSelectable = false,
                CustomContent = new HorizontalStackLayout
                {
                    Spacing = 6,
                    Children =
                    {
                        Chip("Mouse & keyboard", () =>
                        {
                            remote.Input.Allow(device.Id, !remote.Input.IsAllowed(device.Id));
                            this.Rebuild();
                        }, remote.Input.IsAllowed(device.Id), tint: Ui.Orange),
                        Chip("Remove", () =>
                        {
                            remote.Input.Allow(device.Id, false);
                            remote.Revoke(device.Id);
                            this.Rebuild();
                        }, tint: Ui.Red)
                    }
                }
            };
            section.Cells.Add(cell);
        }
        if (remote.Devices.Count > 1)
        {
            var all = Button("Remove every phone", () =>
            {
                foreach (var device in remote.Devices)
                    remote.Input.Allow(device.Id, false);
                remote.RevokeAll();
                this.Rebuild();
            });
            all.ButtonTextColor = Ui.Red;
            section.Cells.Add(all);
        }
        return section;
    }

    // ---------------------------------------------------------------------------------------------
    // Mouse and keyboard, and presentation mode
    // ---------------------------------------------------------------------------------------------

    TableSection DeckInputSection(DeckInput input, AppSettings settings)
    {
        var footer = input.IsAvailable
            ? "A paired phone's Remote page becomes a touchpad and keyboard for this computer: it moves the pointer, clicks and types into whatever is in front, like you could. Only phones you turn it on for below, only while this is on, and the notch's Deck tab shows when a phone is driving. The deck's keystroke keys (the slide keys, Press keys) need the system's permission but not this switch."
            : "Using this computer's mouse and keyboard from a phone isn't available here yet. The rest of the deck, and the slide keys' presentation mode, still work.";
        var section = Section("Mouse & keyboard", footer);
        if (!input.IsAvailable)
            return section;

        input.CheckTrust();
        var enabled = Switch("Let paired phones use the mouse and keyboard", "keyboard", Ui.Orange, settings.DeckInputEnabled, on => settings.DeckInputEnabled = on);
        section.Cells.Add(enabled);
        if (input.TrustLocation is { } location)
        {
            var permission = new LabelCell
            {
                Title = "Permission",
                ValueText = input.IsTrusted ? "Allowed" : "Not allowed yet",
                Description = input.IsTrusted ? "" : $"The system has to let Notcho control this computer, for phones and for keystroke keys: {location}. A new build of Notcho may need allowing again.",
                IsSelectable = false
            };
            section.Cells.Add(permission);
            if (!input.IsTrusted)
                section.Cells.Add(Button("Allow Notcho…", () =>
                {
                    input.RequestTrust();
                    this.Dispatcher.DispatchDelayed(TimeSpan.FromSeconds(3), () => this.Rebuild());
                }));
        }
        return section;
    }

    TableSection PresentationSection(DeckService deck, AppSettings settings, PresentationService presentation)
    {
        var section = Section("Presentation mode", $"One switch on the deck (Presentation mode) gets this computer ready to present, and puts everything back the way it was when it's turned off - or when Notcho quits. The deck's Presentation folder has it, with keys for the slides: they press the keys PowerPoint, Keynote and most slide apps share (→, ←, B, Esc), and each can be changed.");
        if (presentation.CanHideIcons)
            section.Cells.Add(Switch("Hide the desktop's icons", "eye.slash", Ui.Orange, settings.PresentHideIcons, on => settings.PresentHideIcons = on));
        if (presentation.CanHideDock)
            section.Cells.Add(Switch($"Hide the {presentation.DockName}", "dock.rectangle", Ui.Orange, settings.PresentHideDock, on => settings.PresentHideDock = on));
        section.Cells.Add(Switch("Keep awake, with the screen on", "cup.and.saucer.fill", Ui.Yellow, settings.PresentKeepAwake, on => settings.PresentKeepAwake = on));

        if (DeckDefaults.CanAddPresentationFolder(deck.Layout, out var slot))
            section.Cells.Add(Button("Add the Presentation folder to the deck", () =>
            {
                this.SaveDeck(deck, DeckDefaults.AddPresentationFolder(deck.Layout, deck.Catalog, slot));
            }));
        return section;
    }
}
