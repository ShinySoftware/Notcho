namespace Notcho.Services;

/// <summary>Tidy's settings.</summary>
public sealed class TidySettings : ChipSettings
{
    /// <summary>Backed up but never synced: folders on this computer.</summary>
    static readonly HashSet<string> ThisComputer = [nameof(TidyFolders), nameof(TidyIgnored)];

    public override IReadOnlySet<string> MachineKeys => ThisComputer;

    /// <summary>
    /// The folders projects are looked for in, as chosen in Settings; null until a folder is added or removed, when the
    /// usual places for code under the home folder are looked in (<see cref="DevSpace.DefaultFolders"/>).
    /// </summary>
    public IReadOnlyList<string>? TidyFolders
    {
        get => this.List(nameof(this.TidyFolders));
        set => this.Set(nameof(this.TidyFolders), (value ?? []).ToArray());
    }

    /// <summary>
    /// Folders Tidy never touches, as chosen in Settings: nothing in one is searched or cleaned, nor anything holding one.
    /// </summary>
    public IReadOnlyList<string> TidyIgnored
    {
        get => this.List(nameof(this.TidyIgnored)) ?? [];
        set => this.Set(nameof(this.TidyIgnored), value.ToArray());
    }

    /// <summary>The rows ticked to clean, by id: what the tab cleans when asked. Until any are ticked, a careful few.</summary>
    public IReadOnlyList<string> TidyChosen
    {
        get => this.List(nameof(this.TidyChosen)) ?? ["projects-dotnet", "xcode-derived-data", "temp"];
        set => this.Set(nameof(this.TidyChosen), value.ToArray());
    }

    /// <summary>Projects built in this many days are left alone, as they'd only be built again; 0 cleans them all.</summary>
    public double TidyKeepDays
    {
        get => this.Double(nameof(this.TidyKeepDays), 7);
        set => this.Set(nameof(this.TidyKeepDays), value);
    }
}
