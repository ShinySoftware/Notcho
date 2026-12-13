using Microsoft.Extensions.DependencyInjection;
using Notcho.Deck.Web;

namespace Notcho.Deck.Pages.Jog;

public static class JogPageExtensions
{
    /// <summary>
    /// The Jog page: a wheel that steps a frame (or scrolls) a notch at a time, with shuttle keys, for video and audio
    /// editors. It presses keys and turns the wheel through the Remote page's module, so it asks nothing new of the
    /// computer: where the Remote may use the mouse and keyboard, so may this.
    /// </summary>
    public static IServiceCollection AddJogPage(this IServiceCollection services)
    {
        services.AddStronglyTypedLocalizations();
        return services.AddDeckPage<JogPage>(p =>
        {
            p.Id = "jog";
            p.Order = 25;
            p.Title = sp => sp.GetRequiredService<JogPageLocalized>().Tab;
            p.Modules = [InputRoutes.Module];
        });
    }
}
