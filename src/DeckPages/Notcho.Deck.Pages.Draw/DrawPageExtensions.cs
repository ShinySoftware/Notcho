using Microsoft.Extensions.DependencyInjection;
using Notcho.Deck.Web;
using Shiny.UniversalHubs;

namespace Notcho.Deck.Pages.Draw;

public static class DrawPageExtensions
{
    /// <summary>
    /// The Draw page: the computer's display in miniature, drawn on with the Draw chip's tools (the slide behind it during
    /// Notcho's slide show), and an air laser moved by tilting the phone. Over the computer's draw module, a hub.
    /// </summary>
    public static IServiceCollection AddDrawPage(this IServiceCollection services)
    {
        services.AddStronglyTypedLocalizations();
        // Over HTTP by address only (the computer the page came from; a browser has no mDNS), with the event stream when the WebSocket won't open.
        DeckHubs.RegisterContracts();
        services.AddUniversalHubClient<IDrawHub>(DrawRoutes.Module, o => o.UseDeckHttp());
        return services.AddDeckPage<DrawPad>(p =>
        {
            p.Id = "draw";
            p.Order = 26;
            p.Title = sp => sp.GetRequiredService<DrawPadLocalized>().Tab;
            p.Modules = [DrawRoutes.Module];
        });
    }
}
