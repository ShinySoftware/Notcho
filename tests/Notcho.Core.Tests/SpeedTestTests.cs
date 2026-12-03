using System.Globalization;
using System.Net;
using Notcho.Services;

namespace Notcho.Core.Tests;

public class SpeedTestTests
{
    [Fact]
    public void Mbps_IsMegabitsASecond()
    {
        Assert.Equal(8, SpeedTestMath.Mbps(1_000_000, 1));
        Assert.Equal(100, SpeedTestMath.Mbps(25_000_000, 2));
        Assert.Equal(0, SpeedTestMath.Mbps(1_000_000, 0));
    }

    [Fact]
    public void GaugeMaximum_FitsTheDialWithRoomAbove()
    {
        Assert.Equal(10, SpeedTestMath.GaugeMaximum(0));
        Assert.Equal(10, SpeedTestMath.GaugeMaximum(9));
        // 9.5 is within a tenth of 10: the next scale up.
        Assert.Equal(25, SpeedTestMath.GaugeMaximum(9.5));
        Assert.Equal(100, SpeedTestMath.GaugeMaximum(85));
        Assert.Equal(1000, SpeedTestMath.GaugeMaximum(460));
        Assert.Equal(1000, SpeedTestMath.GaugeMaximum(900));
        Assert.Equal(2500, SpeedTestMath.GaugeMaximum(940));
        // Faster than any dial: pegged on the largest.
        Assert.Equal(10000, SpeedTestMath.GaugeMaximum(50_000));
    }

    [Fact]
    public void Ago_SaysHowLongInWords()
    {
        Assert.Equal("just now", SpeedTestMath.Ago(TimeSpan.FromSeconds(40)));
        Assert.Equal("1 minute ago", SpeedTestMath.Ago(TimeSpan.FromSeconds(90)));
        Assert.Equal("12 minutes ago", SpeedTestMath.Ago(TimeSpan.FromMinutes(12.7)));
        Assert.Equal("1 hour ago", SpeedTestMath.Ago(TimeSpan.FromMinutes(61)));
        Assert.Equal("2 hours ago", SpeedTestMath.Ago(TimeSpan.FromHours(2.5)));
        Assert.Equal("3 days ago", SpeedTestMath.Ago(TimeSpan.FromDays(3)));
        Assert.Equal("2 months ago", SpeedTestMath.Ago(TimeSpan.FromDays(65)));
    }

    [Fact]
    public void NextStep_StartsSmallAndStaysSmallOnASlowLink()
    {
        Assert.Equal(new TransferStep(100_000, 1), SpeedTestMath.FirstStep);

        // 1 Mbps: 100 kB takes 0.8 s, so it stays at 100 kB.
        Assert.Equal(new TransferStep(100_000, 1), SpeedTestMath.NextStep(new TransferBatch(100_000, 0.8)));
    }

    [Fact]
    public void NextStep_StepsUpToWhatTakesAboutASecond()
    {
        // 100 kB in 50 ms is 2 MB/s: 1 MB is the largest size under a second.
        Assert.Equal(new TransferStep(1_000_000, 1), SpeedTestMath.NextStep(new TransferBatch(100_000, 0.05)));

        // 1 MB in 80 ms is 12.5 MB/s: 10 MB.
        Assert.Equal(new TransferStep(10_000_000, 1), SpeedTestMath.NextStep(new TransferBatch(1_000_000, 0.08)));
    }

    [Fact]
    public void NextStep_AddsConnectionsAtTheTopSizeOnAFastLink()
    {
        // 25 MB in 0.4 s is 62.5 MB/s (500 Mbps): two at once.
        Assert.Equal(new TransferStep(25_000_000, 2), SpeedTestMath.NextStep(new TransferBatch(25_000_000, 0.4)));

        // 2 Gbps and up: never more than four.
        Assert.Equal(new TransferStep(25_000_000, SpeedTestMath.MaxStreams), SpeedTestMath.NextStep(new TransferBatch(100_000_000, 0.2)));
    }

    [Fact]
    public void NextStep_StartsAgainAfterAStepThatMovedNothing()
        => Assert.Equal(SpeedTestMath.FirstStep, SpeedTestMath.NextStep(new TransferBatch(0, 0)));

    [Fact]
    public void Summarize_TakesThe90thPercentileOfStepsLongEnoughToCount()
    {
        var batches = new[]
        {
            new TransferBatch(100_000, 0.02),    // 40 Mbps, too short to count
            new TransferBatch(1_000_000, 0.1),   // 80 Mbps, too short to count
            new TransferBatch(10_000_000, 0.8),  // 100 Mbps
            new TransferBatch(10_000_000, 1.0),  // 80 Mbps
            new TransferBatch(10_000_000, 0.4),  // 200 Mbps
            new TransferBatch(10_000_000, 0.5)   // 160 Mbps
        };

        // Sorted 80, 100, 160, 200: the 90th percentile is 70% of the way from 160 to 200.
        Assert.Equal(188, SpeedTestMath.Summarize(batches), 6);
    }

    [Fact]
    public void Summarize_FallsBackToEverythingWhenNoStepIsLongEnough()
    {
        var batches = new[] { new TransferBatch(100_000, 0.1), new TransferBatch(100_000, 0.1) };
        Assert.Equal(8, SpeedTestMath.Summarize(batches), 6);
        Assert.Equal(0, SpeedTestMath.Summarize([]));
    }

    [Fact]
    public void MedianAndJitter()
    {
        double[] samples = [20, 22, 19, 25, 21];
        Assert.Equal(21, SpeedTestMath.Median(samples));
        // |22-20| + |19-22| + |25-19| + |21-25| = 15, over 4.
        Assert.Equal(3.75, SpeedTestMath.Jitter(samples));
        Assert.Equal(0, SpeedTestMath.Jitter([20]));
    }

    [Fact]
    public void ServerMilliseconds_ReadsTheLongestDuration()
    {
        Assert.Equal(17, SpeedTestMath.ServerMilliseconds("cfSpeedEdge;dur=3, cfSpeedWorker;dur=17, cfL4;desc=\"?proto=TCP&rtt=21335\""));
        Assert.Equal(0, SpeedTestMath.ServerMilliseconds("cfL4;desc=\"?proto=TCP\""));
        Assert.Equal(0, SpeedTestMath.ServerMilliseconds(null));
    }

    [Fact]
    public void Format_PicksUnitsAndPrecision()
    {
        var culture = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        try
        {
            Assert.Equal("4.2 Mbps", SpeedTestMath.Format(4.21));
            Assert.Equal("245 Mbps", SpeedTestMath.Format(245.4));
            Assert.Equal("1.24 Gbps", SpeedTestMath.Format(1240));
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
        }
    }

    [Fact]
    public void Result_RoundTripsThroughSettings()
    {
        var result = new SpeedTestResult(312.5, 21.25, 18.4, 2.1, DateTimeOffset.FromUnixTimeSeconds(1_796_308_466));
        Assert.Equal(result, SpeedTestResult.Parse(result.Serialize()));

        Assert.Null(SpeedTestResult.Parse(null));
        Assert.Null(SpeedTestResult.Parse(""));
        Assert.Null(SpeedTestResult.Parse("2|1|2|3|4|5"));
        Assert.Null(SpeedTestResult.Parse("1|fast|2|3|4|5"));
        Assert.Null(SpeedTestResult.Parse("1|-1|2|3|4|5"));
    }

    /// <summary>The whole test against a fake server: every request answered, nothing on the network.</summary>
    [Fact]
    public async Task Run_MeasuresAgainstTheServer()
    {
        var server = new FakeServer();
        using var http = new HttpClient(server);
        var reports = new List<SpeedTestProgress>();
        var tester = new SpeedTester(http, server: new Uri("https://speed.example/"));

        var result = await tester.RunAsync(new SyncProgress(reports.Add), TestContext.Current.CancellationToken);

        Assert.True(result.DownloadMbps > 0);
        Assert.True(result.UploadMbps > 0);
        Assert.True(result.LatencyMs >= 0);
        Assert.Equal(SpeedTester.LatencySamples + 1, server.Pings);
        Assert.True(server.Downloads > 0);
        Assert.True(server.Uploads > 0);
        Assert.Contains(reports, r => r.Phase == SpeedTestPhase.Download);
        Assert.Contains(reports, r => r.Phase == SpeedTestPhase.Upload && r.DownloadMbps != null);
        Assert.Equal(1, reports[^1].Fraction);
        Assert.All(reports.Zip(reports.Skip(1)), pair => Assert.True(pair.Second.Fraction >= pair.First.Fraction - 1e-9));
    }

    [Fact]
    public async Task Run_StopsWhenCancelled()
    {
        var server = new FakeServer();
        using var http = new HttpClient(server);
        using var cancel = new CancellationTokenSource();
        var tester = new SpeedTester(http, server: new Uri("https://speed.example/"));

        var run = tester.RunAsync(new SyncProgress(p =>
        {
            if (p.Phase == SpeedTestPhase.Download)
                cancel.Cancel();
        }), cancel.Token);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);
    }

    /// <summary>
    /// Runs the real test against speed.cloudflare.com, so it's skipped unless asked for: set
    /// NOTCHO_LIVE_SPEEDTEST=1. The numbers go to the test output.
    /// </summary>
    [Fact]
    public async Task Run_AgainstCloudflare()
    {
        Assert.SkipUnless(Environment.GetEnvironmentVariable("NOTCHO_LIVE_SPEEDTEST") == "1", "Set NOTCHO_LIVE_SPEEDTEST=1 to run the live speed test.");

        using var http = SpeedTester.CreateClient();
        var started = DateTime.UtcNow;
        var result = await new SpeedTester(http).RunAsync(null, TestContext.Current.CancellationToken);
        var took = DateTime.UtcNow - started;

        TestContext.Current.SendDiagnosticMessage(
            $"Download {result.DownloadMbps:0.0} Mbps, upload {result.UploadMbps:0.0} Mbps, latency {result.LatencyMs:0.0} ms, jitter {result.JitterMs:0.0} ms, in {took.TotalSeconds:0.0} s");
        Console.WriteLine($"LIVE: down {result.DownloadMbps:0.0} Mbps, up {result.UploadMbps:0.0} Mbps, latency {result.LatencyMs:0.0} ms, jitter {result.JitterMs:0.0} ms, took {took.TotalSeconds:0.0} s");

        Assert.True(result.DownloadMbps > 0);
        Assert.True(result.UploadMbps > 0);
        Assert.True(result.LatencyMs > 0);
        Assert.True(took < TimeSpan.FromSeconds(30));
    }

    /// <summary>Reports straight away, on the thread that reports, unlike Progress&lt;T&gt;.</summary>
    sealed class SyncProgress(Action<SpeedTestProgress> report) : IProgress<SpeedTestProgress>
    {
        readonly Lock gate = new();

        public void Report(SpeedTestProgress value)
        {
            lock (this.gate)
                report(value);
        }
    }

    /// <summary>
    /// Answers like Cloudflare's endpoints: __down with the bytes asked for, slowly enough to be measured
    /// (about 400 Mbps), and __up by reading the whole body.
    /// </summary>
    sealed class FakeServer : HttpMessageHandler
    {
        int pings, downloads, uploads;

        public int Pings => this.pings;
        public int Downloads => this.downloads;
        public int Uploads => this.uploads;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;
            if (path == "/__up")
            {
                Interlocked.Increment(ref this.uploads);
                using var sink = new ThrottledStream(Stream.Null, 0);
                await request.Content!.CopyToAsync(sink, cancellationToken);
                await Task.Delay(5, cancellationToken);
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([]) };
            }

            var bytes = Int64.Parse(request.RequestUri.Query.Split('=')[1], CultureInfo.InvariantCulture);
            if (bytes == 0)
                Interlocked.Increment(ref this.pings);
            else
                Interlocked.Increment(ref this.downloads);

            await Task.Delay(2, cancellationToken);
            var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new ThrottledStream(Stream.Null, bytes)) };
            response.Headers.TryAddWithoutValidation("Server-Timing", "cfSpeedEdge;dur=0, cfSpeedWorker;dur=1");
            return response;
        }
    }

    /// <summary>Reads <c>length</c> zero bytes, or swallows writes, at about 50 MB a second.</summary>
    sealed class ThrottledStream(Stream inner, long length) : Stream
    {
        const int BytesPerMs = 50_000;
        long position;

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => length;
        public override long Position { get => this.position; set => throw new NotSupportedException(); }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            var count = (int)Math.Min(buffer.Length, length - this.position);
            if (count <= 0)
                return 0;
            await Task.Delay(Math.Max(1, count / BytesPerMs), cancellationToken);
            buffer.Span[..count].Clear();
            this.position += count;
            return count;
        }

        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            await Task.Delay(Math.Max(1, buffer.Length / BytesPerMs), cancellationToken);
            await inner.WriteAsync(buffer, cancellationToken);
        }

        public override int Read(byte[] buffer, int offset, int count) => this.ReadAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();
        public override void Write(byte[] buffer, int offset, int count) => this.WriteAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
    }
}
