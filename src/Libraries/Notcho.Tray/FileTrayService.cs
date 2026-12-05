using System.Text.Json.Serialization;
using Notcho.Chips;
using Notcho.Platform;

namespace Notcho.Tray;

/// <summary>
/// A shelf for files: drop them on the notch, then copy them back out to paste anywhere, share them,
/// or reveal them. Holds references, not copies, and forgets files that have since been moved or deleted.
/// </summary>
[Singleton]
public sealed class FileTrayService
{
    readonly IChipStore<TrayFiles> settings;
    readonly List<string> files;
    readonly FileTrayServiceLocalized l;

    public FileTrayService(IChipStore<TrayFiles> settings, IFileActions actions, Notcho.Tray.FileTrayServiceLocalized l)
    {
        this.settings = settings;
        this.l = l;
        this.Actions = actions;
        this.files = settings.Value.Paths.Where(Exists).ToList();
    }

    public IReadOnlyList<string> Files => this.files;

    public event EventHandler? Changed;

    public void Add(IEnumerable<string> paths)
    {
        var added = false;
        foreach (var path in paths)
        {
            if (Exists(path) && !this.files.Contains(path))
            {
                this.files.Add(path);
                added = true;
            }
        }
        if (added)
            this.Save();
    }

    public void Remove(string path)
    {
        if (this.files.Remove(path))
            this.Save();
    }

    public void Clear()
    {
        this.files.Clear();
        this.Save();
    }

    /// <summary>Drops entries whose file has gone. Called before the tray is shown.</summary>
    public void Prune()
    {
        if (this.files.RemoveAll(p => !Exists(p)) > 0)
            this.Save();
    }

    public IFileActions Actions { get; }

    /// <summary>What the last <see cref="RemoveQuarantineAsync"/> came to, shown over the tray until dismissed.</summary>
    public TrayNotice? Notice { get; private set; }

    /// <summary>Trusts a dropped app (see <see cref="IFileActions.RemoveQuarantineAsync"/>) and says how it went.</summary>
    public async Task RemoveQuarantineAsync(string path)
    {
        this.Notice = new TrayNotice(this.l.TrustingFormat(System.IO.Path.GetFileNameWithoutExtension(path)), Working: true);
        this.Changed?.Invoke(this, EventArgs.Empty);
        try
        {
            this.Notice = new TrayNotice(await this.Actions.RemoveQuarantineAsync(path));
        }
        catch (Exception ex)
        {
            this.Notice = new TrayNotice(this.l.CouldntTrustFormat(System.IO.Path.GetFileNameWithoutExtension(path), ex.Message), Failed: true);
        }
        this.Changed?.Invoke(this, EventArgs.Empty);
    }

    public void DismissNotice()
    {
        this.Notice = null;
        this.Changed?.Invoke(this, EventArgs.Empty);
    }

    static bool Exists(string path) => File.Exists(path) || Directory.Exists(path);

    void Save()
    {
        _ = this.settings.UpdateAsync(_ => new TrayFiles { Paths = this.files.ToList() });
        this.Changed?.Invoke(this, EventArgs.Empty);
    }
}

public sealed record TrayNotice(string Message, bool Failed = false, bool Working = false);

/// <summary>The files on the tray: paths on this computer, so never backed up. Version 1.</summary>
public sealed record TrayFiles
{
    public IReadOnlyList<string> Paths { get; init; } = [];
}

[JsonSerializable(typeof(TrayFiles))]
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
partial class TrayJson : JsonSerializerContext;

/// <summary>
/// The tray's own chip: no tab, just its document and service, so it loads (and can fail) on its own. A chip that
/// uses the tray says <c>chip.Requires(TrayLibrary.Id)</c>, and is left out with a reason when the tray didn't start.
/// </summary>
public sealed class TrayLibrary : NotchoChip
{
    public const string ChipId = "tray-files";

    public override string Id => ChipId;

    public override void Configure(ChipBuilder chip)
    {
        chip.Services.AddTrayServices();
        chip.Services.AddStronglyTypedLocalizations();
        chip.Local(TrayJson.Default.TrayFiles, version: 1, m => m.FromLegacy(old => new System.Text.Json.Nodes.JsonObject
        {
            ["paths"] = new System.Text.Json.Nodes.JsonArray((old.List("TrayFiles") ?? []).Select(p => (System.Text.Json.Nodes.JsonNode?)System.Text.Json.Nodes.JsonValue.Create(p)).ToArray())
        }));
    }
}
