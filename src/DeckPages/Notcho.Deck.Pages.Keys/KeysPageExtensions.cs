using Microsoft.Extensions.DependencyInjection;
using Notcho.Deck.Web;

namespace Notcho.Deck.Pages.Keys;

public static class KeysPageExtensions
{
    /// <summary>The Deck page: the deck's keys and dials. On the deck's own API, so it's always shown.</summary>
    public static IServiceCollection AddKeysPage(this IServiceCollection services)
    {
        services.AddStronglyTypedLocalizations();
        services.AddScoped<KeysState>();
        services.AddScoped<IDeckEvents>(sp => sp.GetRequiredService<KeysState>());
        return services.AddDeckPage<KeysPage>(p =>
        {
            // "deck", not "keys": what the phone saved before pages had ids (Deck), and what ?page= has always meant.
            p.Id = "deck";
            p.Order = 10;
            p.Title = sp => sp.GetRequiredService<KeysPageLocalized>().Tab;
        });
    }
}
