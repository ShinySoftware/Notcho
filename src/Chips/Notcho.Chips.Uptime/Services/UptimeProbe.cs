using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;
using Shiny;

namespace Notcho.Services;

/// <summary>Checks a watch once. An interface so the service can be driven by a made-up one.</summary>
public interface IUptimeProbe
{
    /// <summary>Checks the watch, never throwing: a failure is a result that isn't up.</summary>
    Task<UptimeResult> CheckAsync(UptimeWatch watch, CancellationToken cancellationToken);
}

/// <summary>
/// Checks watches over the network. A page is asked for with a plain GET (redirects not followed, as a 3xx already counts
/// as up), timed to its answer's first line, its body read only when the watch looks for text in it (and then only so
/// far); an https page's certificate is read as the connection is made. A certificate watch only makes the TLS
/// handshake. Each check has a connection of its own, so its certificate is always read and its time includes
/// connecting, as a visitor's would. A port watch only connects (and closes at once, sending nothing); a name is resolved
/// through the system's resolver, as an app on this computer would find it; a ping is one ICMP echo, its round trip the
/// time. What each answer means is <see cref="UptimeRules"/>'s.
/// </summary>
[Singleton]
public sealed class UptimeProbe : IUptimeProbe
{
    /// <summary>The most of a page's body read to look for the watch's text.</summary>
    const int MaxBody = 512 * 1024;

    readonly TimeProvider time;

    public UptimeProbe(TimeProvider time) => this.time = time;

    /// <summary>
    /// Makes the handler a page is asked through, given the callback that reads its certificate: a fresh
    /// <see cref="SocketsHttpHandler"/> here, a made-up one in the tests.
    /// </summary>
    internal Func<RemoteCertificateValidationCallback, HttpMessageHandler> Handler { get; init; } = callback => new SocketsHttpHandler
    {
        AllowAutoRedirect = false,
        ConnectTimeout = UptimeRules.Timeout,
        PooledConnectionLifetime = TimeSpan.Zero,
        AutomaticDecompression = System.Net.DecompressionMethods.All,
        SslOptions = new SslClientAuthenticationOptions { RemoteCertificateValidationCallback = callback }
    };

    /// <summary>Connects to a host and port, then lets go: a real socket here, a made-up one in the tests.</summary>
    internal Func<string, int, CancellationToken, Task> Connect { get; init; } = async (host, port, cancellationToken) =>
    {
        using var tcp = new TcpClient();
        await tcp.ConnectAsync(host, port, cancellationToken).ConfigureAwait(false);
    };

    /// <summary>A name's addresses, through the system's resolver here, made up in the tests.</summary>
    internal Func<string, CancellationToken, Task<IPAddress[]>> Resolve { get; init; } = Dns.GetHostAddressesAsync;

    /// <summary>One ICMP echo, its status and round trip in milliseconds: the system's ping here, made up in the tests.</summary>
    internal Func<string, TimeSpan, CancellationToken, Task<(IPStatus Status, long Milliseconds)>> Echo { get; init; } = async (host, timeout, cancellationToken) =>
    {
        using var ping = new Ping();
        var reply = await ping.SendPingAsync(host, timeout, cancellationToken: cancellationToken).ConfigureAwait(false);
        return (reply.Status, reply.RoundtripTime);
    };

    public Task<UptimeResult> CheckAsync(UptimeWatch watch, CancellationToken cancellationToken) => watch.Kind switch
    {
        UptimeKind.Page => this.CheckPageAsync(watch, cancellationToken),
        UptimeKind.Tcp => this.CheckPortAsync(watch, cancellationToken),
        UptimeKind.Dns => this.CheckNameAsync(watch, cancellationToken),
        UptimeKind.Ping => this.CheckPingAsync(watch, cancellationToken),
        _ => this.CheckCertificateAsync(watch, cancellationToken)
    };

    /// <summary>A port is up when it takes a connection within <see cref="UptimeRules.Timeout"/>; nothing is sent on it.</summary>
    async Task<UptimeResult> CheckPortAsync(UptimeWatch watch, CancellationToken cancellationToken)
    {
        var at = this.time.GetUtcNow();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(UptimeRules.Timeout);
        var clock = Stopwatch.StartNew();
        try
        {
            await this.Connect(watch.Host, watch.Port, timeout.Token).ConfigureAwait(false);
            return new UptimeResult(at, true, UptimeProblem.None, null, clock.Elapsed);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new UptimeResult(at, false, UptimeProblem.Timeout);
        }
        catch (SocketException ex)
        {
            return new UptimeResult(at, false, UptimeRules.SocketProblem(ex.SocketErrorCode));
        }
        catch (IOException)
        {
            return new UptimeResult(at, false, UptimeProblem.Unreachable);
        }
    }

    /// <summary>A name is up when it resolves within <see cref="UptimeRules.Timeout"/>, to the watch's address when it names one.</summary>
    async Task<UptimeResult> CheckNameAsync(UptimeWatch watch, CancellationToken cancellationToken)
    {
        var at = this.time.GetUtcNow();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(UptimeRules.Timeout);
        var clock = Stopwatch.StartNew();
        try
        {
            var addresses = await this.Resolve(watch.Host, timeout.Token).ConfigureAwait(false);
            var took = clock.Elapsed;
            var problem = UptimeRules.Resolved(addresses, watch.Contains);
            return new UptimeResult(at, problem == UptimeProblem.None, problem, null, took);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new UptimeResult(at, false, UptimeProblem.Timeout);
        }
        catch (SocketException ex)
        {
            return new UptimeResult(at, false, Unrefused(UptimeRules.SocketProblem(ex.SocketErrorCode)));
        }
    }

    /// <summary>
    /// A host is up when one echo comes back within <see cref="UptimeRules.Timeout"/>. Where the system won't let Notcho
    /// ping, the result says so (<see cref="UptimeProblem.NotAllowed"/>) rather than calling the host unreachable.
    /// </summary>
    async Task<UptimeResult> CheckPingAsync(UptimeWatch watch, CancellationToken cancellationToken)
    {
        var at = this.time.GetUtcNow();
        try
        {
            var (status, milliseconds) = await this.Echo(watch.Host, UptimeRules.Timeout, cancellationToken).ConfigureAwait(false);
            var problem = UptimeRules.PingProblem(status);
            return problem == UptimeProblem.None
                ? new UptimeResult(at, true, UptimeProblem.None, null, TimeSpan.FromMilliseconds(milliseconds))
                : new UptimeResult(at, false, problem);
        }
        catch (Exception ex) when (UptimeRules.PingRefusedBySystem(ex))
        {
            return new UptimeResult(at, false, UptimeProblem.NotAllowed);
        }
        catch (Exception ex) when (ex is PingException or SocketException or InvalidOperationException)
        {
            var problem = ex is SocketException socket ? UptimeRules.SocketProblem(socket.SocketErrorCode)
                : ex.InnerException is SocketException inner ? UptimeRules.SocketProblem(inner.SocketErrorCode)
                : UptimeProblem.Unreachable;
            return new UptimeResult(at, false, Unrefused(problem));
        }
    }

    /// <summary>Refused means nothing listening on a port: a name or a ping that fails that way is only unreachable.</summary>
    static UptimeProblem Unrefused(UptimeProblem problem) => problem == UptimeProblem.Refused ? UptimeProblem.Unreachable : problem;

    async Task<UptimeResult> CheckPageAsync(UptimeWatch watch, CancellationToken cancellationToken)
    {
        var at = this.time.GetUtcNow();
        var certificate = new CertificateSeen();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(UptimeRules.Timeout);
        var handler = this.Handler(certificate.Check);
        using var client = new HttpClient(handler, disposeHandler: true) { Timeout = Timeout.InfiniteTimeSpan };
        using var request = new HttpRequestMessage(HttpMethod.Get, watch.Target);
        request.Headers.UserAgent.ParseAdd("Notcho/1.0");
        var clock = Stopwatch.StartNew();
        try
        {
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
            var took = clock.Elapsed;
            var status = (int)response.StatusCode;
            var body = watch.Contains.Trim().Length > 0 && status is >= 200 and < 400 ? await ReadSomeAsync(response, timeout.Token).ConfigureAwait(false) : null;
            var up = UptimeRules.IsUp(status, body, watch.Contains);
            var problem = up ? UptimeProblem.None : status is >= 200 and < 400 ? UptimeProblem.MissingText : UptimeProblem.Status;
            return new UptimeResult(at, up, problem, status, took, certificate.Expires, certificate.Trusted);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new UptimeResult(at, false, UptimeProblem.Timeout, null, null, certificate.Expires, certificate.Trusted);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or SocketException or System.Security.Authentication.AuthenticationException)
        {
            return new UptimeResult(at, false, UptimeProblem.Unreachable, null, null, certificate.Expires, certificate.Trusted);
        }
    }

    /// <summary>The start of a page's body, as text, up to <see cref="MaxBody"/>: enough to find the watch's text on any sane page.</summary>
    static async Task<string> ReadSomeAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        var buffer = new byte[MaxBody];
        var read = 0;
        var last = -1;
        while (read < buffer.Length && last != 0)
        {
            last = await stream.ReadAsync(buffer.AsMemory(read), cancellationToken).ConfigureAwait(false);
            read += last;
        }
        return System.Text.Encoding.UTF8.GetString(buffer, 0, read);
    }

    async Task<UptimeResult> CheckCertificateAsync(UptimeWatch watch, CancellationToken cancellationToken)
    {
        var at = this.time.GetUtcNow();
        var certificate = new CertificateSeen();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(UptimeRules.Timeout);
        var clock = Stopwatch.StartNew();
        try
        {
            using var tcp = new TcpClient();
            await tcp.ConnectAsync(watch.Host, watch.Port, timeout.Token).ConfigureAwait(false);
            await using var tls = new SslStream(tcp.GetStream(), leaveInnerStreamOpen: false);
            var options = new SslClientAuthenticationOptions { TargetHost = watch.Host, RemoteCertificateValidationCallback = certificate.Check };
            await tls.AuthenticateAsClientAsync(options, timeout.Token).ConfigureAwait(false);
            var took = clock.Elapsed;
            return new UptimeResult(at, true, UptimeProblem.None, null, took, certificate.Expires, certificate.Trusted);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new UptimeResult(at, false, UptimeProblem.Timeout, null, null, certificate.Expires, certificate.Trusted);
        }
        catch (Exception ex) when (ex is IOException or SocketException or System.Security.Authentication.AuthenticationException)
        {
            return new UptimeResult(at, false, UptimeProblem.Unreachable, null, null, certificate.Expires, certificate.Trusted);
        }
    }

    /// <summary>
    /// The certificate a server showed, read as the connection is made. It's let through whatever's wrong with it, so a
    /// page with a bad certificate still says whether it answered; what's wrong is kept for the watch to show.
    /// </summary>
    sealed class CertificateSeen
    {
        public DateTimeOffset? Expires { get; private set; }

        public bool? Trusted { get; private set; }

        public bool Check(object sender, X509Certificate? certificate, X509Chain? chain, SslPolicyErrors errors)
        {
            var seen = certificate as X509Certificate2;
            if (seen != null)
                this.Expires = new DateTimeOffset(seen.NotAfter.ToUniversalTime(), TimeSpan.Zero);
            this.Trusted = seen != null && errors == SslPolicyErrors.None;
            return true;
        }
    }
}
