using Notcho.Platform;

namespace Notcho.Services;

/// <summary>What a Move to Trash from the map came to.</summary>
public enum MapTrashOutcome
{
    /// <summary>It's in the Trash, and off the map.</summary>
    Moved,

    /// <summary>The system left it where it was (in use, not allowed): it's still on the map.</summary>
    Left,

    /// <summary>A protected place: nothing was asked of the system.</summary>
    Refused,

    /// <summary>This head can't put things in the Trash, or it isn't something that can go (the top, a folder's smaller files).</summary>
    NotOffered
}

/// <summary>
/// Moving a row of the map to the Trash, and only the Trash: never deleted outright, so it can be put back. Every row is
/// asked of <see cref="ProtectedPlaces"/> as one the person picked (<see cref="ProtectedUse.Picked"/>), when it's drawn and
/// again just before it goes, and a protected one is never offered. The places and the file actions are given, so tests
/// use their own and nothing real is touched.
/// </summary>
public sealed class MapTrash(ProtectedPlaces places, IFileActions? files)
{
    /// <summary>Whether this head can move things to the Trash at all.</summary>
    public bool CanTrash => files?.CanTrash == true;

    /// <summary>Why a row may not go, or <see cref="ProtectedReason.None"/>.</summary>
    public ProtectedReason Why(MapNode node) => places.Why(MapPlaces.AsShown(node.Path), ProtectedUse.Picked);

    /// <summary>Whether a row gets a Move to Trash: the head can, it's a file or folder of its own, and it isn't protected.</summary>
    public bool Offers(MapNode node) => this.CanTrash && node.Parent != null && !node.IsRest && this.Why(node) == ProtectedReason.None;

    /// <summary>Moves <paramref name="node"/> to the Trash, asking again first, and takes it off the map once it's there.</summary>
    public async Task<MapTrashOutcome> TrashAsync(MapNode node)
    {
        if (!this.CanTrash || node.Parent == null || node.IsRest)
            return MapTrashOutcome.NotOffered;
        if (this.Why(node) != ProtectedReason.None)
            return MapTrashOutcome.Refused;
        var result = await files!.MoveToTrashAsync([MapPlaces.AsShown(node.Path)]);
        if (result.Moved > 0 && result.Left.Count == 0)
        {
            node.Remove();
            return MapTrashOutcome.Moved;
        }
        return MapTrashOutcome.Left;
    }
}
