using Microsoft.Extensions.Logging;
using Shiny;
using Notcho.Platform;

namespace Notcho.Services;

/// <summary>
/// The top plate as the menu bar, on a Mac: while <see cref="AppSettings.TopPlateIsMenuBar"/> is on, the system hides its own
/// menu bar (<see cref="IMenuBarHiding"/>) and the plate has the top of the screen, the app's menus and the status items on
/// it; pushing up past it brings the system's down (<see cref="TopPlate"/>). Notcho puts the hiding back as it quits, or
/// once the switch goes off, only when it was Notcho that turned it on (<see cref="AppSettings.TopPlateHidMenuBar"/>);
/// after a crash the next start sees to it.
/// </summary>
[Singleton]
public sealed class PlateMenuBar(AppSettings settings, IEnumerable<IMenuBarHiding> hidings, IEnumerable<ITopPlateWindows> plates, ILogger<PlateMenuBar> logger)
{
    readonly IMenuBarHiding? hiding = hidings.FirstOrDefault();
    bool started;

    /// <summary>This head has a menu bar that hides itself and a plate to take its place.</summary>
    public bool IsSupported => this.hiding != null && plates.Any();

    /// <summary>Why the plate couldn't take the menu bar's place the last time it was asked to, in words to show; null when it could.</summary>
    public string? Problem { get; private set; }

    /// <summary><see cref="Problem"/> changed.</summary>
    public event EventHandler? Changed;

    /// <summary>Hides the system's menu bar if the plate is to be it, and follows the switch from then on.</summary>
    public void Start()
    {
        if (this.started || !this.IsSupported)
            return;
        this.started = true;
        settings.Changed += (_, key) =>
        {
            if (key == nameof(AppSettings.TopPlateIsMenuBar))
                this.Apply();
        };
        this.Apply();
    }

    void Apply()
    {
        if (!settings.TopPlateIsMenuBar)
        {
            this.PutBack();
            return;
        }
        try
        {
            if (!this.hiding!.HidesItself)
            {
                this.hiding.SetHidesItself(true);
                settings.TopPlateHidMenuBar = true;
            }
            this.Say(null);
        }
        catch (InvalidOperationException ex)
        {
            logger.LogWarning(ex, "The menu bar couldn't be hidden for the plate");
            this.Say(ex.Message);
            // Not the menu bar after all: the plate would cover the system's, which keeps its place.
            settings.TopPlateIsMenuBar = false;
        }
    }

    void Say(string? problem)
    {
        if (problem == this.Problem)
            return;
        this.Problem = problem;
        this.Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Shows the system's menu bar again if Notcho hid it: as it quits (the plate going with it), and as the switch goes off.
    /// Never the person's own hiding.
    /// </summary>
    public void PutBack()
    {
        if (this.hiding == null || !settings.TopPlateHidMenuBar)
            return;
        settings.TopPlateHidMenuBar = false;
        try
        {
            if (this.hiding.HidesItself)
                this.hiding.SetHidesItself(false);
        }
        catch (InvalidOperationException ex)
        {
            logger.LogWarning(ex, "The menu bar couldn't be shown again");
        }
    }

    /// <summary>
    /// The plate made the menu bar in one go: the whole width and solid on each display, with whatever it covers that a widget
    /// stands in for (the app's menus, the status items) put on it where it isn't, and then the switch.
    /// </summary>
    public void TakeOver(IEnumerable<string> displayIds, IReadOnlyList<Chips.NotchItem> items)
    {
        foreach (var id in displayIds)
        {
            settings.SetTopPlateWidth(id, 1);
            settings.SetTopPlateStyle(id, TopPlateStyle.Solid);
        }
        var missing = items.Where(i => i.StandsInAt != null && i.IsAvailable && settings.TopPlateWidgets.All(w => w.Id != i.Id));
        // A widget pinned where the real thing is (the menus) goes on the left; the rest on the right, as Settings' button does.
        var added = missing.Select(i => new TopPlateWidgetSetting(!i.IsPinnedWhenLarge, i.Id, i.StandsInAt!.Value)).ToList();
        if (added.Count > 0)
            settings.TopPlateWidgets = [.. settings.TopPlateWidgets, .. added];
        settings.TopPlateIsMenuBar = true;
    }
}
