using Notcho.Services;

namespace Notcho.Chips;

/// <summary>
/// Converting images, documents and movies, and reading and writing their details: shared by the Converter and Capture
/// (which turns recordings into GIFs). No tab of its own; chips that use it say <c>chip.Requires(ConvertLibrary.ChipId)</c>.
/// </summary>
public sealed class ConvertLibrary : NotchoChip
{
    public const string ChipId = "convert";

    public override string Id => ChipId;

    public override void Configure(ChipBuilder chip)
    {
        chip.Services.AddConvertServices();
        chip.Services.AddStronglyTypedLocalizations();
        chip.Settings<ConvertSettings>();
    }
}
