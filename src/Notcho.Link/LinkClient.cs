using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.Security;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Security.Cryptography.X509Certificates;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Notcho.Drop;

namespace Notcho.Link;

/// <summary>How a pairing went: the Notcho paired with, or why not (one of <see cref="LinkReasons"/>).</summary>
public sealed record LinkPairResult(LinkPairedPeer? Paired, string? Reason)
{
    public static LinkPairResult Refused(string reason) => new(null, reason);
}

/// <summary>How a message went: the reply's bytes (empty for none) when it was taken, else why not (one of <see cref="LinkReasons"/>).</summary>
public sealed record LinkSendResult(byte[]? Reply, string? Reason)
{
    public static LinkSendResult Refused(string reason) => new(null, reason);
}

/// <summary>
/// Pairs with another Notcho, sends it features' messages, and tells it when it's removed. Its own certificate says who
/// it is; the other's must match the fingerprint it was found or paired with, so nothing else can stand in for it.
/// Nothing here throws for what the network or the other side does.
/// </summary>
public sealed class LinkClient
{
    static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(30);

    /// <summary>
    /// One client per identity and peer, shared by every LinkClient: each message would otherwise make its own handler,
    /// and so a TCP connection and a full TLS handshake, per peer. Its connections close when idle; a peer's client goes
    /// when this Notcho removes it.
    /// </summary>
    static readonly ConcurrentDictionary<(string Identity, string Peer), Lazy<HttpClient>> Clients = new();

    readonly DropIdentity identity;
    readonly string name;
    readonly ILogger logger;

    public LinkClient(DropIdentity identity, string name, ILogger? logger = null)
    {
        this.identity = identity;
        this.name = name;
        this.logger = logger ?? NullLogger.Instance;
    }

    /// <summary>Pairs with the Notcho showing <paramref name="code"/>.</summary>
    public async Task<LinkPairResult> PairAsync(LinkPeer peer, string code, CancellationToken cancellationToken = default)
    {
        var given = new string((code ?? "").Where(Char.IsDigit).ToArray());
        if (given.Length != LinkPairingCode.Digits)
            return LinkPairResult.Refused(LinkReasons.WrongCode);

        try
        {
            var http = this.ClientFor(peer.Fingerprint);
            var (baseUri, started) = await this.FirstAnswerAsync(peer, b => http.PostAsJsonAsync(new Uri(b, LinkProtocol.PairStartPath), new LinkPairStart(this.identity.Id, this.name), LinkJson.Default.LinkPairStart, cancellationToken));
            if (baseUri == null || started == null)
                return LinkPairResult.Refused(LinkReasons.Unreachable);

            LinkPairChallenge? challenge;
            using (started)
            {
                if (!started.IsSuccessStatusCode)
                    return LinkPairResult.Refused(await ReasonOf(started, cancellationToken));
                challenge = await started.Content.ReadFromJsonAsync(LinkJson.Default.LinkPairChallenge, cancellationToken);
            }
            if (challenge == null)
                return LinkPairResult.Refused(LinkReasons.Failed);

            var srp = new LinkSrp.Client();
            var answer = srp.Answer(Convert.FromBase64String(challenge.Salt), Convert.FromBase64String(challenge.B), LinkSrp.User(peer.Fingerprint, this.identity.Fingerprint), given);
            if (answer is not { } proof)
                return LinkPairResult.Refused(LinkReasons.Failed);

            var finish = new LinkPairFinish(challenge.SessionId, Convert.ToBase64String(proof.A), Convert.ToBase64String(proof.M1));
            using var finished = await http.PostAsJsonAsync(new Uri(baseUri, LinkProtocol.PairFinishPath), finish, LinkJson.Default.LinkPairFinish, cancellationToken);
            if (!finished.IsSuccessStatusCode)
                return LinkPairResult.Refused(await ReasonOf(finished, cancellationToken));
            var done = await finished.Content.ReadFromJsonAsync(LinkJson.Default.LinkPairDone, cancellationToken);
            // The other side has to have known the code too: a server that only took our proof isn't paired with.
            if (done == null || !srp.Check(Convert.FromBase64String(done.M2)))
                return LinkPairResult.Refused(LinkReasons.Failed);

            var shown = String.IsNullOrWhiteSpace(done.Name) ? peer.Name : done.Name.Trim();
            return new LinkPairResult(new LinkPairedPeer(peer.Fingerprint, done.Id ?? peer.Id, shown), null);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return LinkPairResult.Refused(LinkReasons.Unreachable);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or FormatException or System.Text.Json.JsonException or ObjectDisposedException)
        {
            this.logger.LogWarning(ex, "Notcho pairing: pairing with {Peer} failed", peer.Name);
            return LinkPairResult.Refused(LinkReasons.Failed);
        }
    }

    /// <summary>Sends a feature's message on <paramref name="channel"/>: the reply when the other side took it, else why not.</summary>
    public async Task<LinkSendResult> SendAsync(LinkPeer peer, string channel, byte[] body, CancellationToken cancellationToken = default)
    {
        if (!LinkProtocol.IsChannelName(channel))
            return LinkSendResult.Refused(LinkReasons.UnknownChannel);
        try
        {
            var http = this.ClientFor(peer.Fingerprint);
            var (_, response) = await this.FirstAnswerAsync(peer, b =>
            {
                var content = new ByteArrayContent(body);
                content.Headers.ContentType = new MediaTypeHeaderValue(LinkProtocol.BodyType);
                var request = new HttpRequestMessage(HttpMethod.Post, new Uri(b, LinkProtocol.ChannelPath + channel)) { Content = content };
                request.Headers.Add(LinkProtocol.NameHeader, Uri.EscapeDataString(this.name));
                return http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            });
            if (response == null)
                return LinkSendResult.Refused(LinkReasons.Unreachable);
            using (response)
            {
                if (!response.IsSuccessStatusCode)
                    return LinkSendResult.Refused(await ReasonOf(response, cancellationToken));
                if (response.Content.Headers.ContentLength > LinkProtocol.MaxReplyBytes)
                    return LinkSendResult.Refused(LinkReasons.TooBig);
                return new LinkSendResult(await response.Content.ReadAsByteArrayAsync(cancellationToken), null);
            }
        }
        // Disposed: the peer was removed while this was on its way.
        catch (Exception ex) when (ex is HttpRequestException or IOException or OperationCanceledException or ObjectDisposedException)
        {
            this.logger.LogInformation(ex, "Notcho pairing: sending on {Channel} to {Peer} failed", channel, peer.Name);
            return LinkSendResult.Refused(LinkReasons.Unreachable);
        }
    }

    /// <summary>
    /// Opens a feature's stream to a paired Notcho: the pipe when it took it, else why not. Its certificate is pinned as a
    /// message's is, and this Notcho's shown, so the other end knows who's on it.
    /// </summary>
    public async Task<LinkOpenResult> OpenStreamAsync(LinkPeer peer, string stream, CancellationToken cancellationToken = default)
    {
        if (!LinkProtocol.IsChannelName(stream))
            return LinkOpenResult.Refused(LinkReasons.UnknownChannel);
        var addresses = peer.Addresses.OrderBy(a => a.AddressFamily == AddressFamily.InterNetwork ? 0 : 1).ToList();
        var reason = LinkReasons.Unreachable;
        foreach (var address in addresses.TakeWhile(_ => reason == LinkReasons.Unreachable))
        {
            var host = address.AddressFamily == AddressFamily.InterNetworkV6 ? $"[{address}]" : address.ToString();
            var socket = this.CreateSocket(peer.Fingerprint);
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeout.CancelAfter(TimeSpan.FromSeconds(5));
                await socket.ConnectAsync(new Uri($"wss://{host}:{peer.Port}{LinkProtocol.StreamPath}{stream}"), timeout.Token);
                return new LinkOpenResult(new ClientLinkPipe(socket) { Stream = stream, Fingerprint = peer.Fingerprint }, null);
            }
            catch (Exception ex) when (ex is WebSocketException or HttpRequestException or IOException or OperationCanceledException or ObjectDisposedException)
            {
                // Answered with a status: the other side turned it away, and another address would say the same.
                reason = socket.HttpStatusCode switch
                {
                    0 => LinkReasons.Unreachable,
                    HttpStatusCode.TooManyRequests => LinkReasons.Busy,
                    HttpStatusCode.Forbidden => LinkReasons.NotAllowed,
                    HttpStatusCode.NotFound => LinkReasons.UnknownChannel,
                    _ => LinkReasons.Failed
                };
                socket.Dispose();
                if (cancellationToken.IsCancellationRequested)
                    return LinkOpenResult.Refused(LinkReasons.Unreachable);
                this.logger.LogInformation(ex, "Notcho pairing: opening {Stream} to {Peer} at {Address} failed", stream, peer.Name, address);
            }
        }
        return LinkOpenResult.Refused(reason);
    }

    /// <summary>A socket that shows this identity and takes only the peer's certificate, as a message's client does.</summary>
    ClientWebSocket CreateSocket(string fingerprint)
    {
        var socket = new ClientWebSocket();
        socket.Options.ClientCertificates = new X509CertificateCollection { this.identity.Certificate };
        socket.Options.RemoteCertificateValidationCallback = (_, certificate, _, _) =>
            certificate != null && String.Equals(DropIdentity.FingerprintOf(certificate), fingerprint, StringComparison.OrdinalIgnoreCase);
        socket.Options.CollectHttpResponseDetails = true;
        socket.Options.KeepAliveInterval = TimeSpan.FromSeconds(5);
        socket.Options.KeepAliveTimeout = TimeSpan.FromSeconds(10);
        socket.Options.SetRequestHeader(LinkProtocol.NameHeader, Uri.EscapeDataString(this.name));
        return socket;
    }

    /// <summary>Tells a paired Notcho that this one has removed it, so it forgets this one too. Best effort.</summary>
    public async Task UnpairAsync(LinkPeer peer, CancellationToken cancellationToken = default)
    {
        try
        {
            var http = this.ClientFor(peer.Fingerprint);
            var (_, response) = await this.FirstAnswerAsync(peer, b => http.DeleteAsync(new Uri(b, LinkProtocol.PairPath), cancellationToken));
            response?.Dispose();
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or OperationCanceledException or ObjectDisposedException)
        {
            this.logger.LogInformation(ex, "Notcho pairing: couldn't tell {Peer} it was removed", peer.Name);
        }
        finally
        {
            // Nothing more goes to it: its client and connections go too.
            Forget(peer.Fingerprint);
        }
    }

    /// <summary>Drops the clients kept for a peer (it was removed, or went away for good).</summary>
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
    async Task<(Uri? Base, HttpResponseMessage? Response)> FirstAnswerAsync(LinkPeer peer, Func<Uri, Task<HttpResponseMessage>> send)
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
                this.logger.LogInformation(ex, "Notcho pairing: {Peer} didn't answer at {Address}", peer.Name, address);
            }
        }
        return (null, null);
    }

    static HttpClient CreateClient(DropIdentity identity, string fingerprint)
    {
        var handler = new SocketsHttpHandler
        {
            ConnectTimeout = TimeSpan.FromSeconds(5),
            // Kept for the next message a while, not for ever: the peer may have changed address or gone.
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
        return new HttpClient(handler) { Timeout = RequestTimeout, MaxResponseContentBufferSize = LinkProtocol.MaxReplyBytes };
    }

    static async Task<string> ReasonOf(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try
        {
            var refused = await response.Content.ReadFromJsonAsync(LinkJson.Default.LinkRefused, cancellationToken);
            if (!String.IsNullOrEmpty(refused?.Reason))
                return refused.Reason;
        }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or NotSupportedException or HttpRequestException)
        {
        }
        return response.StatusCode switch
        {
            HttpStatusCode.TooManyRequests => LinkReasons.Busy,
            HttpStatusCode.Forbidden => LinkReasons.NotPairing,
            HttpStatusCode.NotFound => LinkReasons.UnknownChannel,
            HttpStatusCode.RequestEntityTooLarge => LinkReasons.TooBig,
            _ => LinkReasons.Failed
        };
    }
}
