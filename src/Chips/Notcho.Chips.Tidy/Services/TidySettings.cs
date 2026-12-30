namespace Notcho.Services;

/// <summary>Tidy's settings.</summary>
public sealed class TidySettings : ChipSettings
{
    /// <summary>
    /// Backed up but never synced: folders on this computer, and the automatic cleans, which delete without asking, so run
    /// only where they were set up.
    /// </summary>
    static readonly HashSet<string> ThisComputer = [nameof(TidyFolders), nameof(TidyIgnored), nameof(TidyJobs)];

    /// <summary>Neither backed up nor synced: what was cleaned off this computer means nothing on another.</summary>
    static readonly HashSet<string> NeverLeaves = [nameof(TidyHistory)];

    public override IReadOnlySet<string> MachineKeys => ThisComputer;

    public override IReadOnlySet<string> LocalKeys => NeverLeaves;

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

    /// <summary>
    /// Large files at least this many megabytes are listed under Your files (<see cref="YourFiles.SizeChoices"/>: 50, 100 to
    /// start with, or 500).
    /// </summary>
    public int TidyLargeMinMb
    {
        get => (int)this.Double(nameof(this.TidyLargeMinMb), 100);
        set => this.Set(nameof(this.TidyLargeMinMb), (double)value);
    }

    /// <summary>
    /// Large files not opened for this many months are listed under Your files (<see cref="YourFiles.MonthChoices"/>: 3, 6
    /// to start with, or 12).
    /// </summary>
    public int TidyLargeUnusedMonths
    {
        get => (int)this.Double(nameof(this.TidyLargeUnusedMonths), 6);
        set => this.Set(nameof(this.TidyLargeUnusedMonths), (double)value);
    }

    /// <summary>The automatic cleans set up in Settings, with when each last ran here (<see cref="TidyJob.ToLine"/>).</summary>
    public IReadOnlyList<TidyJob> TidyJobs
    {
        get => (this.List(nameof(this.TidyJobs)) ?? []).Select(TidyJob.Parse).OfType<TidyJob>().ToList();
        set => this.Set(nameof(this.TidyJobs), value.Select(j => j.ToLine()).ToArray());
    }

    /// <summary>The cleans that ran here, newest first, with what each freed (<see cref="TidyRun.ToLine"/>).</summary>
    public IReadOnlyList<TidyRun> TidyHistory
    {
        get => (this.List(nameof(this.TidyHistory)) ?? []).Select(TidyRun.Parse).OfType<TidyRun>().ToList();
        set => this.Set(nameof(this.TidyHistory), value.Select(r => r.ToLine()).ToArray(), notify: false);
    }
}
