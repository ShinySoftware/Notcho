using Shiny.Net.Discovery;
using Notcho.Pages;
using Notcho.Services;

namespace Notcho.Chips;

/// <summary>
/// Notcho pairing (<see cref="INotchoPairing"/>): this computer paired with the person's others, once, with a code, and
/// each feature that works between them switched computer by computer in Settings ▸ Computers. No tab: the features
/// themselves (the Clipboard's sharing, Drop, settings sync) are the chips that use it, and say
/// <c>chip.Requires(ComputersLibrary.ChipId)</c>.
/// </summary>
public sealed class ComputersLibrary : NotchoChip
{
    public const string ChipId = "computers";

    /// <summary>Settings ▸ Computers, for a feature's own page to open.</summary>
    public const string PageId = "Computers";

    /// <summary>The tour anchor on the page's On switch, where a feature's tour points to start sharing with another computer.</summary>
    public const string OnTour = "computers.on";

    public override string Id => ChipId;

    public override void Configure(ChipBuilder chip)
    {
        chip.Services.AddComputersServices();
        // The one service, by its interface too: the features ask INotchoPairing, the page and the start the class.
        chip.Services.AddSingleton<INotchoPairing>(sp => sp.GetRequiredService<NotchoPairingService>());
        // Notcho Drop's identity: one certificate is who this computer is to the others, for Drop and pairing alike.
        // Restored only where there's none.
        chip.Services.AddSingleton(new PairingIdentity(NotchoPairingService.IdentityKey));
        // mDNS: Bonjour on macOS; a managed responder on UDP 5353 on Windows and Linux. One for every chip that uses it.
        if (chip.Services.All(d => d.ServiceType != typeof(IMdnsManager)))
            chip.Services.AddMdns();
        chip.Services.AddStronglyTypedLocalizations();
        chip.Settings<ComputersSettings>();
        chip.SettingsPage<ComputersPage>();
        chip.Lifecycle<ComputersLifecycle>();
    }
}

/// <summary>Notcho pairing on the network from launch, unless it's turned off, and off at quit.</summary>
sealed class ComputersLifecycle(NotchoPairingService pairing) : IChipLifecycle
{
    public Task StartAsync(CancellationToken ct)
    {
        pairing.Start();
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken ct) => pairing.StopAsync();
}
