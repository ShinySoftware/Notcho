using System.Diagnostics;
using Notcho.Platform;
using Shiny;

namespace Notcho.Services;

/// <summary>
/// Getting an episode's sound ready for Whisper: a link downloaded, then 16 kHz mono WAV made of it by the system's own
/// decoders (<see cref="IAudioExtractor"/>), so nothing has to be installed. ffmpeg, when someone already has it, is
/// only the fallback for a kind the system can't read (WebM or Matroska on a Mac), found where it's usually installed,
/// as the Converter finds it: an app opened from the Dock or the Start menu isn't given the terminal's PATH.
/// </summary>
[Singleton]
public sealed class EpisodeMedia(IEnumerable<IAudioExtractor> extractors)
{
    static readonly HttpClient http = new() { Timeout = Timeout.InfiniteTimeSpan };

    /// <summary>ffmpeg's path; null when it isn't installed.</summary>
    public string? Ffmpeg => Find("ffmpeg");

    /// <summary>The system's decoders, where this head has them.</summary>
    IAudioExtractor? Extractor => extractors.FirstOrDefault(e => e.IsAvailable);

    /// <summary>Something here can take the sound out of a recording: the system's decoders, or ffmpeg.</summary>
    public bool CanExtract => this.Extractor != null || this.Ffmpeg != null;

    /// <summary>
    /// Downloads a link's recording into <paramref name="folder"/> as <paramref name="id"/>: the file's path, and its
    /// name, for the episode's. A link to a web page rather than a recording (a video site's page) is refused.
    /// </summary>
    public static async Task<(string Path, string? Title)> DownloadAsync(string url, string folder, string id, IProgress<double> progress, CancellationToken ct)
    {
        var uri = new Uri(url);
        using var response = await http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        var type = response.Content.Headers.ContentType?.MediaType;
        if (type != null && (type.StartsWith("text/", StringComparison.OrdinalIgnoreCase) || type.Contains("html", StringComparison.OrdinalIgnoreCase)))
            throw new EpisodeNotARecordingException();

        // Named for what came back (a podcast host's link redirects to the file), else what the link says, else its type.
        var final = response.RequestMessage?.RequestUri ?? uri;
        var extension = new[] { Path.GetExtension(final.AbsolutePath), Path.GetExtension(uri.AbsolutePath), EpisodeText.ExtensionOf(type) }
            .FirstOrDefault(e => e is { Length: > 1 } && EpisodeText.IsMedia("x" + e));
        if (extension == null)
            throw new EpisodeNotARecordingException();

        var path = Path.Combine(folder, id + extension.ToLowerInvariant());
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
        var title = Path.GetFileNameWithoutExtension(Uri.UnescapeDataString(final.AbsolutePath));
        return (path, String.IsNullOrWhiteSpace(title) ? null : title);
    }

    /// <summary>
    /// The recording's sound as Whisper reads it: 16 kHz mono 16-bit WAV, by the system's decoders, or ffmpeg where they
    /// can't read it and it's installed. <see cref="EpisodeCantReadException"/> when nothing here can.
    /// </summary>
    public async Task ExtractAudioAsync(string input, string wav, IProgress<double> progress, CancellationToken ct)
    {
        if (this.Extractor is { } extractor)
        {
            try
            {
                await extractor.ExtractAsync(input, wav, progress, ct).ConfigureAwait(false);
                return;
            }
            catch (NotSupportedException) when (this.Ffmpeg != null)
            {
                // ffmpeg reads more kinds than the system does: it has a go below.
            }
            catch (NotSupportedException)
            {
                throw new EpisodeCantReadException(Path.GetExtension(input));
            }
        }

        var tool = this.Ffmpeg ?? throw new EpisodeCantReadException(Path.GetExtension(input));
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
        // ffmpeg's own libraries, where a package manager put them beside it.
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

    /// <summary>Where ffmpeg is usually installed, past the PATH: Homebrew's, MacPorts', Snap's, Scoop's and winget's.</summary>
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

    /// <summary>A tool's path: <c>FFMPEG_PATH</c>, the PATH, then the usual folders.</summary>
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
}

/// <summary>A link that isn't to a recording: a web page (a video site's), or something that isn't audio or video.</summary>
public sealed class EpisodeNotARecordingException() : Exception("The link isn't to a recording.");

/// <summary>Nothing on this computer reads this kind of file (the extension, dot and all).</summary>
public sealed class EpisodeCantReadException(string extension) : Exception($"Can't read {extension} files.")
{
    public string Extension { get; } = extension;
}
