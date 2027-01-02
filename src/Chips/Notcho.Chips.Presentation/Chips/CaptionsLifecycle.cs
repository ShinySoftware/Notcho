using Microsoft.Extensions.Logging;
using Notcho.Platform;
using Notcho.Services;

namespace Notcho.Chips;

/// <summary>
/// Live captions from launch: follows Settings and the slide show, and takes them down as Notcho quits. The shortcut that
/// turns them on and off is a binding of <c>presentation.captions</c>, watched by Notcho's presses.
/// </summary>
sealed class CaptionsLifecycle : IChipLifecycle
{
    readonly CaptionsService captions;
    readonly ILogger logger;

    public CaptionsLifecycle(CaptionsService captions, ILogger<CaptionsLifecycle> logger)
    {
        this.captions = captions;
        this.logger = logger;
    }

    public Task StartAsync(CancellationToken ct)
    {
        this.captions.Start();
        return Task.CompletedTask;
    }

    public async Task StopAsync(CancellationToken ct)
    {
        try
        {
            await this.captions.TurnOffAsync();
        }
        catch (Exception ex)
        {
            this.logger.LogDebug(ex, "Captions didn't stop as Notcho quit");
        }
    }
}

/// <summary>The shortcut that turned captions on and off (<see cref="DesktopSettings.CaptionsKey"/>, none to start with) as a binding of <c>presentation.captions</c>.</summary>
sealed class CaptionsPressMigration(DesktopSettings settings) : Notcho.Services.Deck.IPressMigration
{
    public string ChipId => "presentation";

    public IReadOnlyList<string> Settings => [nameof(DesktopSettings.CaptionsKey)];

    public IEnumerable<Notcho.Services.Deck.MovedBinding> Move(Notcho.Services.Deck.PressKeysHere here)
    {
        var shortcut = KeyShortcuts.Normalise(settings.CaptionsKey);
        settings.CaptionsKey = "";
        return shortcut != null && here.Shortcuts ? [Notcho.Services.Deck.MovedBinding.ForKey(shortcut, CaptionsQuickTools.ToolId)] : [];
    }
}
