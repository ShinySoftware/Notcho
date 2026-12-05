using System.Text.Json.Nodes;
using System.Text.Json.Serialization.Metadata;

namespace Notcho.Chips;

/// <summary>A chip's document, in Notcho's store.</summary>
public interface IChipStore<T> where T : class, new()
{
    T Value { get; }

    /// <summary>Changes the document and saves it: records change with <c>s =&gt; s with { ... }</c>.</summary>
    Task UpdateAsync(Func<T, T> change);

    event EventHandler<SettingsChange>? Changed;
}

/// <summary>Made by the host, which owns the store.</summary>
public interface IChipStoreFactory
{
    IChipStore<T> Create<T>(DocumentRegistration registration, JsonTypeInfo<T> json) where T : class, new();
}

public sealed record SettingsChange(SettingsChangeReason Reason);

public enum SettingsChangeReason { Edited, Restored, Migrated }

/// <summary>How a document gets from an older version to the current one: on raw JSON, so old types never have to be kept.</summary>
public sealed class MigrationBuilder
{
    readonly SortedDictionary<int, Action<JsonObject>> steps = [];

    public Func<ILegacySettings, JsonObject>? Legacy { get; private set; }

    /// <summary>
    /// Reads today's key/value settings into the document as version 1: for moving existing users over, and for
    /// restoring a backup made before chips.
    /// </summary>
    public MigrationBuilder FromLegacy(Func<ILegacySettings, JsonObject> read)
    {
        this.Legacy = read;
        return this;
    }

    /// <summary>One step from <paramref name="version"/> to the next. Also runs on restore.</summary>
    public MigrationBuilder From(int version, Action<JsonObject> step)
    {
        this.steps[version] = step;
        return this;
    }

    /// <summary>
    /// Takes <paramref name="json"/> from <paramref name="from"/> up to <paramref name="to"/>. Throws when a step is missing:
    /// a document that can't be brought up to date is never loaded half migrated.
    /// </summary>
    public JsonObject Run(JsonObject json, int from, int to)
    {
        var missing = Enumerable.Range(from, Math.Max(0, to - from)).Where(v => !this.steps.ContainsKey(v)).ToList();
        if (missing.Count > 0)
            throw new InvalidOperationException($"No migration from version {missing[0]}.");

        foreach (var version in Enumerable.Range(from, Math.Max(0, to - from)))
            this.steps[version](json);
        return json;
    }
}

/// <summary>Today's key/value settings, read by a chip's first migration.</summary>
public interface ILegacySettings
{
    string? Text(string key);

    double? Number(string key);

    bool? Flag(string key);

    string[]? List(string key);
}
