using Microsoft.Extensions.DependencyInjection;
using Notcho.Deck.Web;
using Shiny.UniversalHubs;

namespace Notcho.Deck.Pages.Sound;

public static class SoundPageExtensions
{
    /// <summary>
    /// The Sound page: the computer's sound devices, the default output and input to pick, a level for each, and the quick
    /// mutes for the microphone and the sound, over the Sound chip's module.
    /// </summary>
    public static IServiceCollection AddSoundPage(this IServiceCollection services)
    {
        services.AddStronglyTypedLocalizations();
        // Over HTTP by address only (the computer the page came from; a browser has no mDNS), with the event stream when the WebSocket won't open.
        DeckHubs.RegisterContracts();
        services.AddUniversalHubClient<ISoundHub>(SoundRoutes.Module, o => o.UseDeckHttp());
        return services.AddDeckPage<SoundPage>(p =>
        {
            p.Id = SoundPage.PageId;
            // After Music: what's playing, then how it's heard.
            p.Order = 17;
            p.Title = sp => sp.GetRequiredService<SoundPageLocalized>().Tab;
            p.Modules = [SoundRoutes.Module];
        });
    }
}
