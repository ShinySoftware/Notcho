using System.Globalization;
using Notcho.Chips;

namespace Notcho.Services;

/// <summary>Tasks's settings, under the names they always had.</summary>
public sealed class TasksSettings : ChipSettings
{
    /// <summary>Never backed up: what names things on this computer, what you've made rather than chosen, and bookkeeping.</summary>
    static readonly HashSet<string> NotBackedUp = [nameof(Tasks)];

    public override IReadOnlySet<string> LocalKeys => NotBackedUp;

    /// <summary>The task list, as JSON (see <see cref="TasksService"/>).</summary>
    public string? Tasks
    {
        get => this.Text(nameof(this.Tasks));
        set => this.Set(nameof(this.Tasks), value ?? "", notify: false);
    }
}
