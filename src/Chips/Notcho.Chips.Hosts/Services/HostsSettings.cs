namespace Notcho.Services;

/// <summary>The Hosts chip's settings. The hosts file itself is the system's, never a setting: it isn't synced or backed up.</summary>
public sealed class HostsSettings : ChipSettings
{
    /// <summary>Flush the DNS cache after each save, so a change takes at once rather than when the cache runs out.</summary>
    public bool HostsFlushDns
    {
        get => this.Bool(nameof(this.HostsFlushDns), true);
        set => this.Set(nameof(this.HostsFlushDns), value);
    }
}
