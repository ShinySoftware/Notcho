using Microsoft.Extensions.DependencyInjection;
using Notcho.Deck.Web;
using Shiny.UniversalHubs;

namespace Notcho.Deck.Pages.Music;

public static class MusicPageExtensions
{
    /// <summary>
    /// The Music page: what the computer is playing, with its artwork, and play/pause, previous, next and seeking, over the
    /// Media chip's music module.
    /// </summary>
    public static IServiceCollection AddMusicPage(this IServiceCollection services)
    {
        services.AddStronglyTypedLocalizations();
        // Over HTTP by address only (the computer the page came from; a browser has no mDNS), with the event stream when the WebSocket won't open.
        DeckHubs.RegisterContracts();
        services.AddUniversalHubClient<IMusicHub>(MusicRoutes.Module, o => o.UseDeckHttp());
        return services.AddDeckPage<MusicPage>(p =>
        {
            p.Id = MusicPage.PageId;
            p.Order = 15;
            p.Title = sp => sp.GetRequiredService<MusicPageLocalized>().Tab;
            p.Modules = [MusicRoutes.Module];
        });
    }
}
