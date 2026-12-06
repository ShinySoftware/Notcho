using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Notcho.Chips;

/// <summary>A backup that passed <see cref="SettingsBackup.Verify"/>, ready to restore.</summary>
/// <param name="Restore">Each chip's settings to put back, and other chips' to keep.</param>
/// <param name="Created">When it was made, when it says.</param>
public sealed record BackupContents(ChipRestore Restore, DateTimeOffset? Created)
{
    /// <summary>Settings it holds that this version doesn't know, which are passed over.</summary>
    public int Unknown => this.Restore.Unknown;
}

/// <summary>
/// Settings ▸ General ▸ Backup: every chip's settings to a file and back. The file says it's Notcho's, which format it
/// is, and carries a SHA-256 of its settings, so a restore can tell it hasn't been damaged or edited since.
/// </summary>
/// <remarks>
/// Format 2 groups the settings by chip, each with its version. Format 1 (before chips) is a flat list of keys, which
/// is shared out to the chips by key.
/// </remarks>
[Singleton]
public sealed class SettingsBackup
{
    /// <summary>The backup format this version writes, and the newest it can read.</summary>
    public const int Format = 2;

    /// <summary>Bigger than any real backup by far; anything this size isn't one.</summary>
    public const long MaxBackupBytes = 4 * 1024 * 1024;

    readonly ChipStorage storage;
    readonly ChipRegistry registry;
    readonly SettingsBackupLocalized l;

    public SettingsBackup(ChipStorage storage, ChipRegistry registry, Notcho.Chips.SettingsBackupLocalized l)
    {
        this.storage = storage;
        this.registry = registry;
        this.l = l;
    }

    /// <summary>The settings you've changed, as JSON.</summary>
    public async Task<string> ExportAsync(DateTimeOffset now)
    {
        var chips = await this.storage.ExportAsync();
        var backup = new JsonObject
        {
            ["app"] = "Notcho",
            ["format"] = Format,
            ["created"] = now.ToString("O", CultureInfo.InvariantCulture),
            ["checksum"] = Checksum(chips),
            ["chips"] = chips
        };
        return backup.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
    }

    /// <summary>
    /// Checks a backup through and through without changing anything: that it's a Notcho backup, in a format this
    /// version reads, that its checksum matches its settings, and that every setting this version knows holds a value
    /// of the kind it keeps there.
    /// </summary>
    /// <exception cref="FormatException">It isn't a backup this version can restore, and why.</exception>
    public BackupContents Verify(string json)
    {
        JsonObject root;
        try
        {
            root = JsonNode.Parse(json) as JsonObject ?? throw new FormatException(this.l.NotABackup);
        }
        catch (JsonException ex)
        {
            throw new FormatException(this.l.NotJson, ex);
        }

        if (Text(root["app"]) != "Notcho")
            throw new FormatException(this.l.NotABackup);
        if (root["format"] is not JsonValue formatValue || !formatValue.TryGetValue<int>(out var format) || format < 1)
            throw new FormatException(this.l.NoFormat);
        if (format > Format)
            throw new FormatException(this.l.NewerVersion);

        var body = format >= Format ? root["chips"] as JsonObject : root["settings"] as JsonObject;
        if (body == null)
            throw new FormatException(this.l.NotABackup);
        if (Text(root["checksum"]) is not { } checksum || !checksum.Equals(Checksum(body), StringComparison.OrdinalIgnoreCase))
            throw new FormatException(this.l.BadChecksum);

        var restore = format >= Format
            ? this.storage.Verify(format, body, null, () => this.l.NewerVersion, this.l.BadSettingFormat)
            : this.storage.Verify(format, null, body, () => this.l.NewerVersion, this.l.BadSettingFormat);
        var created = DateTimeOffset.TryParse(Text(root["created"]), CultureInfo.InvariantCulture, DateTimeStyles.None, out var at) ? at : (DateTimeOffset?)null;
        return new BackupContents(restore, created);
    }

    /// <summary>
    /// Puts back a verified backup's settings, raising each chip's Changed for each, as changing it in Settings would,
    /// then tells each chip its settings were restored. Only ever given what <see cref="Verify"/> passed.
    /// </summary>
    /// <returns>How many settings were restored.</returns>
    public async Task<int> RestoreAsync(BackupContents backup)
    {
        var changed = await this.storage.RestoreAsync(backup.Restore);
        await this.registry.SettingsRestoredAsync(changed);
        return backup.Restore.Count;
    }

    /// <summary>A string value, or null when it's missing or not a string.</summary>
    static string? Text(JsonNode? node) => node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    /// <summary>SHA-256 of the settings as compact JSON, in hex.</summary>
    static string Checksum(JsonObject values)
        => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(values.ToJsonString())));
}
