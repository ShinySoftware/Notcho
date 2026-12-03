using System.Diagnostics;
using Microsoft.Extensions.Logging;
using Shiny;
using Notcho.Platform;

namespace Notcho.Services.Deck;

/// <summary>
/// The deck's launcher on every platform, through each one's own opener: <c>open</c> and <c>shortcuts</c>
/// on macOS, the shell on Windows, <c>xdg-open</c> on Linux. Processes always get an argument list, never a
/// command line put together from text, so nothing in a path or an argument is ever run as a command.
/// </summary>
[Singleton]
public sealed class DeckLauncher : IDeckLauncher
{
    readonly ILogger<DeckLauncher> logger;
    readonly DeckLauncherLocalized l;

    public DeckLauncher(ILogger<DeckLauncher> logger, Notcho.Services.Deck.DeckLauncherLocalized l)
    {
        this.logger = logger;
        this.l = l;
    }

    public bool HasShortcuts => OperatingSystem.IsMacOS();

    public string ScriptKind => OperatingSystem.IsWindows() ? this.l.WindowsScripts : OperatingSystem.IsMacOS() ? "zsh" : "sh";

    public void OpenUrl(Uri url)
    {
        if (url.Scheme is "file" or "javascript")
            throw new InvalidOperationException(this.l.BadAddressKind);
        this.Open(url.AbsoluteUri);
    }

    public void Open(string target)
    {
        if (OperatingSystem.IsWindows())
        {
            using var process = Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
            return;
        }

        var opener = OperatingSystem.IsMacOS() ? "/usr/bin/open" : "xdg-open";
        using var started = this.Start(opener, [target]);
    }

    public async Task RunShortcutAsync(string name, CancellationToken cancellationToken)
    {
        if (!this.HasShortcuts)
            throw new PlatformNotSupportedException(this.l.ShortcutsMacOnly);
        await this.RunAsync("/usr/bin/shortcuts", ["run", name], TimeSpan.FromMinutes(5), cancellationToken);
    }

    public Task RunScriptAsync(string path, IReadOnlyList<string> arguments, TimeSpan timeout, CancellationToken cancellationToken)
    {
        if (!File.Exists(path))
            throw new FileNotFoundException(this.l.ScriptGone, path);

        if (OperatingSystem.IsWindows())
        {
            var extension = Path.GetExtension(path).ToLowerInvariant();
            return extension switch
            {
                ".ps1" => this.RunAsync("powershell.exe", ["-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File", path, .. arguments], timeout, cancellationToken),
                ".bat" or ".cmd" => this.RunAsync("cmd.exe", ["/c", path, .. arguments], timeout, cancellationToken),
                _ => this.RunAsync(path, arguments, timeout, cancellationToken)
            };
        }

        var shell = OperatingSystem.IsMacOS() ? "/bin/zsh" : "/bin/sh";
        return this.RunAsync(shell, [path, .. arguments], timeout, cancellationToken);
    }

    async Task RunAsync(string program, IReadOnlyList<string> arguments, TimeSpan timeout, CancellationToken cancellationToken)
    {
        using var process = this.Start(program, arguments, capture: true);
        var error = process.StandardError.ReadToEndAsync(cancellationToken);
        var output = process.StandardOutput.ReadToEndAsync(cancellationToken);

        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(timeout);
        try
        {
            await process.WaitForExitAsync(limit.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException(this.l.TimedOutFormat(timeout.TotalSeconds.ToString("0")));
        }

        var stderr = (await error).Trim();
        this.logger.LogInformation("{Program} exited {Code}: {Output}", Path.GetFileName(program), process.ExitCode, (await output).Trim());
        if (process.ExitCode != 0)
            throw new InvalidOperationException(stderr.Length > 0 ? stderr.Split('\n')[^1] : this.l.ExitCodeFormat(process.ExitCode));
    }

    Process Start(string program, IReadOnlyList<string> arguments, bool capture = false)
    {
        var info = new ProcessStartInfo(program)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardError = capture,
            RedirectStandardOutput = capture
        };
        foreach (var argument in arguments)
            info.ArgumentList.Add(argument);
        return Process.Start(info) ?? throw new InvalidOperationException(this.l.DidntStartFormat(Path.GetFileName(program)));
    }
}
