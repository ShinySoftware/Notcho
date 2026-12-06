using System.Buffers;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;

namespace Notcho.Services;

public enum SpeedTestPhase { Latency, Download, Upload }

/// <summary>Where a running speed test has got to.</summary>
/// <param name="Fraction">How far through the whole test, 0..1.</param>
/// <param name="Mbps">The speed of the transfer under way, in megabits a second, once there is one.</param>
/// <param name="LatencyMs">The latency measured so far, once there is one.</param>
public sealed record SpeedTestProgress(SpeedTestPhase Phase, double Fraction, double? Mbps = null, double? LatencyMs = null, double? DownloadMbps = null);

/// <summary>A finished speed test. Speeds are in megabits a second, as speed tests and internet plans count them.</summary>
/// <param name="JitterMs">How much the latency varied from one reading to the next, on average.</param>
public sealed record SpeedTestResult(double DownloadMbps, double UploadMbps, double LatencyMs, double JitterMs, DateTimeOffset When)
{
    const string Version = "1";

    /// <summary>The result as one line for <see cref="AppSettings.SpeedTestLast"/>, the same in every culture.</summary>
    public string Serialize()
        => String.Join('|',
            Version,
            this.DownloadMbps.ToString("R", CultureInfo.InvariantCulture),
            this.UploadMbps.ToString("R", CultureInfo.InvariantCulture),
            this.LatencyMs.ToString("R", CultureInfo.InvariantCulture),
            this.JitterMs.ToString("R", CultureInfo.InvariantCulture),
            this.When.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture));

    /// <summary>A result written by <see cref="Serialize"/>, or null for anything else.</summary>
    public static SpeedTestResult? Parse(string? text)
    {
        var parts = text?.Split('|') ?? [];
        if (parts.Length != 6 || parts[0] != Version)
            return null;

        static double? Number(string s) => Double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) && Double.IsFinite(n) && n >= 0 ? n : null;

        if (Number(parts[1]) is not { } down || Number(parts[2]) is not { } up || Number(parts[3]) is not { } latency || Number(parts[4]) is not { } jitter)
            return null;
        if (!Int64.TryParse(parts[5], NumberStyles.Integer, CultureInfo.InvariantCulture, out var seconds))
            return null;

        return new SpeedTestResult(down, up, latency, jitter, DateTimeOffset.FromUnixTimeSeconds(seconds));
    }
}

/// <summary>How much to move in one go: a size, fetched or sent on this many connections at once.</summary>
public readonly record struct TransferStep(long Bytes, int Streams);

/// <summary>A step done: the bytes moved across all its connections, and how long they took together.</summary>
public readonly record struct TransferBatch(long Bytes, double Seconds)
{
    public double Mbps => SpeedTestMath.Mbps(this.Bytes, this.Seconds);
}

/// <summary>
/// The arithmetic of the speed test, apart from the network so it can be tested: how big the next transfer
/// should be, and what the transfers add up to.
/// </summary>
public static class SpeedTestMath
{
    static readonly SpeedTesterLocalized L = new(Strings.For<SpeedTester>());

    /// <summary>
    /// The sizes a test steps up through. It starts small, so a slow link answers in a second rather than
    /// taking minutes, and moves up as soon as a size is over too quickly to measure. Cloudflare refuses
    /// a single download of 100 MB.
    /// </summary>
    public static readonly long[] Sizes = [100_000, 1_000_000, 10_000_000, 25_000_000];

    /// <summary>
    /// Connections at once at the largest size. One connection can't fill a fast link (each starts slowly
    /// and is limited by its own window), so a link that moves the largest size in well under
    /// <see cref="TargetSeconds"/> gets more of them.
    /// </summary>
    public const int MaxStreams = 4;

    /// <summary>How long each step should take, about. Long enough to measure, short enough to step up quickly.</summary>
    public const double TargetSeconds = 1.0;

    /// <summary>Steps shorter than this are mostly connection start-up, and don't count towards the result.</summary>
    public const double MinCountedSeconds = 0.25;

    public static TransferStep FirstStep => new(Sizes[0], 1);

    /// <summary>
    /// The step after <paramref name="last"/>: the largest size the link moved at its last speed would take
    /// about <see cref="TargetSeconds"/> to move, on more connections at the top size when one isn't enough.
    /// A step that moved nothing starts again from the smallest.
    /// </summary>
    public static TransferStep NextStep(TransferBatch last)
    {
        if (last.Bytes <= 0 || last.Seconds <= 0)
            return FirstStep;

        var wanted = last.Bytes / last.Seconds * TargetSeconds;
        var size = Sizes.Where(s => s <= wanted).DefaultIfEmpty(Sizes[0]).Max();
        var streams = size == Sizes[^1] ? (int)Math.Clamp(Math.Floor(wanted / size), 1, MaxStreams) : 1;
        return new TransferStep(size, streams);
    }

    /// <summary>Bytes over seconds, in megabits a second.</summary>
    public static double Mbps(long bytes, double seconds) => seconds <= 0 ? 0 : bytes * 8 / seconds / 1_000_000;

    /// <summary>
    /// The speed of a direction from its steps: the 90th percentile of the steps long enough to count, so
    /// the slow start of each connection and a moment's stall elsewhere on the network don't drag it down,
    /// and one lucky step doesn't set it either. When none is long enough (the time ran out first), all
    /// the bytes over all the time.
    /// </summary>
    public static double Summarize(IReadOnlyCollection<TransferBatch> batches)
    {
        var counted = batches.Where(b => b.Bytes > 0 && b.Seconds >= MinCountedSeconds).Select(b => b.Mbps).ToList();
        if (counted.Count > 0)
            return Percentile(counted, 0.9);

        var seconds = batches.Sum(b => b.Seconds);
        return Mbps(batches.Sum(b => b.Bytes), seconds);
    }

    /// <summary>The value <paramref name="p"/> of the way up the sorted values, between neighbours where it falls between them.</summary>
    public static double Percentile(IEnumerable<double> values, double p)
    {
        var sorted = values.Order().ToList();
        if (sorted.Count == 0)
            return 0;

        var rank = Math.Clamp(p, 0, 1) * (sorted.Count - 1);
        var below = (int)Math.Floor(rank);
        var above = Math.Min(below + 1, sorted.Count - 1);
        return sorted[below] + (sorted[above] - sorted[below]) * (rank - below);
    }

    public static double Median(IEnumerable<double> values) => Percentile(values, 0.5);

    /// <summary>The average change from one latency reading to the next, the way speed tests report jitter.</summary>
    public static double Jitter(IReadOnlyList<double> samples)
        => samples.Count < 2 ? 0 : samples.Zip(samples.Skip(1), (a, b) => Math.Abs(b - a)).Average();

    /// <summary>
    /// The time the server says it spent on a request, from its Server-Timing header
    /// ("cfSpeedEdge;dur=3, cfSpeedWorker;dur=17"): the longest of its durations, since the spans nest.
    /// That time is the server's, not the network's, so it comes off a latency reading. 0 when it doesn't say.
    /// </summary>
    public static double ServerMilliseconds(string? serverTiming)
    {
        if (String.IsNullOrEmpty(serverTiming))
            return 0;

        return serverTiming
            .Split(',')
            .SelectMany(metric => metric.Split(';'))
            .Select(p => p.Trim())
            .Where(p => p.StartsWith("dur=", StringComparison.OrdinalIgnoreCase))
            .Select(p => Double.TryParse(p[4..], NumberStyles.Float, CultureInfo.InvariantCulture, out var ms) ? ms : 0)
            .DefaultIfEmpty(0)
            .Max();
    }

    /// <summary>
    /// The ends a speed gauge's dial can have, in megabits a second. A dial to 1000 would leave a 20 Mbps link
    /// barely off the peg, so the dial is fitted to the speed it shows from these.
    /// </summary>
    public static readonly double[] GaugeScales = [10, 25, 50, 100, 250, 500, 1000, 2500, 5000, 10000];

    /// <summary>The dial's end before there's a speed to fit it to.</summary>
    public const double DefaultGaugeMaximum = 100;

    /// <summary>
    /// The end of a speed gauge's dial for <paramref name="mbps"/>: the smallest of <see cref="GaugeScales"/>
    /// that leaves a tenth of the dial above it, so the needle has room to swing past the reading and back.
    /// A speed beyond the largest pegs it.
    /// </summary>
    public static double GaugeMaximum(double mbps)
        => GaugeScales.Where(scale => mbps <= scale * 0.9).DefaultIfEmpty(GaugeScales[^1]).Min();

    /// <summary>"just now", "1 minute ago", "2 hours ago", "3 days ago": how long ago a test was taken.</summary>
    public static string Ago(TimeSpan ago)
    {
        static string Count(int n, string one, Func<object, string> many) => n == 1 ? one : many(n);

        return ago switch
        {
            { TotalMinutes: < 1 } => L.JustNow,
            { TotalHours: < 1 } => Count((int)ago.TotalMinutes, L.MinuteAgo, L.MinutesAgoFormat),
            { TotalDays: < 1 } => Count((int)ago.TotalHours, L.HourAgo, L.HoursAgoFormat),
            { TotalDays: < 30 } => Count((int)ago.TotalDays, L.DayAgo, L.DaysAgoFormat),
            _ => Count((int)(ago.TotalDays / 30), L.MonthAgo, L.MonthsAgoFormat)
        };
    }

    /// <summary>"4.2 Mbps", "245 Mbps", "1.24 Gbps".</summary>
    public static string Format(double mbps)
        => mbps >= 1000 ? L.GbpsFormat($"{mbps / 1000:0.00}")
            : mbps >= 9.95 ? L.MbpsFormat($"{mbps:0}")
            : L.MbpsFormat($"{mbps:0.0}");
}

/// <summary>
/// Measures the connection against Cloudflare's speed test (speed.cloudflare.com, the one its own test page
/// uses; free and keyless). Latency is the time to an empty response on a connection already open, less the
/// time the server says it took, over a dozen tries: their median is the latency, and how much they vary
/// the jitter. Download and upload each step up through <see cref="SpeedTestMath.Sizes"/>, aiming for steps of
/// about a second, until <see cref="PhaseTime"/> is up or <see cref="DownloadCap"/>/<see cref="UploadCap"/>
/// have moved.
/// </summary>
/// <remarks>
/// Nothing about the user is sent: no cookies are kept, there's no identifier in the requests, and the
/// location Cloudflare reports back in its headers is never read. The uploaded bytes are random.
/// </remarks>
public sealed class SpeedTester
{
    public static readonly Uri DefaultServer = new("https://speed.cloudflare.com/");

    /// <summary>Latency readings taken, after one more that opens the connection.</summary>
    public const int LatencySamples = 12;

    /// <summary>How long download and upload each get. A transfer still going when it's up counts what it moved.</summary>
    public static readonly TimeSpan PhaseTime = TimeSpan.FromSeconds(8);

    /// <summary>The most a test downloads, so a fast link on a metered plan isn't charged for a gigabyte.</summary>
    public const long DownloadCap = 250_000_000;

    /// <summary>The most a test uploads.</summary>
    public const long UploadCap = 100_000_000;

    const int ChunkSize = 64 * 1024;

    // Share of the progress bar each part takes: latency is quick, the transfers take the time.
    const double LatencyShare = 0.1;
    const double TransferShare = 0.45;

    static readonly TimeSpan ReportEvery = TimeSpan.FromMilliseconds(100);

    /// <summary>Random, so nothing along the way can compress it. Sent over and over.</summary>
    static readonly byte[] UploadChunk = RandomNumberGenerator.GetBytes(ChunkSize);

    readonly HttpClient http;
    readonly TimeProvider time;
    readonly Uri server;

    public SpeedTester(HttpClient http, TimeProvider? time = null, Uri? server = null)
    {
        this.http = http;
        this.time = time ?? TimeProvider.System;
        this.server = server ?? DefaultServer;
    }

    /// <summary>
    /// A client set up for the test: no cookies, nothing decompressed, and no time limit of its own (each
    /// direction has <see cref="PhaseTime"/>, and the caller's token stops it all).
    /// </summary>
    public static HttpClient CreateClient()
        => new(new HttpClientHandler { UseCookies = false, AutomaticDecompression = DecompressionMethods.None })
        {
            Timeout = Timeout.InfiniteTimeSpan
        };

    /// <summary>Runs the whole test. Cancelling <paramref name="cancel"/> stops it at once and throws.</summary>
    public async Task<SpeedTestResult> RunAsync(IProgress<SpeedTestProgress>? progress, CancellationToken cancel)
    {
        var samples = await this.MeasureLatencyAsync(progress, cancel).ConfigureAwait(false);
        var latency = SpeedTestMath.Median(samples);
        var jitter = SpeedTestMath.Jitter(samples);

        var down = await this.MeasureAsync(SpeedTestPhase.Download, latency, null, progress, cancel).ConfigureAwait(false);
        var up = await this.MeasureAsync(SpeedTestPhase.Upload, latency, down, progress, cancel).ConfigureAwait(false);

        progress?.Report(new SpeedTestProgress(SpeedTestPhase.Upload, 1, up, latency, down));
        return new SpeedTestResult(down, up, latency, jitter, this.time.GetUtcNow());
    }

    Uri Down(long bytes) => new(this.server, $"__down?bytes={bytes.ToString(CultureInfo.InvariantCulture)}");

    Uri Up => new(this.server, "__up");

    async Task<List<double>> MeasureLatencyAsync(IProgress<SpeedTestProgress>? progress, CancellationToken cancel)
    {
        progress?.Report(new SpeedTestProgress(SpeedTestPhase.Latency, 0));

        // The first request opens the connection (DNS, TCP, TLS), which isn't latency.
        await this.PingAsync(cancel).ConfigureAwait(false);

        var samples = new List<double>();
        for (var i = 0; i < LatencySamples; i++)
        {
            samples.Add(await this.PingAsync(cancel).ConfigureAwait(false));
            progress?.Report(new SpeedTestProgress(SpeedTestPhase.Latency, LatencyShare * (i + 1) / LatencySamples, null, SpeedTestMath.Median(samples)));
        }
        return samples;
    }

    async Task<double> PingAsync(CancellationToken cancel)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, this.Down(0));
        var start = this.time.GetTimestamp();
        using var response = await this.http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancel).ConfigureAwait(false);
        var elapsed = this.time.GetElapsedTime(start).TotalMilliseconds;
        response.EnsureSuccessStatusCode();

        var serverTime = SpeedTestMath.ServerMilliseconds(ServerTiming(response.Headers));
        // A server that says it took longer than the whole round trip is wrong about something; keep the trip.
        return serverTime < elapsed ? elapsed - serverTime : elapsed;
    }

    static string? ServerTiming(HttpResponseHeaders headers)
        => headers.TryGetValues("Server-Timing", out var values) ? String.Join(", ", values) : null;

    async Task<double> MeasureAsync(SpeedTestPhase phase, double latencyMs, double? downloadMbps, IProgress<SpeedTestProgress>? progress, CancellationToken cancel)
    {
        var cap = phase == SpeedTestPhase.Download ? DownloadCap : UploadCap;
        var shareStart = phase == SpeedTestPhase.Download ? LatencyShare : LatencyShare + TransferShare;
        var batches = new List<TransferBatch>();
        var phaseStart = this.time.GetTimestamp();
        long moved = 0;

        using var timeUp = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        timeUp.CancelAfter(PhaseTime);

        var meter = new Meter(this.time, (fraction, mbps) => new SpeedTestProgress(phase, shareStart + TransferShare * fraction, mbps, latencyMs, downloadMbps), progress, phaseStart, cap);
        progress?.Report(new SpeedTestProgress(phase, shareStart, null, latencyMs, downloadMbps));
        var step = SpeedTestMath.FirstStep;
        while (!timeUp.IsCancellationRequested && moved < cap)
        {
            meter.StartBatch(moved);
            var batch = await this.RunBatchAsync(phase, step, latencyMs, meter, timeUp.Token, cancel).ConfigureAwait(false);
            cancel.ThrowIfCancellationRequested();

            batches.Add(batch);
            moved += batch.Bytes;
            step = SpeedTestMath.NextStep(batch);
        }

        cancel.ThrowIfCancellationRequested();
        return SpeedTestMath.Summarize(batches);
    }

    async Task<TransferBatch> RunBatchAsync(SpeedTestPhase phase, TransferStep step, double latencyMs, Meter meter, CancellationToken timeUp, CancellationToken cancel)
    {
        var transfers = await Task.WhenAll(Enumerable.Range(0, step.Streams).Select(_ => phase == SpeedTestPhase.Download
            ? this.DownloadAsync(step.Bytes, meter, timeUp, cancel)
            : this.UploadAsync(step.Bytes, latencyMs, meter, timeUp, cancel))).ConfigureAwait(false);

        var finished = transfers.Where(t => t.Bytes > 0).ToList();
        if (finished.Count == 0)
            return new TransferBatch(0, 0);

        // Together: from the first one starting to the last one finishing.
        var seconds = (finished.Max(t => t.End) - finished.Min(t => t.Start)).TotalSeconds;
        return new TransferBatch(finished.Sum(t => t.Bytes), seconds);
    }

    /// <summary>One transfer: bytes moved, and when it started and stopped moving them, on the test's clock.</summary>
    readonly record struct Transfer(long Bytes, TimeSpan Start, TimeSpan End);

    /// <summary>
    /// Fetches <paramref name="bytes"/>, timed from the response's first byte to its last, so the request's
    /// own round trip isn't counted as transfer time. Time running out part way counts what arrived.
    /// </summary>
    async Task<Transfer> DownloadAsync(long bytes, Meter meter, CancellationToken timeUp, CancellationToken cancel)
    {
        var buffer = ArrayPool<byte>.Shared.Rent(ChunkSize);
        long received = 0;
        var start = meter.Now;
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, this.Down(bytes));
            using var response = await this.http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeUp).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            await using var body = await response.Content.ReadAsStreamAsync(timeUp).ConfigureAwait(false);

            start = meter.Now;
            var read = await body.ReadAsync(buffer.AsMemory(0, ChunkSize), timeUp).ConfigureAwait(false);
            while (read > 0)
            {
                received += read;
                meter.Add(read);
                read = await body.ReadAsync(buffer.AsMemory(0, ChunkSize), timeUp).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
        {
            // Time's up for this direction: what arrived still counts.
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
        return new Transfer(received, start, meter.Now);
    }

    /// <summary>
    /// Sends <paramref name="bytes"/> of random data, timed from the start of the request to its response,
    /// less one round trip for the response to come back. Time running out part way counts what was sent.
    /// </summary>
    async Task<Transfer> UploadAsync(long bytes, double latencyMs, Meter meter, CancellationToken timeUp, CancellationToken cancel)
    {
        var content = new RandomContent(bytes, meter);
        var start = meter.Now;
        var end = start;
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, this.Up) { Content = content };
            using var response = await this.http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeUp).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            end = meter.Now - TimeSpan.FromMilliseconds(latencyMs);
            // Never less than the time the bytes were actually being written.
            if (end < content.LastWrite)
                end = content.LastWrite;
        }
        catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
        {
            end = meter.Now;
        }
        finally
        {
            content.Dispose();
        }
        return new Transfer(content.Sent, start, end);
    }

    /// <summary>A request body of <c>length</c> random bytes, written in chunks and counted as they go.</summary>
    sealed class RandomContent : HttpContent
    {
        readonly long length;
        readonly Meter meter;
        long sent;

        public RandomContent(long length, Meter meter)
        {
            this.length = length;
            this.meter = meter;
            this.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        }

        public long Sent => Interlocked.Read(ref this.sent);

        public TimeSpan LastWrite { get; private set; }

        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context)
            => this.SerializeToStreamAsync(stream, context, CancellationToken.None);

        protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context, CancellationToken cancellationToken)
        {
            var left = this.length;
            while (left > 0)
            {
                var size = (int)Math.Min(left, UploadChunk.Length);
                await stream.WriteAsync(UploadChunk.AsMemory(0, size), cancellationToken).ConfigureAwait(false);
                left -= size;
                Interlocked.Add(ref this.sent, size);
                this.LastWrite = this.meter.Now;
                this.meter.Add(size);
            }
        }

        protected override bool TryComputeLength(out long length)
        {
            length = this.length;
            return true;
        }
    }

    /// <summary>
    /// Counts bytes as they move, from every connection at once, and reports progress and the speed of the
    /// step under way, ten times a second at most.
    /// </summary>
    sealed class Meter
    {
        readonly TimeProvider time;
        readonly Func<double, double, SpeedTestProgress> describe;
        readonly IProgress<SpeedTestProgress>? progress;
        readonly long phaseStart;
        readonly long cap;
        readonly Lock gate = new();
        long movedBefore;
        long batchBytes;
        long batchStart;
        long lastReport;

        /// <param name="describe">Makes the report from how far through the direction it is (0..1) and the step's speed.</param>
        public Meter(TimeProvider time, Func<double, double, SpeedTestProgress> describe, IProgress<SpeedTestProgress>? progress, long phaseStart, long cap)
        {
            this.time = time;
            this.describe = describe;
            this.progress = progress;
            this.phaseStart = phaseStart;
            this.batchStart = phaseStart;
            this.cap = cap;
        }

        /// <summary>Time since the direction started, on the test's clock.</summary>
        public TimeSpan Now => this.time.GetElapsedTime(this.phaseStart);

        public void StartBatch(long movedBefore)
        {
            lock (this.gate)
            {
                this.movedBefore = movedBefore;
                this.batchBytes = 0;
                this.batchStart = this.time.GetTimestamp();
            }
        }

        public void Add(int bytes)
        {
            SpeedTestProgress? report = null;
            lock (this.gate)
            {
                this.batchBytes += bytes;
                var now = this.time.GetTimestamp();
                if (this.time.GetElapsedTime(this.lastReport, now) >= ReportEvery)
                {
                    this.lastReport = now;
                    var seconds = this.time.GetElapsedTime(this.batchStart, now).TotalSeconds;
                    var byTime = this.time.GetElapsedTime(this.phaseStart, now) / PhaseTime;
                    var byBytes = (double)(this.movedBefore + this.batchBytes) / this.cap;
                    var fraction = Math.Clamp(Math.Max(byTime, byBytes), 0, 1);
                    report = this.describe(fraction, SpeedTestMath.Mbps(this.batchBytes, seconds));
                }
            }
            if (report != null)
                this.progress?.Report(report);
        }
    }
}
