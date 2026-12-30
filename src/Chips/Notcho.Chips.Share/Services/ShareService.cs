using System.Globalization;
using System.Security.Cryptography;
using Microsoft.Extensions.Logging;
using Shiny;
using Shiny.Net.HttpServer.Ssh;
using Notcho.Deck.Server;
using Notcho.Platform;
using Notcho.Share.Server;

namespace Notcho.Services;

/// <summary>
/// The Share tab: a folder on this computer shared over the local network (HTTPS, with the same certificate
/// as the deck's Remote) and, on request, through a public link. Read only, or read and write; with an access
/// code typed into the share's own page, or open to anyone with the address. Or, in place of the folder, a set of
/// files (the tray's, or picked on the tab), read only, each served from where it is; or, where the head has one
/// (<see cref="IPhotoLibrary"/>), the photo library, all of it or the albums picked, always read only.
/// </summary>
/// <remarks>
/// <para>
/// Never on at launch: sharing starts when it's asked for and stops when Notcho quits. The folder, the
/// read/write choice and the code apply at once while it's on - nobody has to reconnect - and a new code
/// signs out everyone who entered the old one.
/// </para>
/// <para>
/// One thing is shared at a time, the folder, the set or the photo library, and moving between them is a tap that
/// applies at once. Photos access is asked for only when the person picks Photos (or starts sharing with it picked),
/// never at launch. Not
/// both together: the folder may be open to writing while a set never is, the page and the invitation name one thing,
/// and handing out a few files shouldn't also hand out whatever folder was shared last week.
/// </para>
/// </remarks>
[Singleton]
public sealed class ShareService : IChipLifecycle, IFileShare, IDisposable
{
    /// <summary>No 0/O or 1/I/L: read off a notch and typed on a phone.</summary>
    const string CodeAlphabet = "ABCDEFGHJKMNPQRSTUVWXYZ23456789";

    readonly ShareSettings settings;
    readonly IFileDialogs dialogs;
    readonly IClipboardWatcher clipboard;
    readonly IDispatcher dispatcher;
    /// <summary>The computer's certificate, from the Deck chip; without it the share is served over HTTP.</summary>
    readonly IComputerCertificate? certificate;
    readonly ILogger logger;
    readonly TimeProvider time;
    /// <summary>The public link being timed, and when it opened: a new address (the tunnel came back) starts the hour again.</summary>
    (string Url, DateTimeOffset Opened)? publicLink;
    readonly ShareServiceLocalized l;
    readonly ShareServerOptions options;
    readonly ShareServer server;
    /// <summary>The set of files, kept whether or not it's what's shared, so going back to it is one tap.</summary>
    readonly ShareFileSet files;
    /// <summary>The head's photo library, where it has one Notcho can read; null elsewhere, and Photos isn't offered.</summary>
    readonly IPhotoLibrary? library;
    /// <summary>The library as the server shares it, kept whether or not it's what's shared, as the set is.</summary>
    readonly SharePhotos? photos;
    /// <summary>The library's albums, read once access is given and Photos is picked, for the tab to pick from.</summary>
    IReadOnlyList<PhotoAlbum> albums = [];
    bool albumsRead;
    bool readingAlbums;
    /// <summary>Why Photos can't be shared: access not given. Shown where the server's own trouble would be.</summary>
    string? photosProblem;
    CancellationTokenSource? tunnelCancel;
    bool busy;

    public ShareService(ShareSettings settings, IFileDialogs dialogs, IClipboardWatcher clipboard, IDispatcher dispatcher, IEnumerable<IComputerCertificate> certificates, ILoggerFactory loggers, TimeProvider time, Notcho.Services.ShareServiceLocalized l, IEnumerable<IPhotoLibrary> libraries)
    {
        this.settings = settings;
        this.l = l;
        this.dialogs = dialogs;
        this.clipboard = clipboard;
        this.dispatcher = dispatcher;
        this.certificate = certificates.FirstOrDefault();
        this.logger = loggers.CreateLogger<ShareService>();
        this.time = time;
        if (String.IsNullOrEmpty(settings.ShareCode))
            settings.ShareCode = NewCodeText();
        // Files moved or deleted since are left out.
        this.files = new ShareFileSet(settings.ShareFiles);
        this.files.Changed += (_, _) => settings.ShareFiles = this.files.Paths;
        this.library = libraries.FirstOrDefault(library => library.IsSupported);
        this.photos = this.library == null ? null : new SharePhotos(new PhotoLibrarySource(this.library), time) { Name = l.Photos };
        this.ApplyAlbums();

        this.options = new ShareServerOptions
        {
            Folder = settings.ShareFolder,
            AllowWrite = settings.ShareAllowWrite,
            Files = this.SharesFiles ? this.files : null,
            Photos = this.SharesPhotos ? this.photos : null,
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

    public string? Error => this.server.Error ?? this.photosProblem;

    public string Folder => this.settings.ShareFolder;

    public string FolderName => String.IsNullOrEmpty(this.Folder) ? this.l.NoFolderChosen : Path.GetFileName(this.Folder.TrimEnd(Path.DirectorySeparatorChar)) is { Length: > 0 } name ? name : this.Folder;

    public bool AllowWrite => this.settings.ShareAllowWrite;

    /// <summary>Visitors may upload, make folders and delete: only in a folder shared read and write.</summary>
    public bool CanWrite => this.AllowWrite && !this.SharesFiles && !this.SharesPhotos;

    /// <summary>The set of files is what's shared (or would be, once sharing starts), rather than the folder.</summary>
    public bool SharesFiles => this.settings.ShareFilesOn && !this.SharesPhotos;

    /// <summary>The head has a photo library Notcho can read, so Photos is offered.</summary>
    public bool CanSharePhotos => this.photos != null;

    /// <summary>The photo library is what's shared (or would be, once sharing starts), rather than the folder or the set.</summary>
    public bool SharesPhotos => this.photos != null && this.settings.SharePhotosOn;

    /// <summary>What the system says about reading the photo library now; denied where there's none.</summary>
    public PhotoAccess PhotoAccess => this.library?.Access ?? PhotoAccess.Denied;

    /// <summary>Notcho may read the photo library: all of it, or the part the person allowed.</summary>
    public bool HasPhotoAccess => this.PhotoAccess is PhotoAccess.Authorized or PhotoAccess.Limited;

    /// <summary>The library's albums, once they've been read: All Photos, Favorites, the person's own, then the system's.</summary>
    public IReadOnlyList<PhotoAlbum> Albums => this.albums;

    /// <summary>The albums are being read: the tab says so rather than that there are none.</summary>
    public bool ReadingAlbums => this.readingAlbums;

    /// <summary>The albums picked, by id; empty for every album.</summary>
    public IReadOnlyList<string> PickedAlbums => this.settings.SharePhotoAlbums;

    /// <summary>Every album is shared, rather than a chosen few.</summary>
    public bool AllAlbums => this.PickedAlbums.Count == 0;

    /// <summary>The set of files, in the order added, leaving out any that have been moved or deleted.</summary>
    public IReadOnlyList<ShareSetItem> Files => this.files.Items.Where(i => i.Exists).ToList();

    /// <summary>
    /// The tab shows the address as a QR code, for a phone to scan, in place of the activity. Not kept: it's on after
    /// files are shared from the tray, and the tab's button turns it on and off.
    /// </summary>
    public bool ShowingCode { get; private set; }

    /// <summary>What's shared, in a few words: the folder's name, "3 files", "Photos", or the one album's name.</summary>
    public string SharedName => this.SharesPhotos
        ? this.PhotosName
        : this.SharesFiles
        ? (this.Files.Count == 1 ? this.Files[0].Name : this.l.FilesCountFormat(this.Files.Count))
        : this.FolderName;

    /// <summary>The photo library's name on the page and in the invitation: the album's, when only one is picked, else "Photos".</summary>
    string PhotosName
    {
        get
        {
            var picked = this.PickedAlbums;
            var one = picked.Count == 1 ? this.albums.FirstOrDefault(a => a.Id == picked[0]) : null;
            return one?.Name ?? this.l.Photos;
        }
    }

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
            this.files.Prune();
            // Photos picked without access yet: asked for now, and nothing starts without it.
            if (this.SharesPhotos && !await this.EnsurePhotoAccessAsync())
                return;
            this.photos?.Refresh();
            if (this.SharesFiles && this.files.Count == 0 && !await this.PickFilesAsync())
                return;
            if (!this.SharesFiles && !this.SharesPhotos && !Directory.Exists(this.Folder) && !await this.PickFolderAsync())
                return;
            this.options.Folder = this.Folder;
            this.options.AllowWrite = this.AllowWrite;
            // Off the UI thread: reading the keychain can wait on the system asking whether Notcho may.
            this.options.Certificate = this.certificate is { } certificate ? await Task.Run(certificate.Ensure) : null;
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
        var chosen = await this.dialogs.PickFolderAsync(this.l.ChooseFolder);
        if (String.IsNullOrEmpty(chosen) || !Directory.Exists(chosen))
            return false;
        this.settings.ShareFolder = chosen;
        this.options.Folder = chosen;
        return true;
    }

    // ---------------------------------------------------------------------------------------------
    // The set of files
    // ---------------------------------------------------------------------------------------------

    /// <inheritdoc/>
    public string Tab => "Share";

    /// <summary>
    /// Shares these files in place of whatever was shared, starting sharing if it wasn't on, with the address shown as a
    /// QR code for a phone to scan. Nothing that's gone is added; with nothing left, nothing changes.
    /// </summary>
    public async Task ShareAsync(IReadOnlyList<string> paths)
    {
        var wanted = paths.Where(p => File.Exists(p) || Directory.Exists(p)).ToList();
        if (wanted.Count == 0)
            return;
        this.files.Replace(wanted);
        this.ShowingCode = true;
        this.Use(ShareSource.Files);
        if (!this.IsRunning)
            await this.StartAsync();
    }

    /// <summary>Asks for files to add to the set (several at once where the system's dialog allows), and shares the set.</summary>
    public async Task AddFilesAsync()
    {
        if (this.busy)
            return;
        this.busy = true;
        this.RaiseChanged();
        try
        {
            if (await this.PickFilesAsync())
                this.Use(ShareSource.Files);
        }
        finally
        {
            this.busy = false;
            this.RaiseChanged();
        }
    }

    async Task<bool> PickFilesAsync()
    {
        var chosen = await this.dialogs.PickFilesAsync(this.l.ChooseFiles);
        this.files.Add(chosen);
        return this.files.Count > 0;
    }

    /// <summary>Takes a file off the set; anyone asking for it after gets a 404.</summary>
    public void RemoveFile(string path)
    {
        this.files.Remove(path);
        this.RaiseChanged();
    }

    /// <summary>Shares the set of files rather than the folder; with no files in it yet, asks for some first.</summary>
    public async Task ShareFilesAsync()
    {
        this.files.Prune();
        if (this.files.Count == 0)
            await this.AddFilesAsync();
        else
            this.Use(ShareSource.Files);
    }

    /// <summary>Shares the folder rather than the set of files; with no folder chosen yet, asks for one first.</summary>
    public async Task ShareFolderAsync()
    {
        if (!Directory.Exists(this.Folder) && !await this.ChooseFolderAsync())
            return;
        this.Use(ShareSource.Folder);
    }

    /// <summary>What's shared: one of the three at a time.</summary>
    enum ShareSource
    {
        Folder,
        Files,
        Photos
    }

    /// <summary>The folder, the set or the photo library, at once: the next request sees it.</summary>
    void Use(ShareSource source)
    {
        this.settings.ShareFilesOn = source == ShareSource.Files;
        this.settings.SharePhotosOn = source == ShareSource.Photos && this.photos != null;
        this.options.Files = this.SharesFiles ? this.files : null;
        this.options.Photos = this.SharesPhotos ? this.photos : null;
        if (!this.SharesPhotos)
            this.photosProblem = null;
        this.RaiseChanged();
    }

    // ---------------------------------------------------------------------------------------------
    // The photo library
    // ---------------------------------------------------------------------------------------------

    /// <summary>
    /// Shares the photo library rather than the folder or the set. Picking it is when access is asked for, the first time;
    /// turned down, Photos stays picked and says why, so the person can allow it in System Settings and come back.
    /// </summary>
    public async Task SharePhotosAsync()
    {
        if (this.photos == null || this.busy)
            return;
        this.Use(ShareSource.Photos);
        if (await this.EnsurePhotoAccessAsync())
            await this.ReadAlbumsAsync();
    }

    /// <summary>Asks for access (the system's prompt, the first time) from the permission's row or the tab's button.</summary>
    public async Task RequestPhotoAccessAsync()
    {
        if (this.library == null)
            return;
        await this.library.RequestAccessAsync();
        this.photosProblem = this.HasPhotoAccess ? null : this.photosProblem;
        if (this.HasPhotoAccess && this.SharesPhotos)
            await this.ReadAlbumsAsync();
        this.dispatcher.Dispatch(this.RaiseChanged);
    }

    /// <summary>
    /// Whether the library may be read, asking first when it's never been asked; false with <see cref="Error"/> saying so
    /// when it may not.
    /// </summary>
    async Task<bool> EnsurePhotoAccessAsync()
    {
        if (this.library == null)
            return false;
        if (this.PhotoAccess == PhotoAccess.NotDetermined)
            await this.library.RequestAccessAsync();
        this.photosProblem = this.HasPhotoAccess ? null : this.l.PhotosNotAllowed;
        this.dispatcher.Dispatch(this.RaiseChanged);
        return this.HasPhotoAccess;
    }

    /// <summary>
    /// Reads the albums for the tab, once, while Photos is picked and may be read. The tab asks as it's built, so they're
    /// there whenever it shows Photos, and never read while it doesn't.
    /// </summary>
    public void EnsureAlbums()
    {
        if (this.albumsRead || this.readingAlbums || !this.SharesPhotos || !this.HasPhotoAccess)
            return;
        _ = this.ReadAlbumsAsync();
    }

    async Task ReadAlbumsAsync()
    {
        if (this.library == null || this.readingAlbums)
            return;
        this.readingAlbums = true;
        try
        {
            this.albums = await Task.Run(() => this.library.GetAlbumsAsync());
        }
        catch (Exception ex)
        {
            this.logger.LogWarning(ex, "The photo library's albums couldn't be read");
        }
        finally
        {
            // Read, or tried: the tab built again for it doesn't ask again, which a library that won't answer would
            // turn into a loop. Picking Photos again reads them again.
            this.albumsRead = true;
            this.readingAlbums = false;
            this.dispatcher.Dispatch(() =>
            {
                this.ApplyAlbums();
                this.RaiseChanged();
            });
        }
    }

    /// <summary>
    /// Shares every album, the way it starts. Applies at once while sharing: the next listing has them all.
    /// </summary>
    public void PickAllAlbums()
    {
        this.settings.SharePhotoAlbums = [];
        this.ApplyAlbums();
        this.RaiseChanged();
    }

    /// <summary>
    /// Adds an album to the few shared, or takes it off; from every album, picking one shares only it, and taking the
    /// last one off shares every album again.
    /// </summary>
    public void ToggleAlbum(string id)
    {
        var picked = this.PickedAlbums.ToList();
        if (!picked.Remove(id))
            picked.Add(id);
        this.settings.SharePhotoAlbums = picked;
        this.ApplyAlbums();
        this.RaiseChanged();
    }

    /// <summary>Hands the albums picked, and the name they go by, to the server.</summary>
    void ApplyAlbums()
    {
        if (this.photos == null)
            return;
        var picked = this.PickedAlbums;
        this.photos.Albums = picked.Count == 0 ? null : picked.ToHashSet(StringComparer.Ordinal);
        this.photos.Name = this.PhotosName;
    }

    /// <summary>The address as a QR code on the tab, or the activity again.</summary>
    public void ToggleCodeShown()
    {
        this.ShowingCode = !this.ShowingCode;
        this.RaiseChanged();
    }

    // ---------------------------------------------------------------------------------------------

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
        this.tunnelCancel?.Dispose();
        var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        this.tunnelCancel = cancel;
        try
        {
            await this.server.StartTunnelAsync(cancel.Token);
        }
        catch (OperationCanceledException)
        {
            await this.TryStopTunnelAsync();
        }
        catch (Exception ex)
        {
            // Started with a discard: anything not caught here would be lost, and the tab left waiting on the link.
            this.logger.LogError(ex, "The public link couldn't open");
            await this.TryStopTunnelAsync();
        }
        finally
        {
            this.RaiseChanged();
        }
    }

    async Task TryStopTunnelAsync()
    {
        try
        {
            await this.server.StopTunnelAsync();
        }
        catch (Exception ex)
        {
            this.logger.LogWarning(ex, "The public link couldn't close");
        }
    }

    async Task CloseTunnelAsync()
    {
        this.tunnelCancel?.Cancel();
        await this.server.StopTunnelAsync();
        this.RaiseChanged();
    }

    /// <summary>
    /// How long a public link lasts: the free tunnel closes it after an hour, and shows each visitor a warning page of
    /// its own before the share.
    /// </summary>
    public static readonly TimeSpan PublicLinkLifetime = TimeSpan.FromMinutes(60);

    /// <summary>How long the public link has left, counted from when its address appeared; null while it isn't open.</summary>
    public TimeSpan? PublicLinkLeft
    {
        get
        {
            if (this.TunnelState != QuickTunnelState.Connected || this.PublicUrl is not { } url)
            {
                this.publicLink = null;
                return null;
            }
            var now = this.time.GetUtcNow();
            if (this.publicLink is not { } link || link.Url != url)
            {
                link = (url, now);
                this.publicLink = link;
            }
            var left = PublicLinkLifetime - (now - link.Opened);
            return left > TimeSpan.Zero ? left : TimeSpan.Zero;
        }
    }

    /// <summary>
    /// The address to give someone: the public link while it's open, this network's otherwise; null while not sharing.
    /// </summary>
    public (string Url, bool IsPublic)? Address => this.PublicUrl is { } url && this.TunnelState == QuickTunnelState.Connected
        ? (url, true)
        : this.LocalUrl is { } local ? (local, false) : null;

    /// <summary>Clears the log: every request, and the transfers that have finished.</summary>
    public void ClearLog()
    {
        this.server.Activity.ClearLog();
        this.RaiseChanged();
    }

    /// <summary>
    /// Puts some text on the clipboard as it is: an address alone, the code alone, or the invitation (see
    /// <see cref="Invitation"/>). Not concealed: it's meant to be sent.
    /// </summary>
    public void CopyText(string text) => this.clipboard.SetText(text);

    /// <summary>The invitation's language, as <see cref="InviteLanguage"/> has it, when it's written in every one.</summary>
    public const string AllLanguages = "all";

    /// <summary>
    /// The language the invitation is written in: the one picked on the tab, or <see cref="AllLanguages"/>; until one
    /// is, Notcho's own (English where Notcho's isn't one it writes in).
    /// </summary>
    public string InviteLanguage
    {
        get
        {
            var picked = this.settings.ShareInviteLanguage;
            if (picked == AllLanguages || Languages.Supported.Any(language => language.Code == picked))
                return picked;
            var mine = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
            return Languages.Supported.Any(language => language.Code == mine) ? mine : Languages.Supported[0].Code;
        }
    }

    /// <summary>Writes the invitation in <paramref name="code"/> (or <see cref="AllLanguages"/>) from now on.</summary>
    public void SetInviteLanguage(string code)
    {
        this.settings.ShareInviteLanguage = code;
        this.RaiseChanged();
    }

    /// <summary>
    /// An invitation, ready to paste into a message: the folder, the address, the code when there is one, and what
    /// the person can do, in <see cref="InviteLanguage"/>.
    /// </summary>
    public string Invitation(string url, bool isPublic)
    {
        var language = this.InviteLanguage;
        if (language != AllLanguages)
            return this.InvitationIn(CultureInfo.GetCultureInfo(language), url, isPublic);

        // The sender's language first, then every other one Notcho speaks, each under its own name: the person
        // receiving it may read Spanish while the sender reads English.
        var mine = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
        var sections = Languages.Supported
            .OrderBy(language => language.Code == mine ? 0 : 1)
            .Select(language => $"--- {language.Name} ---{Environment.NewLine}{this.InvitationIn(CultureInfo.GetCultureInfo(language.Code), url, isPublic)}");
        return String.Join(Environment.NewLine + Environment.NewLine, sections);
    }

    /// <summary>The invitation in one language: the strings are read in <paramref name="culture"/> while it's written.</summary>
    string InvitationIn(CultureInfo culture, string url, bool isPublic) => In(culture, () => this.InvitationLines(url, isPublic));

    /// <summary>Text written with the strings read in <paramref name="culture"/>, the sender's language put back after.</summary>
    static string In(CultureInfo culture, Func<string> write)
    {
        var before = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = culture;
        try
        {
            return write();
        }
        finally
        {
            CultureInfo.CurrentUICulture = before;
        }
    }

    string InvitationLines(string url, bool isPublic)
    {
        var lines = new List<string>
        {
            this.InviteWhat(),
            "",
            this.l.InviteOpenFormat(url)
        };
        lines.Add(this.UseCode ? this.l.InviteCodeFormat(this.Code) : this.l.InviteNoCode);
        lines.Add("");
        lines.Add(this.SharesPhotos ? this.l.InviteDownloadPhotos
            : this.SharesFiles ? this.l.InviteDownloadFiles
            : this.CanWrite ? this.l.InviteUpload
            : this.l.InviteDownload);
        if (isPublic)
            lines.Add(this.SharesPhotos ? this.l.InvitePublicPhotos : this.SharesFiles ? this.l.InvitePublicFiles : this.l.InvitePublic);
        else
        {
            lines.Add(this.l.InviteLocal);
            if (this.IsHttps)
                lines.Add(this.l.InviteCertificate);
        }
        return String.Join(Environment.NewLine, lines);
    }

    /// <summary>
    /// What the invitation is about, for where a message has a subject (Mail's): its first line, the folder or the
    /// files by name, in the invitation's language (the sender's when it's in all of them).
    /// </summary>
    public string InvitationSubject()
        => this.InviteLanguage is var language && language != AllLanguages
            ? In(CultureInfo.GetCultureInfo(language), this.InviteWhat)
            : this.InviteWhat();

    /// <summary>The invitation's first line: the folder, or the files by name (the first few, and how many more).</summary>
    string InviteWhat()
    {
        if (this.SharesPhotos)
            return this.l.InviteSharingPhotosFormat(this.PhotosName);
        if (!this.SharesFiles)
            return this.l.InviteSharingFormat(this.FolderName);
        var shared = this.Files;
        if (shared.Count == 1)
            return this.l.InviteSharingFileFormat(shared[0].Name);
        const int Named = 4;
        var names = String.Join(", ", shared.Take(Named).Select(f => f.Name));
        return shared.Count > Named
            ? this.l.InviteSharingFilesMoreFormat(shared.Count, names, shared.Count - Named)
            : this.l.InviteSharingFilesFormat(shared.Count, names);
    }

    void RaiseChanged() => this.Changed?.Invoke(this, EventArgs.Empty);

    /// <summary>Nothing at launch: sharing only starts when it's asked for.</summary>
    Task IChipLifecycle.StartAsync(CancellationToken ct) => Task.CompletedTask;

    /// <summary>
    /// Restored from a backup: the read/write choice and whether a code is asked for apply at once, as they do when
    /// changed on the tab - otherwise a running share keeps serving by the old ones.
    /// </summary>
    Task IChipLifecycle.OnSettingsChangedAsync(SettingsChange change)
    {
        this.options.AllowWrite = this.AllowWrite;
        this.server.SetAccessCode(this.UseCode ? this.Code : null);
        this.dispatcher.Dispatch(this.RaiseChanged);
        return Task.CompletedTask;
    }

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
