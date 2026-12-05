using Notcho.Services;
using Notcho.Views;

namespace Notcho.Chips;

/// <summary>Clipboard: what you've copied, as cards to copy again or pin.</summary>
public sealed class ClipboardChip : NotchoChip
{
    public override string Id => "clipboard";

    public override void Configure(ChipBuilder chip)
    {
        chip.Requires(ClipboardLibrary.ChipId);
        chip.Services.AddStronglyTypedLocalizations();
        chip.Tab<ClipboardTab>(t =>
        {
            t.Id = "Clipboard";
            t.Symbol = "doc.on.clipboard";
            t.Name = sp => sp.GetRequiredService<ClipboardChipLocalized>().Clipboard;
            t.Group = TabGroup.Files;
            t.GroupOrder = 2;
            t.RebuildOn<ClipboardService>((s, h) => s.Changed += h, (s, h) => s.Changed -= h);
        });
    }
}
