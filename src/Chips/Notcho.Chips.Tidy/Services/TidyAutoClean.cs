using Microsoft.Extensions.Logging;
using Notcho.Platform;
using Shiny;

namespace Notcho.Services;

/// <summary>
/// Runs Tidy's automatic cleans (<see cref="TidySettings.TidyJobs"/>): every <see cref="LookEvery"/>, if any job is due,
/// it looks whether the computer is idle (<see cref="TidyIdle"/>: the time since input, the processor's share since the
/// last look, the battery) and runs each due job in turn through <see cref="TidyService.CleanByItselfAsync"/>, noting
/// when it ran and what it freed. Nothing runs in the first <see cref="LookEvery"/> after launch.
/// </summary>
[Singleton]
public sealed class TidyAutoClean : IChipLifecycle, IDisposable
{
    /// <summary>How often it looks; the processor's share is measured over the same span.</summary>
    static readonly TimeSpan LookEvery = TimeSpan.FromMinutes(5);

    readonly TidySettings settings;
    readonly TidyService tidy;
    readonly IIdleTime? idle;
    readonly ISystemCounters? counters;
    readonly IBatteryReader? battery;
    readonly TimeProvider time;
    readonly ILogger logger;
    readonly SemaphoreSlim running = new(1, 1);
    ITimer? timer;
    /// <summary>The processor's counters at the last look, to measure its share since.</summary>
    (ulong Busy, ulong Total)? lastCpu;

    public TidyAutoClean(
        TidySettings settings,
        TidyService tidy,
        IEnumerable<IIdleTime> idle,
        IEnumerable<ISystemCounters> counters,
        IEnumerable<IBatteryReader> battery,
        TimeProvider time,
        ILogger<TidyAutoClean> logger)
    {
        this.settings = settings;
        this.tidy = tidy;
        this.idle = idle.FirstOrDefault();
        this.counters = counters.FirstOrDefault();
        this.battery = battery.FirstOrDefault();
        this.time = time;
        this.logger = logger;
    }

    /// <summary>Whether this computer can tell it's idle at all: by the time since input, or by the processor.</summary>
    public bool CanTellIdle => this.idle != null || this.counters != null;

    public Task StartAsync(CancellationToken ct)
    {
        this.lastCpu = this.ReadCpu();
        this.timer = this.time.CreateTimer(_ => _ = this.LookAsync(), null, LookEvery, LookEvery);
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken ct)
    {
        this.Dispose();
        return Task.CompletedTask;
    }

    public void Dispose()
    {
        this.timer?.Dispose();
        this.timer = null;
    }

    /// <summary>Runs one job now, idle or not: Settings' Run now.</summary>
    public Task RunNowAsync(string jobId) => this.RunAsync(this.settings.TidyJobs.Where(j => j.Id == jobId).ToList());

    /// <summary>The timer's tick: runs the due jobs if the computer is idle. Off the main thread.</summary>
    async Task LookAsync()
    {
        // Read every time, so the processor's share always covers the span since the last look.
        var cpu = this.CpuSinceLastLook();
        var due = this.settings.TidyJobs.Where(j => j.IsDue(this.time.GetUtcNow())).ToList();
        if (due.Count == 0)
            return;
        var sinceInput = this.idle?.SinceInput();
        var power = this.battery?.Read();
        if (!TidyIdle.IsIdle(sinceInput, cpu, power))
        {
            this.logger.LogDebug("Tidy: {Count} automatic cleans due, waiting for idle (input {Input}, processor {Cpu}%, on power {Power})", due.Count, sinceInput, cpu, power?.OnPower);
            return;
        }
        await this.RunAsync(due).ConfigureAwait(false);
    }

    async Task RunAsync(IReadOnlyList<TidyJob> jobs)
    {
        if (!await this.running.WaitAsync(0).ConfigureAwait(false))
            return;
        try
        {
            foreach (var job in jobs)
                await this.RunOneAsync(job).ConfigureAwait(false);
        }
        finally
        {
            this.running.Release();
        }
    }

    async Task RunOneAsync(TidyJob job)
    {
        var freed = await this.tidy.CleanByItselfAsync(job.Rows).ConfigureAwait(false);
        if (freed is not { } done)
            return;
        this.logger.LogInformation("Tidy: automatic clean {Job} freed {Bytes} bytes", job.Id, done.Bytes);
        var ran = this.time.GetUtcNow();
        // Read again: the list may have changed in Settings while it ran.
        this.settings.TidyJobs = this.settings.TidyJobs
            .Select(j => j.Id == job.Id ? j with { LastRun = ran, LastFreed = done.Bytes } : j)
            .ToList();
    }

    (ulong Busy, ulong Total)? ReadCpu()
    {
        try
        {
            return this.counters?.CpuTicks();
        }
        catch (Exception e)
        {
            this.logger.LogDebug(e, "Tidy: the processor's counters couldn't be read");
            return null;
        }
    }

    /// <summary>The processor's busy share since the last look, or null when it can't be read.</summary>
    double? CpuSinceLastLook()
    {
        var now = this.ReadCpu();
        var before = this.lastCpu;
        this.lastCpu = now;
        if (now is not { } after || before is not { } start || after.Total <= start.Total)
            return null;
        return 100d * (after.Busy - start.Busy) / (after.Total - start.Total);
    }
}
