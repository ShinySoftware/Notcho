using Microsoft.Extensions.DependencyInjection;
using Shiny;
using Shiny.Extensions.Stores;

namespace Notcho.Services;

/// <summary>
/// Access tokens, kept on Shiny's secure store (the Keychain on macOS, DPAPI on Windows) rather than with
/// the rest of the settings - so they never go into a settings backup either. Each chip adds its own as extension
/// properties over <see cref="Get"/> and <see cref="Set"/>, under the names they always had.
/// </summary>
[Singleton]
public sealed class Secrets
{
    readonly IKeyValueStore store;

    public Secrets([FromKeyedServices(StoreKeys.Secure)] IKeyValueStore store) => this.store = store;

    /// <summary>A token changed. The argument is its name.</summary>
    public event EventHandler<string>? Changed;

    /// <summary>The token kept as <paramref name="key"/>; null for none (or one that can't be read).</summary>
    public string? Get(string key)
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

    /// <summary>Keeps a token, trimmed; an empty one is taken away.</summary>
    public void Set(string key, string? value)
    {
        var trimmed = value?.Trim();
        if (String.IsNullOrEmpty(trimmed))
            this.store.Remove(key);
        else
            this.store.Set(key, trimmed);
        this.Changed?.Invoke(this, key);
    }
}
