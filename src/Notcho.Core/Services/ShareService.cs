using System.Security.Cryptography;
using Microsoft.Extensions.Logging;
using Shiny;
using Shiny.Net.HttpServer.Ssh;
using Notcho.Deck.Server;
using Notcho.Platform;
using Notcho.Services.Deck;
using Notcho.Share.Server;

namespace Notcho.Services;

/// <summary>
/// The Share tab: a folder on this computer shared over the local network (HTTPS, with the same certificate
/// as the deck's Remote) and, on request, through a public link. Read only, or read and write; with an access
/// code typed into the share's own page, or open to anyone with the address.
/// </summary>
/// <remarks>
/// Never on at launch: sharing starts when it's asked for and stops when Notcho quits. The folder, the
/// read/write choice and the code apply at once while it's on - nobody has to reconnect - and a new code
/// signs out everyone who entered the old one.
/// </remarks>
[Singleton]
public sealed class ShareService : IDisposable
{
    /// <summary>No 0/O or 1/I/L: read off a notch and typed on a phone.</summary>
    const string CodeAlphabet = "ABCDEFGHJKMNPQRSTUVWXYZ23456789";

    readonly AppSettings settings;
    readonly IFileDialogs dialogs;
    readonly IClipboardWatcher clipboard;
    readonly IDispatcher dispatcher;
    readonly DeckRemote remote;
    readonly ILogger logger;
    readonly ShareServerOptions options;
    readonly ShareServer server;
    CancellationTokenSource? tunnelCancel;
    bool busy;

    public ShareService(AppSettings settings, IFileDialogs dialogs, IClipboardWatcher clipboard, IDispatcher dispatcher, DeckRemote remote, ILoggerFactory loggers)
    {
        this.settings = settings;
        this.dialogs = dialogs;
        this.clipboard = clipboard;
        this.dispatcher = dispatcher;
        this.remote = remote;
        this.logger = loggers.CreateLogger<ShareService>();
        if (String.IsNullOrEmpty(settings.ShareCode))
            settings.ShareCode = NewCodeText();

        this.options = new ShareServerOptions
        {
            Folder = settings.ShareFolder,
            AllowWrite = settings.ShareAllowWrite,
            // Unfinished uploads wait here, out of the shared folder, until they're whole.
            UploadsDirectory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Notcho", "Share Uploads"),
            Logger = this.logger,
            LoggerFactory = loggers
        };
        this.server = new ShareServer(this.options);
        this.server.SetAccessCode(settings.ShareUseCode ? settings.ShareCode : null);
        this.server.Changed += (_, _) => this.dispatcher.Dispatch(this.RaiseChanged);
    }

    /// <summary>On or off, the addresses, the tunnel, or an option changed: the tab's controls change. On the UI thread.</summary>
    public event EventHandler? Changed;

    public ShareActivity Activity => this.server.Activity;

    /// <summary>How long after their last request someone still counts as on the share.</summary>
    static readonly TimeSpan OnShareFor = TimeSpan.FromMinutes(2);

    /// <summary>Who's on the share and how fast files are moving, while sharing and someone is; otherwise null.</summary>
    public ShareGlance? Glance
    {
        get
        {
            if (!this.IsRunning)
                return null;
            var glance = this.server.Activity.Glance(OnShareFor);
            return glance.People > 0 ? glance : null;
        }
    }

    public bool IsRunning => this.server.Status == ShareServerStatus.Running;

    /// <summary>Starting or stopping, or choosing a folder: the button waits.</summary>
    public bool IsBusy => this.busy || this.server.Status == ShareServerStatus.Starting;

    public string? Error => this.server.Error;

    public string Folder => this.settings.ShareFolder;

    public string FolderName => String.IsNullOrEmpty(this.Folder) ? "No folder chosen" : Path.GetFileName(this.Folder.TrimEnd(Path.DirectorySeparatorChar)) is { Length: > 0 } name ? name : this.Folder;

    public bool AllowWrite => this.settings.ShareAllowWrite;

    public bool UseCode => this.settings.ShareUseCode;

    /// <summary>The access code, as shown: "K7QM-3XPA".</summary>
    public string Code => this.settings.ShareCode;

    /// <summary>The address on the local network, while sharing: this computer's address and the share's port.</summary>
    public string? LocalUrl
    {
        get
        {
            if (!this.IsRunning || this.server.Port is not { } port)
                return null;
            var address = DeckNetwork.LanAddresses().FirstOrDefault()?.Address.ToString() ?? "localhost";
            return $"{(this.server.IsHttps ? "https" : "http")}://{address}:{port}/";
        }
    }

    public bool IsHttps => this.server.IsHttps;

    public string? PublicUrl => this.server.PublicUrl;

    public QuickTunnelState TunnelState => this.server.TunnelState;

    /// <summary>The tunnel's trouble, in its own words, when it couldn't open or dropped.</summary>
    public string? TunnelError => this.server.TunnelError;

    // ---------------------------------------------------------------------------------------------

    /// <summary>Starts sharing, asking for a folder first if there isn't one (or it's gone).</summary>
    public async Task StartAsync()
    {
        if (this.IsRunning || this.busy)
            return;
        this.busy = true;
        this.RaiseChanged();
        try
        {
            if (!Directory.Exists(this.Folder) && !await this.PickFolderAsync())
                return;
            this.options.Folder = this.Folder;
            this.options.AllowWrite = this.AllowWrite;
            // Off the UI thread: reading the keychain can wait on the system asking whether Notcho may.
            this.options.Certificate = await Task.Run(this.remote.EnsureCertificate);
            await this.server.StartAsync();
        }
        catch (Exception ex)
        {
            this.logger.LogError(ex, "Sharing couldn't start");
        }
        finally
        {
            this.busy = false;
            this.RaiseChanged();
        }
    }

    public async Task StopAsync()
    {
        this.tunnelCancel?.Cancel();
        this.busy = true;
        this.RaiseChanged();
        try
        {
            await this.server.StopAsync();
        }
        finally
        {
            this.busy = false;
            this.RaiseChanged();
        }
    }

    /// <summary>Asks for a folder to share; a different one applies at once while sharing. False when cancelled.</summary>
    public async Task<bool> ChooseFolderAsync()
    {
        if (this.busy)
            return false;
        this.busy = true;
        this.RaiseChanged();
        try
        {
            return await this.PickFolderAsync();
        }
        finally
        {
            this.busy = false;
            this.RaiseChanged();
        }
    }

    async Task<bool> PickFolderAsync()
    {
        var chosen = await this.dialogs.PickFolderAsync("Choose a folder to share");
        if (String.IsNullOrEmpty(chosen) || !Directory.Exists(chosen))
            return false;
        this.settings.ShareFolder = chosen;
        this.options.Folder = chosen;
        return true;
    }

    public void SetAllowWrite(bool allow)
    {
        this.settings.ShareAllowWrite = allow;
        this.options.AllowWrite = allow;
        this.RaiseChanged();
    }

    public void ToggleCode()
    {
        this.settings.ShareUseCode = !this.UseCode;
        this.server.SetAccessCode(this.UseCode ? this.Code : null);
        this.RaiseChanged();
    }

    /// <summary>A new access code: anyone who entered the old one has to enter this one.</summary>
    public void NewCode()
    {
        this.settings.ShareCode = NewCodeText();
        if (this.UseCode)
            this.server.SetAccessCode(this.Code);
        this.RaiseChanged();
    }

    /// <summary>Opens the public link, or closes it.</summary>
    public void ToggleTunnel()
    {
        if (this.TunnelState == QuickTunnelState.Stopped || this.TunnelState == QuickTunnelState.Failed)
            _ = this.OpenTunnelAsync();
        else
            _ = this.CloseTunnelAsync();
    }

    async Task OpenTunnelAsync()
    {
        if (!this.IsRunning)
            return;
        this.tunnelCancel?.Cancel();
        var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        this.tunnelCancel = cancel;
        try
        {
            await this.server.StartTunnelAsync(cancel.Token);
        }
        catch (OperationCanceledException)
        {
            await this.server.StopTunnelAsync();
        }
        this.RaiseChanged();
    }

    async Task CloseTunnelAsync()
    {
        this.tunnelCancel?.Cancel();
        await this.server.StopTunnelAsync();
        this.RaiseChanged();
    }

    /// <summary>
    /// Puts an invitation on the clipboard, ready to paste into a message: the folder, the address, the code
    /// when there is one, and what the person can do. Not concealed: it's meant to be sent.
    /// </summary>
    /// <param name="isPublic">The public link rather than this network's address.</param>
    public void Copy(string? url, bool isPublic)
    {
        if (!String.IsNullOrEmpty(url))
            this.clipboard.SetText(this.Invitation(url, isPublic));
    }

    /// <summary>The words <see cref="Copy"/> puts on the clipboard, for these settings.</summary>
    public string Invitation(string url, bool isPublic)
    {
        var lines = new List<string>
        {
            $"I'm sharing a folder with you: \"{this.FolderName}\".",
            "",
            $"Open it here: {url}"
        };
        lines.Add(this.UseCode ? $"Access code: {this.Code}" : "No code needed: the link is all you need.");
        lines.Add("");
        lines.Add(this.AllowWrite
            ? "You can download files, and upload your own (big uploads pick up where they left off if the connection drops)."
            : "You can download anything in it. If a big download stops part way, your browser can resume it.");
        if (isPublic)
            lines.Add("The link works from anywhere, for as long as I'm sharing.");
        else
        {
            lines.Add("The link works on the same network as me (the same Wi-Fi).");
            if (this.IsHttps)
                lines.Add("Your browser may say the connection isn't private the first time. That's this computer's own certificate, so it's fine to continue.");
        }
        return String.Join(Environment.NewLine, lines);
    }

    void RaiseChanged() => this.Changed?.Invoke(this, EventArgs.Empty);

    static string NewCodeText()
    {
        var chars = Enumerable.Range(0, 8).Select(_ => CodeAlphabet[RandomNumberGenerator.GetInt32(CodeAlphabet.Length)]).ToArray();
        return $"{new string(chars, 0, 4)}-{new string(chars, 4, 4)}";
    }

    public void Dispose()
    {
        this.tunnelCancel?.Cancel();
        _ = this.server.DisposeAsync().AsTask();
    }
}
