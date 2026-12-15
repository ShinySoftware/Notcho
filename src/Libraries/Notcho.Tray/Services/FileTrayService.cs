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
    readonly FileTrayServiceLocalized l;

    /// <summary>Tells Get started when the person has done one of its steps.</summary>
    readonly GuideMarks? guide;

    public FileTrayService(TraySettings settings, IFileActions actions, Notcho.Services.FileTrayServiceLocalized l, GuideMarks? guide = null)
    {
        this.guide = guide;
        this.settings = settings;
        this.l = l;
        this.Actions = actions;
        this.files = settings.TrayFiles.Where(Exists).ToList();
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
        this.Changed?.Invoke(this, EventArgs.Empty);
    }
}

public sealed record TrayNotice(string Message, bool Failed = false, bool Working = false);

/// <summary>The tray's Get started steps, by id (stored once done: never renamed).</summary>
public static class TrayGuide
{
    /// <summary>A file reached the tray (dropped on the notch).</summary>
    public const string Dropped = "tray.drop";
}
