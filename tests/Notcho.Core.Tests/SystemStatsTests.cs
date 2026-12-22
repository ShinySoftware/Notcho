using Notcho.Platform;
using Notcho.Services;

namespace Notcho.Core.Tests;

/// <summary>The readings a deck key asks for, with nothing else (the System tab, the closed notch) sampling them.</summary>
public class SystemStatsTests
{
    readonly Clock clock = new();
    readonly Counters counters = new();

    // The speed test plays no part in the readings.
    SystemStatsService Service() => new(this.clock, this.counters, null!);

    [Fact]
    public void The_first_ask_takes_the_baseline_and_a_later_one_gives_a_reading()
    {
        var stats = this.Service();
        Assert.Null(stats.SampleOrBegin());

        this.clock.Advance(TimeSpan.FromSeconds(1));
        this.counters.Cpu = (150, 300);

        Assert.Equal(25, stats.SampleOrBegin()!.CpuPercent);
    }

    [Fact]
    public void Asking_again_at_once_doesnt_read_the_counters_again()
    {
        var stats = this.Service();
        for (var i = 0; i < 5; i++)
            Assert.Null(stats.SampleOrBegin());

        Assert.Equal(1, this.counters.NetworkReads);
    }

    sealed class Counters : ISystemCounters
    {
        public (ulong Busy, ulong Total) Cpu { get; set; } = (100, 100);

        public int NetworkReads { get; private set; }

        public (ulong Busy, ulong Total) CpuTicks() => this.Cpu;

        public (ulong Used, ulong Total) Memory() => (1, 2);

        public double? GpuUtilisation() => null;

        public DateTimeOffset? BootTime() => null;

        public (ulong Read, ulong Written) DiskBytes() => (0, 0);

        public (ulong In, ulong Out) NetworkBytes()
        {
            this.NetworkReads++;
            return (0, 0);
        }

        public IReadOnlyList<VolumeReading> Volumes() => [];
    }

    /// <summary>A clock that stands still until told.</summary>
    sealed class Clock : TimeProvider
    {
        DateTimeOffset now = new(2026, 12, 12, 9, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => this.now;

        public void Advance(TimeSpan by) => this.now += by;
    }
}
