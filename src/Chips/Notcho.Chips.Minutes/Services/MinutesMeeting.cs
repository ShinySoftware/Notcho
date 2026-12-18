using System.Text.Json.Serialization;

namespace Notcho.Services;

/// <summary>Where a meeting is on its way from the microphone to its minutes. Stored by name: never renamed.</summary>
public enum MinutesState
{
    /// <summary>Being recorded now.</summary>
    Recording,
    /// <summary>Recorded, waiting its turn to be transcribed (or for a transcriber to be set up).</summary>
    Waiting,
    /// <summary>Being transcribed.</summary>
    Transcribing,
    /// <summary>The AI service writing its summary and action items.</summary>
    Writing,
    /// <summary>Transcribed (and written, unless <see cref="MinutesMeeting.WriteProblem"/> says why not): in the list.</summary>
    Done,
    /// <summary>Stopped with <see cref="MinutesMeeting.Error"/>; it can be tried again while its recording is kept.</summary>
    Failed
}

/// <summary>A stretch of speech with where it is in the meeting, in seconds.</summary>
public sealed record MinutesLine(double Start, double End, string Text);

/// <summary>An action item, and whether it was put on the task list.</summary>
public sealed record MinutesAction(string Text, bool AddedToTasks = false);

/// <summary>
/// One meeting, recording, on its way or done: its transcript, its summary and its action items. Kept as a file of its own
/// in Notcho's folder on this computer, never synced or backed up (what was said in a meeting stays here). The recording
/// itself is deleted once it's transcribed, unless Settings says to keep it.
/// </summary>
public sealed class MinutesMeeting
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    /// <summary>The calendar's meeting it was recorded in, else the day and time it started; the AI's title once written, for a meeting the calendar didn't name.</summary>
    public string Name { get; set; } = "";

    /// <summary>The name came from the calendar, so the AI's title doesn't replace it.</summary>
    public bool NamedByCalendar { get; set; }

    public DateTimeOffset Started { get; set; }

    public DateTimeOffset? Finished { get; set; }

    public MinutesState State { get; set; }

    /// <summary>Why it stopped, for <see cref="MinutesState.Failed"/>.</summary>
    public string? Error { get; set; }

    /// <summary>Notcho quit while it was recording: what was recorded up to then is all there is.</summary>
    public bool Interrupted { get; set; }

    /// <summary>The recording's path while it's kept; null once deleted.</summary>
    public string? Recording { get; set; }

    /// <summary>How long it is, in seconds.</summary>
    public double Duration { get; set; }

    /// <summary>The language heard ("en"), once transcribed.</summary>
    public string? Language { get; set; }

    public List<MinutesLine> Lines { get; set; } = [];

    /// <summary>A few short paragraphs: what was discussed and decided.</summary>
    public string? Summary { get; set; }

    public List<MinutesAction> Actions { get; set; } = [];

    /// <summary>The AI service that wrote the summary.</summary>
    public string? WrittenBy { get; set; }

    /// <summary>Transcribed, but why nothing was written from it (no service set up, the service's error).</summary>
    public string? WriteProblem { get; set; }

    /// <summary>Nothing was written only for want of an AI service: it's written as soon as one is ready.</summary>
    public bool WriteWhenReady { get; set; }

    /// <summary>How far the step under way has got, 0 to 1; null when it doesn't say. Never kept.</summary>
    [JsonIgnore]
    public double? Progress { get; set; }

    [JsonIgnore]
    public bool IsWorking => this.State is MinutesState.Transcribing or MinutesState.Writing;

    [JsonIgnore]
    public bool HasWriting => this.Summary != null || this.Actions.Count > 0;
}

[JsonSerializable(typeof(MinutesMeeting))]
[JsonSourceGenerationOptions(WriteIndented = false, UseStringEnumConverter = true)]
sealed partial class MinutesJson : JsonSerializerContext;
