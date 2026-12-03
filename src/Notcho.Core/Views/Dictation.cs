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
public static class Dictation
{
    static readonly TimeSpan ReadEvery = TimeSpan.FromSeconds(5);
    static bool reportedOff;
    static bool heard;
    static bool? settingOff;
    static DateTimeOffset readAt = DateTimeOffset.MinValue;

    public static string Note => OperatingSystem.IsMacOS()
        ? "Speech to text needs Dictation: turn it on in System Settings ▸ Keyboard ▸ Dictation."
        : "Speech to text needs the system's speech recognition turned on.";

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

    /// <summary>The note, in orange, and a button to the setting where the head can open it.</summary>
    public static View NoteView()
    {
        var label = Ui.Label(Note, 11, color: Ui.Orange);
        label.LineBreakMode = LineBreakMode.WordWrap;
        label.MaxLines = 2;
        var row = new Grid
        {
            ColumnSpacing = 8,
            ColumnDefinitions = [new ColumnDefinition(GridLength.Star), new ColumnDefinition(GridLength.Auto)],
            Children = { label.CenteredVertically().At(column: 0) }
        };
        if (Ui.Platform.CanOpenDictationSettings)
            row.Children.Add(Ui.Chip("Open Settings", () => Ui.Platform.OpenDictationSettings(), tint: Ui.Orange, symbol: "keyboard").At(column: 1));
        return row;
    }
}
