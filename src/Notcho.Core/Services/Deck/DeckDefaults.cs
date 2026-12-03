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

        layout = AddPresentationFolder(layout, catalog, new DeckSlot(root, 13));
        layout = DeckLayoutEditor.AddFolder(layout, new DeckSlot(root, 14), catalog.Localized.MoreFolder, out _);
        return layout;
    }

    /// <summary>
    /// The Presentation folder's label, which is also how it's found again, so it stays the same in every
    /// language.
    /// </summary>
    public const string PresentationFolderName = "Presentation";

    /// <summary>The actions the Presentation folder holds, in order after its Back key.</summary>
    static readonly string[] PresentationKeys =
    [
        "present.mode", "slides.start", "slides.previous", "slides.next",
        "present.icons", "present.dock", "slides.black", "slides.end", "awake.toggle"
    ];

    /// <summary>
    /// A Presentation folder in <paramref name="slot"/>: presentation mode, the slide keys, and the switches
    /// presentation mode is made of. Keys for actions this computer lacks are left out.
    /// </summary>
    public static DeckLayout AddPresentationFolder(DeckLayout layout, DeckCatalog catalog, DeckSlot slot)
    {
        layout = DeckLayoutEditor.AddFolder(layout, slot, PresentationFolderName, out var folderId);
        var folder = layout.Folder(folderId);
        if (folder == null)
            return layout;

        var actions = PresentationKeys.Select(catalog.Action).Where(a => a is { IsAvailable: true }).ToList();
        var first = DeckLayoutEditor.FirstKeySlot(folder);
        var room = Math.Min(actions.Count, folder.Keys.Count - first);
        for (var i = 0; i < room; i++)
            layout = DeckLayoutEditor.SetKey(layout, new DeckSlot(folderId, first + i), NewKey(actions[i]!));
        return layout;
    }

    /// <summary>The deck's Presentation folder: on the first page if there's one there, else anywhere; null when there's none.</summary>
    public static string? PresentationFolderId(DeckLayout layout)
    {
        bool IsPresentation(DeckKey? k) => k is { ActionId: DeckActionIds.Folder, Label: PresentationFolderName, FolderId: { } id } && layout.Folder(id) != null;
        return layout.Root.Keys.FirstOrDefault(IsPresentation)?.FolderId
            ?? layout.Folders.SelectMany(f => f.Keys).FirstOrDefault(IsPresentation)?.FolderId;
    }

    /// <summary>Whether a Presentation folder can be added to the root: there's room, and there isn't one already.</summary>
    public static bool CanAddPresentationFolder(DeckLayout layout, out DeckSlot slot)
    {
        slot = default;
        var hasOne = layout.Root.Keys.Any(k => k?.ActionId == DeckActionIds.Folder && k.Label == PresentationFolderName);
        if (hasOne || DeckLayoutEditor.FirstEmptySlot(layout.Root) is not { } empty)
            return false;
        slot = new DeckSlot(layout.Root.Id, empty);
        return true;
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
