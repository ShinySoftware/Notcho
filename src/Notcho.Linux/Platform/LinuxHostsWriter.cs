using System.Diagnostics;
using Shiny;
using Notcho.Platform;

namespace Notcho.Linux;

/// <summary>
/// Writes <c>/etc/hosts</c> through <c>pkexec</c>, polkit's way for a desktop app to run one command as root behind the
/// desktop's own password prompt, running <see cref="HostsScripts.Unix"/> with systemd-resolved's cache flushed in the
/// same call where there is one.
/// </summary>
[Singleton]
sealed class LinuxHostsWriter : IHostsWriter
{
    /// <summary>pkexec's exit code when the prompt was dismissed or the person isn't allowed.</summary>
    const int NotAuthorized = 126;
    /// <summary>pkexec's exit code when there's no polkit agent to ask with, or it failed itself.</summary>
    const int NoAgent = 127;

    public string HostsPath => "/etc/hosts";

    public string BackupPath => "/etc/" + HostsScripts.BackupName;

    public async Task<HostsWriteResult> WriteAsync(HostsWriteRequest request)
    {
        var pkexec = new[] { "/usr/bin/pkexec", "/bin/pkexec" }.FirstOrDefault(File.Exists);
        if (pkexec == null)
            return new HostsWriteResult(HostsWriteOutcome.Failed, "pkexec isn't installed");
        try
        {
            var info = new ProcessStartInfo(pkexec) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
            string[] args = ["/bin/sh", "-c", HostsScripts.Unix(HostsScripts.LinuxFlush), "sh", request.NewFile, request.ReadFile, this.HostsPath, this.BackupPath, request.FlushDns ? "1" : "0"];
            foreach (var arg in args)
                info.ArgumentList.Add(arg);
            using var process = Process.Start(info);
            if (process == null)
                return new HostsWriteResult(HostsWriteOutcome.Failed, "pkexec");
            var output = process.StandardOutput.ReadToEndAsync();
            var error = process.StandardError.ReadToEndAsync();
            await process.WaitForExitAsync().ConfigureAwait(false);
            await output.ConfigureAwait(false);
            var detail = (await error.ConfigureAwait(false)).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).LastOrDefault();
            return process.ExitCode switch
            {
                NotAuthorized => new HostsWriteResult(HostsWriteOutcome.Cancelled),
                NoAgent => new HostsWriteResult(HostsWriteOutcome.Failed, detail ?? "pkexec"),
                var code => HostsScripts.Outcome(code, detail)
            };
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return new HostsWriteResult(HostsWriteOutcome.Failed, e.Message);
        }
    }
}
