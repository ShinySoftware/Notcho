namespace Notcho.Services;

/// <summary>Window sets' settings: the sets themselves, which fit this computer's displays, so backed up but never synced.</summary>
public sealed class WindowSetsSettings : ChipSettings
{
    static readonly HashSet<string> ThisMachine = [nameof(WindowSets)];

    public override IReadOnlySet<string> MachineKeys => ThisMachine;

    /// <summary>Each set a line (<see cref="WindowSetRules.Write"/>), in the order they were saved.</summary>
    public IReadOnlyList<string> WindowSets
    {
        get => this.List(nameof(this.WindowSets)) ?? [];
        set => this.Set(nameof(this.WindowSets), value.ToArray());
    }
}
