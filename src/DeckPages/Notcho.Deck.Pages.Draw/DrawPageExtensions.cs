using Microsoft.Extensions.DependencyInjection;
using Notcho.Deck.Web;

namespace Notcho.Deck.Pages.Draw;

public static class DrawPageExtensions
{
    /// <summary>
    /// The Draw page: the computer's display in miniature, drawn on with the Draw chip's tools (the slide behind it during
    /// Notcho's slide show), and an air laser moved by tilting the phone. Over the computer's draw module.
    /// </summary>
    public static IServiceCollection AddDrawPage(this IServiceCollection services)
    {
        services.AddStronglyTypedLocalizations();
        return services.AddDeckPage<DrawPad>(p =>
        {
            p.Id = "draw";
            p.Order = 26;
            p.Title = sp => sp.GetRequiredService<DrawPadLocalized>().Tab;
            p.Modules = [DrawRoutes.Module];
        });
    }
}
