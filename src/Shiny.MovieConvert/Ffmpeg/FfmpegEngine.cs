using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Shiny.MovieConvert.Internals;

namespace Shiny.MovieConvert.Ffmpeg;

/// <summary>
/// Shells out to ffmpeg / ffprobe. Handles every container; used on desktop and as a fallback wherever ffmpeg is installed.
/// </summary>
sealed class FfmpegEngine(FfmpegOptions options) : IMovieEngine
{
    readonly Lazy<string?> ffmpeg = new(() => FfmpegLocator.Find("ffmpeg", options.FfmpegPath));

    string? Ffprobe => FfmpegLocator.Find("ffprobe", options.FfprobePath, this.ffmpeg.Value);

    public string Name => "ffmpeg";

    public bool IsAvailable => this.ffmpeg.Value != null;

    public bool CanRead(VideoContainer container) => this.IsAvailable;
    public bool CanConvert(VideoContainer input, VideoContainer output, MovieConvertOptions o) => this.IsAvailable;
    public bool CanWriteMetadata(VideoContainer container) => this.IsAvailable;


    public async Task<MovieInfo> GetInfoAsync(string path, CancellationToken cancellationToken)
    {
        using var json = await this.ProbeAsync(path, cancellationToken).ConfigureAwait(false);
        return ParseInfo(json.RootElement, path);
    }


    public async Task<MovieMetadata> GetMetadataAsync(string path, CancellationToken cancellationToken)
    {
        using var json = await this.ProbeAsync(path, cancellationToken).ConfigureAwait(false);
        return ParseMetadata(json.RootElement);
    }


    public async Task ConvertAsync(
        string inputPath,
        string outputPath,
        VideoContainer output,
        MovieInfo source,
        MovieConvertOptions o,
        MovieMetadata? metadata,
        IProgress<double>? progress,
        CancellationToken cancellationToken
    )
    {
        var args = FfmpegArguments.Convert(inputPath, outputPath, output, source, o, metadata, options);

        var total = source.Duration;
        if (o.Start != null)
            total -= o.Start.Value;
        if (o.Duration != null && o.Duration < total)
            total = o.Duration.Value;

        await this.RunAsync(this.ffmpeg.Value!, args, line =>
        {
            // -progress lines: out_time_us=1234567 ... progress=continue|end
            if (progress == null || total <= TimeSpan.Zero)
                return;

            if (line.StartsWith("out_time_us=") && long.TryParse(line.AsSpan(12), out var us) && us >= 0)
                progress.Report(Math.Clamp(us / 1_000_000.0 / total.TotalSeconds, 0, 1));
            else if (line == "progress=end")
                progress.Report(1);
        }, cancellationToken).ConfigureAwait(false);
    }


    public async Task WriteMetadataAsync(string inputPath, string outputPath, MovieMetadata metadata, CancellationToken cancellationToken)
    {
        var container = ContainerSniffer.Detect(inputPath) ?? VideoContainerExtensions.ParseFromPath(inputPath);
        var existing = await this.GetMetadataAsync(inputPath, cancellationToken).ConfigureAwait(false);
        var merged = existing.Merge(metadata);

        var temp = outputPath + ".shinytmp" + container.GetFileExtension();
        try
        {
            await this.RunAsync(this.ffmpeg.Value!, FfmpegArguments.WriteMetadata(inputPath, temp, container, merged), null, cancellationToken).ConfigureAwait(false);
            File.Move(temp, outputPath, true);
        }
        finally
        {
            if (File.Exists(temp))
                File.Delete(temp);
        }
    }


    async Task<JsonDocument> ProbeAsync(string path, CancellationToken cancellationToken)
    {
        var probe = this.Ffprobe ?? throw new MovieConvertException("ffprobe was not found - install ffmpeg or set FfmpegOptions.FfprobePath");
        var output = new StringBuilder();
        await this.RunAsync(probe, FfmpegArguments.Probe(path), line => output.AppendLine(line), cancellationToken).ConfigureAwait(false);
        return JsonDocument.Parse(output.ToString());
    }


    async Task RunAsync(string exe, List<string> args, Action<string>? onStdout, CancellationToken cancellationToken)
    {
        var psi = new ProcessStartInfo(exe)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        foreach (var arg in args)
            psi.ArgumentList.Add(arg);

        using var process = new Process { StartInfo = psi };
        var errors = new StringBuilder();
        process.OutputDataReceived += (_, e) =>
        {
            if (e.Data != null)
                onStdout?.Invoke(e.Data);
        };
        process.ErrorDataReceived += (_, e) =>
        {
            if (e.Data != null && errors.Length < 16_000)
                errors.AppendLine(e.Data);
        };

        if (!process.Start())
            throw new MovieConvertException($"Failed to start {exe}");

        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        try
        {
            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            try
            {
                process.Kill(true);
            }
            catch (InvalidOperationException)
            {
            }
            throw;
        }

        if (process.ExitCode != 0)
            throw new MovieConvertException($"{Path.GetFileName(exe)} failed (exit {process.ExitCode}): {errors.ToString().Trim()}");
    }


    // ---- ffprobe json ----------------------------------------------------------------------------

    internal static MovieInfo ParseInfo(JsonElement root, string path)
    {
        var format = root.TryGetProperty("format", out var f) ? f : default;
        var streams = root.TryGetProperty("streams", out var s) ? s.EnumerateArray().ToList() : [];
        var video = streams.FirstOrDefault(x => Str(x, "codec_type") == "video" && !IsAttachedPicture(x));
        var audio = streams.FirstOrDefault(x => Str(x, "codec_type") == "audio");

        var rotation = 0;
        if (video.ValueKind == JsonValueKind.Object)
        {
            // old ffprobe: "rotate" tag, clockwise. Newer: display matrix side data, counter-clockwise
            if (video.TryGetProperty("tags", out var vt) && Int(vt, "rotate") is { } rotate)
            {
                rotation = rotate;
            }
            else if (video.TryGetProperty("side_data_list", out var sd))
            {
                foreach (var item in sd.EnumerateArray())
                {
                    if (item.TryGetProperty("rotation", out var r) && r.TryGetDouble(out var deg))
                        rotation = -(int)Math.Round(deg);
                }
            }
            rotation = ((rotation % 360) + 360) % 360;
        }

        var w = video.ValueKind == JsonValueKind.Object ? Int(video, "width") ?? 0 : 0;
        var h = video.ValueKind == JsonValueKind.Object ? Int(video, "height") ?? 0 : 0;
        var swap = rotation is 90 or 270;

        var duration = Dbl(format, "duration") ?? (video.ValueKind == JsonValueKind.Object ? Dbl(video, "duration") : null) ?? 0;
        var container = ContainerSniffer.Detect(path);

        return new MovieInfo(
            container,
            TimeSpan.FromSeconds(duration),
            swap ? h : w,
            swap ? w : h,
            rotation,
            video.ValueKind == JsonValueKind.Object ? Rate(Str(video, "avg_frame_rate")) ?? Rate(Str(video, "r_frame_rate")) ?? 0 : 0,
            video.ValueKind == JsonValueKind.Object ? Str(video, "codec_name") : null,
            audio.ValueKind == JsonValueKind.Object ? Str(audio, "codec_name") : null,
            (long?)Dbl(format, "bit_rate"),
            audio.ValueKind == JsonValueKind.Object ? Int(audio, "channels") : null,
            audio.ValueKind == JsonValueKind.Object ? Int(audio, "sample_rate") : null,
            new FileInfo(path).Length
        );
    }


    internal static MovieMetadata ParseMetadata(JsonElement root)
    {
        var tags = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (root.TryGetProperty("format", out var format) && format.TryGetProperty("tags", out var t))
        {
            foreach (var p in t.EnumerateObject())
                tags[p.Name] = p.Value.ToString();
        }

        string? Get(params string[] keys)
        {
            foreach (var key in keys)
            {
                if (tags.TryGetValue(key, out var v) && !String.IsNullOrWhiteSpace(v))
                    return v.Trim();
            }
            return null;
        }

        var dateText = Get("com.apple.quicktime.creationdate", "creation_time", "date", "DATE_RECORDED");
        DateTimeOffset? date = dateText != null && DateTimeOffset.TryParse(dateText, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var d) ? d : null;
        var location = Mp4.Mp4Parser.ParseIso6709(Get("com.apple.quicktime.location.ISO6709", "location"));

        return new MovieMetadata
        {
            Title = Get("title", "com.apple.quicktime.title"),
            Artist = Get("artist", "com.apple.quicktime.artist"),
            Album = Get("album"),
            Comment = Get("comment", "com.apple.quicktime.comment"),
            Description = Get("description", "com.apple.quicktime.description"),
            Copyright = Get("copyright"),
            Genre = Get("genre"),
            Make = Get("com.apple.quicktime.make", "make"),
            Model = Get("com.apple.quicktime.model", "model"),
            Encoder = Get("com.apple.quicktime.software", "encoder", "encoding_tool"),
            CreationDate = date,
            Latitude = location?.Latitude,
            Longitude = location?.Longitude,
            Altitude = location?.Altitude,
            Tags = tags
        };
    }


    static bool IsAttachedPicture(JsonElement stream)
        => stream.TryGetProperty("disposition", out var d) && d.TryGetProperty("attached_pic", out var a) && a.ValueKind == JsonValueKind.Number && a.GetInt32() == 1;

    static string? Str(JsonElement e, string name)
        => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) ? v.ToString() : null;

    static int? Int(JsonElement e, string name)
        => Str(e, name) is { } s && int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var i) ? i : null;

    static double? Dbl(JsonElement e, string name)
        => Str(e, name) is { } s && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : null;

    static double? Rate(string? fraction)
    {
        if (fraction == null)
            return null;
        var parts = fraction.Split('/');
        if (parts.Length == 2 && double.TryParse(parts[0], CultureInfo.InvariantCulture, out var n) && double.TryParse(parts[1], CultureInfo.InvariantCulture, out var dd) && dd > 0 && n > 0)
            return Math.Round(n / dd, 3);
        return null;
    }
}
