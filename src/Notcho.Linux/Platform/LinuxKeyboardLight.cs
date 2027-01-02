using Microsoft.Extensions.Logging;
using Notcho.Platform;
using Tmds.DBus.Protocol;

namespace Notcho.Linux;

/// <summary>
/// The keyboard's backlight through UPower's <c>KbdBacklight</c> on the system bus, which any signed-in person may set
/// (the kernel's LED files need root). Its range is the keyboard's own steps (<c>GetMaxBrightness</c>), read once; the
/// level is kept from UPower's <c>BrightnessChanged</c> news and from what was set, as a dial asks for it on the main
/// thread and the bus answers later. Supported only once UPower says there's a keyboard light with more than off.
/// Untried on a laptop with one: the Ubuntu VM has none.
/// </summary>
[Singleton]
sealed class LinuxKeyboardLight : IKeyboardLight, IDisposable
{
    const string Service = "org.freedesktop.UPower";
    const string Path = "/org/freedesktop/UPower/KbdBacklight";
    const string Interface = "org.freedesktop.UPower.KbdBacklight";

    readonly ILogger logger;
    IDisposable? watch;
    int steps;
    int level;

    public LinuxKeyboardLight(ILogger<LinuxKeyboardLight> logger)
    {
        this.logger = logger;
        _ = this.StartAsync();
    }

    public bool IsSupported => Volatile.Read(ref this.steps) > 0;

    public double? Level => this.IsSupported ? Volatile.Read(ref this.level) / (double)this.steps : null;

    public void SetLevel(double level)
    {
        if (!this.IsSupported)
            return;
        var step = (int)Math.Round(Math.Clamp(level, 0, 1) * this.steps);
        Volatile.Write(ref this.level, step);
        _ = this.SendAsync(step);
    }

    async Task StartAsync()
    {
        try
        {
            var connection = DBusConnection.System;
            var most = await connection.CallMethodAsync(
                DBus.Call(connection, Service, Path, Interface, "GetMaxBrightness"),
                static (Message reply, object? _) => reply.GetBodyReader().ReadInt32()).ConfigureAwait(false);
            var now = await connection.CallMethodAsync(
                DBus.Call(connection, Service, Path, Interface, "GetBrightness"),
                static (Message reply, object? _) => reply.GetBodyReader().ReadInt32()).ConfigureAwait(false);
            Volatile.Write(ref this.level, now);
            this.watch = await connection.WatchSignalAsync(
                Service, Path, Interface, "BrightnessChanged",
                static (Message message, object? _) => message.GetBodyReader().ReadInt32(),
                (Notification<int> n) =>
                {
                    if (n.HasValue)
                        Volatile.Write(ref this.level, n.Value);
                },
                ObserverFlags.None,
                emitOnCapturedContext: false).ConfigureAwait(false);
            Volatile.Write(ref this.steps, Math.Max(0, most));
        }
        catch (Exception ex)
        {
            // No UPower, or no keyboard light: the dial isn't offered.
            this.logger.LogDebug(ex, "No keyboard light through UPower");
        }
    }

    async Task SendAsync(int step)
    {
        try
        {
            var connection = DBusConnection.System;
            await connection.CallMethodAsync(DBus.Call(connection, Service, Path, Interface, "SetBrightness", "i", (ref w) => w.WriteInt32(step))).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            this.logger.LogDebug(ex, "Setting the keyboard light failed");
        }
    }

    public void Dispose() => this.watch?.Dispose();
}
