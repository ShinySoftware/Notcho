using Notcho.Services;

namespace Notcho.Chips;

/// <summary>
/// The clipboard's history: watched from launch, kept on this computer, and shared by the chips that copy and paste
/// (Clipboard, Post, Translation, Capture). No tab of its own; chips that use it say
/// <c>chip.Requires(ClipboardLibrary.ChipId)</c>.
/// </summary>
public sealed class ClipboardLibrary : NotchoChip
{
    public const string ChipId = "clipboard-history";

    public override string Id => ChipId;

    public override void Configure(ChipBuilder chip)
    {
        chip.Services.AddClipboardServices();
        chip.Services.AddStronglyTypedLocalizations();
        chip.Settings<ClipboardSettings>();
        chip.Services.AddSingleton<ClipboardWatch>();
        chip.Lifecycle<ClipboardWatch>();
    }
}

/// <summary>Starts watching the clipboard at launch, as the notches used to.</summary>
sealed class ClipboardWatch(ClipboardService clipboard) : IChipLifecycle
{
    public Task StartAsync(CancellationToken ct)
    {
        clipboard.Start();
        return Task.CompletedTask;
    }
}
