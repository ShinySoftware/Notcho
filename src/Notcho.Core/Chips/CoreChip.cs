using Notcho.Services;

namespace Notcho.Chips;

/// <summary>
/// What's always there: the notch itself, the strip, the plate, the language and the settings shared by everything.
/// Added first, and can't be left out.
/// </summary>
public sealed class CoreChip : NotchoChip
{
    public const string ChipId = "core";

    public override string Id => ChipId;

    public override void Configure(ChipBuilder chip)
    {
        chip.Settings<AppSettings>();
        chip.Item<MuteItem>();
        chip.Item<BatteryItem>();
        chip.Item<ClockItem>();
        chip.Item<LaunchersItem>();
    }
}
