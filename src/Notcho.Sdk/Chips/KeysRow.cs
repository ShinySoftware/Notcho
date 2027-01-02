using Notcho.Platform;
using Notcho.Services;
using Notcho.Services.Deck;
using Notcho.Views;
using CustomCell = Shiny.Maui.Controls.Cells.CustomCell;

namespace Notcho.Chips;

/// <summary>
/// A feature's Settings page's keys: the bindings that press one of its actions, shown and picked in place, from the one
/// store every trigger is kept in (<see cref="IPressBindings"/>), so a key is never set in two places that disagree. The
/// chips are None, the keys this head offers held on their own, and the feature's own suggested shortcuts, leaving out
/// any another binding or feature has; picking one moves the action's first key there (or binds one), None takes every
/// key off it. Any other shortcut is made in Settings ▸ Keys and gestures, which lists it here too.
/// </summary>
public sealed class KeysRow
{
    static readonly KeysRowLocalized L = new(Strings.For<KeysRow>());

    KeysRow()
    {
    }

    /// <summary>
    /// The chips for <paramref name="actionId"/>'s key (with <paramref name="parameter"/> at <paramref name="value"/>,
    /// where one's named), under <paramref name="caption"/>. <paramref name="held"/>: offer the keys held on their own;
    /// <paramref name="shortcuts"/>: the shortcuts offered where the head takes them. <paramref name="changed"/> is called
    /// once the binding changed, to build the page again.
    /// </summary>
    public static CustomCell Picker(IPressBindings presses, string caption, string actionId, Action changed, bool held = true, IEnumerable<string>? shortcuts = null,
        string? parameter = null, string? value = null, Color? tint = null, string? note = null, bool caughtByItself = false)
    {
        var mac = OperatingSystem.IsMacOS();
        var mine = presses.KeysFor(actionId, parameter, value);
        var current = mine.FirstOrDefault();
        var taken = presses.TakenKeys(current?.Id);
        var offered = new List<string>();
        if (held)
            offered.AddRange(presses.KeysHere);
        // A feature that catches its own keys (the KVM's, in its capture's handler) takes shortcuts where the head can't watch them.
        if ((presses.HasShortcuts || caughtByItself) && shortcuts != null)
            offered.AddRange(shortcuts.Select(KeyShortcuts.Normalise).OfType<string>());
        // A key made in Settings ▸ Keys and gestures is shown as picked, though it's none of these.
        if (current != null && !offered.Contains(current.Place, StringComparer.OrdinalIgnoreCase))
            offered.Insert(0, current.Place);
        var colour = tint ?? Ui.Blue;
        var chips = offered
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(k => String.Equals(k, current?.Place, StringComparison.OrdinalIgnoreCase) || !taken.Contains(PressBindingLists.Normal(k)))
            .Select(k => SettingsKit.Chip(PressBinding.Labels.Of(PressTriggers.KindOf(k), k, mac), () =>
            {
                Pick(presses, actionId, parameter, value, k);
                changed();
            }, String.Equals(k, current?.Place, StringComparison.OrdinalIgnoreCase), colour))
            .Prepend(SettingsKit.Chip(L.None, () =>
            {
                foreach (var binding in presses.KeysFor(actionId, parameter, value))
                    presses.Remove(binding.Id);
                changed();
            }, current == null, colour))
            .ToList();
        var more = mine.Skip(1).Select(b => b.Label(mac)).ToList();
        var said = more.Count > 0 ? L.AlsoFormat(String.Join(", ", more)) : null;
        var lines = new[] { note, said, L.Elsewhere }.Where(t => !String.IsNullOrEmpty(t));
        return SettingsKit.Captioned(caption, SettingsKit.ChipRows(chips), String.Join("\n", lines));
    }

    /// <summary>The action's first key moved to <paramref name="key"/>, or a key bound for it where it has none.</summary>
    public static void Pick(IPressBindings presses, string actionId, string? parameter, string? value, string key)
    {
        var first = presses.KeysFor(actionId, parameter, value).FirstOrDefault();
        var kind = PressTriggers.KindOf(key);
        if (first != null)
        {
            presses.Update(first.Id, b => b with { Trigger = kind, Place = PressBindingLists.Normal(key), On = true });
            return;
        }
        IReadOnlyDictionary<string, string>? parameters = parameter == null || value == null ? null : new Dictionary<string, string> { [parameter] = value };
        presses.Add(new MovedBinding(kind, key, actionId, parameters));
    }

    /// <summary>A key's or a shortcut's name as it's shown, for a feature's own words ("Ready: hold Right ⌥").</summary>
    public static string Label(string key) => PressBinding.Labels.Of(PressTriggers.KindOf(key), key, OperatingSystem.IsMacOS());
}
