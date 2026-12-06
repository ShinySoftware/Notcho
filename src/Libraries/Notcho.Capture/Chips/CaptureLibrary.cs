using Notcho.Services;

namespace Notcho.Chips;

/// <summary>
/// The capture folder and the latest captures, as a chip with no tab: its own document and <see cref="CaptureShelf"/>,
/// so it loads (and can fail) on its own. A chip that saves captures says <c>chip.Requires(CaptureLibrary.ChipId)</c>.
/// </summary>
public sealed class CaptureLibrary : NotchoChip
{
    public const string ChipId = "capture-files";

    public override string Id => ChipId;

    public override void Configure(ChipBuilder chip)
    {
        chip.Services.AddCaptureFilesServices();
        chip.Settings<CaptureShelfSettings>();
    }
}
