using Notcho.Chips;
using Notcho.Platform;
using Notcho.Views;

namespace Notcho.Services;

/// <summary>
/// Capture's buttons for the bar under every tab and the closed notch: a screenshot of an area, a window or a display, a
/// recording, text read off the screen and a colour picked, each only where the head can. Recording is lit while it
/// records, and a press then stops it.
/// </summary>
sealed class CaptureQuickTools : IQuickToolSource
{
    readonly CaptureService capture;
    readonly CaptureQuickToolsLocalized l;
    readonly CaptureChipLocalized chip;

    public CaptureQuickTools(CaptureService capture, CaptureQuickToolsLocalized l, CaptureChipLocalized chip)
    {
        this.capture = capture;
        this.l = l;
        this.chip = chip;
        capture.Changed += (_, _) => this.Changed?.Invoke(this, EventArgs.Empty);
    }

    public string Id => "capture";

    public string Name => this.chip.Capture;

    public int Order => 10;

    public event EventHandler? Changed;

    public IReadOnlyList<QuickTool> Tools => this.capture.IsAvailable ? this.Offered().ToList() : [];

    IEnumerable<QuickTool> Offered()
    {
        if (this.capture.Supports(CaptureMode.Screenshot, CaptureScope.Area))
            yield return this.Take("capture.area", this.l.ShotArea, "rectangle.dashed", CaptureMode.Screenshot, CaptureScope.Area);
        // A window is clicked on the screen, where the head can; elsewhere it's picked from the tab's list.
        if (this.capture.Supports(CaptureMode.Screenshot, CaptureScope.Window) && this.capture.ChoosesWindowsOnScreen)
            yield return this.Take("capture.window", this.l.ShotWindow, "macwindow", CaptureMode.Screenshot, CaptureScope.Window);
        if (this.capture.Supports(CaptureMode.Screenshot, CaptureScope.Screen))
            yield return this.Take("capture.screen", this.l.ShotScreen, "display", CaptureMode.Screenshot, CaptureScope.Screen);
        if (this.capture.Supports(CaptureMode.Record, CaptureScope.Area))
        {
            var recording = this.capture.State is CaptureState.CountingDown or CaptureState.Recording;
            yield return new QuickTool("capture.record", this.l.RecordArea, "record.circle", Ui.Red, fold =>
            {
                if (recording)
                    _ = this.capture.StopAsync();
                else
                    _ = this.capture.StartAsync(CaptureScope.Area, fold, mode: CaptureMode.Record);
            }) { IsOn = recording };
        }
        if (this.capture.Supports(CaptureMode.Text, CaptureScope.Area))
            yield return this.Take("capture.text", this.l.ReadText, "text.viewfinder", CaptureMode.Text, CaptureScope.Area);
        if (this.capture.CanPickColour)
            yield return new QuickTool("capture.colour", this.l.PickColour, "eyedropper", Ui.Pink, fold => _ = this.capture.PickColourAsync(fold));
    }

    QuickTool Take(string id, string name, string symbol, CaptureMode mode, CaptureScope scope)
        => new(id, name, symbol, Ui.Blue, fold => _ = this.capture.StartAsync(scope, fold, mode: mode));
}
