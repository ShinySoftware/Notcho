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

    /// <summary>A window dragged by its title onto another's, held a moment and let go, joins it. Off to start with.</summary>
    public bool WindowSetsJoin
    {
        get => this.Bool(nameof(this.WindowSetsJoin), false);
        set => this.Set(nameof(this.WindowSetsJoin), value);
    }

    /// <summary>How a new join is arranged: a <see cref="Platform.JoinLayout"/> by name.</summary>
    public string WindowSetsJoinLayout
    {
        get => this.Text(nameof(this.WindowSetsJoinLayout)) ?? nameof(Platform.JoinLayout.Columns);
        set => this.Set(nameof(this.WindowSetsJoinLayout), value);
    }
}
