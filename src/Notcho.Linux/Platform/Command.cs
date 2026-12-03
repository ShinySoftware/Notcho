using System.Diagnostics;

namespace Notcho.Linux;

/// <summary>Runs the small desktop tools the head leans on (pactl, xdg-open, canberra-gtk-play).</summary>
static class Command
{
    /// <summary>Runs a tool to the end and returns what it printed, or null when it's missing or failed.</summary>
    public static string? Read(string file, params string[] args) => Read(TimeSpan.FromSeconds(2), file, args);

    /// <summary>
    /// Runs a tool that may take longer (ddcutil, which waits on monitors over DDC/CI) for up to
    /// <paramref name="timeout"/>. Only ever called off the main thread.
    /// </summary>
    public static string? Read(TimeSpan timeout, string file, params string[] args)
    {
        try
        {
            using var process = Process.Start(Info(file, true, args));
            if (process == null)
                return null;

            // Read alongside the wait, so a tool that hangs without closing its output is still given up on.
            var output = process.StandardOutput.ReadToEndAsync();
            // A hung tool would hang the main thread; none of these take more than a moment.
            if (!process.WaitForExit(timeout) || !output.Wait(timeout))
            {
                process.Kill();
                return null;
            }
            return process.ExitCode == 0 ? output.Result : null;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Starts a tool and leaves it to finish on its own. False when it couldn't be started.</summary>
    public static bool Start(string file, params string[] args)
    {
        try
        {
            // Not redirected: nobody reads it, and a full pipe would stall the tool.
            using var process = Process.Start(Info(file, false, args));
            return process != null;
        }
        catch
        {
            return false;
        }
    }

    public static ProcessStartInfo Info(string file, bool redirect, params string[] args)
    {
        var info = new ProcessStartInfo(file)
        {
            RedirectStandardOutput = redirect,
            UseShellExecute = false
        };
        // Untranslated, so "Mute: yes" reads the same in every locale.
        info.Environment["LC_ALL"] = "C";
        foreach (var arg in args)
            info.ArgumentList.Add(arg);
        return info;
    }
}
