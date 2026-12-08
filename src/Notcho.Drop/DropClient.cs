using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Notcho.Drop;

/// <summary>Another Notcho, as its mDNS record describes it.</summary>
/// <param name="Key">The record's full name: what the list is kept by.</param>
public sealed record DropPeer(string Key, string Id, string Name, string Fingerprint, IReadOnlyList<IPAddress> Addresses, int Port, string? Os, bool Compatible);

/// <summary>
/// Sends files to another Notcho: offers them, waits for a yes, then sends each one. Its own certificate says who
/// it is; the receiver's must match the fingerprint it was found with, so nothing else can stand in for it.
/// </summary>
public sealed class DropClient
{
    readonly DropIdentity identity;
    readonly string name;
    readonly TimeProvider time;
    readonly ILogger logger;

    public DropClient(DropIdentity identity, string name, TimeProvider? time = null, ILogger? logger = null)
    {
        this.identity = identity;
        this.name = name;
        this.time = time ?? TimeProvider.System;
        this.logger = logger ?? NullLogger.Instance;
    }

    /// <summary>The transfer for these paths, waiting to be sent with <see cref="SendAsync"/>.</summary>
    public DropTransfer Prepare(DropPeer peer) => new("", DropDirection.Sending, peer.Name, this.time.GetUtcNow());

    /// <summary>
    /// Offers the files and folders, then sends them. The transfer says how it's going and how it ended; this
    /// doesn't throw for anything the network or the other side does. <paramref name="changed"/> is called as it moves.
    /// </summary>
    public async Task SendAsync(DropPeer peer, IReadOnlyList<string> paths, DropTransfer transfer, Action? changed, CancellationToken cancellationToken)
    {
        var items = new List<(string Path, DropFile File, bool Temporary)>();
        string? acceptedId = null;
        string? token = null;
        HttpClient? http = null;
        Uri? baseUri = null;
        try
        {
            // Filled as it goes, so the zips made before a failure are still deleted below.
            await Task.Run(() => Package(paths, items), cancellationToken);
            if (items.Count == 0)
            {
                transfer.Finish(DropTransferState.Failed, DropReasons.BadOffer);
                return;
            }
            transfer.Files = items.Select(i => i.File).ToList();
            changed?.Invoke();

            var offer = new DropOffer(this.identity.Id, this.name, transfer.Files);
            (http, baseUri, var response) = await this.OfferAsync(peer, offer, cancellationToken);
            if (http == null || baseUri == null || response == null)
            {
                transfer.Finish(DropTransferState.Failed, DropReasons.Unreachable);
                return;
            }

            using (response)
            {
                if (!response.IsSuccessStatusCode)
                {
                    var reason = await ReasonOf(response, cancellationToken);
                    transfer.Finish(reason == DropReasons.Failed ? DropTransferState.Failed : DropTransferState.Refused, reason);
                    return;
                }
                var accepted = await response.Content.ReadFromJsonAsync(DropJson.Default.DropAccepted, cancellationToken);
                acceptedId = accepted?.TransferId;
                token = accepted?.Token;
            }
            if (acceptedId == null || token == null)
            {
                transfer.Finish(DropTransferState.Failed, DropReasons.Failed);
                return;
            }

            transfer.Id = acceptedId;
            transfer.State = DropTransferState.Moving;
            changed?.Invoke();
            for (var index = 0; index < items.Count; index++)
            {
                var sent = await this.SendFileAsync(http, baseUri, acceptedId, token, index, items[index].Path, transfer, cancellationToken);
                if (!sent)
                {
                    transfer.Finish(DropTransferState.Failed, DropReasons.Failed);
                    return;
                }
                changed?.Invoke();
            }
            transfer.Finish(DropTransferState.Done);
        }
        catch (OperationCanceledException)
        {
            transfer.Finish(DropTransferState.Cancelled, DropReasons.Cancelled);
            if (http != null && baseUri != null && acceptedId != null && token != null)
                await this.TellCancelledAsync(http, baseUri, acceptedId, token);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or UnauthorizedAccessException or InvalidDataException or System.Text.Json.JsonException)
        {
            this.logger.LogWarning(ex, "Drop: sending to {Peer} failed", peer.Name);
            transfer.Finish(DropTransferState.Failed, DropReasons.Failed);
        }
        finally
        {
            http?.Dispose();
            foreach (var item in items.Where(i => i.Temporary))
                TryDelete(item.Path);
            changed?.Invoke();
        }
    }

    /// <summary>Files as they are; each folder zipped to a temporary file, unpacked on arrival.</summary>
    static void Package(IReadOnlyList<string> paths, List<(string Path, DropFile File, bool Temporary)> items)
    {
        foreach (var path in paths.Where(p => File.Exists(p) || Directory.Exists(p)))
        {
            var trimmed = path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var name = Path.GetFileName(trimmed);
            if (Directory.Exists(trimmed))
            {
                var zip = Path.Combine(Path.GetTempPath(), $"notcho-drop-{Guid.NewGuid():N}.zip");
                try
                {
                    ZipFile.CreateFromDirectory(trimmed, zip, CompressionLevel.Fastest, includeBaseDirectory: false);
                }
                catch
                {
                    // Half written: not in the list yet, so nothing else would delete it.
                    TryDelete(zip);
                    throw;
                }
                items.Add((zip, new DropFile(name, new FileInfo(zip).Length, true), true));
            }
            else
            {
                items.Add((trimmed, new DropFile(name, new FileInfo(trimmed).Length, false), false));
            }
        }
    }

    /// <summary>The offer, to each of the peer's addresses until one answers. The client that got through, kept for the files.</summary>
    async Task<(HttpClient? Http, Uri? Base, HttpResponseMessage? Response)> OfferAsync(DropPeer peer, DropOffer offer, CancellationToken cancellationToken)
    {
        // IPv4 first: link-local IPv6 needs a scope that isn't always there.
        var addresses = peer.Addresses
            .OrderBy(a => a.AddressFamily == AddressFamily.InterNetwork ? 0 : 1)
            .ToList();
        foreach (var address in addresses)
        {
            var http = this.CreateClient(peer.Fingerprint);
            var host = address.AddressFamily == AddressFamily.InterNetworkV6 ? $"[{address}]" : address.ToString();
            var baseUri = new Uri($"https://{host}:{peer.Port}");
            try
            {
                using var waiting = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                waiting.CancelAfter(DropServer.AnswerTimeout + TimeSpan.FromSeconds(15));
                var response = await http.PostAsJsonAsync(new Uri(baseUri, DropProtocol.OfferPath), offer, DropJson.Default.DropOffer, waiting.Token);
                return (http, baseUri, response);
            }
            catch (HttpRequestException ex)
            {
                this.logger.LogInformation(ex, "Drop: {Peer} didn't answer at {Address}", peer.Name, address);
                http.Dispose();
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                http.Dispose();
                return (null, null, null);
            }
            catch
            {
                // The user cancelled, or anything else: the client isn't handed back, so it goes here.
                http.Dispose();
                throw;
            }
        }
        return (null, null, null);
    }

    async Task<bool> SendFileAsync(HttpClient http, Uri baseUri, string id, string token, int index, string path, DropTransfer transfer, CancellationToken cancellationToken)
    {
        await using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true);
        using var content = new CountingContent(file, transfer);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        content.Headers.ContentLength = file.Length;
        using var request = new HttpRequestMessage(HttpMethod.Put, new Uri(baseUri, $"{DropProtocol.TransferPath}{id}/{index}")) { Content = content };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await http.SendAsync(request, cancellationToken);
        return response.IsSuccessStatusCode;
    }

    async Task TellCancelledAsync(HttpClient http, Uri baseUri, string id, string token)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Delete, new Uri(baseUri, $"{DropProtocol.TransferPath}{id}"));
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var gone = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            using var _ = await http.SendAsync(request, gone.Token);
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException)
        {
            this.logger.LogInformation(ex, "Drop: couldn't say the transfer was cancelled");
        }
    }

    HttpClient CreateClient(string fingerprint)
    {
        var handler = new SocketsHttpHandler
        {
            ConnectTimeout = TimeSpan.FromSeconds(5),
            SslOptions = new SslClientAuthenticationOptions
            {
                ClientCertificates = new X509CertificateCollection { this.identity.Certificate },
                // The receiver is who it was found as: its certificate's fingerprint, not a chain or a name.
                RemoteCertificateValidationCallback = (_, certificate, _, _) =>
                    certificate != null && String.Equals(DropIdentity.FingerprintOf(certificate), fingerprint, StringComparison.OrdinalIgnoreCase)
            }
        };
        return new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
    }

    static async Task<string> ReasonOf(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try
        {
            var refused = await response.Content.ReadFromJsonAsync(DropJson.Default.DropRefused, cancellationToken);
            if (!String.IsNullOrEmpty(refused?.Reason))
                return refused.Reason;
        }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or NotSupportedException or HttpRequestException)
        {
        }
        return response.StatusCode switch
        {
            HttpStatusCode.RequestTimeout => DropReasons.TimedOut,
            HttpStatusCode.TooManyRequests => DropReasons.Busy,
            HttpStatusCode.InsufficientStorage => DropReasons.NoRoom,
            HttpStatusCode.Forbidden => DropReasons.Declined,
            _ => DropReasons.Failed
        };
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

    /// <summary>A file sent as it's read, adding what's gone to the transfer.</summary>
    sealed class CountingContent(Stream source, DropTransfer transfer) : HttpContent
    {
        protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context)
            => await this.SerializeToStreamAsync(stream, context, CancellationToken.None);

        protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context, CancellationToken cancellationToken)
        {
            var buffer = new byte[81920];
            int read;
            while ((read = await source.ReadAsync(buffer, cancellationToken)) > 0)
            {
                await stream.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                transfer.Add(read);
            }
        }

        protected override bool TryComputeLength(out long length)
        {
            length = source.Length;
            return true;
        }
    }
}
