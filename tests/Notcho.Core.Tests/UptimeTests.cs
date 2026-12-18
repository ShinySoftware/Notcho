using System.Net;
using System.Net.Security;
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

    static UptimeProbe Probe(Func<HttpRequestMessage, HttpResponseMessage> answer)
        => new(TimeProvider.System) { Handler = _ => new Fake(answer) };

    sealed class Fake(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(answer(request));
    }
}
