using System.Text.RegularExpressions;

namespace Notcho.Platform;

/// <summary>
/// Writes the system's hosts file, which only an administrator may change: the Hosts chip reads it as anyone can, and
/// hands its new contents to this to put in place, behind the system's own password or consent prompt. One per head;
/// a head without one leaves the Hosts tab read only.
/// </summary>
public interface IHostsWriter
{
    /// <summary>The hosts file itself: <c>/etc/hosts</c>, or <c>%SystemRoot%\System32\drivers\etc\hosts</c> on Windows.</summary>
    string HostsPath { get; }

    /// <summary>
    /// Where the file as it was before each write is kept, beside it (<c>hosts.notcho-backup</c>), so the last change can
    /// always be undone, by Notcho or by hand.
    /// </summary>
    string BackupPath { get; }

    /// <summary>
    /// Asks for administrator rights and, with them, puts the new file in place: only when the hosts file still holds
    /// what was read (another editor's change is never written over), copying it to <see cref="BackupPath"/> first, and
    /// flushing the DNS cache after when asked. Never throws: how it went is in the result.
    /// </summary>
    Task<HostsWriteResult> WriteAsync(HostsWriteRequest request);
}

/// <summary>One write of the hosts file.</summary>
/// <param name="NewFile">A file holding the new contents, readable by an administrator.</param>
/// <param name="ReadFile">
/// A file holding the hosts file as it was read, compared with the hosts file under the administrator's rights just
/// before it's replaced; a path that doesn't exist when there was no hosts file.
/// </param>
/// <param name="FlushDns">Flush the system's DNS cache after, so the change takes at once.</param>
/// <param name="Prompt">What the password prompt says, where the system lets an app say it (macOS).</param>
public sealed record HostsWriteRequest(string NewFile, string ReadFile, bool FlushDns, string Prompt);

/// <summary>How a write went.</summary>
public enum HostsWriteOutcome
{
    /// <summary>The new file is in place.</summary>
    Written,
    /// <summary>The hosts file had changed since it was read, so nothing was written.</summary>
    ChangedOnDisk,
    /// <summary>The password or consent prompt was dismissed.</summary>
    Cancelled,
    /// <summary>It couldn't be written; the result's detail says why, when the system said.</summary>
    Failed
}

/// <summary>How a write went, and why it failed when it did.</summary>
public sealed record HostsWriteResult(HostsWriteOutcome Outcome, string? Detail = null);

/// <summary>
/// The scripts the heads run with administrator rights to put a new hosts file in place: the same steps everywhere, kept
/// here so they can be tried against files in a temp folder rather than the real hosts file. Each takes the new file,
/// the file as it was read, the hosts file, its backup and <c>1</c> to flush the DNS cache, and exits with one of the
/// codes below.
/// </summary>
public static class HostsScripts
{
    /// <summary>Written.</summary>
    public const int Done = 0;
    /// <summary>The new file wasn't there to copy.</summary>
    public const int NoNewFile = 3;
    /// <summary>The backup couldn't be written.</summary>
    public const int BackupFailed = 4;
    /// <summary>The new file couldn't be copied over the hosts file.</summary>
    public const int CopyFailed = 5;
    /// <summary>The hosts file isn't what was read: another editor changed it.</summary>
    public const int Changed = 6;

    /// <summary>The usual name of the backup, beside the hosts file.</summary>
    public const string BackupName = "hosts.notcho-backup";

    /// <summary>macOS's own way to flush its DNS cache: the directory service's cache, then mDNSResponder's.</summary>
    public const string MacFlush = "dscacheutil -flushcache; killall -HUP mDNSResponder";

    /// <summary>systemd-resolved's cache, where there is one; other resolvers on Linux keep no cache to flush.</summary>
    public const string LinuxFlush = "if command -v resolvectl >/dev/null 2>&1; then resolvectl flush-caches; fi";

    /// <summary>
    /// The POSIX shell script for macOS and Linux, run as <c>sh -c script sh new read hosts backup flush</c>. Copying
    /// over the hosts file (rather than moving a new one in) keeps its owner, mode and, on a Mac, the <c>/etc</c> link.
    /// </summary>
    /// <param name="flush">The commands that flush the DNS cache; failures there don't fail the write.</param>
    public static string Unix(string flush) => $$"""
        new="$1"; read="$2"; hosts="$3"; backup="$4"
        [ -f "$new" ] || exit {{NoNewFile}}
        if [ -f "$hosts" ]; then
          [ -f "$read" ] || exit {{Changed}}
          cmp -s "$read" "$hosts" || exit {{Changed}}
          cp -p "$hosts" "$backup" || exit {{BackupFailed}}
          cp "$new" "$hosts" || exit {{CopyFailed}}
        else
          [ -f "$read" ] && exit {{Changed}}
          cp "$new" "$hosts" || exit {{CopyFailed}}
          chmod 644 "$hosts"
        fi
        if [ "$5" = 1 ]; then
          { {{flush}}; } >/dev/null 2>&1
        fi
        exit {{Done}}
        """;

    /// <summary>
    /// The batch script for Windows, run elevated as <c>cmd /d /s /c ""script" "new" "read" "hosts" "backup" "flush""</c>.
    /// <c>fc /b</c> compares the files byte for byte; <c>copy /b</c> copies them as bytes, not text.
    /// </summary>
    public const string Windows = """
        @echo off
        if not exist "%~1" exit /b 3
        if exist "%~3" (
          if not exist "%~2" exit /b 6
          fc /b "%~2" "%~3" >nul 2>&1 || exit /b 6
          copy /b /y "%~3" "%~4" >nul 2>&1 || exit /b 4
        ) else (
          if exist "%~2" exit /b 6
        )
        copy /b /y "%~1" "%~3" >nul 2>&1 || exit /b 5
        if "%~5"=="1" ipconfig /flushdns >nul 2>&1
        exit /b 0
        """;

    /// <summary>What a script's exit code means for the write.</summary>
    public static HostsWriteResult Outcome(int code, string? detail = null) => code switch
    {
        Done => new(HostsWriteOutcome.Written),
        Changed => new(HostsWriteOutcome.ChangedOnDisk),
        _ => new(HostsWriteOutcome.Failed, detail is { Length: > 0 } ? detail : $"exit {code}")
    };

    /// <summary>
    /// The number at the end of an <c>osascript</c> error ("execution error: … (6)"): a <c>do shell script</c>'s exit code,
    /// or AppleScript's own error (-128 for a prompt that was cancelled). Null when there's none.
    /// </summary>
    public static int? AppleScriptStatus(string error)
    {
        var match = Regex.Match(error, @"\((-?\d+)\)\s*$");
        return match.Success && Int32.TryParse(match.Groups[1].Value, out var status) ? status : null;
    }

    /// <summary>What an <c>osascript</c> run that wrote the hosts file came to, from its exit code and what it printed.</summary>
    public static HostsWriteResult FromAppleScript(int exitCode, string error)
    {
        if (exitCode == 0)
            return new(HostsWriteOutcome.Written);
        var status = AppleScriptStatus(error);
        if (status == -128)
            return new(HostsWriteOutcome.Cancelled);
        var detail = error.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).LastOrDefault();
        return status is { } code && code > 0 ? Outcome(code, detail) : new(HostsWriteOutcome.Failed, detail);
    }
}
