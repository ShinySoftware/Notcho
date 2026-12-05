using Microsoft.Extensions.DependencyInjection;
using Shiny;
using Shiny.Extensions.Stores;

namespace Notcho.Services;

/// <summary>
/// Access tokens, kept on Shiny's secure store (the Keychain on macOS, DPAPI on Windows) rather than with
/// the rest of the settings - so they never go into a settings backup either.
/// </summary>
[Singleton]
public sealed class Secrets
{
    readonly IKeyValueStore store;

    public Secrets([FromKeyedServices(StoreKeys.Secure)] IKeyValueStore store) => this.store = store;

    /// <summary>A token changed. The argument is its name.</summary>
    public event EventHandler<string>? Changed;

    /// <summary>The access token for a code provider's server (see <see cref="CodeAccount.Host"/>); null for none.</summary>
    public string? CodeToken(CodeProvider provider, string host) => this.Get(CodeTokenKey(provider, host));

    public void SetCodeToken(CodeProvider provider, string host, string? token) => this.Set(CodeTokenKey(provider, host), token);

    public static string CodeTokenKey(CodeProvider provider, string host) => $"CodeToken|{provider}|{host.ToLowerInvariant()}";

    /// <summary>An X API bearer token. X has no free way to read posts, so without one there's no X.</summary>
    public string? XBearerToken
    {
        get => this.Get(nameof(this.XBearerToken));
        set => this.Set(nameof(this.XBearerToken), value);
    }

    /// <summary>
    /// A DeepL API key, for the Translation tab. Optional: without one, MyMemory translates, which needs no
    /// account. A free key ends in ":fx".
    /// </summary>
    public string? DeepLKey
    {
        get => this.Get(nameof(this.DeepLKey));
        set => this.Set(nameof(this.DeepLKey), value);
    }

    /// <summary>
    /// The paired deck devices' token hashes, by device id, as one JSON object. Hashes, not tokens: a phone's
    /// token is never kept, only checked.
    /// </summary>
    public string? DeckTokenHashes
    {
        get => this.Get(nameof(this.DeckTokenHashes));
        set => this.Set(nameof(this.DeckTokenHashes), value);
    }

    /// <summary>
    /// The receiver's identity (see Notcho.AirPlay.AirPlayIdentity), private key included: made once, so devices
    /// keep recognising it, and never backed up.
    /// </summary>
    public string? AirPlayIdentity
    {
        get => this.Get(nameof(this.AirPlayIdentity));
        set => this.Set(nameof(this.AirPlayIdentity), value);
    }

    /// <summary>This install's Notcho Drop identity (see Notcho.Drop.DropIdentity), private key included: never backed up.</summary>
    public string? DropIdentity
    {
        get => this.Get(nameof(this.DropIdentity));
        set => this.Set(nameof(this.DropIdentity), value);
    }

    /// <summary>Remote's HTTPS certificate with its private key (PKCS#12, base64): one per computer, never backed up.</summary>
    public string? DeckCertificate
    {
        get => this.Get(nameof(this.DeckCertificate));
        set => this.Set(nameof(this.DeckCertificate), value);
    }

    string? Get(string key)
    {
        try
        {
            return this.store.Get<string?>(key, null) is { Length: > 0 } value ? value : null;
        }
        catch
        {
            return null;
        }
    }

    void Set(string key, string? value)
    {
        var trimmed = value?.Trim();
        if (String.IsNullOrEmpty(trimmed))
            this.store.Remove(key);
        else
            this.store.Set(key, trimmed);
        this.Changed?.Invoke(this, key);
    }
}
