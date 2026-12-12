using Notcho.Services;

namespace Notcho.Chips;

/// <summary>
/// The server ContactDAV and CalendarDAV share: one HTTPS port, one list of devices let in, each with a password of its
/// own, started at launch when either is on. No tab and no page of its own: the Calendar chip serves its calendars
/// through it and shows CalendarDAV in Settings ▸ Calendar, the Contacts chip its contacts and ContactDAV in
/// Settings ▸ Contacts (see <see cref="IDavShare"/>). Chips that use it say <c>chip.Requires(DavLibrary.ChipId)</c>.
/// </summary>
/// <remarks>
/// Its id is the one the Phone Sync chip had, so its stored settings (the switches, the port, the devices and the names
/// phones gave what they made) are read as they were, and a phone already syncing keeps its server, port and password.
/// </remarks>
public sealed class DavLibrary : NotchoChip
{
    public const string ChipId = "dav";

    public override string Id => ChipId;

    public override void Configure(ChipBuilder chip)
    {
        chip.Services.AddDavServices();
        // Each device's password hash belongs to this computer's devices, which a restore never touches.
        chip.Services.AddSingleton(new LocalSecret(DavService.SecretPrefix, IsPrefix: true));
        chip.Services.AddStronglyTypedLocalizations();
        chip.Settings<DavSettings>();
        chip.Lifecycle<DavLifecycle>(StartPhase.Late);
    }
}

/// <summary>Serving from launch when it's on (a phone syncs whenever it likes), and stopping at quit.</summary>
sealed class DavLifecycle(DavService dav) : IChipLifecycle
{
    public Task StartAsync(CancellationToken ct)
    {
        _ = dav.ApplyAsync();
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken ct) => dav.StopAsync();
}
