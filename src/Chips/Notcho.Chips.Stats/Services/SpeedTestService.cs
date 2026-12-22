using Shiny;

namespace Notcho.Services;

/// <summary>
/// The System tab's speed test: runs <see cref="SpeedTester"/> when the user presses its button, and never
/// otherwise, and remembers the last result in Settings. It keeps running if the tab is closed part way,
/// and can be stopped at any time.
/// </summary>
[Singleton]
public sealed class SpeedTestService
{
    readonly StatsSettings settings;
    readonly TimeProvider time;
    readonly SpeedTestServiceLocalized l;
    readonly HttpClient http = SpeedTester.CreateClient();
    CancellationTokenSource? running;

    public SpeedTestService(StatsSettings settings, TimeProvider time, Notcho.Services.SpeedTestServiceLocalized l)
    {
        this.settings = settings;
        this.l = l;
        this.time = time;
    }

    /// <summary>A test is under way.</summary>
    public bool IsRunning => this.running != null;

    /// <summary>Where the test under way has got to; null when none is running.</summary>
    public SpeedTestProgress? Progress { get; private set; }

    /// <summary>The last test that finished, from Settings, so it survives a restart.</summary>
    public SpeedTestResult? Last => SpeedTestResult.Parse(this.settings.SpeedTestLast);

    /// <summary>The tests kept, oldest first, the last among them: at most <see cref="SpeedTestLog.Keep"/>.</summary>
    public IReadOnlyList<SpeedTestResult> History => SpeedTestLog.Read(this.settings.SpeedTestHistory, this.Last);

    /// <summary>Why the last test didn't finish, when it failed or was stopped; cleared when the next starts.</summary>
    public string? Problem { get; private set; }

    /// <summary>A test started, moved on, finished or stopped. Raised on the thread that started it.</summary>
    public event EventHandler? Changed;

    /// <summary>Starts a test, or stops the one running.</summary>
    public void Toggle()
    {
        if (this.running is { } test)
            test.Cancel();
        else
            _ = this.RunAsync();
    }

    async Task RunAsync()
    {
        using var test = new CancellationTokenSource();
        this.running = test;
        this.Problem = null;
        this.Progress = new SpeedTestProgress(SpeedTestPhase.Latency, 0);
        this.Changed?.Invoke(this, EventArgs.Empty);

        // Progress<T> brings each report back to the thread that started the test.
        var progress = new Progress<SpeedTestProgress>(p =>
        {
            if (this.running != test)
                return;
            this.Progress = p;
            this.Changed?.Invoke(this, EventArgs.Empty);
        });

        try
        {
            var result = await new SpeedTester(this.http, this.time).RunAsync(progress, test.Token).ConfigureAwait(true);
            this.settings.SpeedTestHistory = SpeedTestLog.Add(this.settings.SpeedTestHistory, this.Last, result);
            this.settings.SpeedTestLast = result.Serialize();
        }
        catch (OperationCanceledException)
        {
            this.Problem = this.l.Stopped;
        }
        catch (HttpRequestException ex)
        {
            this.Problem = ex.StatusCode is { } status ? this.l.ServerSaidNoFormat((int)status) : this.l.ServerUnreachable;
        }
        catch (IOException)
        {
            this.Problem = this.l.ConnectionDropped;
        }
        catch (Exception ex)
        {
            // Nothing awaits this task: anything else is said on the tab rather than lost.
            this.Problem = ex.Message;
        }
        finally
        {
            this.running = null;
            this.Progress = null;
            this.Changed?.Invoke(this, EventArgs.Empty);
        }
    }
}
