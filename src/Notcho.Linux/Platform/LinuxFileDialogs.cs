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
            var file = await dialog.SaveAsync(null);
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
            var file = await dialog.OpenAsync(null);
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
            var file = await dialog.OpenAsync(null);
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
            var folder = await dialog.SelectFolderAsync(null);
            return folder?.GetPath();
        }
        catch (GLib.GException)
        {
            return null;
        }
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
