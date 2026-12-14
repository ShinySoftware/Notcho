using Microsoft.Extensions.DependencyInjection;
using Notcho.Deck.Web;
using Shiny.UniversalHubs;

namespace Notcho.Deck.Pages.Lights;

public static class LightsPageExtensions
{
    /// <summary>
    /// The Lights page: every light Notcho found, by room, with its switch, brightness, colour and white, a room's or every
    /// light's at once, and the Hue app's scenes, over the Lights chip's module.
    /// </summary>
    public static IServiceCollection AddLightsPage(this IServiceCollection services)
    {
        services.AddStronglyTypedLocalizations();
        // Over HTTP by address only (the computer the page came from; a browser has no mDNS), with the event stream when the WebSocket won't open.
        DeckHubs.RegisterContracts();
        services.AddUniversalHubClient<ILightsHub>(LightsRoutes.Module, o => o.UseDeckHttp());
        return services.AddDeckPage<LightsPad>(p =>
        {
            p.Id = LightsPad.PageId;
            // After Sound: the room the computer is in, after how it sounds.
            p.Order = 18;
            p.Title = sp => sp.GetRequiredService<LightsPadLocalized>().Tab;
            p.Modules = [LightsRoutes.Module];
        });
    }
}
