namespace Notcho.Services;

/// <summary>How much room a file or folder takes, as the uninstaller and the heads' app lists measure it.</summary>
public static class DiskSize
{
    /// <summary>
    /// A file's length, or a folder's files added up, without following links (a link counts as nothing) and passing over
    /// what can't be read; 0 for what isn't there.
    /// </summary>
    public static long Of(string path)
    {
        try
        {
            var file = new FileInfo(path);
            if (file.LinkTarget != null)
                return 0;
            if (file.Exists)
                return file.Length;
            var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
            return Directory.Exists(path) ? new DirectoryInfo(path).EnumerateFiles("*", options).Sum(f => f.Length) : 0;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return 0;
        }
    }
}
