using System.Collections.Concurrent;
using System.IO.Compression;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Shiny.Net.HttpServer;

namespace Notcho.Drop;

public sealed class DropServerOptions
{
    /// <summary>Taken, the system picks one: the port is in the mDNS record, so the others still find it.</summary>
    public int Port { get; set; } = DropProtocol.DefaultPort;

    public IPAddress Address { get; set; } = IPAddress.Any;

    /// <summary>This install's identity: the server's certificate, which senders pin.</summary>
    public required DropIdentity Identity { get; set; }

    /// <summary>Where accepted files are saved. Read for each offer, so it can change while receiving.</summary>
    public Func<string> Folder { get; set; } = () => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");

    /// <summary>
    /// What to do with an offer: asks the user, or answers at once for a trusted sender or when receiving is off.
    /// Cancelled when the sender gives up; anything not answered within <see cref="DropServer.AnswerTimeout"/> is
    /// a timeout.
    /// </summary>
    public Func<DropOfferRequest, CancellationToken, Task<DropDecision>> Decide { get; set; } = (_, _) => Task.FromResult(DropDecision.Decline);

    public TimeProvider Time { get; set; } = TimeProvider.System;

    public ILogger Logger { get; set; } = NullLogger.Instance;
}

/// <summary>An offer as the receiver sees it: who it's from is the certificate's fingerprint; the name is only shown.</summary>
public sealed record DropOfferRequest(string SenderId, string SenderName, string Fingerprint, IReadOnlyList<DropFile> Files, IPAddress? Address)
{
    public long TotalBytes => this.Files.Sum(f => f.Size);
}

public enum DropDecision
{
    Accept,
    Decline,
    /// <summary>Receiving is off.</summary>
    Off,
    /// <summary>Only trusted machines may send, and this isn't one.</summary>
    TrustedOnly
}

/// <summary>
/// Takes offers and files from other Notchos, over HTTPS with a certificate on both ends: the server's (this
/// install's identity) and the sender's, which says who it is. An offer waits for <see cref="DropServerOptions.Decide"/>;
/// accepted, it gets a random token for its files, which go to a hidden partial file in the folder and are moved
/// to a free name when whole (a folder arrives as a zip and is unpacked). One offer is answered at a time.
/// </summary>
public sealed class DropServer : IAsyncDisposable
{
    public static readonly TimeSpan AnswerTimeout = TimeSpan.FromSeconds(75);
    const int MaxFiles = 500;
    const int OffersPerMinute = 10;
    const string PartialSuffix = ".notcho-partial";
    static readonly TimeSpan Idle = TimeSpan.FromMinutes(2);

    readonly DropServerOptions options;
    readonly ILogger logger;
    readonly SemaphoreSlim lifecycle = new(1, 1);
    readonly Lock gate = new();
    readonly ConcurrentDictionary<string, Inbound> inbound = new();
    readonly Dictionary<string, Queue<DateTimeOffset>> offers = new();
    HttpServer? server;
    ITimer? sweeper;
    int deciding;

    public DropServer(DropServerOptions options)
    {
        this.options = options;
        this.logger = options.Logger;
    }

    /// <summary>The port listened on while running.</summary>
    public int? Port { get; private set; }

    public bool IsRunning => this.server != null;

    /// <summary>The last start's failure, if it failed.</summary>
    public string? Error { get; private set; }

    /// <summary>A transfer started, moved on, or ended. Raised on any thread.</summary>
    public event EventHandler<DropTransfer>? TransferChanged;

    sealed class Inbound(DropTransfer transfer, string fingerprint, byte[] tokenHash, string folder)
    {
        public DropTransfer Transfer { get; } = transfer;
        public string Fingerprint { get; } = fingerprint;
        public byte[] TokenHash { get; } = tokenHash;
        public string Folder { get; } = folder;
        // Done, Receiving, Saved and Partials are read and changed under the server's gate: a sender's PUTs
        // can arrive side by side.
        public bool[] Done { get; set; } = [];
        /// <summary>The files being written now: a second PUT for one of them is refused rather than share its partial.</summary>
        public bool[] Receiving { get; set; } = [];
        public List<string> Saved { get; } = [];
        /// <summary>The partial files being written; each writer deletes its own if it doesn't finish.</summary>
        public List<string> Partials { get; } = [];
        /// <summary>
        /// Cancelled when the transfer ends (cancelled, swept, stopped), so a writer stops and cleans up after
        /// itself rather than having its file deleted under it. Not disposed: a writer may still be linking to it.
        /// </summary>
        public CancellationTokenSource Ending { get; } = new();
        long lastActivity;
        int ended;

        public DateTimeOffset LastActivity
        {
            get => new(Interlocked.Read(ref this.lastActivity), TimeSpan.Zero);
            set => Interlocked.Exchange(ref this.lastActivity, value.UtcTicks);
        }

        /// <summary>True for the one caller that ends it: the last file and a failure can both try at once.</summary>
        public bool TryEnd() => Interlocked.Exchange(ref this.ended, 1) == 0;
    }

    // ---------------------------------------------------------------------------------------------
    // Starting and stopping
    // ---------------------------------------------------------------------------------------------

    public async Task StartAsync(CancellationToken cancellationToken = default)
    {
        await this.lifecycle.WaitAsync(cancellationToken);
        try
        {
            if (this.server != null)
                return;
            this.Error = null;
            int[] ports = this.options.Port == 0 ? [0] : [this.options.Port, 0];
            foreach (var port in ports.Where(_ => this.server == null))
            {
                var attempt = this.Build(port);
                try
                {
                    await attempt.StartAsync(cancellationToken);
                    this.server = attempt;
                }
                catch (Exception ex) when (ex is SocketException or IOException or InvalidOperationException)
                {
                    this.Error = ex.Message;
                    this.logger.LogWarning(ex, "Drop couldn't listen on port {Port}", port);
                    await attempt.DisposeAsync();
                }
            }

            if (this.server is not { } running)
                return;
            this.Error = null;
            this.Port = running.ListenUrls
                .Select(u => Uri.TryCreate(u, UriKind.Absolute, out var uri) ? uri.Port : (int?)null)
                .FirstOrDefault(p => p is > 0);
            this.sweeper = this.options.Time.CreateTimer(_ => this.Sweep(), null, TimeSpan.FromSeconds(15), TimeSpan.FromSeconds(15));
        }
        finally
        {
            this.lifecycle.Release();
        }
    }

    public async Task StopAsync()
    {
        await this.lifecycle.WaitAsync();
        try
        {
            this.sweeper?.Dispose();
            this.sweeper = null;
            var running = this.server;
            this.server = null;
            this.Port = null;
            foreach (var transfer in this.inbound.Values.Where(t => t.Transfer.IsActive).ToList())
                this.End(transfer, DropTransferState.Cancelled, DropReasons.Cancelled);
            if (running != null)
            {
                await running.StopAsync();
                await running.DisposeAsync();
            }
        }
        finally
        {
            this.lifecycle.Release();
        }
    }

    public async ValueTask DisposeAsync() => await this.StopAsync();

    HttpServer Build(int port)
    {
        var settings = new HttpServerOptions { HideExceptionDetails = true, RebindOnNetworkChange = true };
        settings.Listen(this.options.Address, port).Https = new HttpsOptions
        {
            Certificate = this.options.Identity.Certificate,
            // Every sender shows its own identity. Self-signed by design: who it is gets checked against the
            // trust list, by fingerprint, not against a chain.
            ClientCertificateMode = ClientCertificateMode.RequireCertificate,
            ClientCertificateValidation = (_, certificate, _, _) => certificate != null
        };
        var http = new HttpServer(settings);
        http.Use((Func<HttpContext, RequestDelegate, ValueTask>)this.HandleAsync);
        return http;
    }

    async ValueTask HandleAsync(HttpContext ctx, RequestDelegate next)
    {
        var path = ctx.Request.Path ?? "";
        var method = ctx.Request.Method;
        var certificate = ctx.Connection.ClientCertificate;
        if (certificate == null)
        {
            await Refuse(ctx, 403, DropReasons.BadOffer);
            return;
        }
        var fingerprint = DropIdentity.FingerprintOf(certificate);

        if (path == DropProtocol.OfferPath && HttpMethods.IsPost(method))
        {
            await this.OfferAsync(ctx, fingerprint);
            return;
        }

        var parts = path.StartsWith(DropProtocol.TransferPath, StringComparison.Ordinal)
            ? path[DropProtocol.TransferPath.Length..].Split('/', StringSplitOptions.RemoveEmptyEntries)
            : [];
        if (parts.Length == 2 && HttpMethods.IsPut(method) && Int32.TryParse(parts[1], out var index))
            await this.ReceiveAsync(ctx, parts[0], index, fingerprint);
        else if (parts.Length == 1 && HttpMethods.IsDelete(method))
            this.Cancel(ctx, parts[0], fingerprint);
        else
            ctx.Response.StatusCode = 404;
    }

    // ---------------------------------------------------------------------------------------------
    // Offers
    // ---------------------------------------------------------------------------------------------

    async Task OfferAsync(HttpContext ctx, string fingerprint)
    {
        if (!this.MayOffer(ctx.Connection.RemoteIpAddress))
        {
            await Refuse(ctx, 429, DropReasons.Busy);
            return;
        }

        var offer = await ReadAsync(ctx, DropJson.Default.DropOffer);
        var files = offer?.Files ?? [];
        if (offer == null || files.Count == 0 || files.Count > MaxFiles || files.Any(f => f.Size < 0 || String.IsNullOrWhiteSpace(f.Name)))
        {
            await Refuse(ctx, 400, DropReasons.BadOffer);
            return;
        }

        var folder = this.options.Folder();
        var name = String.IsNullOrWhiteSpace(offer.SenderName) ? "Notcho" : offer.SenderName.Trim();
        if (name.Length > 63)
            name = name[..63];
        var request = new DropOfferRequest(offer.SenderId ?? "", name, fingerprint, files, ctx.Connection.RemoteIpAddress);
        if (!HasRoom(folder, request.TotalBytes))
        {
            await Refuse(ctx, 507, DropReasons.NoRoom);
            return;
        }

        // One question at a time: a second offer while the first is waiting is told to try again.
        if (Interlocked.CompareExchange(ref this.deciding, 1, 0) != 0)
        {
            await Refuse(ctx, 429, DropReasons.Busy);
            return;
        }

        DropDecision decision;
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ctx.RequestAborted);
            timeout.CancelAfter(AnswerTimeout);
            decision = await this.options.Decide(request, timeout.Token);
        }
        catch (OperationCanceledException)
        {
            if (!ctx.RequestAborted.IsCancellationRequested)
                await Refuse(ctx, 408, DropReasons.TimedOut);
            return;
        }
        finally
        {
            Interlocked.Exchange(ref this.deciding, 0);
        }

        var refused = decision switch
        {
            DropDecision.Off => DropReasons.Off,
            DropDecision.TrustedOnly => DropReasons.TrustedOnly,
            DropDecision.Decline => DropReasons.Declined,
            _ => null
        };
        if (refused != null)
        {
            await Refuse(ctx, 403, refused);
            return;
        }

        var now = this.options.Time.GetUtcNow();
        var id = Convert.ToHexString(RandomNumberGenerator.GetBytes(12)).ToLowerInvariant();
        var token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        var transfer = new DropTransfer(id, DropDirection.Receiving, name, now) { Files = files, State = DropTransferState.Moving, PeerFingerprint = fingerprint };
        var entry = new Inbound(transfer, fingerprint, SHA256.HashData(Encoding.UTF8.GetBytes(token)), folder)
        {
            Done = new bool[files.Count],
            Receiving = new bool[files.Count],
            LastActivity = now
        };
        this.inbound[id] = entry;
        this.TransferChanged?.Invoke(this, transfer);
        await Send(ctx, 200, new DropAccepted(id, token), DropJson.Default.DropAccepted);
    }

    bool MayOffer(IPAddress? address)
    {
        var key = address?.ToString() ?? "";
        var now = this.options.Time.GetUtcNow();
        lock (this.gate)
        {
            if (!this.offers.TryGetValue(key, out var times))
            {
                times = new Queue<DateTimeOffset>();
                this.offers[key] = times;
            }
            while (times.Count > 0 && now - times.Peek() > TimeSpan.FromMinutes(1))
                times.Dequeue();
            if (times.Count >= OffersPerMinute)
                return false;
            times.Enqueue(now);
            this.ForgetOldOffers(now);
            return true;
        }
    }

    /// <summary>Addresses that haven't offered for a minute are forgotten: otherwise one entry each, forever. Under the gate.</summary>
    void ForgetOldOffers(DateTimeOffset now)
    {
        var old = this.offers
            .Where(o => o.Value.Count == 0 || now - o.Value.Last() > TimeSpan.FromMinutes(1))
            .Select(o => o.Key)
            .ToList();
        foreach (var key in old)
            this.offers.Remove(key);
    }

    static bool HasRoom(string folder, long bytes)
    {
        try
        {
            Directory.CreateDirectory(folder);
            var root = Path.GetPathRoot(Path.GetFullPath(folder));
            if (String.IsNullOrEmpty(root))
                return true;
            var drive = new DriveInfo(root);
            // A folder arrives as a zip and is unpacked beside it, so it can briefly need twice its size; the
            // margin covers most of that without refusing what would fit.
            return drive.AvailableFreeSpace > bytes + 64L * 1024 * 1024;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return true;
        }
    }

    // ---------------------------------------------------------------------------------------------
    // Files
    // ---------------------------------------------------------------------------------------------

    async Task ReceiveAsync(HttpContext ctx, string id, int index, string fingerprint)
    {
        if (!this.inbound.TryGetValue(id, out var entry) || !this.Allowed(ctx, entry, fingerprint))
        {
            await Refuse(ctx, 403, DropReasons.BadOffer);
            return;
        }
        var transfer = entry.Transfer;
        var inRange = index >= 0 && index < transfer.Files.Count;
        var file = inRange ? transfer.Files[index] : null;
        var clean = file == null ? "" : DropNames.Clean(file.Name);
        var partial = Path.Combine(entry.Folder, $".{clean}.{id}.{index}{PartialSuffix}");
        var claimed = false;
        lock (this.gate)
        {
            // Claimed under the gate: two PUTs for the same file would otherwise write the same partial.
            if (transfer.IsActive && inRange && !entry.Done[index] && !entry.Receiving[index])
            {
                entry.Receiving[index] = true;
                entry.Partials.Add(partial);
                claimed = true;
            }
        }
        if (!claimed || file == null)
        {
            await Refuse(ctx, 409, DropReasons.BadOffer);
            return;
        }

        long written = 0;
        using var aborted = CancellationTokenSource.CreateLinkedTokenSource(ctx.RequestAborted, entry.Ending.Token);
        try
        {
            // The server's own limit on a request's body is far below a large file: this one may be as big as was offered.
            if (!ctx.Request.IsMaxBodySizeReadOnly)
                ctx.Request.MaxBodySize = Math.Max(file.Size, 1);
            Directory.CreateDirectory(entry.Folder);
            await using (var output = new FileStream(partial, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true))
            {
                var buffer = new byte[81920];
                int read;
                while ((read = await ctx.Request.Body.ReadAsync(buffer, aborted.Token)) > 0)
                {
                    written += read;
                    // Never more than was offered: the user said yes to that size.
                    if (written > file.Size)
                        throw new InvalidDataException("More than was offered");
                    await output.WriteAsync(buffer.AsMemory(0, read), aborted.Token);
                    transfer.Add(read);
                    entry.LastActivity = this.options.Time.GetUtcNow();
                }
            }
            if (written != file.Size)
                throw new InvalidDataException("Less than was offered");

            aborted.Token.ThrowIfCancellationRequested();
            var saved = Place(partial, entry.Folder, clean, file.Folder);
            DropMarks.MarkDownloaded(saved, transfer.PeerName);
            bool all;
            lock (this.gate)
            {
                entry.Partials.Remove(partial);
                entry.Saved.Add(saved);
                entry.Done[index] = true;
                entry.Receiving[index] = false;
                all = entry.Done.All(d => d);
                if (all)
                    transfer.Saved = entry.Saved.ToList();
            }
            ctx.Response.StatusCode = 204;

            if (all)
            {
                this.End(entry, DropTransferState.Done, null);
            }
            else
            {
                this.TransferChanged?.Invoke(this, transfer);
            }
        }
        catch (Exception ex)
        {
            // Whatever went wrong, from the disk or from the server reading the body, the partial file goes.
            this.logger.LogWarning(ex, "Drop: {File} from {Peer} didn't arrive whole", clean, transfer.PeerName);
            lock (this.gate)
            {
                entry.Partials.Remove(partial);
                entry.Receiving[index] = false;
            }
            TryDelete(partial);
            transfer.Add(-written);
            // Ended from here (cancelled, swept, stopped): already over, the sender's told so.
            var ended = entry.Ending.IsCancellationRequested;
            if (!ctx.RequestAborted.IsCancellationRequested)
                await Refuse(ctx, ended ? 409 : ex is InvalidDataException ? 400 : 500, ended ? DropReasons.Cancelled : DropReasons.Failed);
            this.End(entry, DropTransferState.Failed, DropReasons.Failed);
        }
    }

    /// <summary>A whole file moved to a free name, or a folder's zip unpacked into one. Where it ended up.</summary>
    static string Place(string partial, string folder, string name, bool isFolder)
    {
        for (var attempt = 0; ; attempt++)
        {
            var target = DropNames.Unique(folder, name);
            try
            {
                if (isFolder)
                {
                    Unpack(partial, target);
                    File.Delete(partial);
                }
                else
                {
                    File.Move(partial, target);
                }
                return target;
            }
            catch (IOException) when (attempt < 5 && (File.Exists(target) || Directory.Exists(target)))
            {
                // Taken between choosing the name and moving there: try the next one.
            }
        }
    }

    /// <summary>
    /// A folder's zip unpacked into <paramref name="target"/>, entry by entry. Only the zip's own size was offered
    /// and checked, so what it unpacks to is counted as it's written and stopped at the disk's free space (a few
    /// kilobytes can claim to hold terabytes); entries that would land outside the folder are refused. Anything
    /// half unpacked is deleted when it fails.
    /// </summary>
    static void Unpack(string zip, string target)
    {
        // Taken between choosing the name and unpacking: Place tries the next one.
        if (Directory.Exists(target) || File.Exists(target))
            throw new IOException($"{target} is taken");

        var root = Path.GetFullPath(target);
        var prefix = root.EndsWith(Path.DirectorySeparatorChar) ? root : root + Path.DirectorySeparatorChar;
        var budget = UnpackBudget(zip, root);
        Directory.CreateDirectory(root);
        try
        {
            using var archive = ZipFile.OpenRead(zip);
            long unpacked = 0;
            var buffer = new byte[81920];
            foreach (var entry in archive.Entries)
            {
                var destination = Path.GetFullPath(Path.Combine(root, entry.FullName));
                if (!destination.StartsWith(prefix, StringComparison.Ordinal) && destination != root)
                    throw new InvalidDataException($"{entry.FullName} would land outside the folder");

                // A directory's entry ends in a slash and has no name.
                if (entry.Name.Length == 0)
                {
                    Directory.CreateDirectory(destination);
                }
                else
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                    using var input = entry.Open();
                    using var output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                    int read;
                    while ((read = input.Read(buffer)) > 0)
                    {
                        unpacked += read;
                        if (unpacked > budget)
                            throw new InvalidDataException("The folder unpacks to more than there's room for");
                        output.Write(buffer, 0, read);
                    }
                    KeepMode(entry, destination);
                }
            }
        }
        catch
        {
            TryDeleteFolder(root);
            throw;
        }
    }

    /// <summary>What a folder may unpack to: the disk's free space, less a margin; a hundred times the zip when that can't be told.</summary>
    static long UnpackBudget(string zip, string folder)
    {
        var fallback = new FileInfo(zip).Length * 100;
        try
        {
            var root = Path.GetPathRoot(folder);
            if (String.IsNullOrEmpty(root))
                return fallback;
            var drive = new DriveInfo(root);
            return Math.Max(0, drive.AvailableFreeSpace - 64L * 1024 * 1024);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return fallback;
        }
    }

    /// <summary>The file's Unix permissions from the zip (a script stays runnable), as ZipFile's own unpacking keeps them.</summary>
    static void KeepMode(ZipArchiveEntry entry, string path)
    {
        var mode = (UnixFileMode)((entry.ExternalAttributes >> 16) & 0x1FF);
        if (OperatingSystem.IsWindows() || mode == UnixFileMode.None)
            return;
        try
        {
            File.SetUnixFileMode(path, mode | UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Its permissions are a nicety.
        }
    }

    static void TryDeleteFolder(string path)
    {
        try
        {
            Directory.Delete(path, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    void Cancel(HttpContext ctx, string id, string fingerprint)
    {
        if (!this.inbound.TryGetValue(id, out var entry) || !this.Allowed(ctx, entry, fingerprint))
        {
            ctx.Response.StatusCode = 403;
            return;
        }
        if (entry.Transfer.IsActive)
            this.End(entry, DropTransferState.Cancelled, DropReasons.Cancelled);
        ctx.Response.StatusCode = 204;
    }

    /// <summary>The token given with the offer, from the machine the offer came from.</summary>
    bool Allowed(HttpContext ctx, Inbound entry, string fingerprint)
    {
        var header = ctx.Request.Headers.GetFirst("Authorization") ?? "";
        var token = header.StartsWith("Bearer ", StringComparison.Ordinal) ? header[7..].Trim() : "";
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(token));
        return token.Length > 0
            && CryptographicOperations.FixedTimeEquals(hash, entry.TokenHash)
            && String.Equals(fingerprint, entry.Fingerprint, StringComparison.Ordinal);
    }

    /// <summary>
    /// Ends a transfer once, whoever asks first. Files still being written are told to stop, and each writer
    /// deletes its own partial file: deleted from here, it would go from under a write still in progress.
    /// </summary>
    void End(Inbound entry, DropTransferState state, string? reason)
    {
        if (!entry.TryEnd())
            return;
        entry.Ending.Cancel();
        entry.Transfer.Finish(state, reason);
        this.inbound.TryRemove(entry.Transfer.Id, out _);
        this.TransferChanged?.Invoke(this, entry.Transfer);
    }

    /// <summary>A transfer nobody's sent to for a while is given up, and its partial files deleted.</summary>
    void Sweep()
    {
        var now = this.options.Time.GetUtcNow();
        foreach (var entry in this.inbound.Values.Where(e => e.Transfer.IsActive && now - e.LastActivity > Idle).ToList())
            this.End(entry, DropTransferState.Failed, DropReasons.TimedOut);
    }

    static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    // ---------------------------------------------------------------------------------------------
    // Responses
    // ---------------------------------------------------------------------------------------------

    static async Task<T?> ReadAsync<T>(HttpContext ctx, JsonTypeInfo<T> type) where T : class
    {
        try
        {
            return await JsonSerializer.DeserializeAsync(ctx.Request.Body, type, ctx.RequestAborted);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    static ValueTask Send<T>(HttpContext ctx, int status, T value, JsonTypeInfo<T> type)
    {
        ctx.Response.StatusCode = status;
        return ctx.Response.WriteBytesAsync(JsonSerializer.SerializeToUtf8Bytes(value, type), "application/json; charset=utf-8", ctx.RequestAborted);
    }

    static ValueTask Refuse(HttpContext ctx, int status, string reason)
        => Send(ctx, status, new DropRefused(reason), DropJson.Default.DropRefused);
}
