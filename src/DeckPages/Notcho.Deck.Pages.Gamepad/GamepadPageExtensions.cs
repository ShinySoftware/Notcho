using Microsoft.Extensions.DependencyInjection;
using Notcho.Deck.Web;

namespace Notcho.Deck.Pages.Gamepad;

public static class GamepadPageExtensions
{
    /// <summary>The Gamepad page: an on-screen controller, over the computer's gamepad module.</summary>
    public static IServiceCollection AddGamepadPage(this IServiceCollection services)
    {
        services.AddStronglyTypedLocalizations();
        return services.AddDeckPage<GamepadPad>(p =>
        {
            p.Id = "gamepad";
            p.Order = 30;
            p.Title = sp => sp.GetRequiredService<GamepadPadLocalized>().Tab;
            p.Modules = ["gamepad"];
        });
    }
}
