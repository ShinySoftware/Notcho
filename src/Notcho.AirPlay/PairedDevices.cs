namespace Notcho.AirPlay;

/// <summary>
/// The devices that have typed the connection code, by their Ed25519 public keys: a device that has paired once
/// comes back with <c>/pair-verify</c> alone, and isn't asked again. Kept by whoever made the receiver (see
/// <see cref="Changed"/>).
/// </summary>
public sealed class PairedDevices
{
    readonly Lock gate = new();
    readonly HashSet<string> keys;

    public PairedDevices(IEnumerable<string>? keys = null)
        => this.keys = new HashSet<string>(keys ?? [], StringComparer.OrdinalIgnoreCase);

    /// <summary>A device paired: the keys, as hex, are to be kept.</summary>
    public event EventHandler? Changed;

    /// <summary>Every key, as hex.</summary>
    public IReadOnlyList<string> Keys
    {
        get
        {
            lock (this.gate)
                return this.keys.Order(StringComparer.Ordinal).ToList();
        }
    }

    public bool Contains(byte[]? key)
    {
        if (key == null)
            return false;
        lock (this.gate)
            return this.keys.Contains(Convert.ToHexString(key));
    }

    public void Add(byte[] key)
    {
        bool added;
        lock (this.gate)
            added = this.keys.Add(Convert.ToHexString(key));
        if (added)
            this.Changed?.Invoke(this, EventArgs.Empty);
    }
}
