using Notcho.Services;
using RoundRectangle = Microsoft.Maui.Controls.Shapes.RoundRectangle;

namespace Notcho.Views;

/// <summary>
/// Voice notes: a record button with the time and the microphone's level, which microphone it is (tap for
/// the next one), and the words as they're heard; then the latest notes to play, put in the tray, reveal or
/// delete, each with its transcript under it.
/// </summary>
sealed class NotesTab : VerticalStackLayout, ILiveView, IDisposable
{
    const int Shown = 4;

    readonly VoiceNotesService notes;
    readonly NotesTabLocalized l;
    readonly IClipboard clipboard;
    readonly CapsuleDrawable meter = new() { Fill = Ui.Red };
    readonly GraphicsView meterView;
    readonly Label elapsed;
    readonly Label live;

    public NotesTab(VoiceNotesService notes, FileTrayService tray, IClipboard clipboard, NotesTabLocalized l)
    {
        this.notes = notes;
        this.l = l;
        this.clipboard = clipboard;
        this.Spacing = 10;

        var recording = notes.IsRecording;
        var record = Ui.SymbolButton(
            recording ? "stop.fill" : "mic.fill",
            () => _ = notes.ToggleRecordingAsync(),
            18,
            recording ? Colors.Black : Ui.Text,
            recording ? l.StopRecording : l.RecordNote,
            recording ? Ui.Red : Ui.Raised,
            new Thickness(10)
        );
        record.StrokeShape = new RoundRectangle { CornerRadius = 22 };

        this.elapsed = Ui.Label("", 20, bold: true);
        this.meterView = Drawing.View(this.meter, 200, 6);
        this.meterView.HorizontalOptions = LayoutOptions.Fill;

        var status = new VerticalStackLayout
        {
            Spacing = 6,
            VerticalOptions = LayoutOptions.Center,
            Children = { this.elapsed, this.meterView }
        };

        var top = new Grid
        {
            ColumnSpacing = 12,
            ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
            Children = { record.At(column: 0), status.At(column: 1), this.Microphone(notes).At(column: 2) }
        };
        this.live = Ui.Label("", 12, color: Ui.Secondary);
        this.live.MaxLines = 3;
        this.live.LineBreakMode = LineBreakMode.HeadTruncation;
        this.live.IsVisible = false;
        var card = new VerticalStackLayout { Spacing = 8, Children = { top } };
        if (this.MicLevel(notes) is { } level)
            card.Children.Add(level);
        card.Children.Add(this.live);
        this.Children.Add(Ui.Card(card, new Thickness(12, 10)));

        // Whisper still fetching its model, or Dictation off for the computer's own: said here, with the way to fix it.
        if (notes.TranscribesNew && Dictation.Problem(notes.Speech) is { } problem)
            this.Children.Add(problem);

        if (notes.IsDenied)
            this.Children.Add(Ui.Label(l.MicDenied, 12, color: Ui.Secondary));

        var list = notes.Notes;
        if (list.Count == 0)
        {
            if (!recording)
                this.Children.Add(Ui.Label(l.Empty, 12, color: Ui.Secondary).Centered());
        }
        else
        {
            var rows = new VerticalStackLayout { Spacing = 2 };
            foreach (var note in list.Take(Shown))
                rows.Children.Add(this.Row(notes, tray, note));
            this.Children.Add(Ui.Card(rows, new Thickness(6, 4)));

        }

        var chips = new HorizontalStackLayout { Spacing = 8 };
        if (list.Count > Shown)
            chips.Children.Add(Ui.Chip(l.AllNotesFormat(list.Count), () => tray.Actions.Reveal([list[0].Path]), symbol: "folder.fill"));
        if (notes.CanTranscribe)
            chips.Children.Add(Ui.Chip(l.Transcribe, notes.ToggleTranscribing, selected: notes.TranscribesNew, tint: Ui.Teal, symbol: "text.bubble"));
        if (chips.Children.Count > 0)
            this.Children.Add(chips);

        this.notes.LevelChanged += this.OnLevel;
        this.notes.HeardChanged += this.OnHeard;
        this.Tick();
    }

    /// <summary>Which microphone: a chip that moves to the next one when there's a choice, else just its name.</summary>
    View Microphone(VoiceNotesService notes)
    {
        var name = notes.Input?.Name ?? this.l.DefaultMicrophone;
        if (notes.Inputs.Count < 2)
            return Ui.Label(name, 11, color: Ui.Secondary);

        var chip = Ui.Chip(Shorten(name), notes.NextInput, symbol: "mic");
        SemanticProperties.SetDescription(chip, this.l.MicrophoneNextFormat(name));
        return chip;
    }

    /// <summary>
    /// The microphone's input level: the system's own, so it's the same slider as the sound settings', and
    /// what every app hears. Nothing where the head can't set it.
    /// </summary>
    View? MicLevel(VoiceNotesService notes)
    {
        if (notes.MicVolume is not { } volume)
            return null;
        var slider = Ui.Slider(0, 1, volume, 0.01, Ui.Teal, Ui.Red);
        slider.ValueChangedEvent += (_, v) => notes.SetMicVolume((float)v);
        SemanticProperties.SetDescription(slider, this.l.MicrophoneLevel);
        return new Grid
        {
            ColumnSpacing = 8,
            ColumnDefinitions = [new ColumnDefinition(GridLength.Auto), new ColumnDefinition(GridLength.Star)],
            Children = { Ui.Symbol("mic.fill", 11, Ui.Secondary).CenteredVertically().At(column: 0), slider.At(column: 1) }
        };
    }

    static string Shorten(string name) => name.Length > 22 ? name[..21] + "…" : name;

    View Row(VoiceNotesService notes, FileTrayService tray, VoiceNote note)
    {
        var playing = notes.Playing == note.Path;
        var row = new Grid
        {
            ColumnSpacing = 6,
            Padding = new Thickness(0, 2),
            ColumnDefinitions =
            [
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(GridLength.Auto)
            ],
            Children =
            {
                Ui.SymbolButton(playing ? "stop.fill" : "play.fill", () => _ = notes.TogglePlayAsync(note), 12, playing ? Ui.Red : Ui.Text, playing ? this.l.Stop : this.l.Play).At(column: 0),
                Ui.Label(notes.Describe(note), 12, bold: playing).At(column: 1),
                Ui.Label(VoiceNotesService.Format(note.Duration), 11, color: Ui.Secondary).At(column: 2),
                new HorizontalStackLayout
                {
                    Spacing = 0,
                    Children =
                    {
                        Ui.SymbolButton("tray.and.arrow.down", () => tray.Add([note.Path]), 11, Ui.Secondary, this.l.PutInTray, padding: new Thickness(4)),
                        Ui.SymbolButton("magnifyingglass", () => tray.Actions.Reveal([note.Path]), 11, Ui.Secondary, this.l.RevealInFormat(tray.Actions.FileManagerName), padding: new Thickness(4)),
                        this.Delete(notes, note)
                    }
                }.At(column: 3)
            }
        };

        var transcript = this.Transcript(notes, note);
        return transcript == null ? row : new VerticalStackLayout { Spacing = 0, Children = { row, transcript } };
    }

    /// <summary>The bin, which asks first: a click turns it into Delete and Keep, and only Delete loses the note.</summary>
    View Delete(VoiceNotesService notes, VoiceNote note)
    {
        if (notes.ConfirmingDelete != note.Path)
            return Ui.SymbolButton("trash", () => notes.AskToDelete(note), 11, Ui.Secondary, this.l.Delete, padding: new Thickness(4));

        return new HorizontalStackLayout
        {
            Spacing = 4,
            Children =
            {
                Ui.Chip(this.l.DeleteConfirm, () => _ = notes.DeleteAsync(note), selected: true, tint: Ui.Red, symbol: "trash.fill"),
                Ui.Chip(this.l.Keep, () => notes.AskToDelete(null))
            }
        };
    }

    /// <summary>
    /// Under a note: its words (with Copy), that they're being worked out, why they couldn't be, or a button
    /// to work them out for a note from before transcribing. Nothing where the computer can't transcribe.
    /// </summary>
    View? Transcript(VoiceNotesService notes, VoiceNote note)
    {
        if (!notes.CanTranscribe)
            return null;

        var text = notes.Transcript(note);
        var error = notes.TranscriptionError(note);
        View? retry = notes.CanTranscribeFile && !notes.IsTranscribing(note) && (text == null || error != null)
            ? Ui.SymbolButton(error != null ? "arrow.clockwise" : "text.bubble", () => _ = notes.TranscribeAsync(note), 10, Ui.Secondary, error != null ? this.l.TryAgain : this.l.Transcribe, padding: new Thickness(4))
            : null;
        View? copy = text is { Length: > 0 } words
            ? Ui.SymbolButton("doc.on.doc", () => _ = this.clipboard.SetTextAsync(words), 10, Ui.Secondary, this.l.CopyTranscript, padding: new Thickness(4))
            : null;

        var message = notes.IsTranscribing(note) ? this.l.Transcribing
            : error ?? (text == null ? null : text.Length == 0 ? this.l.NoWords : text);
        if (message == null && retry == null)
            return null;

        var label = Ui.Label(message ?? this.l.NotTranscribed, 11, color: text is { Length: > 0 } && error == null ? Ui.Text : Ui.Tertiary);
        label.MaxLines = 2;
        label.LineBreakMode = LineBreakMode.TailTruncation;
        var line = new Grid
        {
            ColumnSpacing = 4,
            Padding = new Thickness(26, 0, 0, 4),
            ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
            Children = { label.At(column: 0) }
        };
        var actions = new HorizontalStackLayout { Spacing = 0 };
        if (copy != null)
            actions.Children.Add(copy);
        if (retry != null)
            actions.Children.Add(retry);
        line.Children.Add(actions.At(column: 1));
        return line;
    }

    void OnHeard(object? sender, EventArgs e)
    {
        var words = this.notes.LiveTranscript;
        var problem = this.notes.ListenProblem;
        this.live.Text = problem ?? (words.Length > 0 ? words : this.l.Listening
);
        this.live.TextColor = problem != null ? Ui.Orange : words.Length > 0 ? Ui.Text : Ui.Secondary;
        this.live.IsVisible = this.notes.IsRecording && this.notes.IsListening;
    }

    void OnLevel(object? sender, EventArgs e)
    {
        this.meter.Value = this.notes.Level;
        this.meterView.Invalidate();
    }

    public void Tick()
    {
        var recording = this.notes.IsRecording;
        this.elapsed.Text = recording ? VoiceNotesService.Format(this.notes.Elapsed) : "0:00";
        this.elapsed.TextColor = recording ? Ui.Text : Ui.Tertiary;
        this.meter.Value = recording ? this.notes.Level : 0;
        this.meterView.Invalidate();
        this.OnHeard(this, EventArgs.Empty);
    }

    public void Dispose()
    {
        this.notes.LevelChanged -= this.OnLevel;
        this.notes.HeardChanged -= this.OnHeard;
    }
}
