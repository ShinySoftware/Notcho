using Notcho.Services;
using Notcho.Views;

namespace Notcho.Chips;

/// <summary>System: CPU, GPU, memory, disks and network, on its tab, the closed notch and the plate; and the speed test.</summary>
public sealed class StatsChip : NotchoChip
{
    public override string Id => "stats";

    public override void Configure(ChipBuilder chip)
    {
        chip.Services.AddStatsChipServices();
        chip.Services.AddStronglyTypedLocalizations();
        chip.Settings<StatsSettings>();
        chip.Tab<StatsTab>(t =>
        {
            t.Id = "Stats";
            t.Symbol = "cpu";
            t.Name = sp => sp.GetRequiredService<StatsChipLocalized>().Stats;
            t.Keywords = sp => sp.GetRequiredService<StatsChipLocalized>().StatsKeywords;
            t.Group = TabGroup.System;
            t.GroupOrder = 0;
            t.StripByDefault = 4;
            // A reading's part opens Processes when System is turned off.
            t.Cousin = "Processes";
        });
        chip.Notch<StatsNotch>();
        chip.Services.AddSingleton<ReadingHistory>();
        chip.Item<CpuReading>();
        chip.Item<GpuReading>();
        chip.Item<MemoryReading>();
        chip.Item<NetworkInReading>();
        chip.Item<NetworkOutReading>();
        chip.Item<DiskReadReading>();
        chip.Item<DiskWriteReading>();
        chip.DeckActions<StatsDeckActions>();
    }
}

/// <summary>The tab samples every second while it shows.</summary>
sealed class StatsNotch : NotchBehaviour
{
    public override void Attach(INotch notch) { }

    public override bool NeedsSeconds(INotch notch) => notch.IsShowing("Stats");
}

/// <summary>The readings' last minute, for the plate's sparklines: a sample a second while the plate shows, apart from the tab's own CPU history.</summary>
sealed class ReadingHistory(SystemStatsService stats, TimeProvider time)
{
    const int Keep = 60;
    readonly Dictionary<string, Queue<double>> values = new();
    DateTimeOffset last = DateTimeOffset.MinValue;

    public IReadOnlyList<double> Of(string id) => this.values.TryGetValue(id, out var queue) ? queue.ToList() : [];

    /// <summary>Samples once a second however many tiles ask, and keeps each reading's last minute.</summary>
    public void Tick(IEnumerable<ReadingItem> all)
    {
        var now = time.GetUtcNow();
        if (now - this.last < TimeSpan.FromMilliseconds(500))
            return;
        this.last = now;
        var sample = stats.Sample();
        var readings = all.Select(r => (r.Id, Value: r.Read(sample))).Where(r => r.Value != null);
        foreach (var (id, value) in readings)
        {
            if (!this.values.TryGetValue(id, out var queue))
                this.values[id] = queue = new Queue<double>();
            queue.Enqueue(value!.Value);
            while (queue.Count > Keep)
                queue.Dequeue();
        }
    }
}

/// <summary>A system reading: on the closed notch by its tag or symbol, on the plate with a sparkline of its last minute.</summary>
abstract class ReadingItem(SystemStatsService stats, ReadingHistory history, StatsChipLocalized l) : NotchItem
{
    protected StatsChipLocalized L => l;

    public override string Tab => "Stats";
    public override int? PlateSettingsOrder => this.PeekSettingsOrder;

    /// <summary>A percentage (CPU, GPU, memory) rather than a rate.</summary>
    protected abstract bool IsPercent { get; }

    /// <summary>Its value in a sample; null where the computer can't say (no GPU reading).</summary>
    public abstract double? Read(SystemStats s);

    string Value(SystemStats? s)
    {
        if (s == null || this.Read(s) is not { } v)
            return "—";
        return this.IsPercent ? $"{Math.Clamp(v, 0, 100):0}%" : SystemStatsService.Compact(v);
    }

    /// <summary>
    /// Its tag ("CPU", in a pill) or icon, then the value. The value is as wide as the widest it can be, so ticking in
    /// place (which doesn't rebuild the wing) never outgrows the room it was given.
    /// </summary>
    public override PeekPart? Peek(PeekKit kit)
    {
        // Carries on from the Stats tab or the last peek when that was a moment ago; else "—" for a second.
        stats.Begin();
        View lead = this.Tag is { } tag ? PeekKit.Tag(tag, this.Color) : PeekKit.Icon(this.Symbol, this.Color);
        var widest = this.Tag != null ? "888%" : SystemStatsService.CompactWidest;
        var row = PeekKit.Row(lead, this.Value(stats.Current), Ui.Text, out var width, out var value, widest);
        kit.Tick(() => value.Text = this.Value(stats.Sample()));
        return new PeekPart(row, width);
    }

    /// <summary>With its last minute drawn after it, from medium.</summary>
    public override PeekPart? Widget(PeekKit kit, WidgetSize size)
    {
        const double SparkWidth = 40;
        if (size != WidgetSize.Medium || this.Peek(kit) is not { } reading)
            return base.Widget(kit, size);
        var spark = new SparklineDrawable { Line = this.Color, Ceiling = this.IsPercent ? 100 : null, Values = history.Of(this.Id) };
        var graph = Drawing.View(spark, SparkWidth, 16);
        kit.Tick(() =>
        {
            history.Tick(this.Siblings());
            spark.Values = history.Of(this.Id);
            graph.Invalidate();
        });
        return PeekKit.Beside(reading, new PeekPart(graph, SparkWidth));
    }

    public override View? Plate(PlateKit kit)
    {
        stats.Begin();
        string Text() => stats.Current is { } s && this.Read(s) is { } v
            ? this.IsPercent ? $"{Math.Clamp(v, 0, 100):0}%" : SystemStatsService.Compact(v)
            : "—";

        View lead = this.Tag != null
            ? Ui.Label(this.Tag, kit.M.Sub, bold: true, color: this.Color)
            : Ui.Symbol(this.Symbol, kit.M.Symbol * 0.75, this.Color);
        lead.VerticalOptions = LayoutOptions.Center;
        var value = kit.Main(Text(), width: kit.Widest(this.IsPercent ? "888%" : SystemStatsService.CompactWidest, kit.M.Title));

        var spark = new SparklineDrawable { Line = this.Color, Ceiling = this.IsPercent ? 100 : null, Values = history.Of(this.Id) };
        var graph = Drawing.View(spark, kit.M.Spark, kit.M.Tile * 0.5);
        kit.Tick(() =>
        {
            history.Tick(this.Siblings());
            value.Text = Text();
            spark.Values = history.Of(this.Id);
            graph.Invalidate();
        });
        var body = new HorizontalStackLayout { Spacing = kit.M.Spacing * 0.75, VerticalOptions = LayoutOptions.Center, Children = { lead, value, graph } };
        return kit.Tile(this, body);
    }

    /// <summary>Every reading, for the history's one sample a second.</summary>
    protected abstract IEnumerable<ReadingItem> Siblings();
}

sealed class CpuReading(SystemStatsService stats, ReadingHistory history, StatsChipLocalized l, IServiceProvider services) : ReadingItem(stats, history, l)
{
    public override string Id => "Cpu";
    public override string Name => this.L.ItemCpu;
    public override string Symbol => "cpu";
    public override Color Color => Ui.Teal;
    public override string? Tag => "CPU";
    public override int? PeekSettingsOrder => 3;
    public override int PeekOrder => 90;
    protected override bool IsPercent => true;
    public override double? Read(SystemStats s) => s.CpuPercent;
    protected override IEnumerable<ReadingItem> Siblings() => Readings.All(services);
}

sealed class GpuReading(SystemStatsService stats, ReadingHistory history, StatsChipLocalized l, IServiceProvider services) : ReadingItem(stats, history, l)
{
    public override string Id => "Gpu";
    public override string Name => this.L.ItemGpu;
    public override string Symbol => "cpu";
    public override Color Color => Ui.Purple;
    public override string? Tag => "GPU";
    public override int? PeekSettingsOrder => 4;
    public override int PeekOrder => 91;
    protected override bool IsPercent => true;
    public override double? Read(SystemStats s) => s.GpuPercent;
    protected override IEnumerable<ReadingItem> Siblings() => Readings.All(services);
}

sealed class MemoryReading(SystemStatsService stats, ReadingHistory history, StatsChipLocalized l, IServiceProvider services) : ReadingItem(stats, history, l)
{
    public override string Id => "Memory";
    public override string Name => this.L.ItemMemory;
    public override string Symbol => "memorychip";
    public override Color Color => Ui.Green;
    public override string? Tag => "MEM";
    public override int? PeekSettingsOrder => 5;
    public override int PeekOrder => 92;
    protected override bool IsPercent => true;
    public override double? Read(SystemStats s) => s.MemoryPercent;
    protected override IEnumerable<ReadingItem> Siblings() => Readings.All(services);
}

sealed class NetworkInReading(SystemStatsService stats, ReadingHistory history, StatsChipLocalized l, IServiceProvider services) : ReadingItem(stats, history, l)
{
    public override string Id => "NetworkIn";
    public override string Name => this.L.ItemNetworkIn;
    public override string Symbol => "arrow.down.circle.fill";
    public override Color Color => Ui.Blue;
    public override int? PeekSettingsOrder => 6;
    public override int PeekOrder => 93;
    protected override bool IsPercent => false;
    public override double? Read(SystemStats s) => s.NetInPerSec;
    protected override IEnumerable<ReadingItem> Siblings() => Readings.All(services);
}

sealed class NetworkOutReading(SystemStatsService stats, ReadingHistory history, StatsChipLocalized l, IServiceProvider services) : ReadingItem(stats, history, l)
{
    public override string Id => "NetworkOut";
    public override string Name => this.L.ItemNetworkOut;
    public override string Symbol => "arrow.up.circle.fill";
    public override Color Color => Ui.Pink;
    public override int? PeekSettingsOrder => 7;
    public override int PeekOrder => 94;
    protected override bool IsPercent => false;
    public override double? Read(SystemStats s) => s.NetOutPerSec;
    protected override IEnumerable<ReadingItem> Siblings() => Readings.All(services);
}

sealed class DiskReadReading(SystemStatsService stats, ReadingHistory history, StatsChipLocalized l, IServiceProvider services) : ReadingItem(stats, history, l)
{
    public override string Id => "DiskRead";
    public override string Name => this.L.ItemDiskRead;
    public override string Symbol => "arrow.down.doc.fill";
    public override Color Color => Ui.Orange;
    public override int? PeekSettingsOrder => 8;
    public override int PeekOrder => 95;
    protected override bool IsPercent => false;
    public override double? Read(SystemStats s) => s.DiskReadPerSec;
    protected override IEnumerable<ReadingItem> Siblings() => Readings.All(services);
}

sealed class DiskWriteReading(SystemStatsService stats, ReadingHistory history, StatsChipLocalized l, IServiceProvider services) : ReadingItem(stats, history, l)
{
    public override string Id => "DiskWrite";
    public override string Name => this.L.ItemDiskWrite;
    public override string Symbol => "arrow.up.doc.fill";
    public override Color Color => Ui.Yellow;
    public override int? PeekSettingsOrder => 9;
    public override int PeekOrder => 96;
    protected override bool IsPercent => false;
    public override double? Read(SystemStats s) => s.DiskWritePerSec;
    protected override IEnumerable<ReadingItem> Siblings() => Readings.All(services);
}

static class Readings
{
    public static IEnumerable<ReadingItem> All(IServiceProvider services) =>
    [
        services.GetRequiredService<CpuReading>(), services.GetRequiredService<GpuReading>(), services.GetRequiredService<MemoryReading>(),
        services.GetRequiredService<NetworkInReading>(), services.GetRequiredService<NetworkOutReading>(),
        services.GetRequiredService<DiskReadReading>(), services.GetRequiredService<DiskWriteReading>()
    ];
}
