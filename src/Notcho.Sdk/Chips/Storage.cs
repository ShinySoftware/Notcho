using System.Text.Json.Nodes;

namespace Notcho.Chips;

public sealed record SettingsChange(SettingsChangeReason Reason);

/// <summary>Why a chip's settings changed under it: edited here, restored from a backup, migrated, or synced from another computer.</summary>
public enum SettingsChangeReason { Edited, Restored, Migrated, Synced }

/// <summary>How a document gets from an older version to the current one: on raw JSON, so old types never have to be kept.</summary>
public sealed class MigrationBuilder
{
    readonly SortedDictionary<int, Action<JsonObject>> steps = [];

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

