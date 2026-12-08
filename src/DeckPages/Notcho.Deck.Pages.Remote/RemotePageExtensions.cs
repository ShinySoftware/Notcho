using Microsoft.Extensions.DependencyInjection;
using Notcho.Deck.Web;

namespace Notcho.Deck.Pages.Remote;

public static class RemotePageExtensions
{
    /// <summary>The Remote page: touchpad, slide buttons and keyboard, over the computer's input module.</summary>
    public static IServiceCollection AddRemotePage(this IServiceCollection services)
    {
        services.AddStronglyTypedLocalizations();
        return services.AddDeckPage<RemotePad>(p =>
        {
            p.Id = "remote";
            p.Order = 20;
            p.Title = sp => sp.GetRequiredService<RemotePadLocalized>().Tab;
            p.Modules = ["remote"];
        });
    }
}
