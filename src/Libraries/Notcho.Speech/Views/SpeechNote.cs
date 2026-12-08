using Microsoft.Maui.Controls.Shapes;
using Notcho.Services;

namespace Notcho.Views;

/// <summary>
/// A thin bar filled as far as something has got, like the Capture and Converter tabs' bars, but moved in place:
/// a download's progress changes a few times a second, and building the view again for each would flicker.
/// </summary>
sealed class ProgressTrack : Grid
{
    const double TrackHeight = 4;
    readonly ColumnDefinition done = new(new GridLength(0.001, GridUnitType.Star));
    readonly ColumnDefinition rest = new(new GridLength(1, GridUnitType.Star));
    readonly Border fill;

    public ProgressTrack(Color? tint = null)
    {
        this.HeightRequest = TrackHeight;
        this.fill = new Border { StrokeThickness = 0, StrokeShape = new RoundRectangle { CornerRadius = TrackHeight / 2 }, BackgroundColor = tint ?? Ui.Purple };
        var bar = new Grid { ColumnDefinitions = [this.done, this.rest] };
        bar.Children.Add(this.fill.At(column: 0));
        this.Children.Add(new Border { StrokeThickness = 0, StrokeShape = new RoundRectangle { CornerRadius = TrackHeight / 2 }, BackgroundColor = Ui.Separator });
        this.Children.Add(bar);
    }

    /// <summary>0 to 1.</summary>
    public double Progress
    {
        set
        {
            var progress = Math.Clamp(value, 0, 1);
            this.done.Width = new GridLength(Math.Max(progress, 0.001), GridUnitType.Star);
            this.rest.Width = new GridLength(Math.Max(1 - progress, 0.001), GridUnitType.Star);
        }
    }

    public Color Tint
    {
        set => this.fill.BackgroundColor = value;
    }
}

/// <summary>
/// What every place that turns speech into text (voice notes, Translation's Speak, the Teleprompter following a
/// voice) shows while Whisper is picked but its model isn't ready: that it needs one, or how its download is
/// going, with the same numbers Settings shows, and a way to Settings ▸ Speech to Text. The same pattern as
/// <see cref="Dictation"/>'s note, which says the computer's own recognizer needs Dictation turned on.
/// </summary>
/// <remarks>Not a static class only so its strings can be looked up by it (see <see cref="L"/>).</remarks>
public sealed class SpeechNote
{
    /// <summary>Its strings: everything here is static, so not from the container (see <see cref="Strings"/>).</summary>
    static readonly SpeechNoteLocalized L = new(Strings.For<SpeechNote>());

    SpeechNote() { }

    /// <summary>Opens Settings at Speech to Text. Set by the app, which owns the Settings window.</summary>
    public static Action? OpenSettings { get; set; }

    /// <summary>The note, with a bar under it while the model downloads, and a button to Settings.</summary>
    public static View Create(SpeechToText speech)
    {
        if (speech.IsParakeet)
            return CreateParakeet(speech.ParakeetModels);
        var models = speech.Models;
        var label = Ui.Label("", 11, color: Ui.Orange);
        label.LineBreakMode = LineBreakMode.WordWrap;
        label.MaxLines = 2;
        var bar = new ProgressTrack();

        void Show()
        {
            var download = models.Status(models.Selected);
            var moving = download.IsInFlight;
            label.Text = Text(download);
            label.TextColor = moving ? Ui.Secondary : Ui.Orange;
            bar.IsVisible = moving;
            bar.Progress = download.Fraction;
            bar.Tint = download.State == ModelDownloadState.Downloading ? Ui.Purple : Ui.Secondary;
        }

        var text = new VerticalStackLayout { Spacing = 5, VerticalOptions = LayoutOptions.Center, Children = { label, bar } };
        var row = new Grid
        {
            ColumnSpacing = 8,
            ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
            Children = { text.At(column: 0) }
        };
        row.Children.Add(Ui.Chip(L.Settings, () => OpenSettings?.Invoke(), tint: Ui.Orange, symbol: "waveform").At(column: 1));
        Follow(row, models, Show);
        return row;
    }

    /// <summary>
    /// A chip for a row of buttons (Translation's): what Speak would be, while Whisper has no model. It goes to
    /// Settings, and reads the download's progress while there is one.
    /// </summary>
    public static View Chip(SpeechToText speech)
    {
        if (speech.IsParakeet)
            return ParakeetChip(speech.ParakeetModels);
        var models = speech.Models;
        var chip = Ui.Chip(L.WhisperModel, () => OpenSettings?.Invoke(), tint: Ui.Orange, symbol: "arrow.down.circle");
        var label = chip is Border { Content: Layout row } ? row.Children.OfType<Label>().LastOrDefault() : null;

        void Show()
        {
            var download = models.Status(models.Selected);
            if (label != null)
                label.Text = download.State switch
                {
                    ModelDownloadState.Downloading => L.WhisperPercentFormat((download.Fraction * 100).ToString("0")),
                    ModelDownloadState.Verifying => L.Verifying,
                    ModelDownloadState.Paused => L.WhisperPaused,
                    ModelDownloadState.Queued or ModelDownloadState.WaitingForNetwork or ModelDownloadState.WaitingForWifi => L.WhisperWaiting,
                    _ => L.WhisperModel
                };
            ToolTipProperties.SetText(chip, Text(download));
        }

        Follow(chip, models, Show);
        return chip;
    }

    /// <summary>The note for Parakeet: it needs its model, or how the download is going, and a button to Settings.</summary>
    static View CreateParakeet(ParakeetDownloads models)
    {
        var label = Ui.Label("", 11, color: Ui.Orange);
        label.LineBreakMode = LineBreakMode.WordWrap;
        label.MaxLines = 2;
        var bar = new ProgressTrack();

        void Show()
        {
            var download = models.Status(models.Selected);
            label.Text = ParakeetText(download);
            label.TextColor = download.IsInFlight ? Ui.Secondary : Ui.Orange;
            bar.IsVisible = download.IsInFlight;
            bar.Progress = download.Fraction;
        }

        var row = new Grid
        {
            ColumnSpacing = 8,
            ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
            Children = { new VerticalStackLayout { Spacing = 5, VerticalOptions = LayoutOptions.Center, Children = { label, bar } }.At(column: 0) }
        };
        row.Children.Add(Ui.Chip(L.Settings, () => OpenSettings?.Invoke(), tint: Ui.Orange, symbol: "waveform").At(column: 1));
        FollowParakeet(row, models, Show);
        return row;
    }

    static View ParakeetChip(ParakeetDownloads models)
    {
        var chip = Ui.Chip(L.ParakeetModel, () => OpenSettings?.Invoke(), tint: Ui.Orange, symbol: "arrow.down.circle");
        var label = chip is Border { Content: Layout row } ? row.Children.OfType<Label>().LastOrDefault() : null;
        void Show()
        {
            var download = models.Status(models.Selected);
            if (label != null)
                label.Text = download.IsInFlight ? L.ParakeetPercentFormat((download.Fraction * 100).ToString("0")) : L.ParakeetModel;
            ToolTipProperties.SetText(chip, ParakeetText(download));
        }
        FollowParakeet(chip, models, Show);
        return chip;
    }

    static string ParakeetText(ParakeetDownload download) => download.State switch
    {
        _ when download.IsInFlight => L.ParakeetPercentFormat((download.Fraction * 100).ToString("0")),
        ModelDownloadState.Failed => download.Problem ?? L.ParakeetModel,
        _ => L.ParakeetNeedsModelFormat(download.Model.DisplayName, SpeechModelText.Bytes(download.Model.SizeBytes))
    };

    static void FollowParakeet(View view, ParakeetDownloads models, Action show)
        => Follow(view, show, moved =>
        {
            models.ProgressChanged += moved;
            models.Changed += moved;
        }, moved =>
        {
            models.ProgressChanged -= moved;
            models.Changed -= moved;
        });

    /// <summary>The note's words for where the selected model's download is.</summary>
    static string Text(ModelDownload download) => download.IsInFlight || download.State == ModelDownloadState.Failed
        ? SpeechModelText.Glance(download)
        : L.NeedsModelFormat(download.Model.DisplayName, download.Model.SizeDisplay);

    /// <summary>Shows now, then again as the download moves, but only while the view is on screen.</summary>
    static void Follow(View view, SpeechModels models, Action show)
        => Follow(view, show, moved => models.ProgressChanged += moved, moved => models.ProgressChanged -= moved);

    /// <summary>
    /// Shows now, and follows the (singleton) models from Loaded to Unloaded only: a note built but never shown never
    /// subscribes, so it isn't kept alive, redrawn four times a second, for the life of the app. One whose Unloaded
    /// never comes (its parent was dropped without unloading) lets go at the first redraw that finds it off screen.
    /// </summary>
    static void Follow(View view, Action show, Action<EventHandler> subscribe, Action<EventHandler> unsubscribe)
    {
        var following = false;
        EventHandler? moved = null;
        void Set(bool on)
        {
            if (on == following)
                return;
            following = on;
            if (on)
            {
                subscribe(moved!);
                show();
            }
            else
            {
                unsubscribe(moved!);
            }
        }
        moved = (_, _) =>
        {
            if (!view.IsLoaded)
                Set(false);
            else
                show();
        };
        show();
        view.Loaded += (_, _) => Set(true);
        view.Unloaded += (_, _) => Set(false);
    }
}
