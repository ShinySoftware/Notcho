using Notcho.Chips;
using Notcho.Platform;
using Notcho.Services;
using Notcho.Services.Deck;
using Notcho.Views;
using static Notcho.Chips.SettingsKit;
using CommandCell = Shiny.Maui.Controls.Cells.CommandCell;
using LabelCell = Shiny.Maui.Controls.Cells.LabelCell;
using TableSection = Shiny.Maui.Controls.Sections.TableSection;

namespace Notcho.Pages;

/// <summary>
/// Settings ▸ Keys and gestures: every key and shortcut bound to an action, in one list, whichever feature's page set it,
/// each turned off, changed or taken away in place; and Add a key, for anything Notcho does (what's in the Deck's
/// catalogue, or the chips' own actions without it), with the parameter a choice needs, held on its own or as a shortcut.
/// Only keys no other binding or feature has are offered. A More row (no tab's gear opens it), shown where the head can
/// watch keys in other apps. Nothing is typed: it shows in the panel everywhere.
/// </summary>
sealed class KeysPage(Presses presses, KeysPageLocalized l) : ChipSettingsPage
{
    public const string PageId = "Keys";

    /// <summary>The binding whose choices are open beneath it; kept as the page is built again.</summary>
    static string? editing;

    /// <summary>A key being added: the group, the action, its choice and the modifiers picked so far, in that order.</summary>
    static bool adding;
    static string? addGroup;
    static string? addAction;
    static string? addChoice;
    static KeyStrokeModifiers? addModifiers;

    SettingsPageHost page = null!;

    public override string Id => PageId;
    public override string Title => l.Title;
    public override string Keywords => l.Keywords;
    public override string? Description => l.Description;
    public override string? Symbol => "keyboard";
    public override bool ShowsInPanel => true;
    public override bool IsShown => presses.HasKeys;

    // Accessibility may have been allowed since: the system says nothing when it is.
    public override void Appearing(SettingsPageHost page) => presses.Follow();

    public override void Build(IList<TableSection> sections, SettingsPageHost page)
    {
        this.page = page;
        var actions = presses.Actions().GroupBy(a => a.Id).ToDictionary(g => g.Key, g => g.First());
        if (!presses.IsTrusted)
            sections.Add(this.AccessSection());
        sections.Add(this.KeysSection(actions));
        sections.Add(this.AddSection(actions.Values));
    }

    TableSection AccessSection()
    {
        var section = Section(l.AccessTitle, null);
        section.Cells.Add(new LabelCell { Title = l.NeedsAccessTitle, Description = l.NeedsAccess, IconSource = Ui.SymbolSource("lock.fill", 16, Ui.Orange), IsSelectable = false });
        section.Cells.Add(Button(l.AllowAccess, () =>
        {
            presses.RequestTrust();
            this.page.Dispatcher.DispatchDelayed(TimeSpan.FromSeconds(3), () =>
            {
                presses.Follow();
                this.page.RebuildPage();
            });
        }));
        return section;
    }

    /// <summary>Every key binding, the action it presses and how it stands; clicked, its switch, its keys and Remove beneath it.</summary>
    TableSection KeysSection(IReadOnlyDictionary<string, DeckAction> actions)
    {
        var mac = OperatingSystem.IsMacOS();
        var section = Section(l.KeysTitle, l.KeysFooter);
        var bindings = presses.All.Where(b => b.IsKey).ToList();
        if (bindings.Count == 0)
            section.Cells.Add(new LabelCell { Title = l.NoKeys, IsSelectable = false });
        foreach (var binding in bindings)
        {
            var action = actions.GetValueOrDefault(binding.ActionId);
            section.Cells.Add(new CommandCell
            {
                Title = action == null ? binding.ActionId : Presses.DescriptionOf(action, binding),
                Description = this.Status(binding, action),
                ValueText = binding.Label(mac),
                Command = new Command(() => this.Changed(() =>
                {
                    Breadcrumbs.Tapped("keys.binding");
                    editing = editing == binding.Id ? null : binding.Id;
                }))
            });
            if (editing == binding.Id)
                this.AddEditing(section, binding, mac);
        }
        return section;
    }

    /// <summary>Why a key isn't doing anything now, or its action's group when it is.</summary>
    string Status(PressBinding binding, DeckAction? action)
    {
        if (action == null)
            return l.NotHere;
        if (!binding.On)
            return l.TurnedOff;
        if (action.CatchesOwnKeys || presses.IsWatching(binding.Id))
            return action.Group;
        if (!action.IsAvailable || !action.Pressable(binding.Key))
            return l.WaitsForFeatureFormat(action.Group);
        return presses.IsTrusted ? l.TakenElsewhere : l.WaitsForAccess;
    }

    void AddEditing(TableSection section, PressBinding binding, bool mac)
    {
        section.Cells.Add(Switch(l.On, "keyboard", Ui.Blue, binding.On, on => this.Changed(() => presses.Update(binding.Id, b => b with { On = on }))));
        this.AddKeyChoices(section, binding.Id, binding.Place, mac, key => presses.Update(binding.Id, b => b with { Trigger = PressTriggers.KindOf(key), Place = PressBindingLists.Normal(key) }));
        section.Cells.Add(Button(l.Remove, () => this.Changed(() =>
        {
            presses.Remove(binding.Id);
            editing = null;
        })));
    }

    /// <summary>
    /// The keys a binding can have: the head's keys held on their own, then a shortcut's modifiers and its key, leaving out
    /// any another binding or feature has.
    /// </summary>
    void AddKeyChoices(TableSection section, string? id, string? current, bool mac, Action<string> picked)
    {
        var taken = presses.TakenKeys(id);
        var held = presses.KeysHere
            .Where(k => String.Equals(k, current, StringComparison.OrdinalIgnoreCase) || !taken.Contains(k))
            .Select(k => Chip(PressBinding.Labels.Of(PressTriggers.Key, k, mac), () => this.Changed(() => picked(k)), String.Equals(k, current, StringComparison.OrdinalIgnoreCase), Ui.Blue))
            .ToList();
        if (held.Count > 0)
            section.Cells.Add(Captioned(l.HeldKey, ChipRows(held)));
        if (!presses.HasShortcuts)
            return;
        var shortcut = KeyShortcuts.Parse(current);
        var modifiers = addModifiers ?? shortcut?.Modifiers ?? (KeyStrokeModifiers.Control | KeyStrokeModifiers.Option | KeyStrokeModifiers.Command);
        var choices = ModifierChoices.Select(m => (m, KeyShortcuts.Label(m, mac))).ToList();
        section.Cells.Add(ChoiceCell(l.Hold, "keyboard", Ui.Blue, choices, modifiers, m => this.Changed(() => addModifiers = m)));
        var keys = KeyShortcuts.Keys
            .Select(k => new KeyStroke(modifiers, k))
            .Where(s => s == shortcut || !taken.Contains(KeyShortcuts.Format(s)))
            .Select(s => Chip(KeyShortcuts.Label(s, mac), () => this.Changed(() =>
            {
                picked(KeyShortcuts.Format(s));
                addModifiers = null;
            }), s == shortcut, Ui.Blue))
            .ToList();
        section.Cells.Add(Captioned(l.ShortcutKey, ChipRows(keys)));
    }

    /// <summary>The modifiers a shortcut is made with here: every pair and three, as the features' own pages offer them.</summary>
    static readonly IReadOnlyList<KeyStrokeModifiers> ModifierChoices =
    [
        KeyStrokeModifiers.Control | KeyStrokeModifiers.Option | KeyStrokeModifiers.Command,
        KeyStrokeModifiers.Control | KeyStrokeModifiers.Option,
        KeyStrokeModifiers.Control | KeyStrokeModifiers.Option | KeyStrokeModifiers.Shift,
        KeyStrokeModifiers.Option | KeyStrokeModifiers.Command,
        KeyStrokeModifiers.Control | KeyStrokeModifiers.Shift
    ];

    /// <summary>
    /// Add a key: a group, one of its actions that a key can press (available here, and needing nothing only a key's
    /// editor gives), the choice it needs, then the key.
    /// </summary>
    TableSection AddSection(IEnumerable<DeckAction> all)
    {
        var mac = OperatingSystem.IsMacOS();
        var section = Section(l.AddTitle, l.AddFooter);
        if (!adding)
        {
            section.Cells.Add(Button(l.AddKey, () => this.Changed(() => adding = true)));
            return section;
        }
        var pressable = all.Where(a => a.IsAvailable && !a.NeedsPicking && !a.CatchesOwnKeys).ToList();
        var groups = pressable.Select(a => a.Group).Distinct().Order(StringComparer.CurrentCulture).ToList();
        section.Cells.Add(Captioned(l.Group, ChipRows(groups.Select(g => Chip(g, () => this.Changed(() =>
        {
            addGroup = g;
            addAction = null;
            addChoice = null;
        }), g == addGroup, Ui.Blue)))));
        var inGroup = pressable.Where(a => a.Group == addGroup).ToList();
        if (inGroup.Count > 0)
        {
            section.Cells.Add(Captioned(l.Action, ChipRows(inGroup.Select(a => Chip(a.Name, () => this.Changed(() =>
            {
                addAction = a.Id;
                addChoice = null;
            }), a.Id == addAction, Ui.Blue)))));
        }
        var action = inGroup.FirstOrDefault(a => a.Id == addAction);
        var choice = action?.Parameters.FirstOrDefault(p => p.Kind == DeckParameterKind.Choice);
        if (choice != null)
        {
            var offered = choice.Choices();
            section.Cells.Add(Captioned(choice.Title, ChipRows(offered.Select(c => Chip(c.Title, () => this.Changed(() => addChoice = c.Value), c.Value == addChoice, Ui.Blue)))));
        }
        var ready = action != null && (choice == null || addChoice != null);
        if (ready)
        {
            IReadOnlyDictionary<string, string>? parameters = choice == null ? null : new Dictionary<string, string> { [choice.Name] = addChoice! };
            this.AddKeyChoices(section, null, null, mac, key =>
            {
                presses.Add(MovedBinding.ForKey(key, action!.Id, parameters));
                Usage.Action("keys.add", ("action", action.Id));
                Cancel();
            });
        }
        section.Cells.Add(Button(l.Cancel, () => this.Changed(Cancel)));
        return section;
    }

    static void Cancel()
    {
        adding = false;
        addGroup = null;
        addAction = null;
        addChoice = null;
        addModifiers = null;
    }

    void Changed(Action change)
    {
        change();
        this.page.RebuildPage();
    }
}
