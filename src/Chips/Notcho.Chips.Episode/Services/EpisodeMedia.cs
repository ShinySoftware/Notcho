using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using Shiny;

namespace Notcho.Services;

/// <summary>A video a link stands for: one for a video's page, one each for a playlist's or a channel's.</summary>
public sealed record EpisodeLink(string Url, string? Title);

/// <summary>
/// Getting an episode's sound ready for Whisper: a link downloaded (straight, or by yt-dlp for YouTube and the other
/// sites it knows), then ffmpeg making 16 kHz mono WAV of it. Both tools are the person's own, found where they're
/// usually installed, as the Converter finds ffmpeg: an app opened from the Dock or the Start menu isn't given the
/// terminal's PATH.
/// </summary>
[Singleton]
public sealed partial class EpisodeMedia
{
    static readonly HttpClient http = new() { Timeout = Timeout.InfiniteTimeSpan };

    /// <summary>ffmpeg's path; null when it isn't installed.</summary>
    public string? Ffmpeg => Find("ffmpeg");

    /// <summary>yt-dlp's path; null when it isn't installed.</summary>
    public string? YtDlp => Find("yt-dlp");

    /// <summary>
    /// The videos a link stands for, through yt-dlp without downloading anything: a playlist or a channel opens out into
    /// its videos (a video's page within a playlist stays the one video).
    /// </summary>
    public async Task<IReadOnlyList<EpisodeLink>> ResolveAsync(string url, CancellationToken ct)
    {
        var tool = this.YtDlp ?? throw new EpisodeToolMissingException("yt-dlp");
        var links = new List<EpisodeLink>();
        await Run(tool, ["--flat-playlist", "--no-playlist", "--no-warnings", "--print", "%(webpage_url,url)s\t%(title)s", url], line =>
        {
            var parts = line.Split('\t', 2);
            if (EpisodeText.IsLink(parts[0]))
                links.Add(new EpisodeLink(parts[0], parts.Length > 1 && parts[1] != "NA" ? parts[1] : null));
        }, ct).ConfigureAwait(false);
        return links;
    }

    /// <summary>
    /// Downloads a link's recording into <paramref name="folder"/> as <paramref name="id"/>, straight when it's a media
    /// file's link, else its sound alone through yt-dlp. The file's path and the title the site gave, when it gave one.
    /// </summary>
    public Task<(string Path, string? Title)> DownloadAsync(string url, string folder, string id, IProgress<double> progress, CancellationToken ct)
        => EpisodeText.IsDirectLink(url)
            ? DownloadDirectAsync(url, folder, id, progress, ct)
            : this.DownloadWithYtDlpAsync(url, folder, id, progress, ct);

    static async Task<(string Path, string? Title)> DownloadDirectAsync(string url, string folder, string id, IProgress<double> progress, CancellationToken ct)
    {
        var uri = new Uri(url);
        var path = Path.Combine(folder, id + Path.GetExtension(uri.AbsolutePath).ToLowerInvariant());
        using var response = await http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        var total = response.Content.Headers.ContentLength;
        await using (var source = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false))
        await using (var target = File.Create(path))
        {
            var buffer = new byte[81920];
            long copied = 0;
            int read;
            while ((read = await source.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
            {
                await target.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                copied += read;
                if (total is > 0)
                    progress.Report((double)copied / total.Value);
            }
        }
        var title = Path.GetFileNameWithoutExtension(Uri.UnescapeDataString(uri.AbsolutePath));
        return (path, String.IsNullOrWhiteSpace(title) ? null : title);
    }

    async Task<(string Path, string? Title)> DownloadWithYtDlpAsync(string url, string folder, string id, IProgress<double> progress, CancellationToken ct)
    {
        var tool = this.YtDlp ?? throw new EpisodeToolMissingException("yt-dlp");
        string? title = null;
        string? file = null;
        var arguments = new List<string>
        {
            "--no-playlist", "--no-warnings", "--newline", "--progress", "--no-simulate",
            // The sound alone where the site offers it apart (most do), so a long video isn't downloaded whole.
            "-f", "bestaudio/best",
            "-o", Path.Combine(folder, id + ".%(ext)s"),
            "--print", "before_dl:TITLE\t%(title)s",
            "--print", "after_move:FILE\t%(filepath)s"
        };
        // yt-dlp needs ffmpeg to join a site's separate streams; pointed at it, as it isn't on an app's PATH either.
        if (this.Ffmpeg is { } ffmpeg)
            arguments.AddRange(["--ffmpeg-location", ffmpeg]);
        arguments.Add(url);

        await Run(tool, arguments, line =>
        {
            if (line.StartsWith("TITLE\t", StringComparison.Ordinal))
                title = line[6..];
            else if (line.StartsWith("FILE\t", StringComparison.Ordinal))
                file = line[5..];
            else if (DownloadPercent().Match(line) is { Success: true } match && Double.TryParse(match.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var percent))
                progress.Report(percent / 100);
        }, ct).ConfigureAwait(false);

        // Older yt-dlp without after_move: the one file it wrote under the id.
        file ??= Directory.EnumerateFiles(folder, id + ".*").FirstOrDefault(f => EpisodeText.IsMedia(f));
        if (file == null || !File.Exists(file))
            throw new InvalidOperationException("yt-dlp didn't download a recording.");
        return (file, title);
    }

    /// <summary>The recording's sound as Whisper reads it: 16 kHz mono 16-bit WAV.</summary>
    public async Task ExtractAudioAsync(string input, string wav, CancellationToken ct)
    {
        var tool = this.Ffmpeg ?? throw new EpisodeToolMissingException("ffmpeg");
        await Run(tool, ["-nostdin", "-hide_banner", "-loglevel", "error", "-y", "-i", input, "-vn", "-ac", "1", "-ar", "16000", "-c:a", "pcm_s16le", wav], _ => { }, ct).ConfigureAwait(false);
        if (!File.Exists(wav))
            throw new InvalidOperationException("ffmpeg didn't make the audio.");
    }

    /// <summary>Runs a tool, each line it writes (out and error both) to <paramref name="line"/>; throws with its last error line when it fails.</summary>
    static async Task Run(string tool, IReadOnlyList<string> arguments, Action<string> line, CancellationToken ct)
    {
        var start = new ProcessStartInfo(tool)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        foreach (var argument in arguments)
            start.ArgumentList.Add(argument);
        // Tools that look for others (yt-dlp for ffmpeg, a Python yt-dlp for its interpreter) find them where Homebrew puts them.
        start.Environment["PATH"] = String.Join(Path.PathSeparator, new[] { Environment.GetEnvironmentVariable("PATH") ?? "" }.Concat(ExtraFolders()).Where(p => p.Length > 0));

        using var process = new Process { StartInfo = start };
        string? lastError = null;
        process.OutputDataReceived += (_, e) =>
        {
            if (e.Data != null)
                line(e.Data);
        };
        process.ErrorDataReceived += (_, e) =>
        {
            if (e.Data is not { Length: > 0 } text)
                return;
            line(text);
            if (text.Contains("ERROR", StringComparison.OrdinalIgnoreCase) || !text.StartsWith('['))
                lastError = text;
        };
        process.Start();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        try
        {
            await process.WaitForExitAsync(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException)
            {
            }
            throw;
        }
        if (process.ExitCode != 0)
            throw new InvalidOperationException(lastError?.Replace("ERROR:", "").Trim() ?? $"{Path.GetFileName(tool)} stopped ({process.ExitCode}).");
    }

    /// <summary>Where the tools are usually installed, past the PATH: Homebrew's, MacPorts', pipx's, Scoop's and winget's.</summary>
    static IEnumerable<string> ExtraFolders()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return
        [
            "/opt/homebrew/bin", "/usr/local/bin", "/usr/bin", "/opt/local/bin", "/snap/bin",
            Path.Combine(home, ".local", "bin"),
            Path.Combine(home, "scoop", "shims"),
            Path.Combine(local, "Microsoft", "WinGet", "Links")
        ];
    }

    /// <summary>A tool's path: <c>FFMPEG_PATH</c>/<c>YT_DLP_PATH</c>, the PATH, then the usual folders.</summary>
    static string? Find(string tool)
    {
        var configured = Environment.GetEnvironmentVariable(tool.Replace('-', '_').ToUpperInvariant() + "_PATH");
        if (!String.IsNullOrEmpty(configured) && File.Exists(configured))
            return configured;
        var exe = OperatingSystem.IsWindows() ? tool + ".exe" : tool;
        return (Environment.GetEnvironmentVariable("PATH") ?? "")
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Concat(ExtraFolders())
            .Where(folder => folder.IndexOfAny(Path.GetInvalidPathChars()) < 0)
            .Select(folder => Path.Combine(folder, exe))
            .FirstOrDefault(File.Exists);
    }

    [GeneratedRegex(@"^\[download\]\s+([\d.]+)%")]
    private static partial Regex DownloadPercent();
}

/// <summary>A tool Episode needs (ffmpeg, yt-dlp) isn't on this computer: the tab says how to get it.</summary>
public sealed class EpisodeToolMissingException(string tool) : Exception($"{tool} isn't installed.")
{
    public string Tool { get; } = tool;
}
