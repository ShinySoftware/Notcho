using Shiny;
using YoutubeExplode;
using YoutubeExplode.Channels;
using YoutubeExplode.Common;
using YoutubeExplode.Exceptions;
using YoutubeExplode.Playlists;
using YoutubeExplode.Videos;
using YoutubeExplode.Videos.Streams;

namespace Notcho.Services;

/// <summary>What a link is to, for the queue: a YouTube video, a playlist or a channel, or anything else (downloaded as it is).</summary>
public enum EpisodeLinkKind
{
    Other,
    Video,
    Playlist,
    Channel
}

/// <summary>A video a playlist's or a channel's link stands for.</summary>
public sealed record EpisodeLink(string Url, string? Title);

/// <summary>
/// YouTube links, in the app through YoutubeExplode (nothing for anyone to install): a playlist or a channel opened out
/// into its videos, and a video's sound downloaded alone, so a long video isn't downloaded whole. YouTube changes how
/// its pages work now and then, and a video can be refused (age, region, members only, a bot check); either way it's an
/// <see cref="EpisodeYouTubeException"/> saying why, and the tab suggests the original recording.
/// </summary>
[Singleton]
public sealed class EpisodeYouTube
{
    static readonly string[] Hosts = ["youtube.com", "youtu.be", "youtube-nocookie.com"];

    readonly YoutubeClient youtube = new();

    /// <summary>What a link is to: a video (a video in a playlist is the one video), a playlist, a channel, or anything else.</summary>
    public static EpisodeLinkKind Kind(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || !Hosts.Any(h => uri.Host.Equals(h, StringComparison.OrdinalIgnoreCase) || uri.Host.EndsWith("." + h, StringComparison.OrdinalIgnoreCase)))
            return EpisodeLinkKind.Other;
        if (VideoId.TryParse(url) != null)
            return EpisodeLinkKind.Video;
        if (PlaylistId.TryParse(url) != null)
            return EpisodeLinkKind.Playlist;
        if (ChannelId.TryParse(url) != null || ChannelHandle.TryParse(url) != null || ChannelSlug.TryParse(url) != null || UserName.TryParse(url) != null)
            return EpisodeLinkKind.Channel;
        return EpisodeLinkKind.Other;
    }

    /// <summary>
    /// A YouTube video's link as one form (<c>https://www.youtube.com/watch?v=…</c>), whether it came as a short link, a
    /// Short or from a playlist, so the same video is never queued twice; any other link as it is.
    /// </summary>
    public static string Canonical(string url)
        => Kind(url) == EpisodeLinkKind.Video && VideoId.TryParse(url) is { } id ? $"https://www.youtube.com/watch?v={id}" : url;

    /// <summary>The videos a playlist's or a channel's link stands for (a channel's uploads, newest first), with their titles.</summary>
    public async Task<IReadOnlyList<EpisodeLink>> VideosAsync(string url, CancellationToken ct)
    {
        try
        {
            var videos = PlaylistId.TryParse(url) is { } playlist
                ? this.youtube.Playlists.GetVideosAsync(playlist, ct)
                : this.youtube.Channels.GetUploadsAsync(await this.ChannelAsync(url, ct).ConfigureAwait(false), ct);
            var links = new List<EpisodeLink>();
            await foreach (var video in videos.ConfigureAwait(false))
                links.Add(new EpisodeLink(Canonical(video.Url), video.Title));
            return links;
        }
        catch (Exception ex) when (ex is YoutubeExplodeException or HttpRequestException)
        {
            throw new EpisodeYouTubeException(ex);
        }
    }

    async Task<ChannelId> ChannelAsync(string url, CancellationToken ct)
    {
        if (ChannelId.TryParse(url) is { } id)
            return id;
        if (ChannelHandle.TryParse(url) is { } handle)
            return (await this.youtube.Channels.GetByHandleAsync(handle, ct).ConfigureAwait(false)).Id;
        if (ChannelSlug.TryParse(url) is { } slug)
            return (await this.youtube.Channels.GetBySlugAsync(slug, ct).ConfigureAwait(false)).Id;
        if (UserName.TryParse(url) is { } user)
            return (await this.youtube.Channels.GetByUserAsync(user, ct).ConfigureAwait(false)).Id;
        throw new EpisodeNotARecordingException();
    }

    /// <summary>
    /// Downloads a video's sound into <paramref name="folder"/> as <paramref name="id"/>: the file's path and the video's
    /// title. The AAC stream (MP4) where there is one, which every computer's own decoders read, else the best there is.
    /// </summary>
    public async Task<(string Path, string? Title)> DownloadAsync(string url, string folder, string id, IProgress<double> progress, CancellationToken ct)
    {
        try
        {
            var videoId = VideoId.Parse(url);
            var video = await this.youtube.Videos.GetAsync(videoId, ct).ConfigureAwait(false);
            var manifest = await this.youtube.Videos.Streams.GetManifestAsync(videoId, ct).ConfigureAwait(false);
            var streams = manifest.GetAudioOnlyStreams().ToList();
            var stream = streams.Where(s => s.Container == Container.Mp4).TryGetWithHighestBitrate()
                         ?? streams.TryGetWithHighestBitrate()
                         ?? throw new EpisodeYouTubeException("no sound to download");
            var path = Path.Combine(folder, $"{id}.{stream.Container.Name}");
            await this.youtube.Videos.Streams.DownloadAsync(stream, path, progress, ct).ConfigureAwait(false);
            return (path, video.Title);
        }
        catch (Exception ex) when (ex is YoutubeExplodeException or HttpRequestException)
        {
            throw new EpisodeYouTubeException(ex);
        }
    }
}

/// <summary>YouTube wouldn't give a video or a list of them: why, in a line.</summary>
public sealed class EpisodeYouTubeException : Exception
{
    public EpisodeYouTubeException(string reason) : base(reason)
    {
    }

    public EpisodeYouTubeException(Exception inner) : base(FirstLine(inner.Message), inner)
    {
    }

    static string FirstLine(string message)
        => message.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault()?.TrimEnd('.') ?? message;
}
