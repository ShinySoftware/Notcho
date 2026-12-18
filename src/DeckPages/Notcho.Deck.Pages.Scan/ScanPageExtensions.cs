using Microsoft.Extensions.DependencyInjection;
using Notcho.Deck.Web;
using Shiny.UniversalHubs;

namespace Notcho.Deck.Pages.Scan;

public static class ScanPageExtensions
{
    /// <summary>
    /// The Scan page: the phone's camera takes a picture of a page or a whiteboard and sends it to the computer, into the
    /// File Tray with the text read out of it, to the photo the computer asked for, or to the Assistant, over the Scan
    /// chip's module.
    /// </summary>
    public static IServiceCollection AddScanPage(this IServiceCollection services)
    {
        services.AddStronglyTypedLocalizations();
        // Over HTTP by address only (the computer the page came from; a browser has no mDNS), with the event stream when the WebSocket won't open.
        DeckHubs.RegisterContracts();
        services.AddUniversalHubClient<IScanHub>(ScanRoutes.Module, o => o.UseDeckHttp());
        return services.AddDeckPage<ScanPad>(p =>
        {
            p.Id = ScanPad.PageId;
            // After Draw: something sent to the computer, before the pages that drive it.
            p.Order = 27;
            p.Title = sp => sp.GetRequiredService<ScanPadLocalized>().Tab;
            p.Modules = [ScanRoutes.Module];
        });
    }
}
