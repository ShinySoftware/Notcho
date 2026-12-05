using System.Globalization;
using Notcho.Chips;

namespace Notcho.Services;

/// <summary>Convert's settings, under the names they always had.</summary>
public sealed class ConvertSettings : ChipSettings
{

    /// <summary>The quality last chosen on the Converter tab (High, Medium or Low), which files dropped next start with.</summary>
    public string ConverterQuality
    {
        get => this.Text(nameof(this.ConverterQuality)) ?? "High";
        set => this.Set(nameof(this.ConverterQuality), value, notify: false);
    }
}
