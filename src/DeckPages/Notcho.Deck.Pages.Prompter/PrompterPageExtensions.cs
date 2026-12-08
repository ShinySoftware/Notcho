using Microsoft.Extensions.DependencyInjection;
using Notcho.Deck.Web;

namespace Notcho.Deck.Pages.Prompter;

public static class PrompterPageExtensions
{
    /// <summary>
    /// The Prompter page: the teleprompter's script, read along with the notch and driven from the phone, over the Prompter
    /// chip's teleprompter module. It names the Presentation chip's presenter module too, for Slides mode, so it shows
    /// when either chip is running.
    /// </summary>
    public static IServiceCollection AddPrompterPage(this IServiceCollection services)
    {
        services.AddStronglyTypedLocalizations();
        return services.AddDeckPage<PrompterPage>(p =>
        {
            p.Id = PrompterPage.PageId;
            p.Order = 40;
            p.Title = sp => sp.GetRequiredService<PrompterPageLocalized>().Tab;
            p.Modules = [TeleprompterRoutes.Module, PrompterPage.PresenterModule];
        });
    }
}
