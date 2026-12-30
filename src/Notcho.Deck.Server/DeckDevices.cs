namespace Notcho.Deck.Server;

/// <summary>A paired device.</summary>
/// <param name="TokenHash">SHA-256 of its token, hex. The token itself is never kept.</param>
public sealed record DeckDevice(string Id, string Name, DateTimeOffset PairedAt, DateTimeOffset LastSeen, string TokenHash);

/// <summary>Where the paired devices are kept.</summary>
public interface IDeckDeviceStore
{
    IReadOnlyList<DeckDevice> Load();

    void Save(IReadOnlyList<DeckDevice> devices);
}

/// <summary>Devices kept in memory only: for tests.</summary>
public sealed class MemoryDeviceStore : IDeckDeviceStore
{
    IReadOnlyList<DeckDevice> devices = [];

    public IReadOnlyList<DeckDevice> Load() => this.devices;

    public void Save(IReadOnlyList<DeckDevice> devices) => this.devices = devices;
}
