using System.Diagnostics;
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
/// connecting, as a visitor's would.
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

    public Task<UptimeResult> CheckAsync(UptimeWatch watch, CancellationToken cancellationToken)
        => watch.Kind == UptimeKind.Page ? this.CheckPageAsync(watch, cancellationToken) : this.CheckCertificateAsync(watch, cancellationToken);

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
