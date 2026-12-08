using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Notcho.Drop;

namespace Notcho.ClipShare;

/// <summary>How a pairing went: the Notcho paired with, or why not (one of <see cref="ClipReasons"/>).</summary>
public sealed record ClipPairResult(ClipPairedPeer? Paired, string? Reason)
{
    public static ClipPairResult Refused(string reason) => new(null, reason);
}

/// <summary>
/// Pairs with another Notcho, sends it what's copied, and tells it when sharing stops. Its own certificate says who
/// it is; the other's must match the fingerprint it was found or paired with, so nothing else can stand in for it.
/// Nothing here throws for what the network or the other side does.
/// </summary>
public sealed class ClipShareClient
{
    static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(15);

    /// <summary>
    /// One client per identity and peer, shared by every ClipShareClient: each copy would otherwise make its own
    /// handler, and so a TCP connection and a full TLS handshake, per peer. Its connections close when idle; a
    /// peer's client goes when this Notcho unpairs from it.
    /// </summary>
    static readonly ConcurrentDictionary<(string Identity, string Peer), Lazy<HttpClient>> Clients = new();

    readonly DropIdentity identity;
    readonly string name;
    readonly ILogger logger;

    public ClipShareClient(DropIdentity identity, string name, ILogger? logger = null)
    {
        this.identity = identity;
        this.name = name;
        this.logger = logger ?? NullLogger.Instance;
    }

    /// <summary>Pairs with the Notcho showing <paramref name="code"/>.</summary>
    public async Task<ClipPairResult> PairAsync(ClipPeer peer, string code, CancellationToken cancellationToken = default)
    {
        var given = new string((code ?? "").Where(Char.IsDigit).ToArray());
        if (given.Length != ClipPairingCode.Digits)
            return ClipPairResult.Refused(ClipReasons.WrongCode);

        try
        {
            var http = this.ClientFor(peer.Fingerprint);
            var (baseUri, started) = await this.FirstAnswerAsync(peer, b => http.PostAsJsonAsync(new Uri(b, ClipProtocol.PairStartPath), new ClipPairStart(this.identity.Id, this.name), ClipJson.Default.ClipPairStart, cancellationToken));
            if (baseUri == null || started == null)
                return ClipPairResult.Refused(ClipReasons.Unreachable);

            ClipPairChallenge? challenge;
            using (started)
            {
                if (!started.IsSuccessStatusCode)
                    return ClipPairResult.Refused(await ReasonOf(started, cancellationToken));
                challenge = await started.Content.ReadFromJsonAsync(ClipJson.Default.ClipPairChallenge, cancellationToken);
            }
            if (challenge == null)
                return ClipPairResult.Refused(ClipReasons.Failed);

            var srp = new ClipSrp.Client();
            var answer = srp.Answer(Convert.FromBase64String(challenge.Salt), Convert.FromBase64String(challenge.B), ClipSrp.User(peer.Fingerprint, this.identity.Fingerprint), given);
            if (answer is not { } proof)
                return ClipPairResult.Refused(ClipReasons.Failed);

            var finish = new ClipPairFinish(challenge.SessionId, Convert.ToBase64String(proof.A), Convert.ToBase64String(proof.M1));
            using var finished = await http.PostAsJsonAsync(new Uri(baseUri, ClipProtocol.PairFinishPath), finish, ClipJson.Default.ClipPairFinish, cancellationToken);
            if (!finished.IsSuccessStatusCode)
                return ClipPairResult.Refused(await ReasonOf(finished, cancellationToken));
            var done = await finished.Content.ReadFromJsonAsync(ClipJson.Default.ClipPairDone, cancellationToken);
            // The other side has to have known the code too: a server that only took our proof isn't paired with.
            if (done == null || !srp.Check(Convert.FromBase64String(done.M2)))
                return ClipPairResult.Refused(ClipReasons.Failed);

            var shown = String.IsNullOrWhiteSpace(done.Name) ? peer.Name : done.Name.Trim();
            return new ClipPairResult(new ClipPairedPeer(peer.Fingerprint, done.Id ?? peer.Id, shown), null);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return ClipPairResult.Refused(ClipReasons.Unreachable);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or FormatException or System.Text.Json.JsonException or ObjectDisposedException)
        {
            this.logger.LogWarning(ex, "Clipboard sharing: pairing with {Peer} failed", peer.Name);
            return ClipPairResult.Refused(ClipReasons.Failed);
        }
    }

    /// <summary>Sends something copied. Whether the other side took it.</summary>
    public async Task<bool> SendAsync(ClipPeer peer, ClipContent content, CancellationToken cancellationToken = default)
    {
        try
        {
            var http = this.ClientFor(peer.Fingerprint);
            var bytes = content.Png ?? System.Text.Encoding.UTF8.GetBytes(content.Text ?? "");
            var type = content.IsImage ? ClipProtocol.ImageType : ClipProtocol.TextType + "; charset=utf-8";
            var (_, response) = await this.FirstAnswerAsync(peer, b =>
            {
                var body = new ByteArrayContent(bytes);
                body.Headers.ContentType = MediaTypeHeaderValue.Parse(type);
                var request = new HttpRequestMessage(HttpMethod.Post, new Uri(b, ClipProtocol.ItemPath)) { Content = body };
                request.Headers.Add(ClipProtocol.NameHeader, Uri.EscapeDataString(this.name));
                return http.SendAsync(request, cancellationToken);
            });
            using (response)
                return response?.IsSuccessStatusCode == true;
        }
        // Disposed: the peer was unpaired while this was on its way.
        catch (Exception ex) when (ex is HttpRequestException or IOException or OperationCanceledException or ObjectDisposedException)
        {
            this.logger.LogInformation(ex, "Clipboard sharing: sending to {Peer} failed", peer.Name);
            return false;
        }
    }

    /// <summary>Tells a paired Notcho that this one has stopped sharing with it, so it forgets this one too. Best effort.</summary>
    public async Task UnpairAsync(ClipPeer peer, CancellationToken cancellationToken = default)
    {
        try
        {
            var http = this.ClientFor(peer.Fingerprint);
            var (_, response) = await this.FirstAnswerAsync(peer, b => http.DeleteAsync(new Uri(b, ClipProtocol.PairPath), cancellationToken));
            response?.Dispose();
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or OperationCanceledException or ObjectDisposedException)
        {
            this.logger.LogInformation(ex, "Clipboard sharing: couldn't tell {Peer} sharing stopped", peer.Name);
        }
        finally
        {
            // Nothing more goes to it: its client and connections go too.
            Forget(peer.Fingerprint);
        }
    }

    /// <summary>Drops the clients kept for a peer (it was unpaired, or went away for good).</summary>
    public static void Forget(string fingerprint)
    {
        var gone = Clients.Keys.Where(k => String.Equals(k.Peer, fingerprint, StringComparison.OrdinalIgnoreCase)).ToList();
        foreach (var key in gone)
        {
            if (Clients.TryRemove(key, out var client) && client.IsValueCreated)
                client.Value.Dispose();
        }
    }

    /// <summary>The long-lived client for a peer, pinned to its fingerprint and showing this identity.</summary>
    HttpClient ClientFor(string fingerprint)
    {
        var key = (this.identity.Fingerprint, fingerprint.ToUpperInvariant());
        var identity = this.identity;
        return Clients.GetOrAdd(key, _ => new Lazy<HttpClient>(() => CreateClient(identity, fingerprint))).Value;
    }

    /// <summary>The request, to each of the peer's addresses until one answers.</summary>
    async Task<(Uri? Base, HttpResponseMessage? Response)> FirstAnswerAsync(ClipPeer peer, Func<Uri, Task<HttpResponseMessage>> send)
    {
        // IPv4 first: link-local IPv6 needs a scope that isn't always there.
        var addresses = peer.Addresses.OrderBy(a => a.AddressFamily == AddressFamily.InterNetwork ? 0 : 1).ToList();
        foreach (var address in addresses)
        {
            var host = address.AddressFamily == AddressFamily.InterNetworkV6 ? $"[{address}]" : address.ToString();
            var baseUri = new Uri($"https://{host}:{peer.Port}");
            try
            {
                return (baseUri, await send(baseUri));
            }
            catch (HttpRequestException ex)
            {
                this.logger.LogInformation(ex, "Clipboard sharing: {Peer} didn't answer at {Address}", peer.Name, address);
            }
        }
        return (null, null);
    }

    static HttpClient CreateClient(DropIdentity identity, string fingerprint)
    {
        var handler = new SocketsHttpHandler
        {
            ConnectTimeout = TimeSpan.FromSeconds(5),
            // Kept for the next copy a while, not for ever: the peer may have changed address or gone.
            PooledConnectionIdleTimeout = TimeSpan.FromMinutes(2),
            PooledConnectionLifetime = TimeSpan.FromMinutes(30),
            SslOptions = new SslClientAuthenticationOptions
            {
                ClientCertificates = new X509CertificateCollection { identity.Certificate },
                // The other Notcho is who it was found or paired as: its certificate's fingerprint, not a chain or a name.
                RemoteCertificateValidationCallback = (_, certificate, _, _) =>
                    certificate != null && String.Equals(DropIdentity.FingerprintOf(certificate), fingerprint, StringComparison.OrdinalIgnoreCase)
            }
        };
        return new HttpClient(handler) { Timeout = RequestTimeout };
    }

    static async Task<string> ReasonOf(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try
        {
            var refused = await response.Content.ReadFromJsonAsync(ClipJson.Default.ClipRefused, cancellationToken);
            if (!String.IsNullOrEmpty(refused?.Reason))
                return refused.Reason;
        }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or NotSupportedException or HttpRequestException)
        {
        }
        return response.StatusCode switch
        {
            HttpStatusCode.TooManyRequests => ClipReasons.Busy,
            HttpStatusCode.Forbidden => ClipReasons.NotPairing,
            _ => ClipReasons.Failed
        };
    }
}
