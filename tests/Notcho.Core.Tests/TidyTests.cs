using Notcho.Services;

namespace Notcho.Core.Tests;

/// <summary>
/// Tidy's finding, measuring and deleting: output is only output beside its project's marker, links are never followed,
/// what ages out only goes once untouched, empty files (sockets look like them) stay, and every item is where each tool
/// keeps it on each system.
/// </summary>
public sealed class TidyTests : IDisposable
{
    // The tests make real files, which the file system stamps with the computer's clock.
    static readonly TimeProvider Clock = TestClock.FromFiles();

    readonly DirectoryInfo root = Directory.CreateTempSubdirectory("notcho-tidy-");

    public void Dispose()
    {
        foreach (var entry in this.root.EnumerateFileSystemInfos("*", SearchOption.AllDirectories))
            entry.Attributes &= ~FileAttributes.ReadOnly;
        this.root.Delete(true);
    }

    string Dir(params string[] parts)
    {
        var path = Path.Combine([this.root.FullName, .. parts]);
        Directory.CreateDirectory(path);
        return path;
    }

    string File(int bytes, params string[] parts)
    {
        var path = Path.Combine([this.root.FullName, .. parts]);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        System.IO.File.WriteAllBytes(path, new byte[bytes]);
        return path;
    }

    IReadOnlyList<BuildOutput> Find(params string[] spare)
        => DevSpace.FindBuildOutput([this.root.FullName], DevSpace.Kinds(DevOs.MacOS), spare, CancellationToken.None);

    [Fact]
    public void TheUsualPlacesIncludeCodeOnTheDesktopAndInDocuments()
    {
        var home = this.Dir("home");
        var source = this.Dir("home", "source", "repos");
        var desktopDev = this.Dir("home", "Desktop", "dev");
        var documentsGitHub = this.Dir("home", "Documents", "GitHub");
        this.Dir("home", "Desktop", "Photos");

        Assert.Equal([source, desktopDev, documentsGitHub], DevSpace.DefaultFolders(home));
    }

    [Fact]
    public void TheUsualPlacesFollowADesktopKeptElsewhere()
    {
        // On Windows the Desktop is often in OneDrive, not the home folder; only the place the system gives is looked in.
        var home = this.Dir("home");
        this.Dir("home", "Desktop", "dev");
        var oneDriveDev = this.Dir("OneDrive", "Desktop", "dev");

        Assert.Equal([oneDriveDev], DevSpace.DefaultFolders(home, [Path.Combine(this.root.FullName, "OneDrive", "Desktop"), ""]));
    }

    [Fact]
    public void NeverSearchesAnIgnoredFolder()
    {
        this.File(1, "Kept", "App", "App.csproj");
        this.File(10, "Kept", "App", "bin", "App.dll");
        this.File(1, "Other", "Lib", "Lib.csproj");
        this.File(20, "Other", "Lib", "obj", "Lib.dll");

        var found = Assert.Single(this.Find(Path.Combine(this.root.FullName, "Kept")));

        Assert.Equal(Path.Combine(this.root.FullName, "Other", "Lib"), found.Project);
    }

    [Fact]
    public void LeavesAProjectWhoseOutputHoldsAnIgnoredFolder()
    {
        this.File(1, "App", "App.csproj");
        this.File(10, "App", "bin", "Keep", "tool.dll");

        Assert.Empty(this.Find(Path.Combine(this.root.FullName, "App", "bin", "Keep")));
    }

    [Fact]
    public void ItemsNeverOfferWhatTouchesAnIgnoredFolder()
    {
        var caches = this.Dir("Caches");
        this.File(10, "Caches", "com.example.keep", "cache.db");
        this.File(20, "Caches", "com.example.app", "cache.db");
        this.File(30, "Caches", "com.example.big", "Kept", "cache.db");
        var nuget = this.Dir("nuget");
        this.File(40, "nuget", "pkg", "pkg.nupkg");
        string[] spare = [Path.Combine(caches, "com.example.keep"), Path.Combine(caches, "com.example.big", "Kept"), Path.Combine(nuget, "pkg")];

        var contents = DevSpace.Measure(new TidyItem("app-caches", TidyGroup.System, [caches], TidyHow.Contents), Clock.GetUtcNow().UtcDateTime, CancellationToken.None, spare);
        var whole = DevSpace.Measure(new TidyItem("nuget-packages", TidyGroup.Caches, [nuget], TidyHow.Whole), Clock.GetUtcNow().UtcDateTime, CancellationToken.None, spare);

        Assert.Equal([Path.Combine(caches, "com.example.app")], contents.Targets);
        Assert.Equal(20, contents.Bytes);
        Assert.Empty(whole.Targets);
        Assert.Equal(0, whole.Bytes);
    }

    [Fact]
    public void TouchesIsInsideOrHolding()
    {
        var keep = Path.Combine(this.root.FullName, "a", "b");

        Assert.True(DevSpace.Touches(keep, [keep]));
        Assert.True(DevSpace.Touches(Path.Combine(keep, "c"), [keep]));
        Assert.True(DevSpace.Touches(Path.Combine(this.root.FullName, "a"), [keep]));
        Assert.False(DevSpace.Touches(Path.Combine(this.root.FullName, "a", "bb"), [keep]));
        Assert.False(DevSpace.Touches(keep, []));
    }

    [Fact]
    public void FindsOnlyTheOutputBesideAProjectFile()
    {
        this.File(10, "repo", "App", "App.csproj");
        this.File(100, "repo", "App", "bin", "Debug", "App.dll");
        this.File(50, "repo", "App", "obj", "project.assets.json");
        // A bin of scripts with no project beside it stays.
        this.File(5, "repo", "tools", "bin", "run.sh");
        // Inside node_modules and hidden folders isn't searched.
        this.File(1, "repo", "node_modules", "pkg", "Pkg.csproj");
        this.File(7, "repo", "node_modules", "pkg", "bin", "x");
        this.File(1, "repo", ".hidden", "H.fsproj");
        this.File(7, "repo", ".hidden", "bin", "x");

        var project = Assert.Single(this.Find());
        Assert.Equal("projects-dotnet", project.Kind);
        Assert.Equal(this.Dir("repo", "App"), project.Project);
        Assert.Equal(150, project.Bytes);
        Assert.Equal(2, project.Paths.Count);
    }

    [Fact]
    public void FindsEachKindBesideItsMarker()
    {
        this.File(1, "web", "package.json");
        this.File(40, "web", "node_modules", "left-pad", "index.js");
        this.File(1, "crate", "Cargo.toml");
        this.File(30, "crate", "target", "debug", "app");
        this.File(1, "android", "build.gradle.kts");
        this.File(20, "android", "build", "out.apk");
        this.Dir("ios", "App.xcodeproj");
        this.File(10, "ios", "build", "App.app");
        // A build folder of sources, with no Gradle or Xcode project beside it, stays.
        this.File(5, "plain", "build", "make.sh");

        var found = this.Find().ToDictionary(p => p.Kind);

        Assert.Equal(["projects-gradle", "projects-node", "projects-rust", "projects-xcode"], found.Keys.Order());
        Assert.Equal(40, found["projects-node"].Bytes);
        Assert.Equal(30, found["projects-rust"].Bytes);
        Assert.Equal(20, found["projects-gradle"].Bytes);
        Assert.Equal(10, found["projects-xcode"].Bytes);
    }

    [Fact]
    public void XcodeProjectsAreOnlyLookedForOnAMac()
    {
        Assert.Contains(DevSpace.Kinds(DevOs.MacOS), k => k.Id == "projects-xcode");
        Assert.DoesNotContain(DevSpace.Kinds(DevOs.Windows), k => k.Id == "projects-xcode");
        Assert.DoesNotContain(DevSpace.Kinds(DevOs.Linux), k => k.Id == "projects-xcode");
    }

    [Fact]
    public void LeavesTheRunningAppsOwnFolder()
    {
        this.File(1, "Me", "Me.csproj");
        var running = this.Dir("Me", "bin", "Debug", "net11.0");
        this.File(10, "Me", "bin", "Debug", "net11.0", "Me.dll");

        Assert.Empty(this.Find(running));
    }

    [Fact]
    public void NeverFollowsALinkWhenMeasuringOrDeleting()
    {
        Links.SkipUnlessAllowed(this.root.FullName);
        var precious = this.File(1000, "precious", "keep.txt");
        this.File(1, "App", "App.csproj");
        this.File(20, "App", "obj", "a.json");
        Directory.CreateSymbolicLink(Path.Combine(this.root.FullName, "App", "obj", "linked"), Path.GetDirectoryName(precious)!);

        var found = Assert.Single(this.Find());
        Assert.Equal(20, found.Bytes);

        var freed = DevSpace.Delete(Path.Combine(this.root.FullName, "App", "obj"), CancellationToken.None);

        Assert.Equal(new Freed(20, 0, 2), freed);
        Assert.False(Directory.Exists(Path.Combine(this.root.FullName, "App", "obj")));
        Assert.True(System.IO.File.Exists(precious));
    }

    [Fact]
    public void DeletesReadOnlyFilesAndFolders()
    {
        var file = this.File(30, "cache", "pack", "lib.dll");
        System.IO.File.SetAttributes(file, FileAttributes.ReadOnly);
        // Go's module cache: the folders can't be written either.
        new DirectoryInfo(Path.GetDirectoryName(file)!).Attributes |= FileAttributes.ReadOnly;

        var freed = DevSpace.Delete(Path.Combine(this.root.FullName, "cache"), CancellationToken.None);

        Assert.Equal(new Freed(30, 0, 1), freed);
        Assert.False(Directory.Exists(Path.Combine(this.root.FullName, "cache")));
    }

    [Fact]
    public void AStoppedDeleteLeavesTheFolderAndThrowsNothing()
    {
        this.File(10, "cache", "a.bin");
        this.File(20, "cache", "b.bin");
        using var stop = new CancellationTokenSource();
        stop.Cancel();

        var freed = DevSpace.Delete(Path.Combine(this.root.FullName, "cache"), stop.Token);

        Assert.Equal(default, freed);
        Assert.Equal(2, Directory.GetFiles(Path.Combine(this.root.FullName, "cache")).Length);
    }

    [Fact]
    public void AStopPartWayCountsWhatWasDeleted()
    {
        for (var i = 0; i < 6; i++)
            this.File(10, "cache", $"{i}.bin");
        var folder = Path.Combine(this.root.FullName, "cache");
        using var stop = new CancellationTokenSource();
        // Three files deleted before Stop, as a clean's walk would: they're counted, and the rest stay with the folder.
        var freed = Directory.GetFiles(folder).Take(3).Aggregate(default(Freed), (sum, f) => sum + DevSpace.Delete(f, stop.Token));
        stop.Cancel();
        freed += DevSpace.Delete(folder, stop.Token);

        Assert.Equal(new Freed(30, 0, 3), freed);
        Assert.Equal(3, Directory.GetFiles(folder).Length);
        Assert.True(Directory.Exists(folder));
    }

    [Fact]
    public void ALinkInPlaceOfTheFolderIsAllThatGoes()
    {
        Links.SkipUnlessAllowed(this.root.FullName);
        var precious = this.File(5, "precious", "keep.txt");
        var link = Path.Combine(this.root.FullName, "packages");
        Directory.CreateSymbolicLink(link, Path.GetDirectoryName(precious)!);

        DevSpace.Delete(link, CancellationToken.None);

        Assert.False(Directory.Exists(link));
        Assert.True(System.IO.File.Exists(precious));
    }

    [Fact]
    public void ContentsOnlyTakesWhatsBeenUntouchedLongEnough()
    {
        var now = Clock.GetUtcNow().UtcDateTime;
        var temp = this.Dir("temp");
        var old = this.File(10, "temp", "old.log");
        System.IO.File.SetLastWriteTimeUtc(old, now.AddDays(-30));
        var oldFolder = this.File(20, "temp", "stale", "a.bin");
        System.IO.File.SetLastWriteTimeUtc(oldFolder, now.AddDays(-30));
        Directory.SetLastWriteTimeUtc(Path.GetDirectoryName(oldFolder)!, now.AddDays(-30));
        // A folder in use: one file in it is new.
        var busy = this.File(5, "temp", "busy", "old.bin");
        System.IO.File.SetLastWriteTimeUtc(busy, now.AddDays(-30));
        this.File(5, "temp", "busy", "new.bin");
        this.File(7, "temp", "fresh.txt");
        // Hidden entries are the system's own.
        var hidden = this.File(3, "temp", ".X11-unix", "X0");
        System.IO.File.SetLastWriteTimeUtc(hidden, now.AddDays(-30));
        Directory.SetLastWriteTimeUtc(Path.GetDirectoryName(hidden)!, now.AddDays(-30));

        var use = DevSpace.Measure(new TidyItem("temp", TidyGroup.System, [temp], TidyHow.Contents, DevSpace.Untouched), now, CancellationToken.None);

        Assert.Equal([old, Path.GetDirectoryName(oldFolder)!], use.Targets.Order());
        Assert.Equal(30, use.Bytes);
        Assert.False(use.Blocked);
    }

    [Fact]
    public void ContentsLeavesWhatItsToldToSkip()
    {
        var caches = this.Dir("Caches");
        this.File(10, "Caches", "Yarn", "pkg.tgz");
        this.File(20, "Caches", "com.example.app", "cache.db");
        this.File(1, "Caches", "desktop.ini");

        var use = DevSpace.Measure(new TidyItem("app-caches", TidyGroup.System, [caches], TidyHow.Contents, Skip: [Path.Combine(caches, "Yarn"), "desktop.ini"]), Clock.GetUtcNow().UtcDateTime, CancellationToken.None);

        Assert.Equal([Path.Combine(caches, "com.example.app")], use.Targets);
        Assert.Equal(20, use.Bytes);
    }

    [Fact]
    public void EmptyFilesStayWhenAskedSoSocketsSurvive()
    {
        this.File(0, "tmux-501", "default");
        this.File(9, "tmux-501", "log.txt");

        var freed = DevSpace.Delete(Path.Combine(this.root.FullName, "tmux-501"), CancellationToken.None, keepEmpty: true);

        // The folder stays, holding what was kept; that isn't counted as left behind.
        Assert.Equal(new Freed(9, 0, 1), freed);
        Assert.True(System.IO.File.Exists(Path.Combine(this.root.FullName, "tmux-501", "default")));
        Assert.False(System.IO.File.Exists(Path.Combine(this.root.FullName, "tmux-501", "log.txt")));
    }

    [Fact]
    public void HoldsIsWholeFoldersOnly()
    {
        var sep = Path.DirectorySeparatorChar;
        Assert.True(DevSpace.Holds($"{sep}a{sep}bin", $"{sep}a{sep}bin{sep}Debug"));
        Assert.True(DevSpace.Holds($"{sep}a{sep}bin", $"{sep}a{sep}bin{sep}"));
        Assert.False(DevSpace.Holds($"{sep}a{sep}bin", $"{sep}a{sep}binary"));
    }

    static Dictionary<string, TidyItem> Items(DevOs os, Func<string, string?>? env = null) => (os switch
    {
        DevOs.MacOS => DevSpace.Items(os, "/Users/me", "", "/var/folders/xy/T", env ?? (_ => null), []),
        DevOs.Linux => DevSpace.Items(os, "/home/me", "", "/tmp", env ?? (_ => null), []),
        _ => DevSpace.Items(os, @"C:\Users\me", @"C:\Users\me\AppData\Local", @"C:\Users\me\AppData\Local\Temp", env ?? (_ => null), [@"C:\$Recycle.Bin\S-1-5-21"])
    }).ToDictionary(i => i.Id);

    [Fact]
    public void ItemsAreWhereEachSystemKeepsThem()
    {
        var mac = Items(DevOs.MacOS);
        var linux = Items(DevOs.Linux);
        var windows = Items(DevOs.Windows);

        Assert.Equal(Path.Combine("/Users/me", ".nuget", "packages"), Assert.Single(mac["nuget-packages"].Paths));
        Assert.Equal(Path.Combine("/Users/me", "Library", "Caches", "Yarn"), Assert.Single(mac["yarn"].Paths));
        Assert.Equal(Path.Combine("/home/me", ".cache", "pip"), Assert.Single(linux["pip"].Paths));
        Assert.Equal(Path.Combine(@"C:\Users\me\AppData\Local", "npm-cache", "_cacache"), Assert.Single(windows["npm"].Paths));
        Assert.Equal(3, windows["nuget-downloads"].Paths.Count);
        Assert.Equal(@"C:\$Recycle.Bin\S-1-5-21", Assert.Single(windows["trash"].Paths));
        Assert.Equal(Path.Combine("/Users/me", ".Trash"), Assert.Single(mac["trash"].Paths));
        Assert.Equal(DevSpace.Untouched, linux["temp"].OlderThan);
        Assert.Equal(TimeSpan.Zero, linux["trash"].OlderThan);
    }

    [Fact]
    public void XcodeIsOnlyOnAMacAndNeverItsArchives()
    {
        var mac = Items(DevOs.MacOS);
        var xcode = mac.Values.Where(i => i.Group == TidyGroup.Xcode).Select(i => i.Id).ToList();

        Assert.Equal(["xcode-derived-data", "xcode-device-support", "xcode-simulator-caches", "xcode-previews", "xcode-unavailable-simulators"], xcode);
        Assert.DoesNotContain(mac.Values.SelectMany(i => i.Paths), p => p.Contains("Archives"));
        Assert.DoesNotContain(Items(DevOs.Windows).Values, i => i.Group == TidyGroup.Xcode);
        Assert.DoesNotContain(Items(DevOs.Linux).Values, i => i.Group == TidyGroup.Xcode);
    }

    [Fact]
    public void AppCachesLeaveEveryOtherRowsFolderToThatRow()
    {
        var mac = Items(DevOs.MacOS);
        var caches = Path.Combine("/Users/me", "Library", "Caches");

        var skip = mac["app-caches"].Skip!;

        Assert.Contains(Path.Combine(caches, "Yarn"), skip);
        Assert.Contains(Path.Combine(caches, "pip"), skip);
        Assert.Contains(Path.Combine(caches, "Homebrew"), skip);
        Assert.Contains(Path.Combine(caches, "CocoaPods"), skip);
        Assert.Contains(Path.Combine(caches, "go-build"), skip);
        Assert.DoesNotContain(Items(DevOs.Windows).Keys, id => id == "app-caches");
    }

    [Fact]
    public void ItemsFollowTheVariablesThatMoveThem()
    {
        var vars = new Dictionary<string, string> { ["NUGET_PACKAGES"] = "/big/nuget", ["XDG_CACHE_HOME"] = "/xdg", ["CARGO_HOME"] = "/rust", ["GOMODCACHE"] = "/gomod" };
        var items = Items(DevOs.Linux, v => vars.GetValueOrDefault(v));

        Assert.Equal("/big/nuget", Assert.Single(items["nuget-packages"].Paths));
        Assert.Equal(Path.Combine("/xdg", "yarn"), Assert.Single(items["yarn"].Paths));
        Assert.Equal(Path.Combine("/rust", "registry", "cache"), items["cargo"].Paths[0]);
        Assert.Equal("/gomod", Assert.Single(items["go-modules"].Paths));
        Assert.Equal("/xdg", Assert.Single(items["app-caches"].Paths));
    }

    [Fact]
    public void RowIdsAreUnique()
    {
        foreach (var os in Enum.GetValues<DevOs>())
        {
            var ids = DevSpace.Kinds(os).Select(k => k.Id).Concat(Items(os).Keys).ToList();
            Assert.Equal(ids.Count, ids.Distinct().Count());
        }
    }
}
