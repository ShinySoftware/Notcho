namespace Notcho.Platform;

/// <summary>The system's own Save and Open dialogs, for files the user puts where they choose.</summary>
public interface IFileDialogs
{
    /// <summary>Asks where to save a file. The chosen path, or null when cancelled.</summary>
    /// <param name="suggestedName">The name the dialog starts with, extension included.</param>
    Task<string?> SaveAsync(string title, string suggestedName);

    /// <summary>Asks for a JSON file to open. The chosen path, or null when cancelled.</summary>
    Task<string?> OpenAsync(string title);

    /// <summary>
    /// Asks for any file, or an app (on macOS an app is a bundle the panel offers as one item), for a deck
    /// key to open or run. The chosen path, or null when cancelled.
    /// </summary>
    Task<string?> PickAnyAsync(string title);

    /// <summary>Asks for a folder, for the Share tab to share. The chosen path, or null when cancelled.</summary>
    Task<string?> PickFolderAsync(string title);

    /// <summary>
    /// Asks for a file of one of these kinds ("pptx", "ppsx"), for a slide deck to open. The chosen path, or null when
    /// cancelled. A head that can't filter by kind offers any file.
    /// </summary>
    Task<string?> PickFileAsync(string title, IReadOnlyList<string> extensions) => this.PickAnyAsync(title);

    /// <summary>
    /// Asks for files, as many as wanted, for the Share tab's set of files. The chosen paths, or none when cancelled. A
    /// head whose dialog picks one at a time offers one.
    /// </summary>
    async Task<IReadOnlyList<string>> PickFilesAsync(string title)
        => await this.PickAnyAsync(title) is { Length: > 0 } path ? [path] : [];
}
