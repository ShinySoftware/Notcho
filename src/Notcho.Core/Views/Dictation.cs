namespace Notcho.Views;

/// <summary>
/// Whether the system's speech recognition can run, for every place Notcho turns speech into text (voice notes,
/// the Translation tab's Speak, the Teleprompter following a voice), and the note each shows when it can't.
/// </summary>
/// <remarks>
/// On macOS the recognizer only runs while Dictation is on in System Settings ▸ Keyboard; with it off, every
/// attempt fails with "Siri and Dictation are disabled", and there's no permission of Notcho's own to give
/// instead. It's known two ways: the setting itself, read where the head can (<see cref="Platform.IPlatformUi.IsDictationOff"/>),
/// and that error, reported by whatever met it. Hearing anything at all clears both: then it's on, whatever the
/// setting seemed to say.
/// </remarks>
/// <remarks>Not a static class only so its strings can be looked up by it (see <see cref="L"/>).</remarks>
public sealed class Dictation
{
    /// <summary>Its strings: everything here is static, so not from the container (see <see cref="Strings"/>).</summary>
    static readonly DictationLocalized L = new(Strings.For<Dictation>());
    static readonly TimeSpan ReadEvery = TimeSpan.FromSeconds(5);
    static bool reportedOff;
    static bool heard;
    static bool? settingOff;
    static DateTimeOffset readAt = DateTimeOffset.MinValue;

    Dictation() { }

    public static string Note => OperatingSystem.IsMacOS() ? L.NoteMac : L.Note;

    /// <summary>Speech to text can't run until Dictation is turned on.</summary>
    public static bool IsOff
    {
        get
        {
            if (heard)
                return false;
            var now = DateTimeOffset.UtcNow;
            if (now - readAt >= ReadEvery)
            {
                readAt = now;
                settingOff = Ui.Platform.IsDictationOff;
            }
            return reportedOff || settingOff == true;
        }
    }

    /// <summary>A recognizer's error: one saying Dictation (or Siri) is off marks it off.</summary>
    public static void Report(string? message)
    {
        var text = message ?? "";
        if (text.Contains("Dictation", StringComparison.OrdinalIgnoreCase) || text.Contains("Siri", StringComparison.OrdinalIgnoreCase))
            reportedOff = true;
    }

    /// <summary>Something was heard: speech to text works.</summary>
    public static void Heard()
    {
        heard = true;
        reportedOff = false;
    }

    /// <summary>
    /// The note, in orange, and a button to the setting where the head can open it. On macOS, also a button to
    /// use Whisper instead, which needs no Dictation: it switches engines, and opens Settings ▸ Speech to Text
    /// when its model isn't downloaded yet (choosing it downloads nothing by itself).
    /// </summary>
    public static View NoteView(Services.SpeechToText speech)
    {
        var label = Ui.Label(Note, 11, color: Ui.Orange);
        label.LineBreakMode = LineBreakMode.WordWrap;
        label.MaxLines = 2;
        var buttons = new HorizontalStackLayout { Spacing = 6, VerticalOptions = LayoutOptions.Center };
        if (Ui.Platform.CanOpenDictationSettings)
            buttons.Children.Add(Ui.Chip(L.OpenSettings, () => Ui.Platform.OpenDictationSettings(), tint: Ui.Orange, symbol: "keyboard"));
        if (OperatingSystem.IsMacOS())
        {
            buttons.Children.Add(Ui.Chip(L.UseWhisper, () =>
            {
                speech.Use(Services.SpeechEngine.Whisper);
                if (!speech.Models.IsSelectedReady)
                    SpeechNote.OpenSettings?.Invoke();
            }, tint: Ui.Teal, symbol: "waveform"));
        }
        return new Grid
        {
            ColumnSpacing = 8,
            ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
            Children = { label.CenteredVertically().At(column: 0), buttons.At(column: 1) }
        };
    }

    /// <summary>
    /// What a place that turns speech into text shows when it can't, or null when it can: Whisper's note while
    /// its model isn't ready, else (with the computer's own recognizer) Dictation's while it's off.
    /// </summary>
    public static View? Problem(Services.SpeechToText speech)
    {
        if (speech.NeedsModel)
            return SpeechNote.Create(speech);
        if (!speech.IsWhisper && IsOff)
            return NoteView(speech);
        return null;
    }
}
