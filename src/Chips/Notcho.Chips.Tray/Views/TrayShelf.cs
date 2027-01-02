using Notcho.Drop;
using Notcho.Services;

namespace Notcho.Views;

/// <summary>
/// The File Tray in a side (<c>tray</c>): the tray's own tab, three tiles a row, so what's shelved is beside the work; made
/// again while it's out when the tray or what's picked in it changes.
/// </summary>
sealed class TrayShelf : ISideShelf
{
    const int Columns = 3;

    readonly FileTrayService tray;
    readonly DropService drop;
    readonly TraySelection selection;
    readonly IReadOnlyList<IFileShare> fileShare;
    readonly INotches notches;
    readonly TrayTabLocalized tab;
    readonly TrayChipLocalized l;
    bool open;

    public TrayShelf(FileTrayService tray, DropService drop, TraySelection selection, IEnumerable<IFileShare> fileShare, INotches notches, TrayTabLocalized tab, TrayChipLocalized l)
    {
        this.tray = tray;
        this.drop = drop;
        this.selection = selection;
        this.fileShare = fileShare.ToList();
        this.notches = notches;
        this.tab = tab;
        this.l = l;
        tray.Changed += (_, _) => this.Raise();
        selection.Changed += (_, _) => this.Raise();
    }

    public string Id => "tray";

    public string Name => this.l.Tray;

    public string Symbol => "tray.and.arrow.down.fill";

    public int Order => 20;

    public event EventHandler? Changed;

    void Raise()
    {
        if (this.open)
            this.Changed?.Invoke(this, EventArgs.Empty);
    }

    public View Create(SideShelfContext context)
    {
        this.open = true;
        this.tray.Prune();
        var open = context.OpenTab ?? this.notches.OpenPinned;
        var view = new TrayTab(this.tray, this.drop, this.selection, this.fileShare.FirstOrDefault(), tab => { context.Close(); open(tab); }, this.tab, columns: Columns)
        {
            WidthRequest = context.Width
        };
        return new ScrollView { Content = view, VerticalScrollBarVisibility = ScrollBarVisibility.Never, HeightRequest = context.Height };
    }

    public void Closed() => this.open = false;

    public bool TakesFiles => true;

    /// <summary>Into the tray, as a drop on the notch puts them, and the shelf shows them at once.</summary>
    public void Drop(IReadOnlyList<string> paths) => this.tray.Add(paths);
}
