using Microsoft.Extensions.DependencyInjection;
using Notcho.Deck.Web;
using Shiny.UniversalHubs;

namespace Notcho.Deck.Pages.Keys;

public static class KeysPageExtensions
{
    /// <summary>The Deck page: the deck's keys and dials, over the Deck chip's keys module.</summary>
    public static IServiceCollection AddKeysPage(this IServiceCollection services)
    {
        services.AddStronglyTypedLocalizations();
        services.AddScoped<KeysState>();
        // Over HTTP by address only (the computer the page came from; a browser has no mDNS), with the event stream when the WebSocket won't open.
        DeckHubs.RegisterContracts();
        services.AddUniversalHubClient<IKeysHub>(KeysRoutes.Module, o => o.UseDeckHttp());
        return services.AddDeckPage<KeysPage>(p =>
        {
            // "deck", not "keys": what the phone saved before pages had ids (Deck), and what ?page= has always meant.
            p.Id = "deck";
            p.Order = 10;
            p.Title = sp => sp.GetRequiredService<KeysPageLocalized>().Tab;
            p.Modules = [KeysRoutes.Module];
        });
    }
}
