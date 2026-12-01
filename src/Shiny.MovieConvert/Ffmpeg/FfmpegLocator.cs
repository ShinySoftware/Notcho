namespace Shiny.MovieConvert.Ffmpeg;

static class FfmpegLocator
{
    public static string? Find(string tool, string? configured, string? siblingOf = null)
    {
        if (!String.IsNullOrEmpty(configured))
            return File.Exists(configured) ? configured : null;

        var exe = OperatingSystem.IsWindows() ? tool + ".exe" : tool;

        if (siblingOf != null && Path.GetDirectoryName(siblingOf) is { } dir && File.Exists(Path.Combine(dir, exe)))
            return Path.Combine(dir, exe);

        var env = Environment.GetEnvironmentVariable(tool.ToUpperInvariant() + "_PATH");
        if (!String.IsNullOrEmpty(env) && File.Exists(env))
            return env;

        var paths = (Environment.GetEnvironmentVariable("PATH") ?? "")
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Concat(["/opt/homebrew/bin", "/usr/local/bin", "/usr/bin", "/opt/local/bin", "/snap/bin"]);

        foreach (var path in paths)
        {
            try
            {
                var candidate = Path.Combine(path, exe);
                if (File.Exists(candidate))
                    return candidate;
            }
            catch (ArgumentException)
            {
            }
        }
        return null;
    }
}
