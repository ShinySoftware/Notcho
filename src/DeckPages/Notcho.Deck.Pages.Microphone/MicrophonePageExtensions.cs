using Microsoft.Extensions.DependencyInjection;
using Notcho.Deck.Web;

namespace Notcho.Deck.Pages.Microphone;

public static class MicrophonePageExtensions
{
    /// <summary>
    /// The Microphone page: the phone's microphone heard by Dictation or the Assistant's voice on the computer, held to
    /// talk or tapped on and off, over the Speech library's microphone module.
    /// </summary>
    public static IServiceCollection AddMicrophonePage(this IServiceCollection services)
    {
        services.AddStronglyTypedLocalizations();
        return services.AddDeckPage<MicrophonePad>(p =>
        {
            p.Id = MicrophonePad.PageId;
            // After Remote: another way of working the computer from the phone.
            p.Order = 22;
            p.Title = sp => sp.GetRequiredService<MicrophonePadLocalized>().Tab;
            p.Modules = [MicrophoneRoutes.Module];
        });
    }
}
