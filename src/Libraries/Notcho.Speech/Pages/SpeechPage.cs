using Shiny.Speech.Whisper;
using Notcho.Services;
using Notcho.Views;
using CustomCell = Shiny.Maui.Controls.Cells.CustomCell;
using LabelCell = Shiny.Maui.Controls.Cells.LabelCell;
using TableSection = Shiny.Maui.Controls.Sections.TableSection;

using Notcho.Chips;
using static Notcho.Chips.SettingsKit;

namespace Notcho.Pages;

/// <summary>
/// Settings ▸ Speech to Text: which engine turns speech into text, and with Whisper, its models: what each is
/// good for, which is in use, and downloading, pausing, resuming, cancelling and deleting them; and the microphones
/// listened to and the speakers spoken through, each in order of preference (see <see cref="AudioDeviceChoice"/>). Nothing is ever
/// downloaded but from here, by a click. Its own page only where the head can't dictate (Linux); elsewhere the same sections
/// are at the top of Settings ▸ Dictation (see <see cref="SpeechSettingsSections"/>).
/// </summary>
sealed partial class SpeechPage : ChipSettingsPage
{
    /// <summary>The page's id: what the notes elsewhere that say Whisper needs a model open Settings on.</summary>
    public const string PageId = "Speech";

    readonly SpeechToText speech;
    readonly SpeechOutput speakers;
    readonly SpeechSettings settings;
    readonly SpeechPageLocalized l;
    /// <summary>
    /// The rows' redraws for a download's numbers, run from the page's own subscription while it shows: the rows don't
    /// subscribe to the (singleton) models themselves, so rows built but never shown, or never unloaded, hold nothing.
    /// </summary>
    readonly List<Action> shows = [];
    /// <summary>Appearings not yet matched by a Disappearing: a rebuild swaps pages, and the two may come in either order.</summary>
    int appeared;
    SettingsPageHost page = null!;

    readonly SpeechSettingsPlace place;

    public SpeechPage(SpeechToText speech, SpeechOutput speakers, SpeechSettings settings, SpeechSettingsPlace place, Notcho.Pages.SpeechPageLocalized l)
    {
        this.speakers = speakers;
        this.place = place;
        this.speech = speech;
        this.settings = settings;
        this.l = l;
    }

    public override string Id => PageId;

    public override string Title => this.l.CategorySpeech;
    public override string Keywords => this.l.Keywords;
    public override string? Description => this.l.Description;
    public override SettingsGroup Group => SettingsGroup.Voice;

    public override int Order => 130;
    public override string? Symbol => "waveform";

    /// <summary>Only where no other page shows these sections (Dictation's, wherever the head can dictate).</summary>
    public override bool IsShown => this.place.HasOwnPage;

    public override void Build(IList<TableSection> sections, SettingsPageHost page)
    {
        this.page = page;
        // Built again: the rows that were are gone.
        this.shows.Clear();
        this.AddSpeechSections(sections, this.speech, this.settings);
    }

    public override void Appearing(SettingsPageHost page)
    {
        this.page = page;
        if (this.appeared++ > 0)
            return;
        this.speech.Changed += this.OnSpeechChanged;
        this.speech.Models.ProgressChanged += this.OnProgress;
        this.speech.ParakeetModels.ProgressChanged += this.OnProgress;
        // The microphones' and the speakers' devices are one list: its change covers both sections.
        this.speech.InputsChanged += this.OnInputsChanged;
        // Moved on while the page was away.
        this.OnProgress(this, EventArgs.Empty);
    }

    public override void Disappearing()
    {
        if (this.appeared == 0 || --this.appeared > 0)
            return;
        this.speech.Changed -= this.OnSpeechChanged;
        this.speech.Models.ProgressChanged -= this.OnProgress;
        this.speech.ParakeetModels.ProgressChanged -= this.OnProgress;
        this.speech.InputsChanged -= this.OnInputsChanged;
    }

    /// <summary>A microphone or speaker came or went, or a default moved: the rows say so (raised on any thread).</summary>
    void OnInputsChanged(object? sender, EventArgs e) => this.page.Dispatcher.Dispatch(this.page.RebuildPage);

    /// <summary>A download's numbers moved: each row on the page draws them in place.</summary>
    void OnProgress(object? sender, EventArgs e)
    {
        foreach (var show in this.shows.ToArray())
            show();
    }

    /// <summary>
    /// A model picked, a download started, paused, finished or failed, or the engine changed: the rows get the buttons
    /// for where each model is now. The numbers in between are drawn in place.
    /// </summary>
    void OnSpeechChanged(object? sender, EventArgs e) => this.page.Dispatcher.Dispatch(this.page.RebuildPage);

    void AddSpeechSections(IList<TableSection> sections, SpeechToText speech, SpeechSettings settings)
    {
        sections.Add(this.SpeechEngineSection(speech));
        if (speech.CanPickInput)
            sections.Add(this.MicrophonesSection(speech));
        if (this.speakers.CanPick)
            sections.Add(this.SpeakersSection(this.speakers));
        if (speech.IsParakeet)
            sections.Add(this.ParakeetModelsSection(speech.ParakeetModels));
        if (speech.IsWhisper)
        {
            sections.Add(this.WhisperSection(speech.Models, settings));
            sections.Add(this.WhisperModelsSection(speech));
        }
    }

    TableSection SpeechEngineSection(SpeechToText speech)
    {
        var section = Section(this.l.SpeechTitle, this.l.SpeechFooter);
        var platform = SpeechToText.PlatformName;
        // Linux has no recognizer of its own: Parakeet and Whisper are the choice there.
        (SpeechEngine, string)[] engines = speech.HasPlatform
            ? [(SpeechEngine.Platform, platform), (SpeechEngine.Parakeet, "Parakeet"), (SpeechEngine.Whisper, "Whisper")]
            : [(SpeechEngine.Parakeet, "Parakeet"), (SpeechEngine.Whisper, "Whisper")];
        section.Cells.Add(ChoiceCell(this.l.SpeechEngine, "waveform", Ui.Teal, engines, speech.Engine, engine =>
        {
            // Picking one downloads nothing: its models, below, download only when you ask.
            // The page is built again for it by OnSpeechChanged.
            speech.Use(engine);
        }));
        section.Cells.Add(new LabelCell
        {
            Title = speech.Engine switch { SpeechEngine.Whisper => "Whisper", SpeechEngine.Parakeet => "Parakeet", _ => platform },
            Description = speech.Engine switch
            {
                SpeechEngine.Whisper => this.l.SpeechWhisperAbout,
                SpeechEngine.Parakeet => this.l.SpeechParakeetAbout,
                _ => OperatingSystem.IsMacOS() ? this.l.SpeechAppleAbout : this.l.SpeechWindowsAbout
            },
            IconSource = Ui.SymbolSource(speech.IsPlatform ? "info.circle" : "cpu", 16, Ui.Secondary),
            IsSelectable = false
        });
        return section;
    }

    /// <summary>
    /// The computer's microphones, each with a switch: those on are listened to in their order, the first connected
    /// one used, the system's default when none is. A picked one that isn't plugged in stays in its place, by name.
    /// </summary>
    TableSection MicrophonesSection(SpeechToText speech)
    {
        var section = Section(this.l.MicTitle, this.l.MicFooter);
        if (speech.InputFollowsDefault)
            section.Cells.Add(new LabelCell { Title = this.l.MicWindowsDefault, IconSource = Ui.SymbolSource("info.circle", 16, Ui.Secondary), IsSelectable = false });
        var list = new DeviceList("SpeechInput", "mic.fill", "mic.slash.fill", this.l.MicNone, () => speech.PickedInputs, picked => speech.PickedInputs = picked, !speech.InputFollowsDefault);
        this.AddDevices(section, list, speech.PickedInputs, speech.Inputs);
        return section;
    }

    /// <summary>
    /// The computer's speakers, the same way: what Notcho says aloud (the Assistant's replies, Translation, the World
    /// Clock) plays through the first connected of those on, the system's default when none is.
    /// </summary>
    TableSection SpeakersSection(SpeechOutput speakers)
    {
        var section = Section(this.l.SpeakerTitle, this.l.SpeakerFooter);
        var list = new DeviceList("SpeechOutput", "speaker.wave.2.fill", "speaker.slash.fill", this.l.SpeakerNone, () => speakers.PickedOutputs, picked => speakers.PickedOutputs = picked, true);
        this.AddDevices(section, list, speakers.PickedOutputs, speakers.Outputs);
        return section;
    }

    /// <summary>One of the page's device lists: how its rows look and where its picks are kept.</summary>
    sealed record DeviceList(string AutomationPrefix, string Symbol, string GoneSymbol, string None, Func<IReadOnlyList<PickedDevice>> Read, Action<IReadOnlyList<PickedDevice>> Write, bool ShowsInUse);

    void AddDevices(TableSection section, DeviceList list, IReadOnlyList<PickedDevice> picked, IReadOnlyList<Shiny.Audio.AudioDevice> connected)
    {
        var rows = AudioDeviceChoice.Rows(picked, connected);
        if (rows.Count == 0)
            section.Cells.Add(new LabelCell { Title = list.None, IconSource = Ui.SymbolSource(list.GoneSymbol, 16, Ui.Secondary), IsSelectable = false });
        foreach (var row in rows)
            section.Cells.Add(this.DeviceCell(list, picked.Count, row));
    }

    /// <summary>A device's row: its switch, a button to prefer it over the one before when it's picked, and what it is now.</summary>
    CustomCell DeviceCell(DeviceList list, int pickedCount, DeviceRow row)
    {
        var on = new Switch { IsToggled = row.IsPicked, OnColor = Ui.Red, VerticalOptions = LayoutOptions.Center, AutomationId = $"{list.AutomationPrefix}{row.Id}" };
        on.Toggled += (_, e) =>
        {
            list.Write(AudioDeviceChoice.Turn(list.Read(), row.Id, row.Name, e.Value));
            this.page.Dispatcher.Dispatch(this.page.RebuildPage);
        };
        var buttons = new HorizontalStackLayout { Spacing = 6, VerticalOptions = LayoutOptions.Center };
        if (row.Rank > 0)
        {
            buttons.Children.Add(Ui.SymbolButton("chevron.up", () =>
            {
                list.Write(AudioDeviceChoice.MoveUp(list.Read(), row.Id));
                this.page.RebuildPage();
            }, 12, Ui.Secondary, this.l.MicMoveUp, Ui.Separator));
        }
        buttons.Children.Add(on);

        var about = new List<string>();
        if (row.IsPicked && pickedCount > 1)
            about.Add(this.l.MicChoiceFormat(row.Rank + 1));
        if (!row.IsConnected)
            about.Add(this.l.MicNotConnected);
        if (row.IsDefault)
            about.Add(this.l.MicDefault);
        if (row.IsInUse && list.ShowsInUse)
            about.Add(this.l.MicInUse);

        var cell = new CustomCell
        {
            Title = row.Name,
            Description = String.Join(" · ", about),
            IconSource = Ui.SymbolSource(row.IsConnected ? list.Symbol : list.GoneSymbol, 16, row.IsInUse ? Ui.Red : Ui.Secondary),
            IsSelectable = false,
            CustomContent = buttons
        };
        // As for switches (see NewSwitchCell): the row's own tap recognizer would take the switch's and button's clicks.
        cell.GestureRecognizers.Clear();
        return cell;
    }

    /// <summary>Parakeet's two models: picked or not, size and languages, and downloading, cancelling and deleting them.</summary>
    TableSection ParakeetModelsSection(ParakeetDownloads models)
    {
        var section = Section(this.l.SpeechModels, this.l.SpeechParakeetFooterFormat(models.ModelDirectory));
        foreach (var model in models.Choices)
            section.Cells.Add(this.ParakeetCell(models, model));
        return section;
    }

    CustomCell ParakeetCell(ParakeetDownloads models, Shiny.Speech.Parakeet.ParakeetModelInfo model)
    {
        var selected = models.Selected == model;
        var mark = Ui.SymbolButton(selected ? "checkmark.circle.fill" : "circle", () => models.Select(model), 16, selected ? Ui.Teal : Ui.Secondary, selected ? this.l.SpeechInUse : this.l.SpeechUseThisModel);
        var name = Ui.Label(model == models.Recommended ? this.l.SpeechRecommendedFormat(model.DisplayName) : model.DisplayName, 13, bold: true);
        var about = Ui.Label($"{SpeechModelText.Bytes(model.SizeBytes)} · {(model.IsEnglishOnly ? this.l.SpeechEnglishOnly : this.l.SpeechParakeetLanguages)}", 11, color: Ui.Secondary);
        about.LineBreakMode = LineBreakMode.WordWrap;
        about.MaxLines = 2;
        var status = Ui.Label("", 11);
        var bar = new ProgressTrack();
        var text = new VerticalStackLayout { Spacing = 3, VerticalOptions = LayoutOptions.Center, Children = { name, about, status, bar } };

        void Show()
        {
            var now = models.Status(model);
            status.Text = now.State switch
            {
                _ when now.IsInFlight => $"{now.Fraction * 100:0}% · {SpeechModelText.Bytes((long)(now.Fraction * model.SizeBytes))} / {SpeechModelText.Bytes(model.SizeBytes)}",
                ModelDownloadState.Downloaded => this.l.SpeechParakeetDownloaded,
                ModelDownloadState.Failed => now.Problem ?? "",
                _ => ""
            };
            status.TextColor = now.State switch { ModelDownloadState.Failed => Ui.Red, ModelDownloadState.Downloaded => Ui.Green, _ => Ui.Text };
            status.IsVisible = now.State != ModelDownloadState.NotDownloaded;
            bar.IsVisible = now.IsInFlight;
            bar.Progress = now.Fraction;
        }

        var buttons = new HorizontalStackLayout { Spacing = 6, VerticalOptions = LayoutOptions.Center };
        foreach (var button in this.ParakeetButtons(models, model, selected))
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
        this.shows.Add(Show);

        var cell = new CustomCell { CustomContent = row, IsSelectable = false, AutomationId = $"ParakeetModel{model.Model}" };
        cell.GestureRecognizers.Clear();
        return cell;
    }

    IEnumerable<View> ParakeetButtons(ParakeetDownloads models, Shiny.Speech.Parakeet.ParakeetModelInfo model, bool selected)
    {
        var status = models.Status(model);
        switch (status.State)
        {
            case var _ when status.IsInFlight:
                yield return Ui.Chip(this.l.SpeechCancel, () => _ = models.CancelAsync(model), tint: Ui.Red, symbol: "xmark");
                break;
            case ModelDownloadState.Downloaded:
                if (!selected)
                    yield return Ui.Chip(this.l.SpeechUse, () => models.Select(model), tint: Ui.Teal, symbol: "checkmark");
                yield return Ui.Chip(this.l.SpeechDelete, () => models.Delete(model), tint: Ui.Red, symbol: "trash");
                break;
            case ModelDownloadState.Failed:
                yield return Ui.Chip(this.l.SpeechRetry, () =>
                {
                    models.Dismiss(model);
                    _ = models.DownloadAsync(model);
                }, tint: Ui.Blue, symbol: "arrow.clockwise");
                yield return Ui.Chip(this.l.SpeechDismiss, () => models.Dismiss(model), symbol: "xmark");
                break;
            default:
                if (!selected)
                    yield return Ui.Chip(this.l.SpeechUse, () => models.Select(model), symbol: "checkmark");
                yield return Ui.Chip(this.l.SpeechDownload, () => _ = models.DownloadAsync(model), tint: Ui.Blue, symbol: "arrow.down.circle");
                break;
        }
    }

    TableSection WhisperSection(SpeechModels models, SpeechSettings settings)
    {
        var section = Section("Whisper", this.l.SpeechWhisperFooterFormat(models.ModelDirectory));
        var wifi = Switch(this.l.SpeechWifiOnly, "wifi", Ui.Blue, settings.WhisperWifiOnly, v => settings.WhisperWifiOnly = v);
        wifi.Description = this.l.SpeechWifiOnlyNote;
        section.Cells.Add(wifi);
        return section;
    }

    /// <summary>
    /// A row per model: picked or not, its size and languages and what it's good for, and its download, drawn in
    /// place as it moves. A download starting, pausing or ending builds the page again for its buttons.
    /// </summary>
    TableSection WhisperModelsSection(SpeechToText speech)
    {
        var models = speech.Models;
        var section = Section(this.l.SpeechModels, this.l.SpeechModelsFooter);
        foreach (var model in models.Choices)
            section.Cells.Add(this.ModelCell(speech, model));
        return section;
    }

    CustomCell ModelCell(SpeechToText speech, WhisperModelInfo model)
    {
        var models = speech.Models;
        var selected = models.Selected == model;
        var download = models.Status(model);

        var mark = Ui.SymbolButton(selected ? "checkmark.circle.fill" : "circle", () => models.Select(model), 16, selected ? Ui.Teal : Ui.Secondary, selected ? this.l.SpeechInUse : this.l.SpeechUseThisModel);

        var name = Ui.Label(model == models.Recommended ? this.l.SpeechRecommendedFormat(model.DisplayName) : model.DisplayName, 13, bold: true);
        var about = Ui.Label($"{model.SizeDisplay} · {(model.IsEnglishOnly ? this.l.SpeechEnglishOnly : this.l.SpeechMultilingual)} · {model.GoodFor}", 11, color: Ui.Secondary);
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
        foreach (var button in this.ModelButtons(speech, model, download, selected))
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
        // Drawn in place a few times a second while it downloads, by the page while it's showing (see OnProgress).
        this.shows.Add(Show);

        var cell = new CustomCell { CustomContent = row, IsSelectable = false, AutomationId = $"WhisperModel{model.FileName}" };
        // As for switches (see NewSwitchCell): the row's own tap recognizer would take the buttons' clicks.
        cell.GestureRecognizers.Clear();
        return cell;
    }

    /// <summary>What can be done with a model's download where it is now.</summary>
    IEnumerable<View> ModelButtons(SpeechToText speech, WhisperModelInfo model, ModelDownload download, bool selected)
    {
        var models = speech.Models;
        switch (download.State)
        {
            case ModelDownloadState.NotDownloaded:
                if (!selected)
                    yield return Ui.Chip(this.l.SpeechUse, () => models.Select(model), symbol: "checkmark");
                yield return Ui.Chip(this.l.SpeechDownload, () => _ = models.DownloadAsync(model), tint: Ui.Blue, symbol: "arrow.down.circle");
                break;
            case ModelDownloadState.Queued or ModelDownloadState.Downloading or ModelDownloadState.WaitingForNetwork or ModelDownloadState.WaitingForWifi:
                yield return Ui.Chip(this.l.SpeechPause, () => _ = models.PauseAsync(model), symbol: "pause.fill");
                yield return Ui.Chip(this.l.SpeechCancel, () => _ = models.CancelAsync(model), tint: Ui.Red, symbol: "xmark");
                break;
            case ModelDownloadState.Paused:
                yield return Ui.Chip(this.l.SpeechResume, () => _ = models.ResumeAsync(model), tint: Ui.Blue, symbol: "play.fill");
                yield return Ui.Chip(this.l.SpeechCancel, () => _ = models.CancelAsync(model), tint: Ui.Red, symbol: "xmark");
                break;
            case ModelDownloadState.Downloaded:
                if (!selected)
                    yield return Ui.Chip(this.l.SpeechUse, () => models.Select(model), tint: Ui.Teal, symbol: "checkmark");
                yield return Ui.Chip(this.l.SpeechDelete, () => models.Delete(model, inUse: selected && speech.IsListening), tint: Ui.Red, symbol: "trash");
                break;
            case ModelDownloadState.Failed:
                yield return Ui.Chip(this.l.SpeechRetry, () =>
                {
                    models.Dismiss(model);
                    _ = models.DownloadAsync(model);
                }, tint: Ui.Blue, symbol: "arrow.clockwise");
                yield return Ui.Chip(this.l.SpeechDismiss, () => models.Dismiss(model), symbol: "xmark");
                break;
        }
    }
}
