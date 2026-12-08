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
            layout = DeckLayoutEditor.SetKey(layout, new DeckSlot(root, slot), Dressed(NewKey(action!, parameters)));

        layout = AddPresentationFolder(layout, catalog, new DeckSlot(root, 13));
        layout = DeckLayoutEditor.AddFolder(layout, new DeckSlot(root, 14), catalog.Localized.MoreFolder, out _);
        layout = DressFolderKey(layout, new DeckSlot(root, 14), MoreFolderFace);
        return layout;
    }

    // ---------------------------------------------------------------------------------------------
    // The starting deck's colours
    // ---------------------------------------------------------------------------------------------

    /// <summary>
    /// What the starting deck's keys wear, by action: a deep tinted key with a bright icon of the same family (media
    /// purple, sound teal, mute salsa, Keep Awake coffee and cheese, timers orange, recording pink, the teleprompter
    /// blue, brightness yellow, the slide keys by what they do). Only the deck Notcho makes (and a Presentation folder
    /// it adds) is dressed; a key someone adds later starts plain, as before. Each colour sits on the key's Inactive
    /// face, so an action's "on" icon and accent still show when it's on.
    /// </summary>
    static readonly Dictionary<string, KeyFace> StartingFaces = new()
    {
        ["media.previous"] = new(IconColor: "#C9A7FF", BackgroundColor: "#24163D"),
        ["media.playpause"] = new(IconColor: "#EBDDFF", BackgroundColor: "#3A1F66"),
        ["media.next"] = new(IconColor: "#C9A7FF", BackgroundColor: "#24163D"),
        ["sound.down"] = new(IconColor: "#2EC4B6", BackgroundColor: "#0E3633"),
        ["sound.up"] = new(IconColor: "#5EE6D8", BackgroundColor: "#0E3633"),
        ["sound.mute"] = new(IconColor: "#FF6B5E", BackgroundColor: "#4A1512"),
        ["awake.toggle"] = new(IconColor: "#FFC93C", BackgroundColor: "#3B2610"),
        ["timer.start"] = new(IconColor: "#FF9F1C", BackgroundColor: "#4A2A08"),
        ["timer.cancel"] = new(IconColor: "#FF8A66", BackgroundColor: "#3A1A12"),
        ["notes.record"] = new(IconColor: "#FF5C8A", BackgroundColor: "#4A0F22"),
        ["prompter.toggle"] = new(IconColor: "#5AB8FF", BackgroundColor: "#10304D"),
        ["display.down"] = new(IconColor: "#E6C200", BackgroundColor: "#3D3405"),
        ["display.up"] = new(IconColor: "#FFD60A", BackgroundColor: "#3D3405"),
        ["present.mode"] = new(IconColor: "#FF9F1C", BackgroundColor: "#3D2508"),
        ["slides.start"] = new(IconColor: "#30D158", BackgroundColor: "#143D24"),
        ["slides.previous"] = new(IconColor: "#5AB8FF", BackgroundColor: "#10304D"),
        ["slides.next"] = new(IconColor: "#5AB8FF", BackgroundColor: "#10304D"),
        ["present.icons"] = new(IconColor: "#C9A7FF", BackgroundColor: "#2A1F3D"),
        ["present.dock"] = new(IconColor: "#C9A7FF", BackgroundColor: "#2A1F3D"),
        ["slides.black"] = new(IconColor: "#EDEDED", BackgroundColor: "#141414"),
        ["slides.end"] = new(IconColor: "#FF6B5E", BackgroundColor: "#4A1512")
    };

    /// <summary>The Presentation folder's key: guacamole green, with a rocket (it takes off into the talk).</summary>
    static readonly KeyFace PresentationFolderFace = new(Icon: DeckCatalog.Icon("rocket", "folder"), IconColor: "#8AC926", BackgroundColor: "#143D24");

    /// <summary>The More folder's key: crema on a dark plate, with the "more" dots.</summary>
    static readonly KeyFace MoreFolderFace = new(Icon: DeckCatalog.Icon("more", "folder"), IconColor: "#FFF5E1", BackgroundColor: "#2B2118");

    /// <summary>A starting key in its colours; one without colours of its own stays as it is.</summary>
    static DeckKey Dressed(DeckKey key)
        => StartingFaces.TryGetValue(key.ActionId, out var face) && key.Inactive.IsEmpty ? key with { Inactive = face } : key;

    /// <summary>The folder key in <paramref name="slot"/> in the given face, when there is one there.</summary>
    static DeckLayout DressFolderKey(DeckLayout layout, DeckSlot slot, KeyFace face)
    {
        var key = layout.Folder(slot.FolderId)?.Keys.ElementAtOrDefault(slot.Index);
        return key is { ActionId: DeckActionIds.Folder } ? DeckLayoutEditor.SetKey(layout, slot, key with { Inactive = face }) : layout;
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
        layout = DressFolderKey(layout, slot, PresentationFolderFace);
        var folder = layout.Folder(folderId);
        if (folder == null)
            return layout;

        var actions = PresentationKeys.Select(catalog.Action).Where(a => a is { IsAvailable: true }).ToList();
        var first = DeckLayoutEditor.FirstKeySlot(folder);
        var room = Math.Min(actions.Count, folder.Keys.Count - first);
        for (var i = 0; i < room; i++)
            layout = DeckLayoutEditor.SetKey(layout, new DeckSlot(folderId, first + i), Dressed(NewKey(actions[i]!)));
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
