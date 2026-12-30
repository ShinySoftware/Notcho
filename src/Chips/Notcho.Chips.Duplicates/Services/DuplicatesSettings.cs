namespace Notcho.Services;

/// <summary>The duplicate finder's settings.</summary>
public sealed class DuplicatesSettings : ChipSettings
{
    /// <summary>Backed up but never synced: folders on this computer.</summary>
    static readonly HashSet<string> ThisComputer = [nameof(DuplicatesFolders)];

    public override IReadOnlySet<string> MachineKeys => ThisComputer;

    /// <summary>
    /// The folders looked in, as chosen in Settings; null until one is added or removed, when Downloads, Documents, Desktop
    /// and Pictures are (<see cref="DuplicatesService.DefaultFolders"/>).
    /// </summary>
    public IReadOnlyList<string>? DuplicatesFolders
    {
        get => this.List(nameof(this.DuplicatesFolders));
        set => this.Set(nameof(this.DuplicatesFolders), (value ?? []).ToArray());
    }

    /// <summary>Files smaller than this many megabytes aren't looked at: they'd be many, and free little.</summary>
    public double DuplicatesMinimumMegabytes
    {
        get => this.Double(nameof(this.DuplicatesMinimumMegabytes), 1);
        set => this.Set(nameof(this.DuplicatesMinimumMegabytes), value);
    }

    /// <summary>Which copy of each group is kept when every duplicate is selected: the oldest, or the one in the shortest path.</summary>
    public DuplicateKeep DuplicatesKeep
    {
        get => this.Text(nameof(this.DuplicatesKeep)) == nameof(DuplicateKeep.ShortestPath) ? DuplicateKeep.ShortestPath : DuplicateKeep.Oldest;
        set => this.Set(nameof(this.DuplicatesKeep), value == DuplicateKeep.ShortestPath ? nameof(DuplicateKeep.ShortestPath) : nameof(DuplicateKeep.Oldest));
    }
}
