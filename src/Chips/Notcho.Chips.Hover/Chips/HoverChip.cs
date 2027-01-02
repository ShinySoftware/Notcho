using Notcho.Pages;
using Notcho.Services;

namespace Notcho.Chips;

/// <summary>
/// Resting the pointer over the system's own icons: readings over the menu bar's battery, sound, clock, Wi-Fi and Now
/// Playing, and a Dock app's windows over its icon. Through the head's <see cref="Platform.IDesktopIcons"/>, a Mac's alone:
/// Windows' taskbar shows an app's windows itself, and the menu bar and the Dock are the Mac's.
/// </summary>
public sealed class HoverChip : NotchoChip
{
    public override string Id => "hover";

    public override void Configure(ChipBuilder chip)
    {
        chip.Services.AddStronglyTypedLocalizations();
        chip.Settings<HoverSettings>();
        chip.Lifecycle<HoverService>();
        chip.SettingsPage<HoverPage>();
    }
}
