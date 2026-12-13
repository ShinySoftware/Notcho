using Notcho.Platform;
using Notcho.Services;
using Notcho.Services.Deck;
using static Notcho.Services.Deck.DeckKit;

namespace Notcho.Chips;

/// <summary>
/// The computer's readings on keys: how busy the CPU is, how full memory is, and the battery's charge, each drawn large.
/// A press opens the System tab. The counters are read only while such a key is on the deck and the deck is being read
/// (every second while it's on screen or Remote is on). Ids are saved in deck layouts: never renamed.
/// </summary>
sealed class StatsDeckActions : IDeckActionSource
{
    readonly SystemStatsService stats;
    readonly IBatteryReader? battery;
    readonly IServiceProvider services;
    readonly StatsDeckActionsLocalized l;
    readonly IReadOnlyList<DeckAction> actions;

    public StatsDeckActions(SystemStatsService stats, IEnumerable<IBatteryReader> batteries, IServiceProvider services, StatsDeckActionsLocalized l)
    {
        this.stats = stats;
        this.battery = batteries.FirstOrDefault();
        this.services = services;
        this.l = l;
        this.actions = this.Build().ToList();
        if (this.battery != null)
            this.battery.Changed += (_, _) => this.Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>With the other live keys.</summary>
    public int Order => 82;

    public event EventHandler? Changed;

    public IEnumerable<DeckAction> Actions => this.actions;

    IEnumerable<DeckAction> Build()
    {
        yield return this.Reading("stats.cpu", this.l.CpuKey, this.l.Cpu, "chip", () => this.Sample()?.CpuPercent);
        yield return this.Reading("stats.memory", this.l.MemoryKey, this.l.Memory, "database", () => this.Sample()?.MemoryPercent);
        yield return new DeckAction
        {
            Id = "stats.battery", Name = this.l.BatteryKey, Group = this.l.GroupLive, Look = Look("battery", "battery", Green, stateful: true),
            Available = () => this.battery?.Read() != null,
            Run = (_, _) => this.OpenTab(),
            // Active while it's charging, so the key can take a face of its own for that.
            State = _ => this.battery?.Read() is { } b ? new DeckActionState(b.Charging, this.l.Battery, Percent(b.Percent)) : DeckActionState.Off,
            Describe = _ => this.l.Battery
        };
    }

    DeckAction Reading(string id, string name, string label, string icon, Func<double?> read) => new()
    {
        Id = id, Name = name, Group = this.l.GroupLive, Look = Look(icon, null, Blue),
        Run = (_, _) => this.OpenTab(),
        State = _ => read() is { } percent ? new DeckActionState(false, label, Percent(percent)) : DeckActionState.Off,
        Describe = _ => label
    };

    /// <summary>
    /// A reading, shared with the tab and the closed notch when they're sampling too (the service gives the same one to
    /// asks within half a second). The first ask after a while only takes the baseline, so its CPU shows from the next.
    /// </summary>
    SystemStats? Sample()
    {
        if (this.stats.Current == null)
        {
            this.stats.Begin();
            return null;
        }
        return this.stats.Sample();
    }

    Task OpenTab() => Done(() => this.services.GetRequiredService<INotches>().OpenPinned("Stats"));

    static string Percent(double value) => $"{Math.Round(Math.Clamp(value, 0, 100)):0}%";
}
