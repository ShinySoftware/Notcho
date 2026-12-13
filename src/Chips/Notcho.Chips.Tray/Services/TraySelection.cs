using Shiny;

namespace Notcho.Services;

/// <summary>
/// The files picked on the tray, while it's selecting: a click on a file picks it or puts it back, and the tray's
/// actions (copy, send, share...) then take only those. Kept here rather than on the tab, which is built again whenever
/// the tray changes. Not kept across a restart: a selection is for the moment.
/// </summary>
[Singleton]
public sealed class TraySelection
{
    readonly List<string> picked = [];

    /// <summary>Picking files, rather than opening them on a click.</summary>
    public bool IsSelecting { get; private set; }

    /// <summary>Selecting began or ended, or a file was picked or put back.</summary>
    public event EventHandler? Changed;

    /// <summary>Starts picking, with nothing picked yet.</summary>
    public void Start()
    {
        this.picked.Clear();
        this.IsSelecting = true;
        this.Raise();
    }

    /// <summary>Stops picking: the tray's actions take every file again.</summary>
    public void Stop()
    {
        this.picked.Clear();
        this.IsSelecting = false;
        this.Raise();
    }

    /// <summary>Picks a file, or puts it back when it's picked already.</summary>
    public void Toggle(string path)
    {
        if (!this.picked.Remove(path))
            this.picked.Add(path);
        this.Raise();
    }

    public bool IsSelected(string path) => this.picked.Contains(path);

    /// <summary>Picks every file in the tray.</summary>
    public void SelectAll(IEnumerable<string> files)
    {
        this.picked.Clear();
        this.picked.AddRange(files.Distinct());
        this.Raise();
    }

    /// <summary>Puts every file back, still selecting.</summary>
    public void SelectNone()
    {
        this.picked.Clear();
        this.Raise();
    }

    /// <summary>
    /// The picked files still in the tray, in the tray's order (not the order they were picked); a file taken off the
    /// tray since is left out.
    /// </summary>
    public IReadOnlyList<string> Of(IReadOnlyList<string> files) => files.Where(this.picked.Contains).ToList();

    /// <summary>
    /// What the tray's actions take: the picked files while selecting, every file otherwise.
    /// </summary>
    public IReadOnlyList<string> Targets(IReadOnlyList<string> files) => this.IsSelecting ? this.Of(files) : files;

    void Raise() => this.Changed?.Invoke(this, EventArgs.Empty);
}
