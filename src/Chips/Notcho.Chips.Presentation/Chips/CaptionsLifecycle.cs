using Microsoft.Extensions.Logging;
using Notcho.Platform;
using Notcho.Services;

namespace Notcho.Chips;

/// <summary>
/// Live captions from launch: follows Settings and the slide show, watches the shortcut that turns captions on and off
/// (Presentation's key <see cref="CaptionsService.KeyOwner"/>), and takes them down as Notcho quits.
/// </summary>
sealed class CaptionsLifecycle : IChipLifecycle
{
    readonly CaptionsService captions;
    readonly DesktopSettings settings;
    readonly IGlobalKey? key;
    readonly ILogger logger;

    public CaptionsLifecycle(CaptionsService captions, DesktopSettings settings, IEnumerable<IGlobalKey> keys, ILogger<CaptionsLifecycle> logger)
    {
        this.captions = captions;
        this.settings = settings;
        this.key = keys.FirstOrDefault();
        this.logger = logger;
    }

    /// <summary>The head can watch a shortcut in other apps.</summary>
    public bool CanWatch => this.key is { CanWatchShortcuts: true };

    public Task StartAsync(CancellationToken ct)
    {
        this.captions.Start();
        if (this.key != null)
            this.key.Changed += this.OnKey;
        this.settings.Changed += (_, name) =>
        {
            if (name == nameof(DesktopSettings.CaptionsKey))
                this.Watch();
        };
        this.Watch();
        return Task.CompletedTask;
    }

    public async Task StopAsync(CancellationToken ct)
    {
        this.key?.Stop(CaptionsService.KeyOwner);
        try
        {
            await this.captions.TurnOffAsync();
        }
        catch (Exception ex)
        {
            this.logger.LogDebug(ex, "Captions didn't stop as Notcho quit");
        }
    }

    void Watch()
    {
        if (this.key is not { CanWatchShortcuts: true } global || !this.captions.IsSupported)
            return;
        if (KeyShortcuts.Normalise(this.settings.CaptionsKey) is { } shortcut)
            global.Watch(CaptionsService.KeyOwner, shortcut);
        else
            global.Stop(CaptionsService.KeyOwner);
    }

    void OnKey(object? sender, GlobalKeyEventArgs e)
    {
        if (e.Owner != CaptionsService.KeyOwner || e.Event != GlobalKeyEvent.Down)
            return;
        _ = this.captions.ToggleAsync();
    }
}
