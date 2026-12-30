using Notcho.Deck;

namespace Notcho.Services.Deck;

/// <summary>
/// The deck Notcho starts with, 8 × 4 with a volume and a brightness dial: media, sound and brightness; the timer, focus,
/// voice and the teleprompter; live keys, lights and the menu bar; window snapping; then a Presentation folder with a
/// slides wheel and the celebrations, and a More folder of the next keys along with the jog wheels for frames and scrolling.
/// </summary>
public static class DeckDefaults
{
    /// <summary>
    /// Raised when the starting deck gains keys, so a deck someone has already changed is topped up once (see
    /// <see cref="TopUp"/>). 3: the More folder filled and the Presentation folder's audience and poll keys. 4: the jog
    /// dials, in the More and Presentation folders' empty dial slots, as the phone's Jog page went. 5: dark mode and Lock
    /// screen, in the More folder. 6: the celebrations (confetti, nachos, fireworks), in the Presentation folder.
    /// </summary>
    public const int Version = 6;

    public static DeckLayout Create(DeckCatalog catalog)
    {
        var layout = DeckLayoutEditor.Empty(DeckGridSize.Large, 2);
        var root = DeckLayoutEditor.RootId;

        // A row each: media, sound and brightness; time, focus and voice; what's going on; windows, then the folders. A
        // key this computer can't do leaves its place empty, so the rows stay in line.
        (string Action, Dictionary<string, string>? Parameters)?[] keys =
        [
            ("media.previous", null), ("media.playpause", null), ("media.next", null), ("sound.down", null), ("sound.up", null), ("sound.mute", null), ("display.down", null), ("display.up", null),
            ("awake.toggle", null), ("timer.start", new() { ["minutes"] = "5" }), ("timer.cancel", null), ("timer.focus", null), ("notes.record", null), ("dictation.toggle", null), ("prompter.toggle", null), ("clean.screen", null),
            ("weather.now", null), ("worldclock.time", null), ("calendar.next", null), ("stats.cpu", null), ("stats.battery", null), ("lights.toggle", null), ("menubar.toggle", null), ("snap.layout", new() { ["layout"] = "Maximise" }),
            ("snap.layout", new() { ["layout"] = "LeftHalf" }), ("snap.layout", new() { ["layout"] = "RightHalf" }), null, null, null, null, null, null
        ];

        var placed = keys
            .Select((spec, slot) => (Slot: slot, Parameters: spec?.Parameters, Action: spec is { } s ? catalog.Action(s.Action) : null))
            .Where(k => k.Action is { IsAvailable: true });
        foreach (var (slot, parameters, action) in placed)
            layout = DeckLayoutEditor.SetKey(layout, new DeckSlot(root, slot), Dressed(NewKey(action!, parameters)));

        layout = AddPresentationFolder(layout, catalog, new DeckSlot(root, 30));
        layout = DeckLayoutEditor.AddFolder(layout, new DeckSlot(root, 31), catalog.Localized.MoreFolder, out var moreId);
        layout = DressFolderKey(layout, new DeckSlot(root, 31), MoreFolderFace);
        layout = Fill(layout, catalog, moreId, MoreKeysBeyond(layout));
        layout = FillDials(layout, catalog.Dial, moreId, MoreDials);
        if (PresentationFolderId(layout) is { } presentation)
            layout = FillDials(layout, catalog.Dial, presentation, PresentationDials);

        // The dials: the volume, and the display's brightness beside it.
        var dials = StartingDials.Select(catalog.Dial).Where(d => d is { IsAvailable: true }).ToList();
        for (var i = 0; i < Math.Min(dials.Count, layout.DialCount); i++)
            layout = DeckLayoutEditor.SetDial(layout, new DeckSlot(root, i, IsDial: true), NewDial(dials[i]!));
        return layout;
    }

    /// <summary>The starting deck's dials, in order.</summary>
    static readonly string[] StartingDials = ["dial.volume", "dial.brightness"];

    /// <summary>The More folder's dials: the jog wheels, stepping frames and scrolling, in the app in front.</summary>
    public static readonly IReadOnlyList<string> MoreDials = [JogDials.Frames, JogDials.Scroll];

    /// <summary>The Presentation folder's dials: a wheel for the slides.</summary>
    public static readonly IReadOnlyList<string> PresentationDials = [JogDials.Slides];

    /// <summary>
    /// Puts dials for these actions in the folder's empty dial slots, in order, skipping any this computer can't do and any
    /// the folder already has; nothing already there is moved or replaced, and a deck without dials gets none.
    /// </summary>
    public static DeckLayout FillDials(DeckLayout layout, Func<string, DeckDialAction?> dials, string folderId, IEnumerable<string> wanted)
    {
        var folder = layout.Folder(folderId);
        if (folder == null)
            return layout;
        var fresh = wanted
            .Select(dials)
            .OfType<DeckDialAction>()
            .Where(d => d.IsAvailable && !folder.Dials.Any(f => f?.ActionId == d.Id));
        foreach (var action in fresh)
        {
            var current = layout.Folder(folderId)!;
            var empty = Enumerable.Range(0, current.Dials.Count).FirstOrDefault(i => current.Dials[i] == null, -1);
            if (empty >= 0)
                layout = DeckLayoutEditor.SetDial(layout, new DeckSlot(folderId, empty, IsDial: true), NewDial(action));
        }
        return layout;
    }

    /// <summary>
    /// What the More folder holds, in order after its Back key: on a deck of today, the next keys along from the first page
    /// (the timer's and focus's others, Dictation's paste, the teleprompter's voice and restart, Clean's others, more
    /// window layouts, the edge light, every menu bar item, dark mode and locking the screen); on a deck from before (5 × 3), which has no room for them on
    /// its first page, the live keys and the rest that page now carries come first. One this computer can't do is left
    /// out, as is one already in the folder.
    /// </summary>
    static readonly (string Action, Dictionary<string, string>? Parameters)[] MoreKeys =
    [
        ("weather.now", null), ("worldclock.time", null), ("calendar.next", null), ("stats.cpu", null), ("stats.battery", null),
        ("dictation.toggle", null), ("timer.focus", null), ("lights.toggle", null), ("clean.screen", null), ("menubar.toggle", null),
        ("snap.layout", new() { ["layout"] = "LeftHalf" }), ("snap.layout", new() { ["layout"] = "RightHalf" }), ("snap.layout", new() { ["layout"] = "Maximise" }),
        ("timer.add", null), ("timer.pause", null), ("timer.focusstop", null), ("dictation.pastelast", null), ("prompter.listen", null), ("prompter.restart", null),
        ("clean.keyboard", null), ("clean.everything", null),
        ("snap.layout", new() { ["layout"] = "LeftThird" }), ("snap.layout", new() { ["layout"] = "CentreThird" }), ("snap.layout", new() { ["layout"] = "RightThird" }),
        ("snap.layout", new() { ["layout"] = "TopHalf" }), ("snap.layout", new() { ["layout"] = "BottomHalf" }), ("snap.layout", new() { ["layout"] = "NextDisplay" }),
        ("edgelight.brighter", null), ("edgelight.dimmer", null), ("menubar.all", null),
        ("appearance.toggle", null), ("system.lock", null)
    ];

    /// <summary>The More folder's keys for a deck whose first page already has the live keys and the rest (today's).</summary>
    static IEnumerable<(string Action, Dictionary<string, string>? Parameters)> MoreKeysBeyond(DeckLayout layout)
        => MoreKeys.Where(k => !layout.Root.Keys.Any(r => r != null && r.ActionId == k.Action && (k.Parameters == null || k.Parameters.All(p => r.Parameter(p.Key) == p.Value))));

    /// <summary>
    /// Puts keys for these actions in the folder's empty slots, in order, skipping any this computer can't do and any the
    /// folder already has (the same action with the same settings); nothing already there is moved or replaced.
    /// </summary>
    static DeckLayout Fill(DeckLayout layout, DeckCatalog catalog, string folderId, IEnumerable<(string Action, Dictionary<string, string>? Parameters)> wanted)
    {
        var folder = layout.Folder(folderId);
        if (folder == null)
            return layout;
        bool Has(DeckFolder f, string action, Dictionary<string, string>? parameters)
            => f.Keys.Any(k => k != null && k.ActionId == action && (parameters == null || parameters.All(p => k.Parameter(p.Key) == p.Value)));

        var fresh = wanted
            .Where(w => catalog.Action(w.Action) is { IsAvailable: true })
            .Where(w => !Has(folder, w.Action, w.Parameters));
        foreach (var (action, parameters) in fresh)
        {
            var current = layout.Folder(folderId)!;
            var empty = DeckLayoutEditor.FirstEmptySlot(current);
            if (empty is { } slot && slot >= DeckLayoutEditor.FirstKeySlot(current))
                layout = DeckLayoutEditor.SetKey(layout, new DeckSlot(folderId, slot), Dressed(NewKey(catalog.Action(action)!, parameters)));
        }
        return layout;
    }

    /// <summary>
    /// A deck someone has changed, given what the starting deck has gained since: its More folder (the one Notcho made,
    /// known by its face) and Presentation folder get the new keys and dials in their empty slots. Nothing is moved, replaced or
    /// added anywhere else, and a folder that's been taken away isn't put back.
    /// </summary>
    public static DeckLayout TopUp(DeckLayout layout, DeckCatalog catalog)
    {
        // Known by its face, or, on a deck from before the starting deck had colours, by its name in Notcho's language.
        bool IsMore(DeckKey? k) => k is { ActionId: DeckActionIds.Folder, FolderId: { } id }
            && layout.Folder(id) is { } folder
            && (k.Inactive.Icon == MoreFolderFace.Icon || folder.Name == catalog.Localized.MoreFolder);
        var more = layout.Folders.SelectMany(f => f.Keys).FirstOrDefault(IsMore)?.FolderId;
        if (more != null)
        {
            layout = Fill(layout, catalog, more, MoreKeysBeyond(layout));
            layout = FillDials(layout, catalog.Dial, more, MoreDials);
        }
        if (PresentationFolderId(layout) is { } presentation)
        {
            layout = Fill(layout, catalog, presentation, PresentationKeys.Select(a => (a, (Dictionary<string, string>?)null)));
            layout = FillDials(layout, catalog.Dial, presentation, PresentationDials);
        }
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
        ["slides.white"] = new(IconColor: "#1C1C1E", BackgroundColor: "#EDEDED"),
        ["slides.goto"] = new(IconColor: "#5AB8FF", BackgroundColor: "#10304D"),
        ["slides.end"] = new(IconColor: "#FF6B5E", BackgroundColor: "#4A1512"),
        ["presentation.audience"] = new(IconColor: "#8AC926", BackgroundColor: "#1E3310"),
        ["presentation.invite"] = new(IconColor: "#FFC93C", BackgroundColor: "#3B2610"),
        ["presentation.pollnext"] = new(IconColor: "#FF5C8A", BackgroundColor: "#4A0F22"),
        ["presentation.pollresults"] = new(IconColor: "#FF9F1C", BackgroundColor: "#4A2A08"),
        ["weather.now"] = new(IconColor: "#5AB8FF", BackgroundColor: "#10304D"),
        ["worldclock.time"] = new(IconColor: "#64D2FF", BackgroundColor: "#0D2B3A"),
        ["calendar.next"] = new(IconColor: "#FF6B5E", BackgroundColor: "#3A1512"),
        ["stats.cpu"] = new(IconColor: "#30D158", BackgroundColor: "#143D24"),
        ["stats.battery"] = new(IconColor: "#8AC926", BackgroundColor: "#1E3310"),
        ["dictation.toggle"] = new(IconColor: "#FF5C8A", BackgroundColor: "#4A0F22"),
        ["timer.focus"] = new(IconColor: "#FF9F1C", BackgroundColor: "#4A2A08"),
        ["lights.toggle"] = new(IconColor: "#FFD60A", BackgroundColor: "#3D3405"),
        ["clean.screen"] = new(IconColor: "#64D2FF", BackgroundColor: "#0D2B3A"),
        ["menubar.toggle"] = new(IconColor: "#EDEDED", BackgroundColor: "#2B2118"),
        ["snap.layout"] = new(IconColor: "#5AB8FF", BackgroundColor: "#10304D"),
        ["appearance.toggle"] = new(IconColor: "#C9A7FF", BackgroundColor: "#1C1630"),
        ["system.lock"] = new(IconColor: "#FF6B5E", BackgroundColor: "#3A1512")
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
        "present.icons", "present.dock", "slides.black", "slides.end", "awake.toggle",
        "presentation.audience", "presentation.invite", "presentation.pollnext", "presentation.pollresults",
        // Live captions, for anyone in the room who reads rather than hears: ahead of the celebrations, so a small grid
        // that can't hold every key drops a celebration, never the captions.
        "presentation.captions",
        // Decorations' celebrations, over the slides at a press: played while presenting, for the room.
        "decor.confetti", "decor.nachos", "decor.fireworks"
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
