namespace Notcho.Deck;

/// <summary>A slot on the deck: a key slot or a dial slot, in a folder.</summary>
public readonly record struct DeckSlot(string FolderId, int Index, bool IsDial = false);

/// <summary>
/// Changes to a layout. Every change returns a new layout and leaves the one given alone, so a caller can
/// compare, undo or throw a change away. Key slots and dial slots never mix.
/// </summary>
public static class DeckLayoutEditor
{
    public const string RootId = "root";

    public static string NewId(string prefix) => prefix + Guid.NewGuid().ToString("N")[..10];

    /// <summary>An empty deck of the given size.</summary>
    public static DeckLayout Empty(DeckGridSize size = DeckGridSize.Standard, int dialCount = 0)
        => new()
        {
            GridSize = size,
            DialCount = dialCount,
            Folders = [NewFolder(RootId, "Deck", null, size, dialCount)]
        };

    static DeckFolder NewFolder(string id, string name, string? parentId, DeckGridSize size, int dialCount)
        => new()
        {
            Id = id,
            Name = name,
            ParentId = parentId,
            Keys = new DeckKey?[DeckGrid.SlotCount(size)],
            Dials = new DeckDial?[dialCount]
        };

    /// <summary>
    /// Puts right a layout read back from settings: every folder sized to the grid and dial count, a root
    /// first, folder keys pointing at folders that exist, nothing in a folder's Back slot.
    /// </summary>
    public static DeckLayout Normalize(DeckLayout? layout)
    {
        if (layout == null || layout.Folders.Count == 0)
            return Empty();

        var dialCount = DeckGrid.DialCounts.Contains(layout.DialCount) ? layout.DialCount : 0;
        var slots = DeckGrid.SlotCount(layout.GridSize);
        var root = layout.Folders.FirstOrDefault(f => f.ParentId == null) ?? layout.Folders[0] with { ParentId = null };
        var ids = layout.Folders.Select(f => f.Id).ToHashSet();

        DeckFolder Fit(DeckFolder folder)
        {
            var keys = folder.Keys.Take(slots).Concat(Enumerable.Repeat<DeckKey?>(null, Math.Max(0, slots - folder.Keys.Count))).ToArray();
            if (folder.ParentId != null)
                keys[0] = null;
            for (var i = 0; i < keys.Length; i++)
            {
                if (keys[i] is { ActionId: DeckActionIds.Folder } key && (key.FolderId == null || !ids.Contains(key.FolderId)))
                    keys[i] = null;
            }
            var dials = folder.Dials.Take(dialCount).Concat(Enumerable.Repeat<DeckDial?>(null, Math.Max(0, dialCount - folder.Dials.Count))).ToArray();
            return folder with { Keys = keys, Dials = dials, Name = String.IsNullOrWhiteSpace(folder.Name) ? "Folder" : folder.Name };
        }

        var others = layout.Folders.Where(f => f.Id != root.Id).Select(f => f.ParentId == null ? f with { ParentId = root.Id } : f);
        return layout with { DialCount = dialCount, Folders = [Fit(root), .. others.Select(Fit)] };
    }

    /// <summary>The first slot keys can go in: past the Back key in a folder.</summary>
    public static int FirstKeySlot(DeckFolder folder) => folder.IsRoot ? 0 : 1;

    public static DeckKey? KeyAt(DeckLayout layout, DeckSlot slot)
        => !slot.IsDial && layout.Folder(slot.FolderId) is { } folder && slot.Index >= 0 && slot.Index < folder.Keys.Count ? folder.Keys[slot.Index] : null;

    public static DeckDial? DialAt(DeckLayout layout, DeckSlot slot)
        => slot.IsDial && layout.Folder(slot.FolderId) is { } folder && slot.Index >= 0 && slot.Index < folder.Dials.Count ? folder.Dials[slot.Index] : null;

    static bool IsBackSlot(DeckLayout layout, DeckSlot slot)
        => !slot.IsDial && slot.Index == 0 && layout.Folder(slot.FolderId) is { IsRoot: false };

    static bool InRange(DeckLayout layout, DeckSlot slot)
        => layout.Folder(slot.FolderId) is { } folder && slot.Index >= 0 && slot.Index < (slot.IsDial ? folder.Dials.Count : folder.Keys.Count);

    static DeckLayout Replace(DeckLayout layout, DeckFolder folder)
        => layout with { Folders = layout.Folders.Select(f => f.Id == folder.Id ? folder : f).ToArray() };

    /// <summary>Puts a key in a slot (null empties it), replacing whatever was there.</summary>
    public static DeckLayout SetKey(DeckLayout layout, DeckSlot slot, DeckKey? key)
    {
        if (slot.IsDial || !InRange(layout, slot) || IsBackSlot(layout, slot))
            return layout;
        var folder = layout.Folder(slot.FolderId)!;
        var keys = folder.Keys.ToArray();
        keys[slot.Index] = key;
        return Replace(layout, folder with { Keys = keys });
    }

    /// <summary>Puts a dial in a dial slot (null empties it).</summary>
    public static DeckLayout SetDial(DeckLayout layout, DeckSlot slot, DeckDial? dial)
    {
        if (!slot.IsDial || !InRange(layout, slot))
            return layout;
        var folder = layout.Folder(slot.FolderId)!;
        var dials = folder.Dials.ToArray();
        dials[slot.Index] = dial;
        return Replace(layout, folder with { Dials = dials });
    }

    /// <summary>Changes a key in place, wherever it is.</summary>
    public static DeckLayout UpdateKey(DeckLayout layout, string keyId, Func<DeckKey, DeckKey> change)
        => layout.FindKey(keyId) is { } at ? SetKey(layout, new DeckSlot(at.Folder.Id, at.Slot), change(at.Folder.Keys[at.Slot]!)) : layout;

    /// <summary>Changes a dial in place, wherever it is.</summary>
    public static DeckLayout UpdateDial(DeckLayout layout, string dialId, Func<DeckDial, DeckDial> change)
        => layout.FindDial(dialId) is { } at ? SetDial(layout, new DeckSlot(at.Folder.Id, at.Slot, IsDial: true), change(at.Folder.Dials[at.Slot]!)) : layout;

    /// <summary>
    /// Drops what's in <paramref name="from"/> on <paramref name="to"/>: moved there if it's empty, swapped
    /// with what's there if not. Across folders too. Keys and dials don't mix, and nothing goes in a Back slot.
    /// </summary>
    public static DeckLayout Move(DeckLayout layout, DeckSlot from, DeckSlot to)
    {
        if (from == to || from.IsDial != to.IsDial || !InRange(layout, from) || !InRange(layout, to) || IsBackSlot(layout, from) || IsBackSlot(layout, to))
            return layout;

        if (from.IsDial)
        {
            var movingDial = DialAt(layout, from);
            var displacedDial = DialAt(layout, to);
            return SetDial(SetDial(layout, from, displacedDial), to, movingDial);
        }

        var moving = KeyAt(layout, from);
        var displaced = KeyAt(layout, to);
        // A folder can't go inside itself.
        if (moving?.FolderId is { } movingFolder && IsWithin(layout, to.FolderId, movingFolder))
            return layout;
        if (displaced?.FolderId is { } displacedFolder && IsWithin(layout, from.FolderId, displacedFolder))
            return layout;

        var moved = SetKey(SetKey(layout, from, displaced), to, moving);
        return Reparent(Reparent(moved, moving, to.FolderId), displaced, from.FolderId);
    }

    /// <summary>A folder key's folder hangs from the folder the key is now in.</summary>
    static DeckLayout Reparent(DeckLayout layout, DeckKey? key, string parentId)
    {
        if (key?.FolderId is not { } folderId || layout.Folder(folderId) is not { } folder || folder.ParentId == parentId)
            return layout;
        return Replace(layout, folder with { ParentId = parentId });
    }

    /// <summary>Whether <paramref name="folderId"/> is <paramref name="ancestorId"/> or inside it.</summary>
    public static bool IsWithin(DeckLayout layout, string? folderId, string ancestorId)
    {
        var current = layout.Folder(folderId);
        var guard = 0;
        while (current != null && guard++ < 64)
        {
            if (current.Id == ancestorId)
                return true;
            current = layout.Folder(current.ParentId);
        }
        return false;
    }

    /// <summary>The first empty key slot in a folder, past its Back key; null when it's full.</summary>
    public static int? FirstEmptySlot(DeckFolder folder)
    {
        for (var i = FirstKeySlot(folder); i < folder.Keys.Count; i++)
        {
            if (folder.Keys[i] == null)
                return i;
        }
        return null;
    }

    /// <summary>Moves a key into a folder's first empty slot. Unchanged when the folder is full or it's the folder's own key.</summary>
    public static DeckLayout MoveIntoFolder(DeckLayout layout, DeckSlot from, string folderId)
    {
        if (from.IsDial || layout.Folder(folderId) is not { } target || FirstEmptySlot(target) is not { } slot)
            return layout;
        return Move(layout, from, new DeckSlot(folderId, slot));
    }

    /// <summary>Moves a key out of its folder into the parent folder's first empty slot.</summary>
    public static DeckLayout MoveUp(DeckLayout layout, DeckSlot from)
    {
        if (from.IsDial || layout.Folder(from.FolderId) is not { ParentId: { } parentId })
            return layout;
        return MoveIntoFolder(layout, from, parentId);
    }

    /// <summary>A new, empty folder behind a folder key in <paramref name="slot"/>.</summary>
    public static DeckLayout AddFolder(DeckLayout layout, DeckSlot slot, string name, out string folderId)
    {
        folderId = NewId("f");
        if (slot.IsDial || !InRange(layout, slot) || IsBackSlot(layout, slot))
            return layout;
        var folder = NewFolder(folderId, name, slot.FolderId, layout.GridSize, layout.DialCount);
        var key = new DeckKey { Id = NewId("k"), ActionId = DeckActionIds.Folder, Label = name, FolderId = folderId };
        var withFolder = layout with { Folders = [.. layout.Folders, folder] };
        return SetKey(withFolder, slot, key);
    }

    /// <summary>Empties a slot. A folder key takes its folder, and everything in it, with it.</summary>
    public static DeckLayout Clear(DeckLayout layout, DeckSlot slot)
    {
        if (slot.IsDial)
            return SetDial(layout, slot, null);
        var key = KeyAt(layout, slot);
        var cleared = SetKey(layout, slot, null);
        if (key?.FolderId is not { } folderId)
            return cleared;
        return cleared with { Folders = cleared.Folders.Where(f => !IsWithin(cleared, f.Id, folderId)).ToArray() };
    }

    /// <summary>How many keys a resize to <paramref name="size"/> would leave without a slot, across every folder.</summary>
    public static int Overflow(DeckLayout layout, DeckGridSize size)
    {
        var slots = DeckGrid.SlotCount(size);
        return layout.Folders.Sum(f => f.Keys.Skip(slots).Count(k => k != null));
    }

    /// <summary>
    /// A different grid or dial count. Keys past the new grid move into the folder's empty slots, and when
    /// there's no room, into a new "More" folder in its last slot (whose own key moves in with them). Dials
    /// past the new count are dropped.
    /// </summary>
    public static DeckLayout Resize(DeckLayout layout, DeckGridSize size, int dialCount)
    {
        var slots = DeckGrid.SlotCount(size);
        var folders = new List<DeckFolder>();
        var extra = new List<DeckFolder>();
        foreach (var folder in layout.Folders)
        {
            var keys = new DeckKey?[slots];
            var first = FirstKeySlot(folder);
            var kept = folder.Keys.Take(slots).ToArray();
            Array.Copy(kept, keys, kept.Length);
            if (!folder.IsRoot)
                keys[0] = null;
            var homeless = new Queue<DeckKey>(folder.Keys.Skip(slots).OfType<DeckKey>());
            for (var i = first; i < slots && homeless.Count > 0; i++)
            {
                if (keys[i] == null)
                    keys[i] = homeless.Dequeue();
            }

            if (homeless.Count > 0)
            {
                // Room for the rest in a new folder in the last slot: what was there goes in first. A folder
                // that fills up gets a "More" of its own, so nothing is lost however small the grid.
                var into = new Queue<DeckKey>();
                if (keys[slots - 1] is { } last)
                    into.Enqueue(last);
                foreach (var key in homeless)
                    into.Enqueue(key);
                keys[slots - 1] = MoreFolders(folder.Id, into, slots, dialCount, extra);
            }

            var dials = folder.Dials.Take(dialCount).Concat(Enumerable.Repeat<DeckDial?>(null, Math.Max(0, dialCount - folder.Dials.Count))).ToArray();
            folders.Add(folder with { Keys = keys, Dials = dials });
        }

        var resized = layout with { GridSize = size, DialCount = dialCount, Folders = [.. folders, .. extra] };        // Folder keys that moved into a "More" folder: their folders now hang from it.
        foreach (var more in extra)
        {
            foreach (var key in more.Keys.OfType<DeckKey>())
                resized = Reparent(resized, key, more.Id);
        }
        return resized;
    }

    /// <summary>A "More" folder holding <paramref name="keys"/>, chained into another when they don't fit; returns its key.</summary>
    static DeckKey MoreFolders(string parentId, Queue<DeckKey> keys, int slots, int dialCount, List<DeckFolder> created)
    {
        var id = NewId("f");
        var moreKeys = new DeckKey?[slots];
        // Slot 0 is the Back key; the last slot chains on when there's more than fits.
        var room = keys.Count > slots - 1 ? slots - 2 : slots - 1;
        for (var i = 1; i <= room && keys.Count > 0; i++)
            moreKeys[i] = keys.Dequeue();
        if (keys.Count > 0)
            moreKeys[slots - 1] = MoreFolders(id, keys, slots, dialCount, created);
        created.Add(new DeckFolder { Id = id, Name = "More", ParentId = parentId, Keys = moreKeys, Dials = new DeckDial?[dialCount] });
        return new DeckKey { Id = NewId("k"), ActionId = DeckActionIds.Folder, Label = "More", FolderId = id };
    }
}
