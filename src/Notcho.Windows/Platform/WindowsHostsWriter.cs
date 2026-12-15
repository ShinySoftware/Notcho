using System.ComponentModel;
using System.Diagnostics;
using Shiny;
using Notcho.Platform;

namespace Notcho.Windows;

/// <summary>
/// Writes the hosts file through an elevated <c>cmd</c> (the <c>runas</c> verb, which shows UAC's consent prompt) running
/// <see cref="HostsScripts.Windows"/> from a temp file, <c>ipconfig /flushdns</c> included, so consent is asked once.
/// Its exit code is read back; nothing else can be, as an elevated process can't have its output redirected.
/// </summary>
[Singleton]
sealed class WindowsHostsWriter : IHostsWriter
{
    /// <summary>ERROR_CANCELLED: the UAC prompt was dismissed.</summary>
    const int Cancelled = 1223;

    public string HostsPath { get; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "drivers", "etc", "hosts");

    public string BackupPath => Path.Combine(Path.GetDirectoryName(this.HostsPath)!, HostsScripts.BackupName);

    public async Task<HostsWriteResult> WriteAsync(HostsWriteRequest request)
    {
        var script = Path.Combine(Path.GetDirectoryName(request.NewFile)!, "write-hosts.cmd");
        try
        {
            await File.WriteAllTextAsync(script, HostsScripts.Windows.ReplaceLineEndings("\r\n")).ConfigureAwait(false);
            // /s: cmd drops only the outer quotes, so every quoted path inside stays whole.
            var info = new ProcessStartInfo("cmd.exe")
            {
                UseShellExecute = true,
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Hidden,
                Arguments = $"/d /s /c \"\"{script}\" \"{request.NewFile}\" \"{request.ReadFile}\" \"{this.HostsPath}\" \"{this.BackupPath}\" {(request.FlushDns ? "1" : "0")}\""
            };
            using var process = Process.Start(info);
            if (process == null)
                return new HostsWriteResult(HostsWriteOutcome.Failed, "cmd");
            await process.WaitForExitAsync().ConfigureAwait(false);
            return HostsScripts.Outcome(process.ExitCode);
        }
        catch (Win32Exception e) when (e.NativeErrorCode == Cancelled)
        {
            return new HostsWriteResult(HostsWriteOutcome.Cancelled);
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            return new HostsWriteResult(HostsWriteOutcome.Failed, e.Message);
        }
    }
}
