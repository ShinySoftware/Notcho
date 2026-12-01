using Notcho.Deck;

namespace Notcho.Services.Deck;

/// <summary>The deck Notcho starts with: the controls people reach for most, 5 × 3, no dials.</summary>
public static class DeckDefaults
{
    public static DeckLayout Create(DeckCatalog catalog)
    {
        var layout = DeckLayoutEditor.Empty(DeckGridSize.Standard, 0);
        var root = DeckLayoutEditor.RootId;

        (string Action, Dictionary<string, string>? Parameters)?[] keys =
        [
            ("media.previous", null), ("media.playpause", null), ("media.next", null), ("sound.down", null), ("sound.up", null),
            ("sound.mute", null), ("awake.toggle", null), ("timer.start", new() { ["minutes"] = "5" }), ("timer.cancel", null), ("notes.record", null),
            ("prompter.toggle", null), ("display.down", null), ("display.up", null), null, null
        ];

        var placed = keys
            .Select((spec, slot) => (Slot: slot, Parameters: spec?.Parameters, Action: spec is { } s ? catalog.Action(s.Action) : null))
            .Where(k => k.Action != null);
        foreach (var (slot, parameters, action) in placed)
            layout = DeckLayoutEditor.SetKey(layout, new DeckSlot(root, slot), NewKey(action!, parameters));

        layout = DeckLayoutEditor.AddFolder(layout, new DeckSlot(root, 14), "More", out _);
        return layout;
    }

    /// <summary>A new key for an action, labelled the way the action describes itself.</summary>
    public static DeckKey NewKey(DeckAction action, IReadOnlyDictionary<string, string>? parameters = null)
    {
        var key = new DeckKey
        {
            Id = DeckLayoutEditor.NewId("k"),
            ActionId = action.Id,
            Parameters = parameters ?? action.Parameters.Where(p => p.Default.Length > 0).ToDictionary(p => p.Name, p => p.Default),
            Confirm = action.NeedsScripts
        };
        return key with { Label = action.Describe(key) is { Length: > 0 } label ? label : action.Name };
    }

    public static DeckDial NewDial(DeckDialAction action)
        => new() { Id = DeckLayoutEditor.NewId("d"), ActionId = action.Id, Label = action.Name };
}
