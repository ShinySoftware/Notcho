using Shiny.Speech.Whisper;
using Notcho.Services;
using Notcho.Views;
using CustomCell = Shiny.Maui.Controls.Cells.CustomCell;
using LabelCell = Shiny.Maui.Controls.Cells.LabelCell;
using TableSection = Shiny.Maui.Controls.Sections.TableSection;

namespace Notcho;

/// <summary>
/// Settings ▸ Speech to Text: which engine turns speech into text, and with Whisper, its models: what each is
/// good for, which is in use, and downloading, pausing, resuming, cancelling and deleting them. Nothing is ever
/// downloaded but from here, by a click.
/// </summary>
public sealed partial class SettingsPage
{
    /// <summary>Opens on Speech to Text next time the page is built: for the notes elsewhere that say Whisper needs a model.</summary>
    internal static void StartOnSpeech() => category = SettingsCategory.Speech;

    void AddSpeechSections(IList<TableSection> sections, SpeechToText speech, AppSettings settings)
    {
        sections.Add(this.SpeechEngineSection(speech));
        if (speech.IsWhisper)
        {
            sections.Add(WhisperSection(speech.Models, settings));
            sections.Add(WhisperModelsSection(speech));
        }
    }

    TableSection SpeechEngineSection(SpeechToText speech)
    {
        var section = Section("Speech to Text", "Voice notes, Translation's Speak and the Teleprompter following your voice all use this. Switching takes effect straight away; anything listening stops, to start again with the new one.");
        if (!speech.HasPlatform)
        {
            section.Cells.Add(new LabelCell
            {
                Title = "Whisper",
                Description = "Linux has no speech recognizer of its own, so Notcho uses Whisper, on this computer.",
                IconSource = Ui.SymbolSource("waveform", 16, Ui.Teal),
                IsSelectable = false
            });
            return section;
        }

        var platform = SpeechToText.PlatformName;
        section.Cells.Add(ChoiceCell("Engine", "waveform", Ui.Teal, [(SpeechEngine.Platform, platform), (SpeechEngine.Whisper, "Whisper")], speech.Engine, engine =>
        {
            // Picking Whisper downloads nothing: its models, below, download only when you ask.
            // The page is built again for it by OnSpeechChanged.
            speech.Use(engine);
        }));
        section.Cells.Add(new LabelCell
        {
            Title = speech.IsWhisper ? "Whisper" : platform,
            Description = speech.IsWhisper
                ? "Runs on this computer, and doesn't need the system's speech recognition or Dictation. It hears a phrase at a time, once you pause."
                : OperatingSystem.IsMacOS()
                    ? "Apple's recognizer: words appear as you say them. It only runs while Dictation is on in System Settings ▸ Keyboard."
                    : "Windows' own recognizer: words appear as you say them. It can't transcribe a recorded voice note; Whisper can.",
            IconSource = Ui.SymbolSource(speech.IsWhisper ? "cpu" : "info.circle", 16, Ui.Secondary),
            IsSelectable = false
        });
        return section;
    }

    static TableSection WhisperSection(SpeechModels models, AppSettings settings)
    {
        var section = Section("Whisper", $"Whisper is OpenAI's speech recognition, run on this computer by whisper.cpp. It's free and MIT licensed, works offline once a model is downloaded, and your audio never leaves the computer. Models are downloaded from Hugging Face and kept in {models.ModelDirectory}; remove one here to free the space.");
        var wifi = Switch("Download models only on Wi-Fi", "wifi", Ui.Blue, settings.WhisperWifiOnly, v => settings.WhisperWifiOnly = v);
        wifi.Description = "Waits for Wi-Fi on any other connection, wired included. For downloads started after changing it.";
        section.Cells.Add(wifi);
        return section;
    }

    /// <summary>
    /// A row per model: picked or not, its size and languages and what it's good for, and its download, drawn in
    /// place as it moves. A download starting, pausing or ending builds the page again for its buttons.
    /// </summary>
    static TableSection WhisperModelsSection(SpeechToText speech)
    {
        var models = speech.Models;
        var section = Section("Models", "Bigger models are more accurate but slower, and take more space. The English ones are more accurate if you only speak English; the others understand about 100 languages. Compact ones are smaller downloads for a little less accuracy. A download carries on where it left off after a dropped connection or a restart, and is checked before it's used.");
        foreach (var model in models.Choices)
            section.Cells.Add(ModelCell(speech, model));
        return section;
    }

    static CustomCell ModelCell(SpeechToText speech, WhisperModelInfo model)
    {
        var models = speech.Models;
        var selected = models.Selected == model;
        var download = models.Status(model);

        var mark = Ui.SymbolButton(selected ? "checkmark.circle.fill" : "circle", () => models.Select(model), 16, selected ? Ui.Teal : Ui.Secondary, selected ? "In use" : "Use this model");

        var name = Ui.Label(model == models.Recommended ? $"{model.DisplayName} · Recommended" : model.DisplayName, 13, bold: true);
        var about = Ui.Label($"{model.SizeDisplay} · {(model.IsEnglishOnly ? "English only" : "Multilingual")} · {model.GoodFor}", 11, color: Ui.Secondary);
        about.LineBreakMode = LineBreakMode.WordWrap;
        about.MaxLines = 2;
        var status = Ui.Label("", 11);
        var bar = new ProgressTrack();
        var text = new VerticalStackLayout { Spacing = 3, VerticalOptions = LayoutOptions.Center, Children = { name, about, status, bar } };

        void Show()
        {
            var now = models.Status(model);
            status.Text = SpeechModelText.Status(now);
            status.TextColor = now.State switch
            {
                ModelDownloadState.Failed => Ui.Red,
                ModelDownloadState.Downloaded => Ui.Green,
                ModelDownloadState.Downloading or ModelDownloadState.Verifying => Ui.Text,
                _ => Ui.Secondary
            };
            status.IsVisible = now.State != ModelDownloadState.NotDownloaded;
            bar.IsVisible = now.IsInFlight;
            bar.Progress = now.State == ModelDownloadState.Verifying ? 1 : now.Fraction;
            bar.Tint = now.State switch
            {
                ModelDownloadState.Downloading => Ui.Purple,
                ModelDownloadState.Verifying => Ui.Teal,
                _ => Ui.Secondary
            };
        }

        var buttons = new HorizontalStackLayout { Spacing = 6, VerticalOptions = LayoutOptions.Center };
        foreach (var button in ModelButtons(speech, model, download, selected))
            buttons.Children.Add(button);

        var row = new Grid
        {
            ColumnSpacing = 10,
            Padding = new Thickness(0, 8),
            WidthRequest = CellContentWidth,
            ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
            Children = { mark.CenteredVertically().At(column: 0), text.At(column: 1), buttons.At(column: 2) }
        };
        Show();
        // Drawn in place a few times a second while it downloads; only while it's on screen.
        EventHandler moved = (_, _) => Show();
        models.ProgressChanged += moved;
        row.Unloaded += (_, _) => models.ProgressChanged -= moved;

        var cell = new CustomCell { CustomContent = row, IsSelectable = false, AutomationId = $"WhisperModel{model.FileName}" };
        // As for switches (see NewSwitchCell): the row's own tap recognizer would take the buttons' clicks.
        cell.GestureRecognizers.Clear();
        return cell;
    }

    /// <summary>What can be done with a model's download where it is now.</summary>
    static IEnumerable<View> ModelButtons(SpeechToText speech, WhisperModelInfo model, ModelDownload download, bool selected)
    {
        var models = speech.Models;
        switch (download.State)
        {
            case ModelDownloadState.NotDownloaded:
                if (!selected)
                    yield return Ui.Chip("Use", () => models.Select(model), symbol: "checkmark");
                yield return Ui.Chip("Download", () => _ = models.DownloadAsync(model), tint: Ui.Blue, symbol: "arrow.down.circle");
                break;
            case ModelDownloadState.Queued or ModelDownloadState.Downloading or ModelDownloadState.WaitingForNetwork or ModelDownloadState.WaitingForWifi:
                yield return Ui.Chip("Pause", () => _ = models.PauseAsync(model), symbol: "pause.fill");
                yield return Ui.Chip("Cancel", () => _ = models.CancelAsync(model), tint: Ui.Red, symbol: "xmark");
                break;
            case ModelDownloadState.Paused:
                yield return Ui.Chip("Resume", () => _ = models.ResumeAsync(model), tint: Ui.Blue, symbol: "play.fill");
                yield return Ui.Chip("Cancel", () => _ = models.CancelAsync(model), tint: Ui.Red, symbol: "xmark");
                break;
            case ModelDownloadState.Downloaded:
                if (!selected)
                    yield return Ui.Chip("Use", () => models.Select(model), tint: Ui.Teal, symbol: "checkmark");
                yield return Ui.Chip("Delete", () => models.Delete(model, inUse: selected && speech.IsListening), tint: Ui.Red, symbol: "trash");
                break;
            case ModelDownloadState.Failed:
                yield return Ui.Chip("Retry", () =>
                {
                    models.Dismiss(model);
                    _ = models.DownloadAsync(model);
                }, tint: Ui.Blue, symbol: "arrow.clockwise");
                yield return Ui.Chip("Dismiss", () => models.Dismiss(model), symbol: "xmark");
                break;
        }
    }
}
