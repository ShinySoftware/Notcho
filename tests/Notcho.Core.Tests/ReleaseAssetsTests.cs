using System.Runtime.InteropServices;
using System.Text.Json;
using Notcho.Platform;
using Notcho.Services;

namespace Notcho.Core.Tests;

/// <summary>
/// What the Windows and Linux updaters download and check: the names they ask for, found in GitHub's real list of
/// Notcho releases (Fixtures), the release's SHA256SUMS.txt read as sha256sum writes it, the installer's arguments, which
/// package manager installed a Linux copy and the command that installs the next one.
/// </summary>
public sealed class ReleaseAssetsTests
{
    /// <summary>An updater that asks for a fixed name, as each head's does for its own architecture and package.</summary>
    sealed class Asks(Func<string, string> name) : IAppUpdater
    {
        public string AssetName(string version) => name(version);

        public Task InstallAsync(AppRelease release, IProgress<double> progress, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    static JsonElement Real()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "github-releases.json");
        return JsonDocument.Parse(File.ReadAllText(path)).RootElement;
    }

    [Theory]
    [InlineData(Architecture.X64, "Notcho-5.1.0-windows-x64-setup.exe")]
    [InlineData(Architecture.Arm64, "Notcho-5.1.0-windows-arm64-setup.exe")]
    public void WindowsIsOfferedItsInstallerWithTheChecksums(Architecture architecture, string expected)
    {
        Assert.Equal(expected, ReleaseAssets.WindowsInstaller("5.1.0", architecture));

        var updater = new Asks(v => ReleaseAssets.WindowsInstaller(v, architecture)!);
        var offered = UpdateService.ToOffer(Real(), updater, "5.0.1", previews: false);

        Assert.NotNull(offered);
        Assert.Equal("5.1.0", offered.Version);
        Assert.Equal($"https://github.com/ShinySoftware/Notcho/releases/download/v5.1.0/{expected}", offered.Download.ToString());
        Assert.Equal("https://github.com/ShinySoftware/Notcho/releases/download/v5.1.0/SHA256SUMS.txt", offered.Checksums?.ToString());
    }

    [Theory]
    [InlineData(Architecture.X64, LinuxPackageKind.Deb, "Notcho-5.1.0-linux-x64.deb")]
    [InlineData(Architecture.X64, LinuxPackageKind.Rpm, "Notcho-5.1.0-linux-x64.rpm")]
    [InlineData(Architecture.Arm64, LinuxPackageKind.Deb, "Notcho-5.1.0-linux-arm64.deb")]
    [InlineData(Architecture.Arm64, LinuxPackageKind.Rpm, "Notcho-5.1.0-linux-arm64.rpm")]
    public void LinuxIsOfferedThePackageItWasInstalledFrom(Architecture architecture, LinuxPackageKind kind, string expected)
    {
        Assert.Equal(expected, ReleaseAssets.LinuxPackage("5.1.0", architecture, kind));

        var offered = UpdateService.ToOffer(Real(), new Asks(v => ReleaseAssets.LinuxPackage(v, architecture, kind)!), "5.0.1", previews: false);
        Assert.Equal($"https://github.com/ShinySoftware/Notcho/releases/download/v5.1.0/{expected}", offered?.Download.ToString());
    }

    [Fact]
    public void NoArchitectureOrPackageNoDownload()
    {
        Assert.Null(ReleaseAssets.WindowsInstaller("5.1.0", Architecture.X86));
        Assert.Null(ReleaseAssets.LinuxPackage("5.1.0", Architecture.X64, LinuxPackageKind.None));
        Assert.Null(ReleaseAssets.LinuxPackage("5.1.0", Architecture.Arm, LinuxPackageKind.Deb));
        // What an updater without one asks for: nothing is offered.
        Assert.Null(UpdateService.ToOffer(Real(), new Asks(_ => ""), "1.0", previews: true));
    }

    [Fact]
    public void ChecksumsAreReadAsSha256sumWritesThem()
    {
        var a = new string('a', 64);
        var b = new string('B', 64);
        var text = $"{a}  Notcho-5.1.0.zip\r\n{b} *Notcho-5.1.0-windows-x64-setup.exe\n\nnot a line\n{a[..63]}  short.deb\n";

        var sums = ReleaseChecksums.Parse(text);

        Assert.Equal(2, sums.Count);
        Assert.Equal(a, sums["Notcho-5.1.0.zip"]);
        Assert.Equal(b.ToLowerInvariant(), ReleaseChecksums.Find(text, "Notcho-5.1.0-windows-x64-setup.exe"));
        Assert.Null(ReleaseChecksums.Find(text, "Notcho-5.1.0-linux-x64.deb"));
        Assert.Null(ReleaseChecksums.Find(text, "short.deb"));
    }

    [Fact]
    public async Task AFilesHashIsSha256sums()
    {
        var path = Path.GetTempFileName();
        try
        {
            await File.WriteAllTextAsync(path, "abc", TestContext.Current.CancellationToken);
            // sha256sum of "abc".
            Assert.Equal("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad", await ReleaseChecksums.HashAsync(path, TestContext.Current.CancellationToken));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void TheInstallerRunsSilentlyAndOpensNotchoAgain()
    {
        var arguments = ReleaseAssets.WindowsInstallerArguments(@"C:\Temp\install.log");

        Assert.Contains("/VERYSILENT", arguments);
        Assert.Contains("/SUPPRESSMSGBOXES", arguments);
        Assert.Contains("/NORESTART", arguments);
        Assert.Contains(ReleaseAssets.RelaunchFlag, arguments);
        Assert.Contains(@"/LOG=C:\Temp\install.log", arguments);
    }

    [Fact]
    public void InnoSetupChecksForTheRelaunchFlag()
    {
        // The installer opens Notcho after a silent install only with the flag the updater passes.
        var script = File.ReadAllText(Path.Combine(RepoRoot(), "installers", "windows", "Notcho.iss"));
        Assert.Contains($"'{ReleaseAssets.RelaunchFlag}'", script);
        Assert.Contains("Check: RelaunchAfterUpdate", script);
    }

    [Theory]
    [InlineData("notcho: /opt/notcho/Notcho.Linux\n", null, LinuxPackageKind.Deb)]
    [InlineData("notcho:amd64: /opt/notcho/Notcho.Linux", null, LinuxPackageKind.Deb)]
    [InlineData(null, "notcho", LinuxPackageKind.Rpm)]
    [InlineData(null, "notcho\n", LinuxPackageKind.Rpm)]
    [InlineData("something-else: /opt/notcho/Notcho.Linux", null, LinuxPackageKind.None)]
    [InlineData(null, "file /opt/notcho/Notcho.Linux is not owned by any package", LinuxPackageKind.None)]
    [InlineData(null, null, LinuxPackageKind.None)]
    public void TheLinuxPackageIsWhicheverOwnsTheProgram(string? dpkg, string? rpm, LinuxPackageKind expected)
        => Assert.Equal(expected, ReleaseAssets.LinuxKind(dpkg, rpm));

    static Func<string, string?> Has(params string[] programs)
        => program => programs.Contains(program) ? $"/usr/bin/{program}" : null;

    [Fact]
    public void ADebIsInstalledWithAptThroughPkexec()
    {
        var command = LinuxPackageInstall.Command(LinuxPackageKind.Deb, "/tmp/n.deb", Has("pkexec", "apt-get", "dpkg"));
        Assert.Equal("/usr/bin/pkexec", command?.Program);
        Assert.Equal(["/usr/bin/apt-get", "install", "-y", "/tmp/n.deb"], command?.Arguments);

        var plain = LinuxPackageInstall.Command(LinuxPackageKind.Deb, "/tmp/n.deb", Has("pkexec", "dpkg"));
        Assert.Equal(["/usr/bin/dpkg", "-i", "/tmp/n.deb"], plain?.Arguments);
    }

    [Fact]
    public void AnRpmIsInstalledWithDnfZypperOrRpm()
    {
        Assert.Equal("/usr/bin/dnf", LinuxPackageInstall.Command(LinuxPackageKind.Rpm, "/tmp/n.rpm", Has("pkexec", "dnf", "zypper", "rpm"))?.Arguments[0]);
        Assert.Equal("/usr/bin/zypper", LinuxPackageInstall.Command(LinuxPackageKind.Rpm, "/tmp/n.rpm", Has("pkexec", "zypper", "rpm"))?.Arguments[0]);
        Assert.Equal(["/usr/bin/rpm", "-U", "/tmp/n.rpm"], LinuxPackageInstall.Command(LinuxPackageKind.Rpm, "/tmp/n.rpm", Has("pkexec", "rpm"))?.Arguments);
    }

    [Fact]
    public void NoPkexecOrNoToolNoCommand()
    {
        Assert.Null(LinuxPackageInstall.Command(LinuxPackageKind.Deb, "/tmp/n.deb", Has("apt-get")));
        Assert.Null(LinuxPackageInstall.Command(LinuxPackageKind.Rpm, "/tmp/n.rpm", Has("pkexec", "apt-get")));
        Assert.Null(LinuxPackageInstall.Command(LinuxPackageKind.None, "/tmp/n", Has("pkexec", "apt-get", "rpm")));
    }

    [Theory]
    [InlineData(126, true)]
    [InlineData(127, true)]
    [InlineData(1, false)]
    [InlineData(100, false)]
    public void PkexecSaysWhenThePasswordWasntGiven(int code, bool refused) => Assert.Equal(refused, LinuxPackageInstall.WasRefused(code));

    static string RepoRoot()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder != null && !File.Exists(Path.Combine(folder.FullName, "Notcho.slnx")))
            folder = folder.Parent;
        return folder?.FullName ?? throw new DirectoryNotFoundException("Notcho.slnx not found above the test.");
    }
}
