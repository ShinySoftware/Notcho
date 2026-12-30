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
        return RunAsync(panel, () => panel.Url?.Path);
    }

    public Task<string?> OpenAsync(string title)
    {
        var panel = NSOpenPanel.OpenPanel;
        panel.Title = title;
        panel.AllowedContentTypes = [UTTypes.Json];
        panel.CanChooseFiles = true;
        panel.CanChooseDirectories = false;
        panel.AllowsMultipleSelection = false;
        return RunAsync(panel, () => panel.Url?.Path);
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
        return RunAsync(panel, () => panel.Url?.Path);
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
        return RunAsync(panel, () => panel.Url?.Path);
    }

    /// <summary>Any number of files, picked together with Command or Shift held.</summary>
    public Task<IReadOnlyList<string>> PickFilesAsync(string title)
    {
        var panel = NSOpenPanel.OpenPanel;
        panel.Title = title;
        panel.CanChooseFiles = true;
        panel.CanChooseDirectories = false;
        panel.AllowsMultipleSelection = true;
        panel.TreatsFilePackagesAsDirectories = false;
        return RunAsync<IReadOnlyList<string>>(panel, () => panel.Urls.Select(u => u.Path).OfType<string>().ToList(), []);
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
        return RunAsync(panel, () => panel.Url?.Path);
    }

    /// <summary>
    /// Shows the panel and gives what was picked, or <paramref name="cancelled"/>. Asked for from a window of Notcho's
    /// own with a title bar (Settings, the setup window), it's a sheet on that window: Settings is kept over the notch
    /// (one level above Status) and put back there as it becomes key, so a panel run on its own at that level went
    /// behind it, and with a modal run waiting nothing else answered, which looked like Notcho had locked up. A sheet
    /// can't fall behind its window. Asked for from the notch's panel (borderless), it's run on its own, over everything
    /// of Notcho's that shows (the panel pinned open, Settings), and Notcho is brought forward first: it's an agent app
    /// with no Dock icon, so the panel would otherwise open behind whatever app was in front.
    /// </summary>
    static Task<T> RunAsync<T>(NSSavePanel panel, Func<T> picked, T cancelled)
    {
        NSApplication.SharedApplication.Activate();
        var owner = Owner();
        if (owner == null)
        {
            var lowered = LowerNotcho(panel);
            try
            {
                panel.Level = AboveNotcho();
                var ok = panel.RunModal() == (nint)(long)NSModalResponse.OK;
                return Task.FromResult(ok ? picked() : cancelled);
            }
            finally
            {
                foreach (var (window, level) in lowered)
                    window.Level = level;
            }
        }

        var done = new TaskCompletionSource<T>();
        panel.BeginSheet(owner, response => done.TrySetResult(response == (nint)(long)NSModalResponse.OK ? picked() : cancelled));
        return done.Task;
    }

    static Task<string?> RunAsync(NSSavePanel panel, Func<string?> picked) => RunAsync(panel, picked, null);

    /// <summary>
    /// Puts every window of Notcho's that floats above other apps (the notch, its panel pinned open) down among ordinary
    /// windows while a picker runs on its own, and says what each was so it can be put back. The open and save panels are
    /// drawn by the system out of Notcho's process, and their window stays at the ordinary level whatever level is asked
    /// for, so a pinned panel covered the picker, and with the picker's modal run waiting nothing else answered: Notcho
    /// was locked until it was quit.
    /// </summary>
    static List<(NSWindow Window, NSWindowLevel Level)> LowerNotcho(NSWindow picker)
    {
        var lowered = NSApplication.SharedApplication.DangerousWindows
            .OfType<NSWindow>()
            .Where(w => w != picker && w.IsVisible && w.Level > NSWindowLevel.Normal)
            .Select(w => (Window: w, Level: w.Level))
            .ToList();
        foreach (var (window, _) in lowered)
            window.Level = NSWindowLevel.Normal;
        return lowered;
    }

    /// <summary>
    /// A level over every window of Notcho's that shows: the notch's panel sits above the menu bar, so one pinned open
    /// covered a picker at a fixed level (Status + 2) where it opens, under the notch.
    /// </summary>
    static NSWindowLevel AboveNotcho()
    {
        var highest = NSApplication.SharedApplication.DangerousWindows
            .OfType<NSWindow>()
            .Where(w => w.IsVisible)
            .Select(w => (long)w.Level)
            .DefaultIfEmpty((long)NSWindowLevel.Status)
            .Max();
        return (NSWindowLevel)Math.Max(highest + 1, (long)NSWindowLevel.Status + 2);
    }

    /// <summary>
    /// The window of Notcho's that asked, when it's one with a title bar that a sheet can hang from and nothing of Notcho's
    /// that shows is over it (the setup window, the update window). Only the key window counts, never the main one: a
    /// desktop widget is titled and becomes key and main once clicked, so after a click on one the main window was a widget
    /// down at the desktop's level, and the picker went on it as a sheet behind every window, the panel pinned open
    /// included, with nothing put down to show it. A titled window under the notch's level (a widget, AirPlay's, a
    /// virtual display's, the slide show's in a window) has the picker run on its own instead.
    /// </summary>
    static NSWindow? Owner()
    {
        var window = NSApplication.SharedApplication.KeyWindow;
        if (window == null || !window.IsVisible || window.AttachedSheet != null || !window.StyleMask.HasFlag(NSWindowStyle.Titled))
            return null;
        var covered = NSApplication.SharedApplication.DangerousWindows
            .OfType<NSWindow>()
            .Any(w => w != window && w.IsVisible && w.Level > window.Level);
        return covered ? null : window;
    }
}
