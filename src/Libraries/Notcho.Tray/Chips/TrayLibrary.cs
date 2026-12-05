using Notcho.Services;

namespace Notcho.Chips;

/// <summary>
/// The tray's own chip: no tab, just its document and service, so it loads (and can fail) on its own. A chip that
/// uses the tray says <c>chip.Requires(TrayLibrary.ChipId)</c>, and is left out with a reason when the tray didn't start.
/// </summary>
public sealed class TrayLibrary : NotchoChip
{
    public const string ChipId = "tray-files";

    public override string Id => ChipId;

    public override void Configure(ChipBuilder chip)
    {
        chip.Services.AddTrayServices();
        chip.Services.AddStronglyTypedLocalizations();
        chip.Settings<TraySettings>();
    }
}
