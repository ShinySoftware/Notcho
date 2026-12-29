using System.Net;
using System.Net.NetworkInformation;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Notcho.Services;

namespace Notcho.Core.Tests;

/// <summary>
/// Uptime's watches as stored and typed, its rules (two failures before down, a certificate's days, when to check next),
/// and the probe against a made-up handler: never the network.
/// </summary>
public sealed class UptimeTests
{
    static readonly DateTimeOffset Now = new(2026, 12, 18, 12, 0, 0, TimeSpan.Zero);

    static UptimeWatch Page(string contains = "", int every = 5, int warn = 14)
        => new("w1", "API", "https://api.example.com/health", every, contains, warn);

    static UptimeResult Ok(int minutesAgo, DateTimeOffset? expires = null, bool trusted = true)
        => new(Now.AddMinutes(-minutesAgo), true, UptimeProblem.None, 200, TimeSpan.FromMilliseconds(120), expires, expires == null ? null : trusted);

    static UptimeResult Fail(int minutesAgo)
        => new(Now.AddMinutes(-minutesAgo), false, UptimeProblem.Timeout);

    [Theory]
    [InlineData("https://example.com/health", "https://example.com/health")]
    [InlineData("http://intranet.local:8080/", "http://intranet.local:8080/")]
    [InlineData("example.com", "https://example.com")]
    [InlineData("example.com/status", "https://example.com/status")]
    [InlineData("Mail.Example.com:993", "mail.example.com:993")]
    [InlineData("10.0.0.5:443", "10.0.0.5:443")]
    public void TypedAddressesAreKeptAsWatches(string typed, string kept)
        => Assert.Equal(kept, UptimeWatch.Normalise(typed));

    [Theory]
    [InlineData("")]
    [InlineData("not a site")]
    [InlineData("ftp://example.com")]
    [InlineData("localhost")]
    [InlineData("example.com:99999")]
    public void WhatCantBeWatchedIsTurnedAway(string typed) => Assert.Null(UptimeWatch.Normalise(typed));

    [Fact]
    public void KindHostAndPortComeFromTheTarget()
    {
        var page = UptimeWatch.New("https://api.example.com/health");
        Assert.Equal(UptimeKind.Page, page.Kind);
        Assert.True(page.HasCertificate);
        Assert.Equal("api.example.com", page.Title);

        var certificate = UptimeWatch.New("mail.example.com:993", "Mail");
        Assert.Equal(UptimeKind.Certificate, certificate.Kind);
        Assert.Equal(("mail.example.com", 993), (certificate.Host, certificate.Port));
        Assert.Equal("Mail", certificate.Title);

        Assert.False(UptimeWatch.New("http://intranet.local/").HasCertificate);
    }

    [Fact]
    public void AWatchSurvivesBeingStored()
    {
        var watch = new UptimeWatch("abc", "Shop | \"main\"", "https://shop.example.com", 15, "Add to cart", 30);
        Assert.Equal(watch, UptimeWatch.Parse(watch.Format()));
        Assert.Null(UptimeWatch.Parse("not json"));
        Assert.Null(UptimeWatch.Parse("{\"id\":\"x\"}"));
    }

    [Fact]
    public void AnIntervalFromElsewhereSnapsToAChoice()
    {
        Assert.Equal(1, UptimeWatch.Interval(0));
        Assert.Equal(5, UptimeWatch.Interval(4));
        Assert.Equal(15, UptimeWatch.Interval(60));
    }

    [Theory]
    [InlineData(200, null, "", true)]
    [InlineData(301, null, "", true)]
    [InlineData(404, null, "", false)]
    [InlineData(503, null, "", false)]
    [InlineData(200, "<p>All systems OK</p>", "systems ok", true)]
    [InlineData(200, "<p>Maintenance</p>", "systems ok", false)]
    public void WhatCountsAsUp(int status, string? body, string contains, bool up) => Assert.Equal(up, UptimeRules.IsUp(status, body, contains));

    [Fact]
    public void NothingCheckedIsUnknown() => Assert.Equal(UptimeHealth.Unknown, UptimeRules.Assess(Page(), [], Now).Health);

    [Fact]
    public void OneFailureIsNotDown()
    {
        var assessment = UptimeRules.Assess(Page(), [Ok(10), Ok(5), Fail(0)], Now);
        Assert.Equal(UptimeHealth.Failing, assessment.Health);
        Assert.False(assessment.IsWrong);
    }

    [Fact]
    public void TwoFailuresInARowAreDown()
    {
        var assessment = UptimeRules.Assess(Page(), [Ok(10), Fail(5), Fail(0)], Now);
        Assert.Equal(UptimeHealth.Down, assessment.Health);
        Assert.True(assessment.IsWrong);
    }

    [Fact]
    public void ASuccessEndsTheRun() => Assert.Equal(UptimeHealth.Up, UptimeRules.Assess(Page(), [Fail(10), Fail(5), Ok(0)], Now).Health);

    [Fact]
    public void ACertificateInsideTheWindowIsExpiring()
    {
        var assessment = UptimeRules.Assess(Page(warn: 14), [Ok(0, Now.AddDays(3).AddHours(5))], Now);
        Assert.Equal(UptimeHealth.Expiring, assessment.Health);
        Assert.Equal(3, assessment.CertificateDays);
        Assert.True(assessment.IsWrong);
    }

    [Fact]
    public void ACertificateOutsideTheWindowIsFine()
        => Assert.Equal(UptimeHealth.Up, UptimeRules.Assess(Page(warn: 14), [Ok(0, Now.AddDays(60))], Now).Health);

    [Fact]
    public void AnExpiredOrUntrustedCertificateIsAProblem()
    {
        Assert.Equal(UptimeHealth.Certificate, UptimeRules.Assess(Page(), [Ok(0, Now.AddDays(-1))], Now).Health);
        Assert.Equal(UptimeHealth.Certificate, UptimeRules.Assess(Page(), [Ok(0, Now.AddDays(200), trusted: false)], Now).Health);
    }

    [Fact]
    public void TheLastCertificateReadCountsWhenTheLatestCheckReadNone()
    {
        var assessment = UptimeRules.Assess(Page(), [Ok(5, Now.AddDays(2)), Fail(0)], Now);
        Assert.Equal(2, assessment.CertificateDays);
        Assert.Equal(UptimeHealth.Expiring, assessment.Health);
    }

    [Fact]
    public void DownOutranksACertificate()
        => Assert.Equal(UptimeHealth.Down, UptimeRules.Assess(Page(), [Ok(10, Now.AddDays(2)), Fail(5), Fail(0)], Now).Health);

    [Fact]
    public void DaysLeftRoundDown()
    {
        Assert.Equal(0, UptimeRules.DaysLeft(Now.AddHours(23), Now));
        Assert.Equal(1, UptimeRules.DaysLeft(Now.AddHours(25), Now));
        Assert.Equal(-1, UptimeRules.DaysLeft(Now.AddHours(-1), Now));
    }

    [Fact]
    public void AllWellWaitsTheWatchsInterval()
    {
        Assert.Equal(TimeSpan.FromMinutes(5), UptimeRules.NextCheck(Page(every: 5), 0, 0.5));
        Assert.Equal(TimeSpan.FromMinutes(4.5), UptimeRules.NextCheck(Page(every: 5), 0, 0));
        Assert.Equal(TimeSpan.FromMinutes(5.5), UptimeRules.NextCheck(Page(every: 5), 0, 1));
    }

    [Fact]
    public void AFirstFailureIsConfirmedSoon()
        => Assert.Equal(UptimeRules.Confirm, UptimeRules.NextCheck(Page(every: 15), 1, 0.5));

    [Fact]
    public void DownBacksOffToALimit()
    {
        Assert.Equal(TimeSpan.FromMinutes(5), UptimeRules.NextCheck(Page(every: 5), 2, 0.5));
        Assert.Equal(TimeSpan.FromMinutes(10), UptimeRules.NextCheck(Page(every: 5), 3, 0.5));
        Assert.Equal(TimeSpan.FromMinutes(20), UptimeRules.NextCheck(Page(every: 5), 4, 0.5));
        Assert.Equal(UptimeRules.LongestBackOff, UptimeRules.NextCheck(Page(every: 5), 40, 0.5));
    }

    [Fact]
    public void ALongGapBetweenTicksIsASleep()
    {
        Assert.False(UptimeRules.Slept(TimeSpan.FromSeconds(12), TimeSpan.FromSeconds(10)));
        Assert.True(UptimeRules.Slept(TimeSpan.FromMinutes(40), TimeSpan.FromSeconds(10)));
    }

    [Fact]
    public async Task ThePageThatAnswersIsUpAndTimed()
    {
        var probe = Probe(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("ok: all systems go") });
        var result = await probe.CheckAsync(Page("all systems go"), CancellationToken.None);
        Assert.True(result.Up);
        Assert.Equal(200, result.Status);
        Assert.NotNull(result.Took);
    }

    [Fact]
    public async Task ThePageWithoutItsTextIsNotUp()
    {
        var probe = Probe(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("maintenance") });
        var result = await probe.CheckAsync(Page("all systems go"), CancellationToken.None);
        Assert.False(result.Up);
        Assert.Equal(UptimeProblem.MissingText, result.Problem);
    }

    [Fact]
    public async Task AnErrorStatusIsNotUp()
    {
        var probe = Probe(_ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        var result = await probe.CheckAsync(Page(), CancellationToken.None);
        Assert.False(result.Up);
        Assert.Equal((UptimeProblem.Status, 503), (result.Problem, result.Status));
    }

    [Fact]
    public async Task NoAnswerIsATimeout()
    {
        var probe = Probe(_ => throw new TaskCanceledException("timed out"));
        Assert.Equal(UptimeProblem.Timeout, (await probe.CheckAsync(Page(), CancellationToken.None)).Problem);
    }

    [Fact]
    public async Task ARefusedConnectionIsUnreachable()
    {
        var probe = Probe(_ => throw new HttpRequestException("refused"));
        Assert.Equal(UptimeProblem.Unreachable, (await probe.CheckAsync(Page(), CancellationToken.None)).Problem);
    }

    [Fact]
    public async Task TheCertificateShownIsReadWhateverIsWrongWithIt()
    {
        using var key = RSA.Create(2048);
        var request = new CertificateRequest("CN=api.example.com", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var notAfter = new DateTimeOffset(2027, 1, 2, 0, 0, 0, TimeSpan.Zero);
        using var certificate = request.CreateSelfSigned(notAfter.AddYears(-1), notAfter);
        var probe = new UptimeProbe(TimeProvider.System)
        {
            Handler = callback => new Fake(_ =>
            {
                // As a real handshake would: the chain doesn't check out, and the probe lets it through all the same.
                Assert.True(callback(new object(), certificate, null, SslPolicyErrors.RemoteCertificateChainErrors));
                return new HttpResponseMessage(HttpStatusCode.OK);
            })
        };
        var result = await probe.CheckAsync(Page(), CancellationToken.None);
        Assert.True(result.Up);
        Assert.Equal(notAfter, result.CertificateExpires);
        Assert.False(result.CertificateTrusted);
        Assert.Equal(UptimeHealth.Certificate, UptimeRules.Assess(Page(), [result], Now).Health);
    }

    [Fact]
    public void AWatchSavedBeforeKindsReadsAsItDid()
    {
        var page = UptimeWatch.Parse("{\"id\":\"a\",\"name\":\"\",\"target\":\"https://example.com\",\"every\":5,\"contains\":\"\",\"warn\":14}")!;
        var certificate = UptimeWatch.Parse("{\"id\":\"b\",\"name\":\"\",\"target\":\"mail.example.com:993\",\"every\":5,\"contains\":\"\",\"warn\":14}")!;
        Assert.Equal(UptimeKind.Page, page.Kind);
        Assert.Equal(UptimeKind.Certificate, certificate.Kind);
        // Written back as it was: no kind is added to a watch that had none.
        Assert.DoesNotContain("kind", page.Format());
        Assert.DoesNotContain("kind", certificate.Format());
    }

    [Theory]
    [InlineData(UptimeKind.Page, "http")]
    [InlineData(UptimeKind.Certificate, "certificate")]
    [InlineData(UptimeKind.Tcp, "tcp")]
    [InlineData(UptimeKind.Dns, "dns")]
    [InlineData(UptimeKind.Ping, "ping")]
    public void EachKindIsStoredByItsName(UptimeKind kind, string name)
    {
        Assert.Equal(name, UptimeWatch.KindName(kind));
        var watch = new UptimeWatch("k", "Thing", "example.com", 1, "10.0.0.5", 14) { Kind = kind };
        Assert.Contains($"\"kind\":\"{name}\"", watch.Format());
        Assert.Equal(watch, UptimeWatch.Parse(watch.Format()));
        Assert.Equal(kind, UptimeWatch.Parse(watch.Format())!.Kind);
    }

    [Fact]
    public void AKindThisVersionDoesntKnowIsLeftOut()
        => Assert.Null(UptimeWatch.Parse("{\"id\":\"a\",\"target\":\"example.com\",\"kind\":\"smtp\"}"));

    [Theory]
    [InlineData(UptimeKind.Tcp, "localhost:3000", "localhost:3000")]
    [InlineData(UptimeKind.Tcp, "DB.Example.com:5432", "db.example.com:5432")]
    [InlineData(UptimeKind.Tcp, "https://example.com/health", "example.com:443")]
    [InlineData(UptimeKind.Dns, "Example.com", "example.com")]
    [InlineData(UptimeKind.Dns, "example.com.", "example.com")]
    [InlineData(UptimeKind.Dns, "https://api.example.com/health", "api.example.com")]
    [InlineData(UptimeKind.Ping, "10.0.0.1", "10.0.0.1")]
    [InlineData(UptimeKind.Ping, "router", "router")]
    [InlineData(UptimeKind.Page, "example.com", "https://example.com")]
    [InlineData(UptimeKind.Page, "localhost:8080", "https://localhost:8080")]
    [InlineData(UptimeKind.Certificate, "mail.example.com:993", "mail.example.com:993")]
    public void TypedTargetsAreKeptForTheirKind(UptimeKind kind, string typed, string kept)
        => Assert.Equal(kept, UptimeWatch.Normalise(typed, kind));

    [Theory]
    [InlineData(UptimeKind.Tcp, "localhost")]
    [InlineData(UptimeKind.Tcp, "localhost:0")]
    [InlineData(UptimeKind.Tcp, "localhost:70000")]
    [InlineData(UptimeKind.Dns, "example.com:53")]
    [InlineData(UptimeKind.Dns, "example.com/path")]
    [InlineData(UptimeKind.Ping, "")]
    [InlineData(UptimeKind.Ping, "two words")]
    public void WhatCantBeAWatchOfItsKindIsTurnedAway(UptimeKind kind, string typed) => Assert.Null(UptimeWatch.Normalise(typed, kind));

    [Fact]
    public void APortANameAndAPingHaveTheirHostAndNoCertificate()
    {
        var port = UptimeWatch.New("localhost:3000", kind: UptimeKind.Tcp);
        Assert.Equal((UptimeKind.Tcp, "localhost", 3000), (port.Kind, port.Host, port.Port));
        Assert.Equal("localhost:3000", port.Title);
        Assert.False(port.HasCertificate);

        var name = UptimeWatch.New("example.com", kind: UptimeKind.Dns);
        Assert.Equal((UptimeKind.Dns, "example.com", 0), (name.Kind, name.Host, name.Port));
        Assert.False(name.HasCertificate);

        var ping = UptimeWatch.New("10.0.0.1", "Router", kind: UptimeKind.Ping);
        Assert.Equal(("10.0.0.1", "Router"), (ping.Host, ping.Title));
        Assert.False(ping.HasCertificate);
    }

    [Fact]
    public void OnlyAWatchThatReadsCertificatesIsJudgedByOne()
    {
        var port = UptimeWatch.New("localhost:443", kind: UptimeKind.Tcp);
        Assert.Equal(UptimeHealth.Up, UptimeRules.Assess(port, [Ok(0, Now.AddDays(-1))], Now).Health);
        Assert.Null(UptimeRules.Assess(port, [Ok(0, Now.AddDays(-1))], Now).CertificateDays);
    }

    [Theory]
    [InlineData(SocketError.ConnectionRefused, UptimeProblem.Refused)]
    [InlineData(SocketError.TimedOut, UptimeProblem.Timeout)]
    [InlineData(SocketError.HostNotFound, UptimeProblem.NoAddress)]
    [InlineData(SocketError.NetworkUnreachable, UptimeProblem.Unreachable)]
    public void ASocketsErrorSaysWhy(SocketError error, UptimeProblem problem) => Assert.Equal(problem, UptimeRules.SocketProblem(error));

    [Fact]
    public void ANameIsUpWhenItResolvesToWhatsExpected()
    {
        IPAddress[] addresses = [IPAddress.Parse("10.0.0.5"), IPAddress.Parse("2001:db8::1")];
        Assert.Equal(UptimeProblem.None, UptimeRules.Resolved(addresses, ""));
        Assert.Equal(UptimeProblem.None, UptimeRules.Resolved(addresses, " 10.0.0.5 "));
        Assert.Equal(UptimeProblem.None, UptimeRules.Resolved(addresses, "2001:DB8::1"));
        Assert.Equal(UptimeProblem.None, UptimeRules.Resolved([IPAddress.Parse("::ffff:10.0.0.5")], "10.0.0.5"));
        Assert.Equal(UptimeProblem.WrongAddress, UptimeRules.Resolved(addresses, "10.0.0.6"));
        Assert.Equal(UptimeProblem.NoAddress, UptimeRules.Resolved([], ""));
        Assert.True(UptimeRules.IsExpectedAddress(""));
        Assert.True(UptimeRules.IsExpectedAddress("10.0.0.5"));
        Assert.False(UptimeRules.IsExpectedAddress("example.com"));
    }

    [Theory]
    [InlineData(IPStatus.Success, UptimeProblem.None)]
    [InlineData(IPStatus.TimedOut, UptimeProblem.Timeout)]
    [InlineData(IPStatus.TtlExpired, UptimeProblem.Timeout)]
    [InlineData(IPStatus.DestinationHostUnreachable, UptimeProblem.Unreachable)]
    public void APingsReplySaysWhy(IPStatus status, UptimeProblem problem) => Assert.Equal(problem, UptimeRules.PingProblem(status));

    [Fact]
    public void APingTheSystemRefusesIsSaidAsSuch()
    {
        Assert.True(UptimeRules.PingRefusedBySystem(new PlatformNotSupportedException()));
        Assert.True(UptimeRules.PingRefusedBySystem(new UnauthorizedAccessException()));
        Assert.True(UptimeRules.PingRefusedBySystem(new PingException("no", new SocketException((int)SocketError.AccessDenied))));
        Assert.False(UptimeRules.PingRefusedBySystem(new PingException("no", new SocketException((int)SocketError.HostUnreachable))));
    }

    [Fact]
    public async Task APortThatTakesAConnectionIsUp()
    {
        // On loopback, never the network: a listener of the test's own.
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var result = await new UptimeProbe(TimeProvider.System).CheckAsync(UptimeWatch.New($"127.0.0.1:{port}", kind: UptimeKind.Tcp), CancellationToken.None);
        Assert.True(result.Up);
        Assert.NotNull(result.Took);
        Assert.Null(result.CertificateExpires);
    }

    [Fact]
    public async Task APortNothingListensOnIsRefused()
    {
        var probe = new UptimeProbe(TimeProvider.System) { Connect = (_, _, _) => throw new SocketException((int)SocketError.ConnectionRefused) };
        var result = await probe.CheckAsync(UptimeWatch.New("localhost:3000", kind: UptimeKind.Tcp), CancellationToken.None);
        Assert.Equal((false, UptimeProblem.Refused), (result.Up, result.Problem));
    }

    [Fact]
    public async Task ANameIsResolvedAndCheckedAgainstItsAddress()
    {
        var probe = new UptimeProbe(TimeProvider.System) { Resolve = (_, _) => Task.FromResult(new[] { IPAddress.Parse("10.0.0.5") }) };
        var any = UptimeWatch.New("example.com", kind: UptimeKind.Dns);
        Assert.True((await probe.CheckAsync(any, CancellationToken.None)).Up);
        var wrong = await probe.CheckAsync(any with { Contains = "10.0.0.6" }, CancellationToken.None);
        Assert.Equal((false, UptimeProblem.WrongAddress), (wrong.Up, wrong.Problem));

        var missing = new UptimeProbe(TimeProvider.System) { Resolve = (_, _) => throw new SocketException((int)SocketError.HostNotFound) };
        Assert.Equal(UptimeProblem.NoAddress, (await missing.CheckAsync(any, CancellationToken.None)).Problem);
    }

    [Fact]
    public async Task APingIsTimedByItsRoundTrip()
    {
        var probe = new UptimeProbe(TimeProvider.System) { Echo = (_, _, _) => Task.FromResult((IPStatus.Success, 12L)) };
        var result = await probe.CheckAsync(UptimeWatch.New("10.0.0.1", kind: UptimeKind.Ping), CancellationToken.None);
        Assert.True(result.Up);
        Assert.Equal(TimeSpan.FromMilliseconds(12), result.Took);

        var lost = new UptimeProbe(TimeProvider.System) { Echo = (_, _, _) => Task.FromResult((IPStatus.TimedOut, 0L)) };
        Assert.Equal(UptimeProblem.Timeout, (await lost.CheckAsync(UptimeWatch.New("10.0.0.1", kind: UptimeKind.Ping), CancellationToken.None)).Problem);
    }

    [Fact]
    public async Task APingTheSystemWontSendIsNotAllowedRatherThanDown()
    {
        var probe = new UptimeProbe(TimeProvider.System) { Echo = (_, _, _) => throw new PingException("refused", new SocketException((int)SocketError.AccessDenied)) };
        var result = await probe.CheckAsync(UptimeWatch.New("10.0.0.1", kind: UptimeKind.Ping), CancellationToken.None);
        Assert.Equal((false, UptimeProblem.NotAllowed), (result.Up, result.Problem));
    }

    static UptimeProbe Probe(Func<HttpRequestMessage, HttpResponseMessage> answer)
        => new(TimeProvider.System) { Handler = _ => new Fake(answer) };

    sealed class Fake(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(answer(request));
    }
}
