using Microsoft.Extensions.DependencyInjection;
using Shiny;
using Shiny.Extensions.Stores;

namespace Notcho.Services;

/// <summary>
/// Access tokens, keys and identities, kept in Notcho's own database (see <see cref="ISecretsBackend"/>) rather than with
/// the settings, so a settings backup carries them only encrypted, with a password. Each chip adds its own as extension
/// properties over <see cref="Get"/> and <see cref="Set"/>, under the names they always had.
/// </summary>
/// <remarks>
/// Older versions kept them on Shiny's secure store (the Keychain on macOS, DPAPI on Windows). A name not yet in the
/// database is looked for there once, ever: copied in when it's found, and written down as empty when it isn't, so the
/// secure store is never asked about it again. Nothing is taken off the secure store, which an older Notcho still reads.
/// </remarks>
[Singleton]
public sealed class Secrets
{
    readonly ISecretsBackend backend;
    readonly IKeyValueStore legacy;
    /// <summary>Every name the database has, an empty value for one known to have none.</summary>
    readonly Dictionary<string, string> values;
    readonly LocalSecret[] local;
    readonly HashSet<string> identities;
    readonly Lock gate = new();

    public Secrets(ISecretsBackend backend, [FromKeyedServices(StoreKeys.Secure)] IKeyValueStore legacy, IEnumerable<LocalSecret>? local = null, IEnumerable<PairingIdentity>? identities = null)
    {
        this.backend = backend;
        this.legacy = legacy;
        this.local = (local ?? []).ToArray();
        this.identities = (identities ?? []).Select(i => i.Key).ToHashSet(StringComparer.Ordinal);
        this.values = new Dictionary<string, string>(backend.LoadSecrets());
    }

    /// <summary>A token changed. The argument is its name.</summary>
    public event EventHandler<string>? Changed;

    /// <summary>The token kept as <paramref name="key"/>; null for none.</summary>
    public string? Get(string key)
    {
        lock (this.gate)
        {
            if (!this.values.TryGetValue(key, out var value))
            {
                value = this.FromLegacy(key) ?? "";
                this.values[key] = value;
                this.backend.SaveSecret(key, value);
            }
            return value.Length > 0 ? value : null;
        }
    }

    /// <summary>Keeps a token, trimmed; an empty one is taken away.</summary>
    public void Set(string key, string? value)
    {
        var trimmed = value?.Trim() ?? "";
        lock (this.gate)
        {
            this.values[key] = trimmed;
            this.backend.SaveSecret(key, trimmed);
        }
        this.Changed?.Invoke(this, key);
    }

    /// <summary>Every token a backup carries: all kept, but those that belong to this computer alone (see <see cref="LocalSecret"/>).</summary>
    public IReadOnlyDictionary<string, string> ForBackup()
    {
        lock (this.gate)
            return this.values.Where(v => v.Value.Length > 0 && !this.IsLocal(v.Key)).ToDictionary(v => v.Key, v => v.Value);
    }

    /// <summary>
    /// A backup may put this one back: it isn't one that belongs to this computer alone, and it isn't an identity this
    /// computer already has (see <see cref="PairingIdentity"/>), so no pairing made here is undone by a restore.
    /// </summary>
    public bool CanRestore(string key) => !this.IsLocal(key) && (!this.identities.Contains(key) || this.Get(key) == null);

    /// <summary>
    /// Settings sync may carry this one between paired computers: it isn't one that belongs to this computer alone, and it
    /// isn't an identity (see <see cref="PairingIdentity"/>), which each computer keeps its own of, whatever the others have.
    /// </summary>
    public bool CanSync(string key) => !this.IsLocal(key) && !this.identities.Contains(key);

    /// <summary>Every name kept with a value that Settings sync may carry (see <see cref="CanSync"/>).</summary>
    public IReadOnlyList<string> ForSync()
    {
        lock (this.gate)
            return this.values.Where(v => v.Value.Length > 0 && this.CanSync(v.Key)).Select(v => v.Key).ToList();
    }

    bool IsLocal(string key) => this.local.Any(l => l.IsPrefix ? key.StartsWith(l.Key, StringComparison.Ordinal) : key == l.Key);

    string? FromLegacy(string key)
    {
        try
        {
            return this.legacy.Get<string?>(key, null) is { Length: > 0 } value ? value.Trim() : null;
        }
        catch
        {
            return null;
        }
    }
}
