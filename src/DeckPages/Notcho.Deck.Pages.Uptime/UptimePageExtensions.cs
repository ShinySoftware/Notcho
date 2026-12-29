using Microsoft.Extensions.DependencyInjection;
using Notcho.Deck.Web;
using Shiny.UniversalHubs;

namespace Notcho.Deck.Pages.Uptime;

public static class UptimePageExtensions
{
    /// <summary>
    /// The Uptime page: the computer's watches as they are, when each was last checked and how long it took, with Check
    /// now, over the Uptime chip's uptime module.
    /// </summary>
    public static IServiceCollection AddUptimePage(this IServiceCollection services)
    {
        services.AddStronglyTypedLocalizations();
        // Over HTTP by address only (the computer the page came from; a browser has no mDNS), with the event stream when the WebSocket won't open.
        DeckHubs.RegisterContracts();
        services.AddUniversalHubClient<IUptimeHub>(UptimeRoutes.Module, o => o.UseDeckHttp());
        return services.AddDeckPage<UptimeDeckPage>(p =>
        {
            p.Id = UptimeDeckPage.PageId;
            p.Order = 28;
            p.Title = sp => sp.GetRequiredService<UptimeDeckPageLocalized>().Tab;
            p.Modules = [UptimeRoutes.Module];
        });
    }
}
