using Notcho.Pages;
using Notcho.Services;
using Notcho.Views;

namespace Notcho.Chips;

/// <summary>
/// Capture: screenshots and screen recordings (as movies or GIFs), text read off the screen, and a colour picker. The
/// countdown and recording show on the closed notch, where clicking the red dot stops it; a new capture (or text or a
/// colour copied) opens the tab for a moment with what can be done with it. A key chosen in Settings takes a screenshot
/// (or reads text, or picks a colour) from any app.
/// </summary>
public sealed class CaptureChip : NotchoChip
{
    public override string Id => "capture";

    public override void Configure(ChipBuilder chip)
    {
        chip.Requires(ConvertLibrary.ChipId);
        chip.Requires(TrayLibrary.ChipId);
        chip.Requires(CaptureLibrary.ChipId);
        chip.Services.AddCaptureChipServices();
        chip.Services.AddStronglyTypedLocalizations();
        chip.Settings<CaptureChoices>();
        chip.GuideStep(CaptureLibrary.ScreenshotTaken, GuideGoals.Present, s => s
            .Order(0)
            .Title<CaptureChipLocalized>(l => l.GuideShot)
            .Detail<CaptureChipLocalized>(l => l.GuideShotDetail)
            .AvailableWhen(sp => sp.GetRequiredService<CaptureService>().IsAvailable)
            .DoItOpens<CaptureChipLocalized>(l => l.GuideOpenCapture, "Capture"));
        // The screenshot key, from any app: its page only where the head can watch a key.
        chip.SettingsPage<CapturePage>();
        chip.PressMigration<CapturePressMigration>();
        chip.Tab((sp, host) => new CaptureTab(sp.GetRequiredService<CaptureService>(), host.FoldAway, host.OpenTab, sp.GetRequiredService<CaptureTabLocalized>()), t =>
        {
            t.Id = "Capture";
            t.Symbol = "camera.viewfinder";
            t.Name = sp => sp.GetRequiredService<CaptureChipLocalized>().Capture;
            t.Keywords = sp => sp.GetRequiredService<CaptureChipLocalized>().CaptureKeywords;
            t.About = sp => sp.GetRequiredService<CaptureChipLocalized>().CaptureAbout;
            t.Group = TabGroup.System;
            t.GroupOrder = 2;
            t.CanBeWidget = false;
            t.IsAvailable = sp => sp.GetRequiredService<CaptureService>().IsAvailable;
        });
        chip.Notch<CaptureNotch>();
        chip.Item<ScreenRecordingItem>();
        chip.QuickTools<CaptureQuickTools>();
        // Every screenshot and recording, for the side notches (which know no chip).
        chip.SideShelf<LandedShelf>();
        chip.DeckActions<CaptureDeckActions>();
        // "Take a screenshot" for the Assistant, with writing allowed for it.
        chip.AiTools<CaptureAiTools>();
    }
}

/// <summary>The countdown and the recording count by the second; a new capture pops the tab open for a moment, hovering keeps it.</summary>
sealed class CaptureNotch(CaptureService capture) : NotchBehaviour
{
    static readonly TimeSpan CapturedHold = TimeSpan.FromSeconds(4);

    public override void Attach(INotch notch)
    {
        this.On(h => capture.Changed += h, h => capture.Changed -= h, () =>
        {
            notch.Rebuild("Capture");
            notch.Tick();
        });
        this.On<CaptureFile>(h => capture.Captured += h, h => capture.Captured -= h, _ =>
        {
            if (!notch.IsOpen)
                notch.PopOpen("Capture", CapturedHold);
        });
        // Text read or a colour picked: the panel shows what went on the clipboard, with Translate for text.
        this.On(h => capture.Copied += h, h => capture.Copied -= h, () =>
        {
            if (!notch.IsOpen)
                notch.PopOpen("Capture", CapturedHold);
        });
    }

    public override bool NeedsSeconds(INotch notch) => notch.IsShowing("Capture") && capture.IsBusy;
}

/// <summary>A screen capture counting down, recording or finishing: clicking it stops it, however the notch opens.</summary>
sealed class ScreenRecordingItem : NotchItem
{
    readonly CaptureService capture;
    readonly CaptureChipLocalized l;

    public ScreenRecordingItem(CaptureService capture, CaptureChipLocalized l)
    {
        this.capture = capture;
        this.l = l;
        capture.Changed += (_, _) => this.RaiseChanged();
    }

    public override string Id => "ScreenRecording";
    public override string Name => this.l.ItemScreenRecording;
    public override string Symbol => "record.circle.fill";
    public override Color Color => Ui.Red;
    public override string Tab => "Capture";
    public override int? PeekSettingsOrder => 11;
    public override int PeekOrder => 40;
    public override int? PlateSettingsOrder => 11;
    public override bool IsAvailable => this.capture.IsAvailable;
    public override string Key => this.capture.ShowsInPeek.ToString();

    public override PeekPart? Peek(PeekKit kit)
        => this.capture.ShowsInPeek ? kit.TickingBadge("record.circle.fill", Ui.Red, () => this.capture.PeekText, Ui.Red, widest: "88:88") : null;

    /// <summary>The red dot stops the recording (or calls off its countdown).</summary>
    public override bool PeekPressed()
    {
        if (!this.capture.ShowsInPeek)
            return false;
        _ = this.capture.StopAsync();
        return true;
    }

    public override View? Plate(PlateKit kit)
    {
        if (!this.capture.ShowsInPeek)
            return null;
        var length = kit.Main(this.capture.PeekText, Ui.Red, kit.Widest("88:88", kit.M.Title));
        kit.Tick(() => length.Text = this.capture.PeekText);
        var body = kit.Row(kit.Symbol(this.Symbol, Ui.Red), kit.Lines(length, kit.Sub(this.l.ScreenRecording)));
        var button = Ui.SymbolButton("stop.fill", () => _ = this.capture.StopAsync(), kit.M.Symbol * 0.7, Ui.Red, this.l.Stop);
        return kit.Tile(this, body, null, button);
    }
}
