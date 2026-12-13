using System.Globalization;
using Notcho.Chips;

namespace Notcho.Services;

/// <summary>Units's settings, under the names they always had.</summary>
public sealed class UnitsSettings : ChipSettings
{
    /// <summary>Backed up but never synced: the tab as it was last left here.</summary>
    static readonly HashSet<string> NotSynced = [nameof(UnitsQuantity), nameof(UnitsFrom), nameof(UnitsValue)];

    public override IReadOnlySet<string> MachineKeys => NotSynced;

    /// <summary>The Units tab's quantity (Length, Mass…), the unit typed in and the number, as last left.</summary>
    public string UnitsQuantity
    {
        get => this.Text(nameof(this.UnitsQuantity)) ?? "Length";
        set => this.Set(nameof(this.UnitsQuantity), value, notify: false);
    }

    public string UnitsFrom
    {
        get => this.Text(nameof(this.UnitsFrom)) ?? "";
        set => this.Set(nameof(this.UnitsFrom), value, notify: false);
    }

    public string UnitsValue
    {
        get => this.Text(nameof(this.UnitsValue)) ?? "1";
        set => this.Set(nameof(this.UnitsValue), value, notify: false);
    }
}
