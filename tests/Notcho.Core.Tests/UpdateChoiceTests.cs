using System.Text.Json;
using Notcho.Platform;
using Notcho.Services;

namespace Notcho.Core.Tests;

/// <summary>
/// Which release the updater offers, against GitHub's real list of Notcho releases (saved in Fixtures, newest 20 as
/// the app asks for them): never an older one, always the newest with this head's download.
/// </summary>
public sealed class UpdateChoiceTests
{
    sealed class MacZips : IAppUpdater
    {
        public string AssetName(string version) => $"Notcho-{version}.zip";

        public Task InstallAsync(AppRelease release, IProgress<double> progress, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    /// <summary>The Windows and Linux heads' names (WindowsAppUpdater, LinuxAppUpdater), which open the download instead.</summary>
    sealed class Download(string pattern) : IAppUpdater
    {
        public string AssetName(string version) => String.Format(pattern, version);

        public bool OpensDownload => true;

        public Task InstallAsync(AppRelease release, IProgress<double> progress, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    static readonly IAppUpdater Updater = new MacZips();

    static JsonElement Real()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "github-releases.json");
        return JsonDocument.Parse(File.ReadAllText(path)).RootElement;
    }

    static JsonElement List(params (string Tag, bool Prerelease, bool HasZip)[] releases)
    {
        var items = releases.Select(r => new
        {
            tag_name = r.Tag,
            name = $"Notcho {r.Tag.TrimStart('v')}",
            draft = false,
            prerelease = r.Prerelease,
            published_at = "2026-12-01T00:00:00Z",
            html_url = $"https://github.com/ShinySoftware/Notcho/releases/tag/{r.Tag}",
            body = "",
            assets = r.HasZip
                ? new[] { new { name = $"Notcho-{r.Tag.TrimStart('v')}.zip", browser_download_url = $"https://example.com/{r.Tag}.zip" } }
                : []
        });
        return JsonDocument.Parse(JsonSerializer.Serialize(items)).RootElement;
    }

    [Theory]
    [InlineData("5.1.0", "1.4.1", 1)]
    [InlineData("1.10.0", "1.9.0", 1)]
    [InlineData("5.2.0", "5.2.0-beta2", 1)]
    [InlineData("5.2.0-beta10", "5.2.0-beta2", 1)]
    [InlineData("5.2.0-beta2", "5.1.0", 1)]
    [InlineData("v5.1.0", "5.1", 0)]
    [InlineData("5.1.0+abc123", "5.1.0", 0)]
    [InlineData("1.0", "5.1.0", -1)]
    public void VersionsOrderAsNumbers(string a, string b, int sign)
    {
        Assert.Equal(sign, Math.Sign(ReleaseVersion.Compare(a, b)!.Value));
        Assert.Equal(-sign, Math.Sign(ReleaseVersion.Compare(b, a)!.Value));
    }

    [Theory]
    [InlineData("not a version")]
    [InlineData("1.2.3.4")]
    [InlineData("")]
    public void NonsenseDoesntCompare(string version) => Assert.Null(ReleaseVersion.Compare(version, "1.0.0"));

    [Theory]
    [InlineData("1.0")]       // a local build: the bundle's own 1.0
    [InlineData("1.4.0")]
    [InlineData("1.4.1")]
    [InlineData("3.0.2")]
    [InlineData("5.0.1")]
    public void AnOlderVersionIsOfferedTheNewest(string current)
    {
        var offered = UpdateService.ToOffer(Real(), Updater, current, previews: true);

        Assert.NotNull(offered);
        Assert.Equal("5.1.0", offered.Version);
        Assert.Equal("https://github.com/ShinySoftware/Notcho/releases/download/v5.1.0/Notcho-5.1.0.zip", offered.Download.ToString());
    }

    [Theory]
    [InlineData("5.1.0")]
    [InlineData("5.1.0+abc123")]
    [InlineData("5.2.0")]
    [InlineData("6.0.0-beta1")]
    public void TheNewestOrLaterIsOfferedNothing(string current) => Assert.Null(UpdateService.ToOffer(Real(), Updater, current, previews: true));

    [Fact]
    public void WhatWasMissedRunsNewestFirstFromTheOneAfterTheRunningOne()
    {
        var offered = UpdateService.ToOffer(Real(), Updater, "4.1.0", previews: true)!;

        Assert.Equal(["5.1.0", "5.0.1", "5.0.0", "4.2.0"], offered.Missed.Select(m => m.Version));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void APointReleaseIsOffered(bool previews)
    {
        var list = List(("v1.2.1", false, true), ("v1.2.0", false, true));

        Assert.Equal("1.2.1", UpdateService.ToOffer(list, Updater, "1.2.0", previews)?.Version);
        Assert.Null(UpdateService.ToOffer(list, Updater, "1.2.1", previews));
    }

    [Fact]
    public void AReleaseWithoutThisHeadsDownloadIsNotOffered()
    {
        // 5.3.0 is still building (no zip yet): 5.2.0 is the one to offer.
        var list = List(("v5.3.0", false, false), ("v5.2.0", false, true), ("v5.1.0", false, true));

        Assert.Equal("5.2.0", UpdateService.ToOffer(list, Updater, "5.1.0", previews: true)?.Version);
    }

    [Fact]
    public void WithoutPreviewsAPrereleaseIsNeverOffered()
    {
        var beta = List(("v5.2.0-beta1", true, true), ("v5.1.0", false, true));
        Assert.Null(UpdateService.ToOffer(beta, Updater, "5.1.0", previews: false));
        // An older release than the running one, newer than a preview: the newest release still wins.
        Assert.Equal("5.1.0", UpdateService.ToOffer(beta, Updater, "5.0.0", previews: false)?.Version);
    }

    [Fact]
    public void OnAPreviewWithPreviewsOffTheNextReleaseIsOffered()
    {
        var list = List(("v5.3.0-beta1", true, true), ("v5.2.0", false, true), ("v5.2.0-beta1", true, true));
        Assert.Equal("5.2.0", UpdateService.ToOffer(list, Updater, "5.2.0-beta1", previews: false)?.Version);
    }

    [Fact]
    public void ANewerPrereleaseIsOfferedAndItsReleaseBeatsIt()
    {
        var beta = List(("v5.2.0-beta1", true, true), ("v5.1.0", false, true));
        Assert.Equal("5.2.0-beta1", UpdateService.ToOffer(beta, Updater, "5.1.0", previews: true)?.Version);

        var released = List(("v5.2.0", false, true), ("v5.2.0-beta1", true, true), ("v5.1.0", false, true));
        Assert.Equal("5.2.0", UpdateService.ToOffer(released, Updater, "5.2.0-beta1", previews: true)?.Version);
    }

    [Fact]
    public void TheListsOrderDoesntMatter()
    {
        var shuffled = List(("v1.4.1", false, true), ("v5.1.0", false, true), ("v3.0.0", false, true), ("v1.10.0", false, true));

        Assert.Equal("5.1.0", UpdateService.ToOffer(shuffled, Updater, "1.4.0", previews: true)?.Version);
    }

    [Theory]
    [InlineData("Notcho-{0}-windows-x64-setup.exe")]
    [InlineData("Notcho-{0}-windows-arm64-setup.exe")]
    [InlineData("Notcho-{0}-linux-x64.deb")]
    [InlineData("Notcho-{0}-linux-arm64.deb")]
    public void WindowsAndLinuxAreOfferedTheSameRelease(string pattern)
    {
        var offered = UpdateService.ToOffer(Real(), new Download(pattern), "1.4.1", previews: true);

        Assert.NotNull(offered);
        Assert.Equal("5.1.0", offered.Version);
        Assert.Equal($"https://github.com/ShinySoftware/Notcho/releases/download/v5.1.0/{String.Format(pattern, "5.1.0")}", offered.Download.ToString());
    }
}
