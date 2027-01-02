using Microsoft.Extensions.Logging.Abstractions;
using Notcho.Platform;
using Notcho.Services;

namespace Notcho.Core.Tests;

/// <summary>
/// Disk space's newer rows and its word with the protected places: the person's own files (large ones, installers,
/// phones' backups and software updates) found by their size and age rules, never where the protected places say no,
/// picked one by one and only ever put in the Trash; the new caches where each system keeps them; Docker's and Time
/// Machine's answers read; and every clean leaving, and counting, what's protected at the last moment.
/// </summary>
public sealed class TidyYourFilesTests : IDisposable
{
    readonly DirectoryInfo root = Directory.CreateTempSubdirectory("notcho-tidy-yours-");

    public void Dispose() => this.root.Delete(true);

    string Home => Path.Combine(this.root.FullName, "home");

    string Under(params string[] parts) => Path.Combine([this.Home, .. parts]);

    string Dir(params string[] parts)
    {
        var path = this.Under(parts);
        Directory.CreateDirectory(path);
        return path;
    }

    /// <summary>A file of <paramref name="bytes"/>, sparse, so a big one costs nothing on the disk.</summary>
    string File(long bytes, params string[] parts)
    {
        var path = this.Under(parts);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using (var stream = System.IO.File.Create(path))
            stream.SetLength(bytes);
        return path;
    }

    static DevOsKind Kind => OperatingSystem.IsWindows() ? DevOsKind.Windows : OperatingSystem.IsMacOS() ? DevOsKind.MacOS : DevOsKind.Linux;

    /// <summary>A pretend system whose home is the test's folder, with its own folders and a system folder beside it.</summary>
    ProtectedPlaces Places() => new(Kind, this.Home,
        [Path.Combine(this.root.FullName, "System")],
        new[] { "Documents", "Desktop", "Downloads", "Movies", "Pictures" }.Select(f => this.Under(f)),
        [this.Under("Notcho")]);

    TidyGuard Guard(params string[] chosen) => new(this.Places(), chosen);

    // The tests make real files, which the file system stamps with the computer's clock.
    static readonly TimeProvider Clock = TestClock.FromFiles();

    static DateTime Now => Clock.GetUtcNow().UtcDateTime;

    // The paths of the new rows, as each system keeps them.

    static Dictionary<string, TidyItem> Items(DevOs os, Func<string, string?>? env = null) => (os switch
    {
        DevOs.MacOS => DevSpace.Items(os, "/Users/me", "", "/var/folders/xy/T", env ?? (_ => null), []),
        DevOs.Linux => DevSpace.Items(os, "/home/me", "", "/tmp", env ?? (_ => null), []),
        _ => DevSpace.Items(os, @"C:\Users\me", @"C:\Users\me\AppData\Local", @"C:\Users\me\AppData\Local\Temp", env ?? (_ => null), [], @"C:\Users\me\AppData\Roaming", @"C:\Users\me\Downloads", @"D:\OneDrive\Desktop")
    }).ToDictionary(i => i.Id);

    [Fact]
    public void YourFilesAreOnlyEverPutInTheTrash()
    {
        foreach (var os in Enum.GetValues<DevOs>())
        {
            var yours = Items(os).Values.Where(i => i.Group == TidyGroup.YourFiles).ToList();
            Assert.All(yours, i => Assert.Equal(TidyHow.Trash, i.How));
            Assert.Contains(yours, i => i.Id == DevSpace.LargeFilesId);
            Assert.Contains(yours, i => i.Id == DevSpace.InstallersId);
            Assert.Contains(yours, i => i.Id == DevSpace.PhoneFirmwareId);
            Assert.DoesNotContain(Items(os).Values.Where(i => i.How == TidyHow.Trash), i => i.Group != TidyGroup.YourFiles);
        }
    }

    [Fact]
    public void YourFilesAreLookedForWhereEachSystemKeepsThem()
    {
        var mac = Items(DevOs.MacOS);
        var windows = Items(DevOs.Windows);
        var linux = Items(DevOs.Linux);

        Assert.Equal(["/Users/me"], mac[DevSpace.LargeFilesId].Paths);
        Assert.Equal([Path.Combine("/Users/me", "Downloads"), Path.Combine("/Users/me", "Desktop")], mac[DevSpace.InstallersId].Paths);
        Assert.Equal([@"C:\Users\me\Downloads", @"D:\OneDrive\Desktop"], windows[DevSpace.InstallersId].Paths);
        Assert.Equal(Path.Combine("/Users/me", "Library", "Application Support", "MobileSync", "Backup"), Assert.Single(mac[DevSpace.PhoneBackupsId].Paths));
        Assert.Equal([Path.Combine(@"C:\Users\me\AppData\Roaming", "Apple Computer", "MobileSync", "Backup"), Path.Combine(@"C:\Users\me", "Apple", "MobileSync", "Backup")], windows[DevSpace.PhoneBackupsId].Paths);
        Assert.DoesNotContain(DevSpace.PhoneBackupsId, linux.Keys);
        Assert.Equal([Path.Combine("/Users/me", "Library", "iTunes", "* Software Updates"), Path.Combine("/Users/me", "Downloads")], mac[DevSpace.PhoneFirmwareId].Paths);
        Assert.Equal([Path.Combine("/home/me", "Downloads")], linux[DevSpace.PhoneFirmwareId].Paths);
    }

    [Fact]
    public void EditorsCachesAreTheirCachesNeverTheirSettingsOrExtensions()
    {
        var mac = Items(DevOs.MacOS)["vscode-caches"];
        var windows = Items(DevOs.Windows)["vscode-caches"];
        var linux = Items(DevOs.Linux)["vscode-caches"];

        Assert.Contains(Path.Combine("/Users/me", "Library", "Application Support", "Code", "CachedData"), mac.Paths);
        Assert.Contains(Path.Combine(@"C:\Users\me\AppData\Roaming", "Code", "GPUCache"), windows.Paths);
        Assert.Contains(Path.Combine("/home/me", ".config", "Code - Insiders", "logs"), linux.Paths);
        Assert.All(new[] { mac, windows, linux }.SelectMany(i => i.Paths), p =>
        {
            Assert.False(p.EndsWith("User", StringComparison.Ordinal));
            Assert.False(p.EndsWith("extensions", StringComparison.Ordinal));
        });
        Assert.Equal(TidyHow.Contents, mac.How);
        Assert.Equal(DevSpace.Untouched, mac.OlderThan);

        Assert.Equal(Path.Combine("/Users/me", "Library", "Caches", "JetBrains"), Assert.Single(Items(DevOs.MacOS)["jetbrains-caches"].Paths));
        Assert.Equal(Path.Combine(@"C:\Users\me\AppData\Local", "JetBrains", "*", "caches"), Assert.Single(Items(DevOs.Windows)["jetbrains-caches"].Paths));
        Assert.Equal(Path.Combine("/home/me", ".cache", "JetBrains"), Assert.Single(Items(DevOs.Linux)["jetbrains-caches"].Paths));
    }

    [Fact]
    public void ModelsAreWhereTheirToolsKeepThemAndFollowTheirVariables()
    {
        Assert.Equal(Path.Combine("/Users/me", ".ollama", "models"), Assert.Single(Items(DevOs.MacOS)[DevSpace.OllamaId].Paths));
        Assert.Equal(Path.Combine("/Users/me", ".cache", "huggingface", "hub"), Assert.Single(Items(DevOs.MacOS)[DevSpace.HuggingFaceId].Paths));
        Assert.Equal(Path.Combine(@"C:\Users\me", ".cache", "huggingface", "hub"), Assert.Single(Items(DevOs.Windows)[DevSpace.HuggingFaceId].Paths));

        var vars = new Dictionary<string, string> { ["OLLAMA_MODELS"] = "/big/ollama", ["HF_HOME"] = "/big/hf" };
        var moved = Items(DevOs.Linux, v => vars.GetValueOrDefault(v));
        Assert.Equal("/big/ollama", Assert.Single(moved[DevSpace.OllamaId].Paths));
        Assert.Equal(Path.Combine("/big/hf", "hub"), Assert.Single(moved[DevSpace.HuggingFaceId].Paths));
        Assert.Equal("/hub", Assert.Single(Items(DevOs.Linux, v => v == "HF_HUB_CACHE" ? "/hub" : null)[DevSpace.HuggingFaceId].Paths));

        // Downloaded again only by gigabytes: whole folders, never among what's ticked to start with.
        Assert.Equal(TidyHow.Whole, moved[DevSpace.OllamaId].How);
        Assert.DoesNotContain(DevSpace.OllamaId, Settings().TidyChosen);
        Assert.DoesNotContain(DevSpace.HuggingFaceId, Settings().TidyChosen);
    }

    [Fact]
    public void BrowsersCachesAreOnlyTheirCaches()
    {
        var mac = Items(DevOs.MacOS);
        var windows = Items(DevOs.Windows);
        var linux = Items(DevOs.Linux);

        Assert.Contains(Path.Combine("/Users/me", "Library", "Caches", "Google", "Chrome", "*", "Cache", "Cache_Data"), mac["browser-chrome"].Paths);
        Assert.Contains(Path.Combine(@"C:\Users\me\AppData\Local", "Microsoft", "Edge", "User Data", "*", "Code Cache", "js"), windows["browser-edge"].Paths);
        Assert.Contains(Path.Combine("/home/me", ".cache", "BraveSoftware", "Brave-Browser", "*", "Cache", "Cache_Data"), linux["browser-brave"].Paths);
        Assert.Equal(Path.Combine("/home/me", ".cache", "mozilla", "firefox", "*", "cache2", "entries"), Assert.Single(linux["browser-firefox"].Paths));
        Assert.Contains(Path.Combine("/Users/me", "Library", "Caches", "com.apple.Safari"), mac["browser-safari"].Paths);
        Assert.DoesNotContain("browser-safari", windows.Keys);
        var browsers = new[] { mac, windows, linux }.SelectMany(d => d.Values).Where(i => i.Id.StartsWith("browser-", StringComparison.Ordinal)).ToList();
        Assert.All(browsers, b => Assert.Equal(DevSpace.Untouched, b.OlderThan));
        Assert.DoesNotContain(browsers.SelectMany(b => b.Paths), p => p.Contains("Cookies") || p.Contains("History") || p.Contains("Extensions"));
    }

    [Fact]
    public void TheMacsExtrasAreOnlyOnAMac()
    {
        var mac = Items(DevOs.MacOS);
        Assert.Equal(TidyHow.Tool, mac[DevSpace.TimeMachineId].How);
        Assert.Equal(Path.Combine("/Users/me", "Library", "Containers", "com.apple.mail", "Data", "Library", "Mail Downloads"), Assert.Single(mac["mail-downloads"].Paths));
        Assert.Equal(DevSpace.Untouched, mac["mail-downloads"].OlderThan);
        foreach (var other in new[] { DevOs.Windows, DevOs.Linux })
        {
            Assert.DoesNotContain(DevSpace.TimeMachineId, Items(other).Keys);
            Assert.DoesNotContain("mail-downloads", Items(other).Keys);
            Assert.Contains(DevSpace.DsStoreId, Items(other).Keys);
            Assert.Equal(TidyHow.Tool, Items(other)[DevSpace.DockerId].How);
        }
    }

    [Fact]
    public void AppCachesLeaveTheNewRowsFoldersToThem()
    {
        var mac = Items(DevOs.MacOS)["app-caches"].Skip!;
        var linux = Items(DevOs.Linux)["app-caches"].Skip!;

        Assert.Contains(Path.Combine("/Users/me", "Library", "Caches", "JetBrains"), mac);
        Assert.Contains(Path.Combine("/Users/me", "Library", "Caches", "Google"), mac);
        Assert.Contains(Path.Combine("/Users/me", "Library", "Caches", "com.apple.Safari"), mac);
        Assert.Contains(Path.Combine("/home/me", ".cache", "huggingface"), linux);
        Assert.Contains(Path.Combine("/home/me", ".cache", "mozilla"), linux);
    }

    [Fact]
    public void RowIdsAreStillUnique()
    {
        foreach (var os in Enum.GetValues<DevOs>())
        {
            var ids = DevSpace.Kinds(os).Select(k => k.Id).Concat(Items(os).Keys).ToList();
            Assert.Equal(ids.Count, ids.Distinct().Count());
        }
    }

    // Folders with a * in them.

    [Fact]
    public void AStarStandsForEveryFolderThatMatches()
    {
        this.Dir("Chrome", "Default", "Cache", "Cache_Data");
        this.Dir("Chrome", "Profile 1", "Cache", "Cache_Data");
        this.Dir("Chrome", "System Profile");
        this.Dir("iTunes", "iPhone Software Updates");
        this.Dir("iTunes", "iPad Software Updates");
        this.Dir("iTunes", "Album Artwork");

        var caches = DevSpace.Expand(Path.Combine(this.Under("Chrome"), "*", "Cache", "Cache_Data"));
        var updates = DevSpace.Expand(Path.Combine(this.Under("iTunes"), "* Software Updates"));

        Assert.Equal([this.Under("Chrome", "Default", "Cache", "Cache_Data"), this.Under("Chrome", "Profile 1", "Cache", "Cache_Data")], caches.Where(Directory.Exists).Order());
        Assert.Equal([this.Under("iTunes", "iPad Software Updates"), this.Under("iTunes", "iPhone Software Updates")], updates.Order());
        Assert.Equal(["/plain/path"], DevSpace.Expand("/plain/path"));
    }

    [Fact]
    public void ABrowsersOldCacheEntriesGoAndItsNewOnesStay()
    {
        var old = this.File(30, "Chrome", "Default", "Cache", "Cache_Data", "f_000001");
        System.IO.File.SetLastWriteTimeUtc(old, Now.AddDays(-30));
        this.File(40, "Chrome", "Default", "Cache", "Cache_Data", "f_000002");
        var item = new TidyItem("browser-chrome", TidyGroup.Caches, [Path.Combine(this.Under("Chrome"), "*", "Cache", "Cache_Data")], TidyHow.Contents, DevSpace.Untouched);

        var use = DevSpace.Measure(item, Now, CancellationToken.None);

        Assert.Equal([old], use.Targets);
        Assert.Equal(30, use.Bytes);
        Assert.Equal(this.Under("Chrome", "Default", "Cache", "Cache_Data"), use.Where);
    }

    // Installers and software updates.

    [Theory]
    [InlineData("Tool.dmg", DevOs.MacOS, true)]
    [InlineData("Tool.pkg", DevOs.MacOS, true)]
    [InlineData("ubuntu.iso", DevOs.Linux, true)]
    [InlineData("ToolSetup.exe", DevOs.MacOS, false)]
    [InlineData("ToolSetup.exe", DevOs.Windows, true)]
    [InlineData("install-tool.EXE", DevOs.Windows, true)]
    [InlineData("tool.msi", DevOs.Windows, true)]
    [InlineData("tool.msi", DevOs.Linux, false)]
    [InlineData("tool.exe", DevOs.Windows, false)]
    [InlineData("tool-installer.zip", DevOs.Windows, false)]
    public void InstallersAreDiskImagesPackagesAndOnWindowsSetupPrograms(string name, DevOs os, bool installer)
        => Assert.Equal(installer, YourFiles.IsInstaller(name, os));

    [Fact]
    public void InstallersAreFoundBigEnoughInDownloadsAndTheDesktop()
    {
        var big = this.File(20_000_000, "Downloads", "Tool.dmg");
        var nested = this.File(6_000_000, "Desktop", "old", "Other.pkg");
        this.File(1_000_000, "Downloads", "Tiny.dmg");
        this.File(20_000_000, "Downloads", "Movie.mov");
        this.File(20_000_000, "Downloads", ".hidden", "Hidden.dmg");
        this.File(20_000_000, "Downloads", "App.app", "Contents", "Inner.dmg");

        var found = YourFiles.FilesIn([this.Under("Downloads"), this.Under("Desktop")], n => YourFiles.IsInstaller(n, DevOs.MacOS), YourFiles.InstallerMinBytes, this.Places(), [], CancellationToken.None);

        Assert.Equal([big, nested], found.Select(f => f.Path));
        Assert.Equal("Tool.dmg", found[0].Name);
        Assert.Equal(20_000_000, found[0].Bytes);
    }

    [Fact]
    public void SoftwareUpdatesAreFoundInEachUpdatesFolder()
    {
        var phone = this.File(5_000, "iTunes", "iPhone Software Updates", "iPhone_17.ipsw");
        var pad = this.File(4_000, "iTunes", "iPad Software Updates", "iPad_17.ipsw");
        this.File(4_000, "iTunes", "iPad Software Updates", "notes.txt");

        var found = YourFiles.FilesIn([Path.Combine(this.Under("iTunes"), "* Software Updates")], YourFiles.IsFirmware, 1, this.Places(), [], CancellationToken.None);

        Assert.Equal([phone, pad], found.Select(f => f.Path));
    }

    [Fact]
    public void ALargeFileIsListedOnceThoughItsAnInstallerToo()
    {
        var dmg = new FoundFile("/Users/me/Downloads/Tool.dmg", "Tool.dmg", 200, Now);
        var movie = new FoundFile("/Users/me/Movies/old.mov", "old.mov", 300, Now);
        var large = YourFiles.Of(new TidyItem(DevSpace.LargeFilesId, TidyGroup.YourFiles, [], TidyHow.Trash), [movie, dmg]);
        var installers = YourFiles.Of(new TidyItem(DevSpace.InstallersId, TidyGroup.YourFiles, [], TidyHow.Trash), [dmg]);

        var items = YourFiles.WithoutRepeats([large, installers]);

        Assert.Equal([movie], items[0].Files!);
        Assert.Equal(300, items[0].Bytes);
        Assert.Equal([dmg], items[1].Files!);
    }

    // Large files and the folders' view settings, on one walk of the home folder.

    YourFiles.HomeFinds Walk(long minBytes = 100, DateTime? unusedSince = null, params string[] chosen)
        => YourFiles.WalkHome(this.Home, chosen, this.Under("Library"), minBytes, unusedSince ?? Now.AddDays(1), true, true, this.Places(), [], CancellationToken.None);

    [Fact]
    public void LargeFilesAreThoseOverTheSizeAndNotUsedSince()
    {
        var movie = this.File(500, "Movies", "trip.mov");
        var opened = this.File(500, "Movies", "opened.mov");
        // Used after the cut-off: not offered. Windows can put a last-open time set ahead back as the file is next opened
        // (the walk's own look at it), so there the file is changed after the cut-off instead; used is the latest of both.
        if (OperatingSystem.IsWindows())
            System.IO.File.SetLastWriteTimeUtc(opened, Now.AddDays(3));
        else
            System.IO.File.SetLastAccessTimeUtc(opened, Now.AddDays(3));
        this.File(50, "Movies", "small.mov");
        var atHome = this.File(800, "disk.img");

        var finds = this.Walk(minBytes: 100, unusedSince: Now.AddDays(2));

        Assert.Equal([atHome, movie], finds.Large.Select(f => f.Path));
        Assert.Equal(800, finds.Large[0].Bytes);
    }

    [Fact]
    public void LastUsedIsTheLatestOfOpenedWrittenAndMade()
    {
        var path = this.File(1, "a.bin");
        System.IO.File.SetLastWriteTimeUtc(path, Now.AddDays(-100));
        System.IO.File.SetLastAccessTimeUtc(path, Now.AddDays(5));

        Assert.True(YourFiles.LastUsed(new FileInfo(path)) >= Now.AddDays(5).AddSeconds(-1));
    }

    [Fact]
    public void LargeFilesAreNeverLookedForInHiddenAppDataBundlesOrProtectedPlaces()
    {
        this.File(500, ".hidden", "big.bin");
        this.File(500, "Library", "Caches", "big.bin");
        this.File(500, "Pictures", "Photos Library.photoslibrary", "originals", "IMG_1.heic");
        this.File(500, "dev", "app", "node_modules", "pkg", "big.node");
        this.File(500, "dev", "kubeconfig", "big.bin");
        this.File(500, "Notcho", "big.db");
        var kept = this.File(500, "dev", "app", "dump.sql");

        Assert.Equal([kept], this.Walk().Large.Select(f => f.Path));
    }

    [Fact]
    public void ViewSettingsFilesAreTakenFromThePersonsOwnFoldersButNeverAProtectedPlace()
    {
        var inDev = this.File(10, "dev", "app", ".DS_Store");
        var thumbs = this.File(10, "dev", "Thumbs.db");
        var inDocuments = this.File(10, "Documents", "Taxes", ".DS_Store");
        this.File(10, "dev", "app", ".git", ".DS_Store");

        var found = this.Walk().Litter.Select(f => f.Path).Order().ToList();

        // Finder makes them again by itself, so Documents needn't be a project folder; inside a .git they stay.
        Assert.Equal(new[] { inDev, thumbs, inDocuments }.Order(), found);
    }

    [Fact]
    public void ViewSettingsFilesInThePersonsOwnFoldersGoAtCleanTime()
    {
        var file = this.File(10, "Documents", "Taxes", ".DS_Store");
        var item = new TidyItem(DevSpace.DsStoreId, TidyGroup.System, []);
        var row = new TidyRow(DevSpace.DsStoreId, TidyGroup.System, [file], 10);

        var freed = this.Cleaner().CleanAsync(row, ScanOf(item), CancellationToken.None).Result;

        Assert.Equal(0, freed.Protected);
        Assert.False(System.IO.File.Exists(file));
    }

    [Fact]
    public void AnEditorsFolderAPackageShippedDoesntKeepItsCache()
    {
        var cache = this.Dir("cache");
        this.File(10, "cache", "some-package", ".vscode", "settings.json");
        this.File(10, "cache", "other-package", ".idea", "misc.xml");
        var item = new TidyItem("npm", TidyGroup.Caches, [cache]);
        var row = new TidyRow("npm", TidyGroup.Caches, [cache], 20);

        var freed = this.Cleaner().CleanAsync(row, ScanOf(item), CancellationToken.None).Result;

        Assert.Equal(0, freed.Protected);
        Assert.False(Directory.Exists(cache));
    }

    // Phones' backups.

    const string BackupInfo = """
        <?xml version="1.0" encoding="UTF-8"?>
        <!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
        <plist version="1.0">
        <dict>
        	<key>Applications</key>
        	<dict>
        		<key>Device Name</key>
        		<string>Not this one</string>
        	</dict>
        	<key>Build Version</key><string>21A</string>
        	<key>Device Name</key>
        	<string>Sam's iPhone</string>
        	<key>Last Backup Date</key>
        	<date>2024-03-05T10:20:30Z</date>
        </dict>
        </plist>
        """;

    [Fact]
    public void ABackupIsNamedByItsDeviceAndDatedByItsLastBackup()
    {
        var backups = this.Dir("Backup");
        var phone = this.Dir("Backup", "00008110-AAAA");
        System.IO.File.WriteAllText(Path.Combine(phone, "Info.plist"), BackupInfo);
        this.File(1000, "Backup", "00008110-AAAA", "ab", "abcdef");
        var bare = this.Dir("Backup", "00008110-BBBB");
        this.File(500, "Backup", "00008110-BBBB", "Manifest.db");
        this.Dir("Backup", "00008110-EMPTY");

        var (found, blocked) = YourFiles.PhoneBackups([backups, this.Under("Nowhere")], this.Places(), [], CancellationToken.None);

        Assert.False(blocked);
        var named = Assert.Single(found, f => f.Path == phone);
        Assert.Equal("Sam's iPhone", named.Name);
        Assert.Equal(new DateTime(2024, 3, 5, 10, 20, 30, DateTimeKind.Utc), named.LastUsed);
        Assert.True(named.Bytes >= 1000);
        Assert.Equal("00008110-BBBB", Assert.Single(found, f => f.Path == bare).Name);
        Assert.Equal(2, found.Count);
    }

    [Fact]
    public void ABackupsInfoThatCantBeReadNamesNothing()
    {
        var path = this.File(0, "Info.plist");
        System.IO.File.WriteAllBytes(path, "bplist00\u0001\u0002"u8.ToArray());

        Assert.Equal((null, null), YourFiles.ReadBackupInfo(path));
        Assert.Equal((null, null), YourFiles.ReadBackupInfo(this.Under("none.plist")));
    }

    // Docker and Time Machine.

    [Theory]
    [InlineData("1.234GB", 1_234_000_000L)]
    [InlineData("512kB", 512_000L)]
    [InlineData("0B", 0L)]
    [InlineData("3.5MB (40%)", 3_500_000L)]
    [InlineData(" 2TB ", 2_000_000_000_000L)]
    public void DockersSizesAreDecimal(string text, long bytes) => Assert.Equal(bytes, DockerCli.Size(text));

    [Fact]
    public void DockersBuildCacheIsReadFromItsAnswers()
    {
        const string df = "Images|1.2GB (50%)\nContainers|0B (0%)\nLocal Volumes|3GB (100%)\nBuild Cache|4.5GB\n";

        Assert.Equal(4_500_000_000L, DockerCli.BuildCacheBytes(df));
        Assert.Null(DockerCli.BuildCacheBytes("Cannot connect to the Docker daemon"));
        Assert.Equal(1_500_000_000L, DockerCli.Reclaimed("ID\tRECLAIMABLE\nabc\ttrue\nTotal:\t1.5GB\n"));
        Assert.Null(DockerCli.Reclaimed("nothing"));
    }

    [Fact]
    public void DockerIsFoundOnThePathOnly()
    {
        var bin = this.Dir("bin");
        var docker = this.File(1, "bin", "docker");
        var programs = this.Dir("Programs");
        var desktop = this.File(1, "Programs", "Docker", "Docker", "resources", "bin", "docker.exe");

        // A Linux path is split at its colons, so it can't hold a folder with a drive letter: that half needs a test folder
        // without one.
        if (!OperatingSystem.IsWindows())
            Assert.Equal(docker, DockerCli.Find(DevOs.Linux, this.Home, v => v == "PATH" ? $"/nowhere:{bin}" : null));
        // An app started from Start doesn't have the terminal's path: Docker Desktop's own folder is looked in too.
        Assert.Equal(desktop, DockerCli.Find(DevOs.Windows, this.Home, v => v == "ProgramFiles" ? programs : null));
    }

    [Fact]
    public void OnlyTimeMachinesSnapshotsAreCounted()
    {
        const string output = "Snapshots for disk /:\ncom.apple.TimeMachine.2024-05-01-101010.local\ncom.apple.TimeMachine.2024-05-02-101010.local\ncom.apple.os.update-ABC\n";

        Assert.Equal(2, TimeMachineSnapshots.Read(output).Count);
        Assert.Empty(TimeMachineSnapshots.Read(""));
    }

    // What's offered, and what a clean takes.

    [Fact]
    public void YourFilesAreNeverTickedWholeOnlyPicked()
    {
        var a = new FoundFile("/x/a.mov", "a.mov", 100, Now);
        var b = new FoundFile("/x/b.mov", "b.mov", 200, Now);
        TidyRow[] rows =
        [
            new(DevSpace.LargeFilesId, TidyGroup.YourFiles, [a.Path, b.Path], 300, How: TidyHow.Trash, Files: [a, b]),
            new(DevSpace.InstallersId, TidyGroup.YourFiles, [], 0, How: TidyHow.Trash, Files: []),
            new("temp", TidyGroup.System, ["/tmp/x"], 10, How: TidyHow.Contents)
        ];

        var none = TidyService.ToClean(rows, new HashSet<string> { DevSpace.LargeFilesId, DevSpace.InstallersId }, new HashSet<string>());
        var picked = TidyService.ToClean(rows, new HashSet<string> { "temp" }, new HashSet<string> { b.Path });

        Assert.Empty(none);
        Assert.Equal([DevSpace.LargeFilesId, "temp"], picked.Select(r => r.Id));
        Assert.Equal([b], picked[0].Files!);
        Assert.Equal([b.Path], picked[0].Targets);
        Assert.Equal(200, picked[0].Bytes);
    }

    [Fact]
    public void AutomaticCleansAreNeverGivenYourFiles()
    {
        var ids = TidyService.AllRowIds();

        Assert.DoesNotContain(DevSpace.LargeFilesId, ids);
        Assert.DoesNotContain(DevSpace.InstallersId, ids);
        Assert.DoesNotContain(DevSpace.PhoneBackupsId, ids);
        Assert.DoesNotContain(DevSpace.PhoneFirmwareId, ids);
        Assert.Contains("temp", ids);
    }

    [Fact]
    public void YourFilesAreShownOnlyWhereTheresATrash()
    {
        var file = new FoundFile(this.Under("big.bin"), "big.bin", 500, Now);
        var item = new TidyItem(DevSpace.LargeFilesId, TidyGroup.YourFiles, [this.Home], TidyHow.Trash);
        var scan = new TidyScan([], [YourFiles.Of(item, [file])], Clock.GetUtcNow());

        Assert.DoesNotContain(Service(new FakeTrash(canTrash: false)).Rows(scan), r => r.Id == DevSpace.LargeFilesId);
        var row = Assert.Single(Service(new FakeTrash()).Rows(scan), r => r.Id == DevSpace.LargeFilesId);
        Assert.True(row.IsYours);
        Assert.Equal([file], row.Files!);
    }

    [Fact]
    public void ABackupThatCantBeSeenSaysSo()
    {
        var item = new TidyItem(DevSpace.PhoneBackupsId, TidyGroup.YourFiles, ["/MobileSync/Backup"], TidyHow.Trash);
        var scan = new TidyScan([], [YourFiles.Of(item, [], blocked: true)], Clock.GetUtcNow());

        Assert.True(Assert.Single(Service(new FakeTrash()).Rows(scan), r => r.Id == DevSpace.PhoneBackupsId).Blocked);
    }

    [Fact]
    public void ACacheInDocumentsIsOfferedOnlyWhenDocumentsIsAProjectFolder()
    {
        this.File(100, "Documents", "nuget", "pkg", "pkg.nupkg");
        this.File(100, "Documents", "GitHub", "app", "App.csproj");
        this.File(300, "Documents", "GitHub", "app", "bin", "App.dll");
        TidyItem[] items = [new("nuget-packages", TidyGroup.Caches, [this.Under("Documents", "nuget")])];
        var kinds = DevSpace.Kinds(DevOs.MacOS);
        var folders = new[] { this.Under("Documents", "GitHub") };

        var refused = TidyService.Scan(new TidyScanPlan(folders, [], [], this.Guard(folders), Clock.GetUtcNow()), items, kinds, this.Home, CancellationToken.None);
        var documents = new[] { this.Under("Documents") };
        var allowed = TidyService.Scan(new TidyScanPlan(documents, [], [], this.Guard(documents), Clock.GetUtcNow()), items, kinds, this.Home, CancellationToken.None);

        // The project's output is in a folder chosen for it, so it counts either way; the cache only once Documents is chosen.
        Assert.Equal(300, Assert.Single(refused.Projects).Bytes);
        Assert.Empty(Assert.Single(refused.Items).Targets);
        Assert.Equal([this.Under("Documents", "nuget")], Assert.Single(allowed.Items).Targets);
    }

    [Fact]
    public void YourFilesAreLookedForOnlyWhereTheresATrash()
    {
        this.File(20_000_000, "Downloads", "Tool.dmg");
        TidyItem[] items = [new(DevSpace.InstallersId, TidyGroup.YourFiles, [this.Under("Downloads")], TidyHow.Trash)];
        var plan = new TidyScanPlan([], [], [], this.Guard(), Clock.GetUtcNow());

        Assert.Empty(TidyService.Scan(plan, items, [], this.Home, CancellationToken.None).Items);
        var found = TidyService.Scan(plan with { CanTrash = true }, items, [], this.Home, CancellationToken.None);
        Assert.Equal("Tool.dmg", Assert.Single(Assert.Single(found.Items).Files!).Name);
    }

    TidyCleaner Cleaner(IFileActions? files = null, string[]? folders = null, string[]? chosen = null, Func<string, IReadOnlyList<string>, TimeSpan, Task<(int, string)>>? run = null, string? docker = null)
        => new(this.Guard(chosen ?? folders ?? []), folders ?? [], [], files, () => Now, run ?? ((_, _, _) => Task.FromResult((0, ""))), docker);

    static TidyScan ScanOf(params TidyItem[] items) => new([], items.Select(i => new ItemUse(i, [], 0, false)).ToList(), Clock.GetUtcNow().AddMinutes(1));

    [Fact]
    public void AProjectsOutputHoldingAGitFolderIsLeftAndCounted()
    {
        var bin = this.Dir("dev", "app", "bin");
        this.File(10, "dev", "app", "bin", ".git", "HEAD");
        var obj = this.Dir("dev", "app", "obj");
        this.File(20, "dev", "app", "obj", "out.dll");
        System.IO.Directory.SetLastWriteTimeUtc(bin, Now.AddDays(-30));
        System.IO.Directory.SetLastWriteTimeUtc(obj, Now.AddDays(-30));
        var row = new TidyRow("projects-dotnet", TidyGroup.Projects, [bin, obj], 30);

        var freed = this.Cleaner(folders: [this.Under("dev")]).CleanAsync(row, ScanOf(), CancellationToken.None).Result;

        Assert.Equal(1, freed.Protected);
        Assert.Equal(20, freed.Bytes);
        Assert.True(Directory.Exists(bin));
        Assert.False(Directory.Exists(obj));
    }

    [Fact]
    public void ACacheHoldingAnEnvFileIsLeftAndCounted()
    {
        var cache = this.Dir("cache");
        this.File(10, "cache", "deep", ".env.local");
        var item = new TidyItem("npm", TidyGroup.Caches, [cache]);
        var row = new TidyRow("npm", TidyGroup.Caches, [cache], 10);

        var freed = this.Cleaner().CleanAsync(row, ScanOf(item), CancellationToken.None).Result;

        Assert.Equal(new Freed(0, 0, 0, 1), freed);
        Assert.True(System.IO.File.Exists(this.Under("cache", "deep", ".env.local")));
    }

    [Fact]
    public void WhatAgesOutLeavesAnEntryHoldingASecretAndTakesTheRest()
    {
        var temp = this.Dir("tmp");
        this.File(10, "tmp", "project", ".git", "config");
        this.File(20, "tmp", "old.log");
        foreach (var entry in new DirectoryInfo(temp).EnumerateFileSystemInfos("*", SearchOption.AllDirectories))
            entry.LastWriteTimeUtc = Now.AddDays(-30);
        var item = new TidyItem("temp", TidyGroup.System, [temp], TidyHow.Contents, DevSpace.Untouched);

        var freed = this.Cleaner().CleanAsync(new TidyRow("temp", TidyGroup.System, [], 30, How: TidyHow.Contents), ScanOf(item), CancellationToken.None).Result;

        Assert.Equal(1, freed.Protected);
        Assert.Equal(20, freed.Bytes);
        Assert.True(Directory.Exists(this.Under("tmp", "project", ".git")));
        Assert.False(System.IO.File.Exists(this.Under("tmp", "old.log")));
    }

    [Fact]
    public void ACacheInDocumentsIsLeftAtCleanTimeUnlessDocumentsIsAProjectFolder()
    {
        var cache = this.Dir("Documents", "nuget");
        this.File(10, "Documents", "nuget", "a.nupkg");
        var item = new TidyItem("nuget-packages", TidyGroup.Caches, [cache]);
        var row = new TidyRow("nuget-packages", TidyGroup.Caches, [cache], 10);

        var refused = this.Cleaner().CleanAsync(row, ScanOf(item), CancellationToken.None).Result;
        Assert.Equal(1, refused.Protected);
        Assert.True(Directory.Exists(cache));

        var allowed = this.Cleaner(chosen: [this.Under("Documents")]).CleanAsync(row, ScanOf(item), CancellationToken.None).Result;
        Assert.Equal(0, allowed.Protected);
        Assert.Equal(10, allowed.Bytes);
        Assert.False(Directory.Exists(cache));
    }

    [Fact]
    public void YourPickedFilesGoToTheTrashAndAreNeverDeleted()
    {
        var movie = this.File(500, "Movies", "trip.mov");
        var dmg = this.File(300, "Downloads", "Tool.dmg");
        System.IO.File.SetLastWriteTimeUtc(movie, Now.AddDays(-200));
        System.IO.File.SetLastWriteTimeUtc(dmg, Now.AddDays(-200));
        var trash = new FakeTrash(folder: Directory.CreateDirectory(Path.Combine(this.root.FullName, "trash")).FullName);
        var row = new TidyRow(DevSpace.LargeFilesId, TidyGroup.YourFiles, [movie, dmg], 800, How: TidyHow.Trash,
            Files: [new(movie, "trip.mov", 500, Now), new(dmg, "Tool.dmg", 300, Now)]);

        var freed = this.Cleaner(trash).CleanAsync(row, ScanOf(), CancellationToken.None).Result;

        Assert.Equal(new Freed(800, 0, 2, 0), freed);
        Assert.Equal([movie, dmg], trash.Asked);
        Assert.True(System.IO.File.Exists(Path.Combine(trash.Folder, "trip.mov")));
    }

    [Fact]
    public void APickedFileInAProtectedPlaceOrChangedSinceTheScanIsLeft()
    {
        var key = this.File(500, "dev", ".ssh", "id_ed25519");
        var changed = this.File(500, "Movies", "edited.mov");
        System.IO.File.SetLastWriteTimeUtc(changed, Now.AddDays(5));
        var trash = new FakeTrash();
        var row = new TidyRow(DevSpace.LargeFilesId, TidyGroup.YourFiles, [key, changed], 1000, How: TidyHow.Trash,
            Files: [new(key, "id_ed25519", 500, Now), new(changed, "edited.mov", 500, Now)]);

        var freed = this.Cleaner(trash).CleanAsync(row, ScanOf(), CancellationToken.None).Result;

        Assert.Equal(new Freed(0, 1, 0, 1), freed);
        Assert.Empty(trash.Asked);
        Assert.True(System.IO.File.Exists(key));
        Assert.True(System.IO.File.Exists(changed));
    }

    [Fact]
    public void WhatTheTrashWontTakeStaysAndWithoutATrashNothingMoves()
    {
        var movie = this.File(500, "Movies", "trip.mov");
        System.IO.File.SetLastWriteTimeUtc(movie, Now.AddDays(-200));
        var row = new TidyRow(DevSpace.LargeFilesId, TidyGroup.YourFiles, [movie], 500, How: TidyHow.Trash, Files: [new(movie, "trip.mov", 500, Now)]);

        var refusing = this.Cleaner(new FakeTrash(refuse: true)).CleanAsync(row, ScanOf(), CancellationToken.None).Result;
        var none = this.Cleaner(new FakeTrash(canTrash: false)).CleanAsync(row, ScanOf(), CancellationToken.None).Result;

        Assert.Equal(new Freed(0, 1, 0, 0), refusing);
        Assert.Equal(new Freed(0, 1, 0, 0), none);
        Assert.True(System.IO.File.Exists(movie));
    }

    [Fact]
    public void ToolsRowsAreCleanedByTheirTools()
    {
        var calls = new List<(string File, string Args)>();
        Task<(int, string)> Run(string file, IReadOnlyList<string> args, TimeSpan _)
        {
            calls.Add((file, String.Join(' ', args)));
            return Task.FromResult((0, "Total:\t2.5GB"));
        }
        var cleaner = this.Cleaner(run: Run, docker: "/usr/local/bin/docker");

        var docker = cleaner.CleanAsync(new TidyRow(DevSpace.DockerId, TidyGroup.Caches, [], 0, Blocked: true, How: TidyHow.Tool), ScanOf(), CancellationToken.None).Result;
        var snapshots = cleaner.CleanAsync(new TidyRow(DevSpace.TimeMachineId, TidyGroup.System, ["com.apple.TimeMachine.x"], 0, Blocked: true, How: TidyHow.Tool), ScanOf(), CancellationToken.None).Result;

        Assert.Equal(2_500_000_000L, docker.Bytes);
        Assert.Equal(("/usr/local/bin/docker", "builder prune --all --force"), calls[0]);
        Assert.Equal(("/usr/bin/tmutil", $"thinlocalsnapshots / {TimeMachineSnapshots.PurgeBytes} 4"), calls[1]);
        Assert.Equal(default, snapshots);
        Assert.Equal(new Freed(0, 1), this.Cleaner().CleanAsync(new TidyRow(DevSpace.DockerId, TidyGroup.Caches, [], 0, How: TidyHow.Tool), ScanOf(), CancellationToken.None).Result);
    }

    [Fact]
    public void AfterACleanOnlyWhatWentToTheTrashIsForgotten()
    {
        var gone = new FoundFile(this.Under("gone.mov"), "gone.mov", 100, Now);
        var stayed = this.File(200, "stayed.mov");
        var kept = new FoundFile(stayed, "stayed.mov", 200, Now);
        var item = new TidyItem(DevSpace.LargeFilesId, TidyGroup.YourFiles, [this.Home], TidyHow.Trash);
        var scan = new TidyScan([], [YourFiles.Of(item, [gone, kept])], Clock.GetUtcNow());
        var cleaned = new TidyRow(DevSpace.LargeFilesId, TidyGroup.YourFiles, [gone.Path, stayed], 300, How: TidyHow.Trash, Files: [gone, kept]);

        var after = TidyService.Forget(scan, [cleaned]);

        Assert.Equal([kept], Assert.Single(after.Items).Files!);
        Assert.Equal(200, after.Items[0].Bytes);
    }

    static TidySettings Settings()
    {
        var settings = new TidySettings();
        settings.Bind(new DrawTests.MemorySettings());
        return settings;
    }

    static TidyService Service(IFileActions files)
        => new(Settings(), [files], [], new Inline(), TimeProvider.System, NullLogger<TidyService>.Instance);

    /// <summary>A Trash that moves what it's given into a folder of its own (or refuses it), and remembers what it was asked.</summary>
    sealed class FakeTrash(bool canTrash = true, bool refuse = false, string? folder = null) : IFileActions
    {
        public string Folder { get; } = folder ?? Path.GetTempPath();

        public List<string> Asked { get; } = [];

        public bool CanTrash => canTrash;

        public Task<TrashResult> MoveToTrashAsync(IReadOnlyList<string> paths)
        {
            this.Asked.AddRange(paths);
            if (refuse)
                return Task.FromResult(new TrashResult(0, paths));
            foreach (var path in paths)
                System.IO.File.Move(path, Path.Combine(this.Folder, Path.GetFileName(path)));
            return Task.FromResult(new TrashResult(paths.Count, []));
        }

        public void Copy(IReadOnlyList<string> paths) { }
        public void Reveal(IReadOnlyList<string> paths) { }
        public string FileManagerName => "Finder";
        public void Open(string path) { }
        public string? ShareName => null;
        public string ShareSymbol => "square.and.arrow.up";
        public void Share(IReadOnlyList<string> paths) { }
    }

    sealed class Inline : IDispatcher
    {
        public bool IsDispatchRequired => false;

        public bool Dispatch(Action action)
        {
            action();
            return true;
        }

        public bool DispatchDelayed(TimeSpan delay, Action action) => true;

        public IDispatcherTimer CreateTimer() => throw new NotSupportedException();
    }
}
