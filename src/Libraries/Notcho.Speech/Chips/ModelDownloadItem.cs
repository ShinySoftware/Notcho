using Notcho.Pages;
using Notcho.Services;
using Notcho.Views;

namespace Notcho.Chips;

/// <summary>
/// A Whisper or Parakeet model coming down, on the closed notch and the plate whatever's turned on (like a Live
/// Activity): how far, ticking each second. Clicking it goes to its row in Settings (Dictation, or Speech to Text where there's no Dictation).
/// </summary>
sealed class ModelDownloadItem : NotchItem
{
    readonly SpeechModels models;
    readonly INotches notches;
    readonly SpeechSettingsPlace place;
    readonly ModelDownloadItemLocalized l;

    public ModelDownloadItem(SpeechModels models, INotches notches, SpeechSettingsPlace place, Notcho.Chips.ModelDownloadItemLocalized l)
    {
        this.place = place;
        this.models = models;
        this.notches = notches;
        this.l = l;
        // Starting, moving on a step (paused, verifying) or ending shows at once.
        models.Changed += (_, _) => this.RaiseChanged();
    }

    public override string Id => "ModelDownload";
    public override string Name => this.l.Whisper;
    public override string Symbol => "arrow.down.circle.fill";
    public override Color Color => Ui.Purple;
    public override bool AlwaysInPeek => true;
    public override int PeekOrder => 80;
    public override bool PlateBadge => true;
    public override int PlateBadgeOrder => 3;

    ModelDownload? Current => this.models.Current is { IsInFlight: true } now ? now : null;

    public override string Key => this.Current?.State.ToString() ?? "";

    public override PeekPart? Peek(PeekKit kit)
    {
        if (this.Current is not { } coming)
            return null;
        var (symbol, tint) = Look(coming.State);
        var part = kit.TickingBadge(symbol, tint, () => this.Current is { } d ? this.Text(d) : "", Ui.Text, widest: this.l.Verifying);
        ToolTipProperties.SetText(part.View, SpeechModelText.Glance(coming));
        return part;
    }

    /// <summary>Opens Settings where the models are, however the notch opens.</summary>
    public override bool PeekPressed()
    {
        this.notches.OpenSettings(this.place.PageId);
        return true;
    }

    public override View? Plate(PlateKit kit)
    {
        if (this.Current is not { } coming)
            return null;
        var (symbol, tint) = Look(coming.State);
        string Text() => this.Current is { } d ? $"{d.Fraction * 100:0}%" : "";
        var percent = kit.Main(Text(), width: kit.Widest("888%", kit.M.Title));
        kit.Tick(() => percent.Text = Text());
        return kit.Tile(this.Id, this.l.Whisper, null, kit.Row(kit.Symbol(symbol, tint), kit.Lines(percent, kit.Sub(this.l.Whisper))), () => this.notches.OpenSettings(this.place.PageId));
    }

    /// <summary>The badge's symbol: coming down, waiting (paused, or for a connection), or being checked.</summary>
    static (string Symbol, Color Tint) Look(ModelDownloadState state) => state switch
    {
        ModelDownloadState.Downloading or ModelDownloadState.Queued => ("arrow.down.circle.fill", Ui.Purple),
        ModelDownloadState.Verifying => ("checkmark.shield.fill", Ui.Teal),
        _ => ("pause.circle.fill", Ui.Secondary)
    };

    /// <summary>"42%", "Verifying" or "Paused": what fits beside the badge's symbol.</summary>
    string Text(ModelDownload download) => download.State switch
    {
        ModelDownloadState.Verifying => this.l.Verifying,
        ModelDownloadState.Paused => this.l.Paused,
        _ => $"{download.Fraction * 100:0}%"
    };
}
