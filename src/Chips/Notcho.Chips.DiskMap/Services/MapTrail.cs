namespace Notcho.Services;

/// <summary>
/// The way back up from the folder shown, for the breadcrumbs along the top of the map: the top, then each folder down
/// to the one shown. A long way down keeps the top and the last few, with a gap (a null) between, so it fits on one line.
/// </summary>
public static class MapTrail
{
    /// <summary>The folders from the top to <paramref name="shown"/>, at most <paramref name="most"/> of them with a null for what's left out.</summary>
    public static IReadOnlyList<MapNode?> Of(MapNode shown, int most = 5)
    {
        var path = new List<MapNode>();
        for (var node = shown; node != null; node = node.Parent)
            path.Insert(0, node);
        if (path.Count <= most || most < 3)
            return path;
        // The top, a gap, and the last ones: as many as fit with those two.
        var last = path.Skip(path.Count - (most - 2)).Cast<MapNode?>();
        return [path[0], null, .. last];
    }
}
