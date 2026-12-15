using System.Diagnostics;
using Shiny;
using Notcho.Platform;

namespace Notcho.MacOS;

/// <summary>
/// Writes <c>/etc/hosts</c> as macOS lets an app: <c>do shell script … with administrator privileges</c>, which shows the
/// system's own password prompt (as Trust in the tray does for an app installed for all users), running
/// <see cref="HostsScripts.Unix"/> with the DNS cache flushed in the same call, so the password is asked once.
/// </summary>
[Singleton]
sealed class MacHostsWriter : IHostsWriter
{
    public string HostsPath => "/etc/hosts";

    public string BackupPath => "/etc/" + HostsScripts.BackupName;

    public async Task<HostsWriteResult> WriteAsync(HostsWriteRequest request)
    {
        // Every value goes in as an argument and is quoted by AppleScript itself, never pasted into the script.
        string[] args =
        [
            "-e", "on run argv",
            "-e", "set command to \"/bin/sh -c \" & quoted form of item 1 of argv & \" sh\"",
            "-e", "repeat with i from 2 to 6",
            "-e", "set command to command & \" \" & quoted form of item i of argv",
            "-e", "end repeat",
            "-e", "do shell script command with prompt (item 7 of argv) with administrator privileges",
            "-e", "end run",
            HostsScripts.Unix(HostsScripts.MacFlush),
            request.NewFile, request.ReadFile, this.HostsPath, this.BackupPath, request.FlushDns ? "1" : "0",
            request.Prompt
        ];
        try
        {
            var info = new ProcessStartInfo("/usr/bin/osascript") { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
            foreach (var arg in args)
                info.ArgumentList.Add(arg);
            using var process = Process.Start(info);
            if (process == null)
                return new HostsWriteResult(HostsWriteOutcome.Failed, "osascript");
            var output = process.StandardOutput.ReadToEndAsync();
            var error = process.StandardError.ReadToEndAsync();
            await process.WaitForExitAsync().ConfigureAwait(false);
            await output.ConfigureAwait(false);
            return HostsScripts.FromAppleScript(process.ExitCode, await error.ConfigureAwait(false));
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return new HostsWriteResult(HostsWriteOutcome.Failed, e.Message);
        }
    }
}
