using Notcho.Services;

namespace Notcho.Core.Tests;

/// <summary>
/// The places nothing Notcho cleans may delete, as a Mac, a PC and Linux name them: the system's folders, secrets and
/// project state wherever they are, the person's own folders for what a rule found, and never the home folder or Notcho's.
/// </summary>
public sealed class ProtectedPlacesTests
{
    static readonly ProtectedPlaces Mac = new(DevOsKind.MacOS, "/Users/sam",
        ["/System", "/bin", "/usr/bin", "/private/etc", "/Users/sam/Library/Keychains"],
        ["/Users/sam/Documents", "/Users/sam/Desktop", "/Users/sam/Downloads", "/Users/sam/Movies", "/Users/sam/Music", "/Users/sam/Pictures"],
        ["/Users/sam/Library/Application Support/Notcho"]);

    static readonly ProtectedPlaces Pc = new(DevOsKind.Windows, @"C:\Users\Sam",
        [@"C:\Windows"],
        [@"C:\Users\Sam\Documents", @"C:\Users\Sam\Downloads"],
        [@"C:\Users\Sam\AppData\Local\Notcho"]);

    static readonly ProtectedPlaces Linux = new(DevOsKind.Linux, "/home/sam",
        ["/etc", "/usr/bin"],
        ["/home/sam/Documents", "/home/sam/Downloads"],
        ["/home/sam/.local/share/Notcho"]);

    [Theory]
    [InlineData("/System/Library/Caches")]
    [InlineData("/usr/bin")]
    [InlineData("/private/etc/hosts")]
    [InlineData("/")]
    public void TheSystemsFoldersAreNeverDeleted(string path)
    {
        Assert.Equal(ProtectedReason.System, Mac.Why(path, ProtectedUse.Picked));
        Assert.Equal(ProtectedReason.System, Mac.Why(path, ProtectedUse.Found));
    }

    [Fact]
    public void AFolderHoldingTheSystemsIsRefusedToo() => Assert.Equal(ProtectedReason.System, Pc.Why(@"C:\", ProtectedUse.Picked));

    [Theory]
    [InlineData("/Users/sam/.ssh", ProtectedReason.Secret)]
    [InlineData("/Users/sam/.ssh/id_ed25519", ProtectedReason.Secret)]
    [InlineData("/Users/sam/dev/app/.env", ProtectedReason.Secret)]
    [InlineData("/Users/sam/dev/app/.env.production", ProtectedReason.Secret)]
    [InlineData("/Users/sam/.kube/config", ProtectedReason.Secret)]
    [InlineData("/Users/sam/Library/Containers/com.docker.docker/Data/vms/0/data/Docker.raw", ProtectedReason.Store)]
    [InlineData("/Users/sam/dev/app/.git", ProtectedReason.ProjectState)]
    [InlineData("/Users/sam/dev/app/.vscode/settings.json", ProtectedReason.ProjectState)]
    [InlineData("/Users/sam/Library/Caches/com.apple.iconservices.store", ProtectedReason.SystemCache)]
    public void SecretsStoresProjectStateAndSystemCachesAreRefusedWhereverTheyAre(string path, ProtectedReason reason)
        => Assert.Equal(reason, Mac.Why(path, ProtectedUse.Picked));

    [Fact]
    public void NamesAreMatchedWholeNotAsPartOfAnotherName()
    {
        Assert.True(Mac.Allows("/Users/sam/Library/Caches/environment-cache", ProtectedUse.Found));
        Assert.True(Mac.Allows("/Users/sam/dev/app/.envrc-cache", ProtectedUse.Found));
        Assert.True(Mac.Allows("/Users/sam/dev/app/.github-cache", ProtectedUse.Found));
    }

    [Fact]
    public void WhatARuleFoundInThePersonsOwnFoldersIsRefused()
    {
        Assert.Equal(ProtectedReason.UserFolder, Mac.Why("/Users/sam/Downloads/Installer.dmg", ProtectedUse.Found));
        Assert.Equal(ProtectedReason.UserFolder, Pc.Why(@"C:\Users\Sam\Documents\old\cache", ProtectedUse.Found));
    }

    [Fact]
    public void WhatThePersonPickedInTheirOwnFoldersMayGo()
    {
        Assert.True(Mac.Allows("/Users/sam/Downloads/Installer.dmg", ProtectedUse.Picked));
        Assert.True(Mac.Allows("/Users/sam/Movies/Old trip.mov", ProtectedUse.Picked));
    }

    [Fact]
    public void WhatARuleFoundInAFolderChosenForItMayGo()
    {
        var chosen = new[] { "/Users/sam/Documents/GitHub" };
        Assert.True(Mac.Allows("/Users/sam/Documents/GitHub/app/node_modules", ProtectedUse.Found, chosen));
        Assert.False(Mac.Allows("/Users/sam/Documents/Taxes/node_modules", ProtectedUse.Found, chosen));
    }

    [Theory]
    [InlineData("/Users/sam/Downloads")]
    [InlineData("/Users/sam/Pictures")]
    public void ThePersonsOwnFolderItselfNeverGoesEvenPicked(string path)
        => Assert.Equal(ProtectedReason.UserFolder, Mac.Why(path, ProtectedUse.Picked));

    [Theory]
    [InlineData("/Users/sam")]
    [InlineData("/Users")]
    public void TheHomeFolderAndWhatHoldsItNeverGo(string path)
        => Assert.Equal(ProtectedReason.Home, Mac.Why(path, ProtectedUse.Picked));

    [Fact]
    public void NotchosOwnFolderNeverGoes()
    {
        Assert.Equal(ProtectedReason.Notcho, Mac.Why("/Users/sam/Library/Application Support/Notcho/settings.db", ProtectedUse.Picked));
        Assert.Equal(ProtectedReason.Notcho, Mac.Why("/Users/sam/Library/Application Support", ProtectedUse.Picked));
    }

    [Fact]
    public void OrdinaryCachesMayGo()
    {
        Assert.True(Mac.Allows("/Users/sam/Library/Caches/com.example.app", ProtectedUse.Found));
        Assert.True(Mac.Allows("/Users/sam/Library/Developer/Xcode/DerivedData", ProtectedUse.Found));
        Assert.True(Pc.Allows(@"C:\Users\Sam\AppData\Local\Temp\x", ProtectedUse.Found));
        Assert.True(Linux.Allows("/home/sam/.cache/pip", ProtectedUse.Found));
    }

    [Fact]
    public void WindowsAndTheMacMatchWithoutCaseLinuxWithIt()
    {
        Assert.Equal(ProtectedReason.System, Pc.Why(@"c:\windows\Temp", ProtectedUse.Found));
        Assert.Equal(ProtectedReason.Secret, Mac.Why("/Users/sam/.SSH", ProtectedUse.Found));
        Assert.True(Linux.Allows("/home/sam/.SSH-backup-cache", ProtectedUse.Found));
        Assert.True(Linux.Allows("/ETC-copy/x", ProtectedUse.Found));
    }

    [Fact]
    public void WhatTheSystemMakesAgainMayGoFromThePersonsOwnFoldersButNotItsPlaces()
    {
        Assert.True(Mac.Allows("/Users/sam/Documents/Taxes/.DS_Store", ProtectedUse.Remade));
        Assert.Equal(ProtectedReason.ProjectState, Mac.Why("/Users/sam/dev/app/.git/.DS_Store", ProtectedUse.Remade));
        Assert.Equal(ProtectedReason.System, Mac.Why("/System/Library/.DS_Store", ProtectedUse.Remade));
        Assert.Equal(ProtectedReason.UserFolder, Mac.Why("/Users/sam/Documents", ProtectedUse.Remade));
    }

    [Fact]
    public void InsideWhatAToolMakesAgainOnlyAGitOrASecretCounts()
    {
        var folder = Path.Combine(Path.GetTempPath(), "notcho-remade-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(Path.Combine(folder, "pkg", ".vscode"));
            File.WriteAllText(Path.Combine(folder, "pkg", ".vscode", "settings.json"), "{}");
            Assert.True(ProtectedPlaces.Here.HoldsProtected(folder));
            Assert.False(ProtectedPlaces.Here.HoldsProtected(folder, remade: true));
            Directory.CreateDirectory(Path.Combine(folder, "pkg", ".git"));
            Assert.True(ProtectedPlaces.Here.HoldsProtected(folder, remade: true));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void AFolderAboutToGoThatHoldsASecretIsSeen()
    {
        var folder = Path.Combine(Path.GetTempPath(), "notcho-protected-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(Path.Combine(folder, "build", "nested"));
            File.WriteAllText(Path.Combine(folder, "build", "nested", "out.dll"), "x");
            Assert.False(ProtectedPlaces.Here.HoldsProtected(Path.Combine(folder, "build")));
            File.WriteAllText(Path.Combine(folder, "build", "nested", ".env"), "KEY=1");
            Assert.True(ProtectedPlaces.Here.HoldsProtected(Path.Combine(folder, "build")));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }
}
