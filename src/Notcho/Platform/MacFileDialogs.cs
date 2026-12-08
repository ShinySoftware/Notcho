using AppKit;
using Shiny;
using UniformTypeIdentifiers;
using Notcho.Platform;

namespace Notcho.MacOS;

/// <summary>NSSavePanel and NSOpenPanel: JSON files for backups, anything for a deck key, slide decks to present.</summary>
[Singleton]
sealed class MacFileDialogs : IFileDialogs
{
    readonly MacFileDialogsLocalized l;

    public MacFileDialogs(Notcho.MacOS.MacFileDialogsLocalized l) => this.l = l;

    public Task<string?> SaveAsync(string title, string suggestedName)
    {
        var panel = NSSavePanel.SavePanel;
        panel.Title = title;
        panel.NameFieldStringValue = suggestedName;
        panel.AllowedContentTypes = [UTTypes.Json];
        panel.CanCreateDirectories = true;
        return Task.FromResult(Run(panel) ? panel.Url?.Path : null);
    }

    public Task<string?> OpenAsync(string title)
    {
        var panel = NSOpenPanel.OpenPanel;
        panel.Title = title;
        panel.AllowedContentTypes = [UTTypes.Json];
        panel.CanChooseFiles = true;
        panel.CanChooseDirectories = false;
        panel.AllowsMultipleSelection = false;
        return Task.FromResult(Run(panel) ? panel.Url?.Path : null);
    }

    public Task<string?> PickAnyAsync(string title)
    {
        var panel = NSOpenPanel.OpenPanel;
        panel.Title = title;
        panel.CanChooseFiles = true;
        panel.CanChooseDirectories = false;
        panel.AllowsMultipleSelection = false;
        // Apps are bundles: offered as one item, not opened up as folders.
        panel.TreatsFilePackagesAsDirectories = false;
        return Task.FromResult(Run(panel) ? panel.Url?.Path : null);
    }

    public Task<string?> PickFileAsync(string title, IReadOnlyList<string> extensions)
    {
        var panel = NSOpenPanel.OpenPanel;
        panel.Title = title;
        // Only the kinds asked for; an extension the system has no type for is left out rather than offering everything.
        panel.AllowedContentTypes = extensions.Select(e => UTType.CreateFromExtension(e)).OfType<UTType>().ToArray();
        panel.CanChooseFiles = true;
        panel.CanChooseDirectories = false;
        panel.AllowsMultipleSelection = false;
        return Task.FromResult(Run(panel) ? panel.Url?.Path : null);
    }

    public Task<string?> PickFolderAsync(string title)
    {
        var panel = NSOpenPanel.OpenPanel;
        panel.Title = title;
        panel.Prompt = this.l.Share;
        panel.CanChooseFiles = false;
        panel.CanChooseDirectories = true;
        panel.CanCreateDirectories = true;
        panel.AllowsMultipleSelection = false;
        return Task.FromResult(Run(panel) ? panel.Url?.Path : null);
    }

    /// <summary>
    /// Runs the panel modally. Notcho is an agent app with no Dock icon, so it's brought forward first, or
    /// the panel would open behind whatever app was in front.
    /// </summary>
    static bool Run(NSSavePanel panel)
    {
        NSApplication.SharedApplication.ActivateIgnoringOtherApps(true);
        return panel.RunModal() == (nint)(long)NSModalResponse.OK;
    }
}
