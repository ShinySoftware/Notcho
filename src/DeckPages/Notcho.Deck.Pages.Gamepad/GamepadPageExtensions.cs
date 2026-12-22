using Microsoft.Extensions.DependencyInjection;
using Notcho.Deck.Web;
using Shiny.UniversalHubs;

namespace Notcho.Deck.Pages.Gamepad;

public static class GamepadPageExtensions
{
    /// <summary>The Gamepad page: an on-screen controller, over the computer's gamepad module.</summary>
    public static IServiceCollection AddGamepadPage(this IServiceCollection services)
    {
        services.AddStronglyTypedLocalizations();
        // Over HTTP by address only (the computer the page came from; a browser has no mDNS), with the event stream when the WebSocket won't open.
        DeckHubs.RegisterContracts();
        services.AddUniversalHubClient<IGamepadHub>(GamepadRoutes.Module, o => o.UseDeckHttp());
        return services.AddDeckPage<GamepadPad>(p =>
        {
            p.Id = "gamepad";
            p.Order = 30;
            p.Title = sp => sp.GetRequiredService<GamepadPadLocalized>().Tab;
            p.Modules = [GamepadRoutes.Module];
        });
    }
}
