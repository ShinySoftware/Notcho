using Microsoft.Extensions.DependencyInjection;
using Notcho.Deck.Web;
using Shiny.UniversalHubs;

namespace Notcho.Deck.Pages.Prompter;

public static class PrompterPageExtensions
{
    /// <summary>
    /// The Prompter page: the teleprompter's script, read along with the notch and driven from the phone (Script mode, over
    /// the Prompter chip's teleprompter module), and Notcho's slide show with its notes, slides and decks (Slides mode,
    /// over the Presentation chip's presenter module). It shows when either module is shown.
    /// </summary>
    public static IServiceCollection AddPrompterPage(this IServiceCollection services)
    {
        services.AddStronglyTypedLocalizations();
        // Both modes' hubs, over HTTP by address only (the computer the page came from; a browser has no mDNS), with the event stream when the WebSocket won't open.
        DeckHubs.RegisterContracts();
        services.AddUniversalHubClient<ITeleprompterHub>(TeleprompterRoutes.Module, o => o.UseDeckHttp());
        services.AddUniversalHubClient<IPresenterHub>(PresenterRoutes.Module, o => o.UseDeckHttp());
        return services.AddDeckPage<PrompterPage>(p =>
        {
            p.Id = PrompterPage.PageId;
            p.Order = 40;
            p.Title = sp => sp.GetRequiredService<PrompterPageLocalized>().Tab;
            p.Modules = [TeleprompterRoutes.Module, PrompterPage.PresenterModule];
        });
    }
}
