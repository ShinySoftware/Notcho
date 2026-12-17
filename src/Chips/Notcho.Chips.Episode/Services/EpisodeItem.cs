using System.Text.Json.Serialization;

namespace Notcho.Services;

/// <summary>Where an episode is on its way from a file or a link to a transcript and what's written from it.</summary>
public enum EpisodeState
{
    /// <summary>In the queue, its turn not come yet.</summary>
    Waiting,
    /// <summary>A link being looked at (a playlist opened out) or downloaded.</summary>
    Fetching,
    /// <summary>Its sound being taken out for Whisper (ffmpeg, to 16 kHz WAV).</summary>
    Preparing,
    /// <summary>Whisper working through it.</summary>
    Transcribing,
    /// <summary>The AI service writing its titles, descriptions and chapters.</summary>
    Writing,
    /// <summary>Transcribed (and written, unless <see cref="EpisodeItem.WriteProblem"/> says why not): in the list.</summary>
    Done,
    /// <summary>Stopped with <see cref="EpisodeItem.Error"/>; it can be tried again.</summary>
    Failed
}

/// <summary>A stretch of speech with where it is in the episode, as Whisper heard it: a subtitle, and a line of the transcript.</summary>
public sealed record EpisodeLine(double Start, double End, string Text);

/// <summary>A chapter: where it starts, in seconds, and its title.</summary>
public sealed record EpisodeChapter(double Start, string Title);

/// <summary>
/// One episode, queued or done: what it came from, its transcript and what was written from it. Kept as a file of its own
/// in Notcho's folder on this computer (never synced: transcripts are big, and so are what they came from).
/// </summary>
public sealed class EpisodeItem
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    /// <summary>A file's path, or the link it came from.</summary>
    public string Source { get; set; } = "";

    /// <summary>What it's called: the file's name, or the video's title once it's known.</summary>
    public string Name { get; set; } = "";

    public DateTimeOffset Added { get; set; }

    public DateTimeOffset? Finished { get; set; }

    public EpisodeState State { get; set; }

    /// <summary>A link already looked at by yt-dlp (one video, not a playlist to open out): only downloaded now.</summary>
    public bool Resolved { get; set; }

    /// <summary>Why it stopped, for <see cref="EpisodeState.Failed"/>.</summary>
    public string? Error { get; set; }

    /// <summary>How long it is, in seconds, once it's transcribed.</summary>
    public double Duration { get; set; }

    /// <summary>The language Whisper heard ("en"), once it's transcribed.</summary>
    public string? Language { get; set; }

    public List<EpisodeLine> Lines { get; set; } = [];

    public List<string> Titles { get; set; } = [];

    /// <summary>The description, about 150 words, for YouTube's description box.</summary>
    public string? Description { get; set; }

    /// <summary>A short one, about 50 words, for a post or a podcast feed.</summary>
    public string? ShortDescription { get; set; }

    public List<EpisodeChapter> Chapters { get; set; } = [];

    public List<string> Tags { get; set; } = [];

    /// <summary>The AI service that wrote them.</summary>
    public string? WrittenBy { get; set; }

    /// <summary>Transcribed, but why nothing was written from it (no service set up, the service's error): it can be written again.</summary>
    public string? WriteProblem { get; set; }

    /// <summary>How far the step under way has got, 0 to 1; null when it doesn't say. Never kept.</summary>
    [JsonIgnore]
    public double? Progress { get; set; }

    [JsonIgnore]
    public bool IsLink => EpisodeText.IsLink(this.Source);

    [JsonIgnore]
    public bool IsWorking => this.State is EpisodeState.Fetching or EpisodeState.Preparing or EpisodeState.Transcribing or EpisodeState.Writing;

    [JsonIgnore]
    public bool HasWriting => this.Titles.Count > 0 || this.Description != null || this.Chapters.Count > 0;
}

[JsonSerializable(typeof(EpisodeItem))]
[JsonSourceGenerationOptions(WriteIndented = false, UseStringEnumConverter = true)]
sealed partial class EpisodeJson : JsonSerializerContext;
