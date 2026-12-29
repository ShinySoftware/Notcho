using Notcho.Platform;

namespace Notcho.Services;

/// <summary>
/// A shelf for files: drop them on the notch, then copy them back out to paste anywhere, share them,
/// or reveal them. Holds references, not copies, and forgets files that have since been moved or deleted.
/// </summary>
[Singleton]
public sealed class FileTrayService
{
    readonly TraySettings settings;
    readonly List<string> files;
    readonly Dictionary<string, DateTimeOffset> added;
    readonly FileTrayServiceLocalized l;
    readonly TimeProvider time;

    /// <summary>Tells Get started when the person has done one of its steps.</summary>
    readonly GuideMarks? guide;

    public FileTrayService(TraySettings settings, IFileActions actions, Notcho.Services.FileTrayServiceLocalized l, GuideMarks? guide = null, TimeProvider? time = null)
    {
        this.guide = guide;
        this.settings = settings;
        this.l = l;
        this.time = time ?? TimeProvider.System;
        this.Actions = actions;
        this.files = settings.TrayFiles.Where(Exists).ToList();
        this.added = ReadAdded(settings.TrayAdded);
    }

    public IReadOnlyList<string> Files => this.files;

    /// <summary>When a file was put in the tray; null for one put there before that was kept.</summary>
    public DateTimeOffset? AddedAt(string path) => this.added.TryGetValue(path, out var at) ? at : null;

    public event EventHandler? Changed;

    public void Add(IEnumerable<string> paths)
    {
        var added = false;
        foreach (var path in paths)
        {
            if (Exists(path) && !this.files.Contains(path))
            {
                this.files.Add(path);
                this.added[path] = this.time.GetUtcNow();
                added = true;
            }
        }
        if (added)
        {
            this.Save();
            this.guide?.Mark(TrayGuide.Dropped);
        }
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
        this.settings.TrayFiles = this.files.ToList();
        // Only the files still there keep their time, so the list never outgrows the tray.
        this.settings.TrayAdded = this.files
            .Where(this.added.ContainsKey)
            .Select(p => $"{this.added[p].ToUnixTimeSeconds().ToString(System.Globalization.CultureInfo.InvariantCulture)}|{p}")
            .ToList();
        this.Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>The times kept with the tray's files, read back; a line that doesn't read is left out.</summary>
    static Dictionary<string, DateTimeOffset> ReadAdded(IEnumerable<string> lines)
    {
        var added = new Dictionary<string, DateTimeOffset>();
        foreach (var line in lines)
        {
            var bar = line.IndexOf('|');
            if (bar > 0 && Int64.TryParse(line.AsSpan(0, bar), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var seconds))
                added[line[(bar + 1)..]] = DateTimeOffset.FromUnixTimeSeconds(seconds);
        }
        return added;
    }
}

public sealed record TrayNotice(string Message, bool Failed = false, bool Working = false);

/// <summary>The tray's Get started steps, by id (stored once done: never renamed).</summary>
public static class TrayGuide
{
    /// <summary>A file reached the tray (dropped on the notch).</summary>
    public const string Dropped = "tray.drop";
}
