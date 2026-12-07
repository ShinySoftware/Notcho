using Notcho.Pages;
using Notcho.Services;

namespace Notcho.Chips;

/// <summary>
/// ContactDAV and CalendarDAV: this computer's contacts and calendars served to phones' own apps over CardDAV and CalDAV.
/// Its page in Settings, and the server, started at launch when either is on. Only where the head has contacts or calendars.
/// </summary>
public sealed class DavChip : NotchoChip
{
    public override string Id => "dav";

    public override void Configure(ChipBuilder chip)
    {
        chip.Services.AddDavChipServices();
        // Each device's password hash belongs to this computer's devices, which a restore never touches.
        chip.Services.AddSingleton(new LocalSecret(DavService.SecretPrefix, IsPrefix: true));
        chip.Services.AddStronglyTypedLocalizations();
        chip.Settings<DavSettings>();
        chip.SettingsPage<DavPage>();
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
