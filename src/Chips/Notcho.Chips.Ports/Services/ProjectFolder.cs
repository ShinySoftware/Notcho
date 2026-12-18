namespace Notcho.Services;

/// <summary>
/// The project a server was started in: the nearest folder at or above its working directory that holds a project's
/// marker (a repository, a package manifest, a solution). The walk never counts the home folder or the root, where a
/// marker would say nothing about the server (dotfiles kept in a repository at home).
/// </summary>
static class ProjectFolder
{
    /// <summary>Files and folders whose name alone marks a project.</summary>
    static readonly HashSet<string> Markers = new(StringComparer.OrdinalIgnoreCase)
    {
        ".git", ".hg", ".svn", "package.json", "deno.json", "deno.jsonc", "Cargo.toml", "go.mod", "pyproject.toml",
        "setup.py", "requirements.txt", "Pipfile", "Gemfile", "composer.json", "pom.xml", "build.gradle", "build.gradle.kts",
        "settings.gradle", "mix.exs", "Package.swift", "pubspec.yaml", "CMakeLists.txt", "Makefile", "global.json"
    };

    /// <summary>Extensions that mark a project whatever the file's called.</summary>
    static readonly string[] MarkerExtensions = [".csproj", ".fsproj", ".vbproj", ".sln", ".slnx", ".xcodeproj", ".xcworkspace"];

    /// <summary>Whether a file or folder named this marks the folder it's in as a project.</summary>
    public static bool IsMarker(string name)
        => Markers.Contains(name) || MarkerExtensions.Any(e => name.EndsWith(e, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// The nearest folder at or above <paramref name="start"/> with a marker in it, stopping short of
    /// <paramref name="home"/> and the root; null when there's none, or no start.
    /// </summary>
    /// <param name="names">The names of what's in a folder (empty when it can't be read).</param>
    public static string? Find(string? start, string? home, Func<string, IEnumerable<string>> names)
    {
        var folder = Trimmed(start);
        var stop = Trimmed(home);
        while (folder is not null && Path.GetDirectoryName(folder) is not null && !String.Equals(folder, stop, StringComparison.OrdinalIgnoreCase))
        {
            if (names(folder).Any(IsMarker))
                return folder;
            folder = Path.GetDirectoryName(folder);
        }
        return null;
    }

    /// <summary>What's in a folder on disk, by name; nothing when it can't be read.</summary>
    public static IEnumerable<string> OnDisk(string folder)
    {
        try
        {
            return Directory.EnumerateFileSystemEntries(folder).Select(Path.GetFileName).OfType<string>().ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return [];
        }
    }

    /// <summary>The folder without a separator at its end (the root keeps its own), or null when there's none.</summary>
    static string? Trimmed(string? path)
    {
        if (String.IsNullOrEmpty(path))
            return null;
        var trimmed = Path.TrimEndingDirectorySeparator(path);
        return trimmed.Length > 0 ? trimmed : path;
    }
}
