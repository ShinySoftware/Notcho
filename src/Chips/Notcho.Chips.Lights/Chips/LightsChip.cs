using Shiny.Net.Discovery;
using Notcho.Pages;
using Notcho.Services;

namespace Notcho.Chips;

/// <summary>
/// Philips Hue, Govee, Elgato and Logitech Litra lights, for the Deck (its keys and dials), presentation mode (lights on
/// while presenting, put back after), the music (lights pulsing and changing colour with what the computer plays), and
/// Settings ▸ Lights, where the Hue bridge is paired and the lights are found. No
/// tab of its own: lights are for pressing, not for looking at. On a paired phone, the Deck's Lights page sets each light,
/// a room or every light to any brightness, colour or white.
/// </summary>
public sealed class LightsChip : NotchoChip
{
    public override string Id => "lights";

    public override void Configure(ChipBuilder chip)
    {
        chip.Services.AddLightsChipServices();
        // Elgato's lights are found by mDNS; the one manager is shared with every other chip that browses.
        if (chip.Services.All(d => d.ServiceType != typeof(IMdnsManager)))
            chip.Services.AddMdns();
        chip.Services.AddStronglyTypedLocalizations();
        chip.Settings<LightsSettings>();
        // The bridge's key belongs to this computer: never in a backup, so a restore elsewhere pairs afresh.
        chip.Services.AddSingleton(new LocalSecret(LightsService.HueKeySecret));
        chip.SettingsPage<LightsPage>();
        chip.Lifecycle<LightsService>();
        // What each light is doing, read every 30 seconds (it decides itself); nothing at all without lights.
        chip.Refresh<LightsService>(TimeSpan.FromSeconds(30));
        chip.DeckActions<LightsDeckActions>();
        // The lights following the music: a Deck key, a quick tool and Settings ▸ Lights start it; lights left following it
        // by a quit are put back at the next launch.
        chip.Lifecycle<LightsMusicSync>();
        chip.QuickTools<LightsQuickTools>();
        // Presentation mode turning on the key light (or a room, or every light), and putting each back afterwards.
        chip.PresentationStep<LightsPresentationStep>();
        // The phone's Lights page: every light by room, with its switch, brightness, colour and white, and Hue's scenes.
        chip.DeckPage<LightsModule>();
        chip.WebGrant<LightsGrant>();
    }
}
