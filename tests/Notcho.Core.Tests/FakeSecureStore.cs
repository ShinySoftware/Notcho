using Shiny.Extensions.Stores;

namespace Notcho.Core.Tests;

/// <summary>The old secure store (the Keychain, in the app), in memory.</summary>
sealed class FakeSecureStore : IKeyValueStore
{
    public Dictionary<string, object?> Values { get; } = [];
    public string Alias => "secure";
    public bool IsReadOnly => false;
    public bool Remove(string key) => this.Values.Remove(key);
    public void Clear() => this.Values.Clear();
    public bool Contains(string key) => this.Values.ContainsKey(key);
    public T? Get<T>(string key) => this.Values.TryGetValue(key, out var value) ? (T?)value : default;
    public void Set<T>(string key, T value) => this.Values[key] = value;
}
