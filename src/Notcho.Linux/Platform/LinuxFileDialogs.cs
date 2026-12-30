using Shiny;
using Notcho.Platform;

namespace Notcho.Linux;

/// <summary>GTK's file dialog (which uses the desktop portal under Flatpak and Snap), limited to JSON files.</summary>
[Singleton]
sealed class LinuxFileDialogs : IFileDialogs
{
    // The static dialog builder's filter as well as the folder picker's button.
    static readonly LinuxFileDialogsLocalized L = new(Strings.For<LinuxFileDialogs>());

    public async Task<string?> SaveAsync(string title, string suggestedName)
    {
        var dialog = Dialog(title);
        dialog.SetInitialName(suggestedName);
        try
        {
            var file = await dialog.SaveAsync(Owner());
            return file?.GetPath();
        }
        catch (GLib.GException)
        {
            // Cancelled, or dismissed.
            return null;
        }
    }

    public async Task<string?> OpenAsync(string title)
    {
        var dialog = Dialog(title);
        try
        {
            var file = await dialog.OpenAsync(Owner());
            return file?.GetPath();
        }
        catch (GLib.GException)
        {
            return null;
        }
    }

    public async Task<string?> PickAnyAsync(string title)
    {
        var dialog = Gtk.FileDialog.New();
        dialog.SetTitle(title);
        dialog.SetModal(true);
        try
        {
            var file = await dialog.OpenAsync(Owner());
            return file?.GetPath();
        }
        catch (GLib.GException)
        {
            return null;
        }
    }

    public async Task<string?> PickFolderAsync(string title)
    {
        var dialog = Gtk.FileDialog.New();
        dialog.SetTitle(title);
        dialog.SetModal(true);
        dialog.SetAcceptLabel(L.Share);
        try
        {
            var folder = await dialog.SelectFolderAsync(Owner());
            return folder?.GetPath();
        }
        catch (GLib.GException)
        {
            return null;
        }
    }

    /// <summary>
    /// The window of Notcho's that asked (the notch's panel, Settings), so the picker opens over it: with no parent it could
    /// open under a notch kept above everything. The active window, else the notch's: under X11 the panel takes no input
    /// unless it's being typed in, so it's seldom the active one, and the picker went under the panel pinned open.
    /// </summary>
    static Gtk.Window? Owner()
    {
        var toplevels = Gtk.Window.GetToplevels();
        var active = Enumerable.Range(0, (int)toplevels.GetNItems())
            .Select(i => toplevels.GetObject((uint)i))
            .OfType<Gtk.Window>()
            .FirstOrDefault(w => w.IsActive);
        if (active != null)
            return active;
        var notch = NotchWindowCorners.Find();
        return notch?.GetVisible() == true ? notch : null;
    }

    static Gtk.FileDialog Dialog(string title)
    {
        var json = Gtk.FileFilter.New();
        json.SetName(L.JsonFiles);
        json.AddPattern("*.json");
        var filters = Gio.ListStore.New(Gtk.FileFilter.GetGType());
        filters.Append(json);

        var dialog = Gtk.FileDialog.New();
        dialog.SetTitle(title);
        dialog.SetModal(true);
        dialog.SetFilters(filters);
        dialog.SetDefaultFilter(json);
        return dialog;
    }
}
