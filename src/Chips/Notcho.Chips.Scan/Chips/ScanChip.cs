using Notcho.Services;

namespace Notcho.Chips;

/// <summary>
/// Scan from your phone: the Deck's Scan page takes a picture of a page or a whiteboard with the phone's camera and sends
/// it here, into the File Tray with the text read out of it, to the photo another feature asked for (the Assistant's,
/// through <see cref="PhotoRequests"/>), or to a feature that takes one unasked (<see cref="IPhotoTarget"/>). No tab of its
/// own: the scan shows where it lands, and the notch opens there for a moment.
/// </summary>
public sealed class ScanChip : NotchoChip
{
    public override string Id => "scan";

    public override void Configure(ChipBuilder chip)
    {
        chip.Requires(TrayLibrary.ChipId);
        chip.Services.AddScanChipServices();
        chip.Services.AddStronglyTypedLocalizations();
        // The phone's Scan page, and whether a phone may send to it.
        chip.DeckPage<ScanModule>();
        chip.WebGrant<ScanGrant>();
        // A phone on the Scan page is somewhere a photo can be asked of, beside the Mirror's camera.
        chip.Services.AddSingleton<IPhotoSource, ScanPhotoSource>();
        chip.Notch<ScanNotch>();
        chip.GuideStep(ScanGuide.Scanned, GuideGoals.Phone, s => s
            .New("7.2")
            .Order(2)
            .Title<ScanChipLocalized>(l => l.GuideScan)
            .Detail<ScanChipLocalized>(l => l.GuideScanDetail)
            .AvailableWhen(sp => sp.GetServices<IWebPairing>().Any()));
    }
}

/// <summary>A phone on the Deck's Scan page, as somewhere another feature can ask for a photo: offered only while one is there.</summary>
sealed class ScanPhotoSource(ScanModule module, ScanChipLocalized l) : IPhotoSource
{
    /// <summary>Taken on the phone, which hears of the ask itself: nothing to open here.</summary>
    public string? TabId => null;

    public string Title => l.FromPhone;

    public string Symbol => "iphone";

    public bool IsAvailable => module.HasPhones;
}

/// <summary>A scan reached a feature: the notch opens on its tab for a moment, to say it came.</summary>
sealed class ScanNotch(ScanService scans) : NotchBehaviour
{
    static readonly TimeSpan Hold = TimeSpan.FromSeconds(4);

    public override void Attach(INotch notch)
        => this.On<string>(h => scans.Arrived += h, h => scans.Arrived -= h, tab => notch.PopOpen(tab, Hold));
}
