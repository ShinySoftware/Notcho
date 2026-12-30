using Notcho.Platform;
using Notcho.Services;

namespace Notcho.Core.Tests;

/// <summary>
/// The uninstaller's rules: which leftovers belong to an app and how sure that is, never what another app also matches
/// nor what's protected, the order things go to the Trash in (through a fake, never the real one), the Mac's Intel-only
/// check against header bytes, and Windows' Uninstall keys against fixtures. Everything on disk is in a temporary folder.
/// </summary>
public sealed class UninstallTests : IDisposable
{
    // The tests make real files, which the file system stamps with the computer's clock.
    static readonly TimeProvider Clock = TestClock.FromFiles();

    readonly string root = Path.Combine(Path.GetTempPath(), "notcho-uninstall-" + Guid.NewGuid().ToString("N"));
    readonly string home;
    readonly string shared;

    public UninstallTests()
    {
        this.home = Path.Combine(this.root, "home");
        this.shared = Path.Combine(this.root, "Library");
        Directory.CreateDirectory(this.home);
        Directory.CreateDirectory(this.shared);
    }

    public void Dispose()
    {
        // Only the temporary folder this test made.
        if (this.root.StartsWith(Path.GetTempPath(), StringComparison.Ordinal) && Directory.Exists(this.root))
            Directory.Delete(this.root, recursive: true);
    }

    static readonly AppIdentity Widget = new("Widget", "com.acme.Widget", "ABCDE12345");

    // The kind of the computer running the test, whose paths these are: a Mac's places look for a folder's contents after
    // a slash, which a Windows path never has.
    ProtectedPlaces Protected(params string[] systemRoots)
        => new(OperatingSystem.IsWindows() ? DevOsKind.Windows : DevOsKind.MacOS, this.home, systemRoots, [Path.Combine(this.home, "Documents")], [Path.Combine(this.home, "Library", "Application Support", "Notcho")]);

    IReadOnlyList<LeftoverPlace> MacPlaces => LeftoverPlaces.Mac(this.home, this.shared);

    string User(string folder, string name, bool isFolder = true) => this.Make(Path.Combine(this.home, "Library", folder, name), isFolder);

    string Shared(string folder, string name, bool isFolder = false) => this.Make(Path.Combine(this.shared, folder, name), isFolder);

    string Make(string path, bool isFolder)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        if (isFolder)
        {
            Directory.CreateDirectory(path);
            File.WriteAllText(Path.Combine(path, "data.bin"), "12345");
        }
        else
        {
            File.WriteAllText(path, "<plist/>");
        }
        return path;
    }

    // Tiers

    [Fact]
    public void LeftoversAreTieredByHowTheyreNamed()
    {
        var expected = new Dictionary<string, LeftoverTier>
        {
            [this.User("Application Support", "com.acme.Widget")] = LeftoverTier.Guaranteed,
            [this.User("Application Support", "Widget")] = LeftoverTier.VeryLikely,
            [this.User("Application Support", "WidgetPro Data")] = LeftoverTier.Possible,
            [this.User("Caches", "com.acme.Widget")] = LeftoverTier.Guaranteed,
            [this.User("Caches", "com.acme.Widget.ShipIt")] = LeftoverTier.VeryLikely,
            [this.User("Caches", "Widget")] = LeftoverTier.VeryLikely,
            [this.User("Preferences", "com.acme.Widget.plist", false)] = LeftoverTier.Guaranteed,
            [this.User("Preferences", "com.acme.Widget.LSSharedFileList.plist", false)] = LeftoverTier.VeryLikely,
            [this.User("Containers", "com.acme.Widget")] = LeftoverTier.Guaranteed,
            [this.User("Group Containers", "ABCDE12345.com.acme.Widget")] = LeftoverTier.Guaranteed,
            [this.User("Group Containers", "group.com.acme.Widget")] = LeftoverTier.Guaranteed,
            [this.User("Group Containers", "ABCDE12345.com.acme.shared")] = LeftoverTier.Possible,
            [this.User("Saved Application State", "com.acme.Widget.savedState")] = LeftoverTier.Guaranteed,
            [this.User("HTTPStorages", "com.acme.Widget")] = LeftoverTier.Guaranteed,
            [this.User("HTTPStorages", "com.acme.Widget.binarycookies", false)] = LeftoverTier.Guaranteed,
            [this.User("WebKit", "com.acme.Widget")] = LeftoverTier.Guaranteed,
            [this.User("Logs", "com.acme.Widget")] = LeftoverTier.Guaranteed,
            [this.User("Logs", "Widget")] = LeftoverTier.Possible,
            [this.User("Cookies", "com.acme.Widget.binarycookies", false)] = LeftoverTier.Guaranteed,
            [this.User("LaunchAgents", "com.acme.Widget.plist", false)] = LeftoverTier.Guaranteed,
            [this.User("LaunchAgents", "com.acme.updater.plist", false)] = LeftoverTier.Possible,
            [this.Shared("Application Support", "com.acme.Widget", true)] = LeftoverTier.Guaranteed,
            [this.Shared("LaunchDaemons", "com.acme.Widget.helper.plist")] = LeftoverTier.VeryLikely,
            [this.Shared("PrivilegedHelperTools", "com.acme.Widget.helper")] = LeftoverTier.VeryLikely,
            [this.Shared("Preferences", "com.acme.Widget.plist")] = LeftoverTier.Guaranteed
        };
        // Never matched: someone else's, Apple's, a name that's only the vendor's, and a cookie file in the wrong place.
        this.User("Application Support", "Unrelated");
        this.User("Application Support", "com.apple.Widget");
        this.User("Application Support", "Acme");
        this.User("Preferences", "com.acme.Widgetry.plist", false);
        this.User("Cookies", "com.acme.Widget", false);

        var found = LeftoverRules.Find(Widget, [], this.MacPlaces, this.Protected());

        Assert.Equal(expected.OrderBy(e => e.Key), found.ToDictionary(f => f.Path, f => f.Tier).OrderBy(e => e.Key));
        var daemon = Assert.Single(found, f => f.Kind == PlaceKind.LaunchDaemons);
        Assert.True(daemon.NeedsAdmin);
        Assert.True(daemon.Shared);
        Assert.All(found.Where(f => f.Path.StartsWith(this.home, StringComparison.Ordinal)), f => Assert.False(f.Shared || f.NeedsAdmin));
    }

    [Fact]
    public void AnAppOfApplesIsMatchedOnlyByItsExactId()
    {
        var pages = new AppIdentity("Pages", "com.apple.iWork.Pages");
        var exact = this.User("Containers", "com.apple.iWork.Pages");
        this.User("Application Support", "Pages Backups");
        this.User("Application Support", "com.apple.Safari");

        var found = LeftoverRules.Find(pages, [], this.MacPlaces, this.Protected());

        Assert.Equal([exact], found.Select(f => f.Path));
    }

    [Fact]
    public void NothingAnotherInstalledAppAlsoMatchesIsOffered()
    {
        var mine = this.User("Application Support", "com.acme.Widget");
        this.User("Caches", "com.acme.Widget.ShipIt");
        this.User("LaunchAgents", "com.acme.updater.plist", false);
        this.User("Application Support", "Widget");
        // Another app whose id is the cache's, another of the vendor's (which claims its updater), and one named Widget Pro
        // (which a loose match of Widget would also find).
        AppIdentity[] others =
        [
            new("Widget ShipIt", "com.acme.Widget.ShipIt"),
            new("Gadget", "com.acme.Gadget"),
            new("Widget Pro", "com.other.widgetpro")
        ];
        this.User("Application Support", "WidgetPro Data");

        var found = LeftoverRules.Find(Widget, others, this.MacPlaces, this.Protected());

        Assert.Equal(new[] { mine, Path.Combine(this.home, "Library", "Application Support", "Widget") }.Order(), found.Select(f => f.Path).Order());
    }

    [Fact]
    public void ASecondCopyOfTheSameAppClaimsEverything()
    {
        this.User("Application Support", "com.acme.Widget");
        this.User("Preferences", "com.acme.Widget.plist", false);

        var found = LeftoverRules.Find(Widget, [Widget], this.MacPlaces, this.Protected());

        Assert.Empty(found);
    }

    [Fact]
    public void ProtectedPlacesAreNeverOffered()
    {
        var support = Path.Combine(this.home, "Library", "Application Support");
        this.User("Application Support", "com.acme.Widget");
        // Named like the app's, but secrets wherever they are.
        this.User("Caches", ".ssh");
        var places = this.Protected(support);

        var found = LeftoverRules.Find(Widget, [], this.MacPlaces, places);

        Assert.DoesNotContain(found, f => f.Path.StartsWith(support, StringComparison.Ordinal));
    }

    // Windows

    [Fact]
    public void WindowsLeftoversAreFoundByPublisherAndName()
    {
        var roaming = Path.Combine(this.root, "Roaming");
        var local = Path.Combine(this.root, "Local");
        var data = Path.Combine(this.root, "ProgramData");
        var firefox = new AppIdentity("Mozilla Firefox (x64 en-US)", null, Publisher: "Mozilla Corporation");
        var guaranteed = this.Make(Path.Combine(roaming, "Mozilla", "Firefox"), true);
        var likely = this.Make(Path.Combine(local, "Mozilla Firefox"), true);
        var possible = this.Make(Path.Combine(data, "Mozilla", "Firefox Updates"), true);
        // Another program of the publisher's, and the publisher's folder itself: never taken whole.
        this.Make(Path.Combine(roaming, "Mozilla", "Thunderbird"), true);
        this.Make(Path.Combine(roaming, "Microsoft"), true);

        var found = LeftoverRules.Find(firefox, [new AppIdentity("Mozilla Thunderbird", null, Publisher: "Mozilla")], LeftoverPlaces.Windows(roaming, local, data), this.Protected());

        Assert.Equal(
            new Dictionary<string, LeftoverTier> { [guaranteed] = LeftoverTier.Guaranteed, [likely] = LeftoverTier.VeryLikely, [possible] = LeftoverTier.Possible }.OrderBy(e => e.Key),
            found.ToDictionary(f => f.Path, f => f.Tier).OrderBy(e => e.Key));
        Assert.True(found.Single(f => f.Path == possible).Shared);
    }

    [Fact]
    public void AWindowsProgramsOwnFolderIsOfferedOnlyWhenItsNamedForItAndDeepEnough()
    {
        var files = Path.Combine(this.root, "Program Files");
        var left = this.Make(Path.Combine(files, "Notepad++"), true);
        var app = Program("Notepad++ (64-bit x64)", "Notepad++ Team", left);
        string[] roots = [files];

        Assert.Equal(left, LeftoverRules.InstallFolder(app, [], roots, this.Protected())?.Path);
        // Program Files itself, a folder named for something else, and one another program is installed under.
        Assert.Null(LeftoverRules.InstallFolder(app with { Path = files }, [], roots, this.Protected()));
        Assert.Null(LeftoverRules.InstallFolder(Program("Other", "Someone", left), [], roots, this.Protected()));
        Assert.Null(LeftoverRules.InstallFolder(app, [Program("Plugin", "x", Path.Combine(left, "plugins"))], roots, this.Protected()));
    }

    static InstalledApp Program(string name, string publisher, string? path)
        => new(name, name, "1.0", null, publisher, path, -1, null, null, AppArchitecture.Unknown, false, "uninst.exe");

    [Fact]
    public void ProgramNamesLoseTheirVersionAndProcessor()
    {
        Assert.Equal("Notepad++", LeftoverRules.Stem("Notepad++ 8.6.4 (64-bit x64)"));
        Assert.Equal("7-Zip", LeftoverRules.Stem("7-Zip 23.01 (x64)"));
        Assert.Equal("Mozilla", LeftoverRules.PublisherStem("Mozilla Corporation"));
        Assert.Equal("Acme", LeftoverRules.PublisherStem("Acme, Inc."));
    }

    // Leftovers of apps already gone

    [Fact]
    public void OrphansAreOnlyOldItemsNamedByAnIdNothingKnows()
    {
        var old = Clock.GetUtcNow().UtcDateTime.AddDays(-90);
        // A folder's time through Directory: Windows won't open a folder as File does.
        string Aged(string path)
        {
            if (Directory.Exists(path))
            {
                foreach (var inside in Directory.EnumerateFiles(path))
                    File.SetLastWriteTimeUtc(inside, old);
                Directory.SetLastWriteTimeUtc(path, old);
            }
            else
                File.SetLastWriteTimeUtc(path, old);
            return path;
        }
        var gone = Aged(this.User("Preferences", "com.gone.app.plist", false));
        var goneSupport = Aged(this.User("Application Support", "com.gone.app"));
        var goneAgent = Aged(this.User("LaunchAgents", "com.gone.agent.plist", false));
        Aged(this.User("Preferences", "com.here.app.plist", false));
        Aged(this.User("Preferences", "com.here.app.helper.plist", false));
        Aged(this.User("Preferences", "com.known.suite.plist", false));
        Aged(this.User("Preferences", "com.apple.finder.plist", false));
        Aged(this.User("Application Support", "Some Folder"));
        Aged(this.User("LaunchAgents", "com.still.running.plist", false));
        Aged(this.Shared("PrivilegedHelperTools", "com.gone.helper"));
        // Named by a gone app's id, but touched lately: something's using it.
        this.User("Caches", "com.gone.fresh");

        var known = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "com.known.suite.helper" };
        var found = LeftoverRules.Orphans(this.MacPlaces, ["com.here.app"], known, path => path == goneAgent, Clock.GetUtcNow(), this.Protected());

        Assert.Equal(new[] { gone, goneSupport, goneAgent }.Order(), found.Select(f => f.Path).Order());
        Assert.All(found, f => Assert.Equal(LeftoverTier.Guaranteed, f.Tier));
    }

    [Theory]
    [InlineData("com.acme.Widget", true)]
    [InlineData("org.example.tool-two", true)]
    [InlineData("com.acme", false)]
    [InlineData("Widget", false)]
    [InlineData("123.acme.widget", false)]
    [InlineData("com.acme.Widget Data", false)]
    public void BundleIdsAreTold(string id, bool expected) => Assert.Equal(expected, LeftoverRules.IsBundleId(id));

    // The run, through fakes

    sealed class FakeTrash : IFileActions
    {
        public List<IReadOnlyList<string>> Calls { get; } = [];
        public HashSet<string> Refuse { get; } = [];
        public bool CanTrash => true;

        public Task<TrashResult> MoveToTrashAsync(IReadOnlyList<string> paths)
        {
            this.Calls.Add(paths.ToList());
            var left = paths.Where(this.Refuse.Contains).ToList();
            return Task.FromResult(new TrashResult(paths.Count - left.Count, left));
        }

        public void Copy(IReadOnlyList<string> paths) { }
        public void Reveal(IReadOnlyList<string> paths) { }
        public string FileManagerName => "Files";
        public void Open(string path) { }
        public string? ShareName => null;
        public string ShareSymbol => "square.and.arrow.up";
        public void Share(IReadOnlyList<string> paths) { }
    }

    sealed class FakeApps : IInstalledApps
    {
        public QuitOutcome Quit { get; set; } = QuitOutcome.Quit;
        public AdminTrashOutcome Admin { get; set; } = AdminTrashOutcome.Done;
        public List<string> Asked { get; } = [];
        public List<IReadOnlyList<string>> AdminCalls { get; } = [];
        public bool RunsUninstallers => false;
        public IReadOnlyList<InstalledApp> List() => [];

        public Task<QuitOutcome> QuitAsync(InstalledApp app, TimeSpan wait)
        {
            this.Asked.Add(app.Name);
            return Task.FromResult(this.Quit);
        }

        public Task<AdminTrashResult> TrashAsAdministratorAsync(IReadOnlyList<string> paths, string prompt)
        {
            this.AdminCalls.Add(paths.ToList());
            return Task.FromResult(new AdminTrashResult(this.Admin, this.Admin == AdminTrashOutcome.Done ? [] : paths));
        }
    }

    InstalledApp Bundle(string folder = "Applications")
    {
        var path = this.Make(Path.Combine(this.root, folder, "Widget.app"), true);
        return new InstalledApp(path, "Widget", "1.0", "com.acme.Widget", null, path, 5000, null, null, AppArchitecture.Universal, false);
    }

    (UninstallPlan Plan, string Support, string Prefs, string Daemon, string SharedSupport) Planned(InstalledApp? app, InstalledApp? quit)
    {
        var support = this.User("Application Support", "com.acme.Widget");
        var prefs = this.User("Preferences", "com.acme.Widget.plist", false);
        var daemon = this.Shared("LaunchDaemons", "com.acme.Widget.helper.plist");
        var sharedSupport = this.Shared("Application Support", "com.acme.Widget", true);
        var leftovers = LeftoverRules.Find(Widget, [], this.MacPlaces, this.Protected()).Select(l => l with { Bytes = 10 }).ToList();
        return (new UninstallPlan(app, quit, leftovers, "prompt"), support, prefs, daemon, sharedSupport);
    }

    [Fact]
    public async Task TheAppGoesToTheTrashFirstThenItsLeftoversThenWhatNeedsAnAdministratorInOnePrompt()
    {
        var app = this.Bundle();
        var (plan, support, prefs, daemon, sharedSupport) = this.Planned(app, app);
        var trash = new FakeTrash();
        var apps = new FakeApps();

        var result = await new UninstallRun(apps, trash, this.Protected()).RunAsync(plan);

        Assert.Equal(["Widget"], apps.Asked);
        Assert.Equal(app.Path, Assert.Single(trash.Calls[0]));
        // The person's own before what every user shares; the daemon only through the administrator, once.
        Assert.Equal(new[] { support, prefs }.Order(), trash.Calls[1].Take(2).Order());
        Assert.Equal(sharedSupport, trash.Calls[1].Last());
        Assert.Equal([daemon], Assert.Single(apps.AdminCalls));
        Assert.Equal(UninstallStop.None, result.Stopped);
        Assert.Equal(5, result.Moved);
        Assert.Equal(5000 + 4 * 10, result.Bytes);
        Assert.True(result.RestartMayBeNeeded);
        Assert.Empty(result.Left);
    }

    [Fact]
    public async Task AnAppThatWontQuitIsLeftAndNothingGoes()
    {
        var app = this.Bundle();
        var (plan, _, _, _, _) = this.Planned(app, app);
        var trash = new FakeTrash();
        var apps = new FakeApps { Quit = QuitOutcome.StillRunning };

        var result = await new UninstallRun(apps, trash, this.Protected()).RunAsync(plan);

        Assert.Equal(UninstallStop.WontQuit, result.Stopped);
        Assert.Empty(trash.Calls);
        Assert.Empty(apps.AdminCalls);
    }

    [Fact]
    public async Task AnAppInstalledForEveryUserGoesWithTheSharedLeftoversInTheAdministratorsOnePrompt()
    {
        var app = this.Bundle();
        var (plan, support, prefs, daemon, sharedSupport) = this.Planned(app, app);
        var trash = new FakeTrash();
        trash.Refuse.Add(app.Path!);
        var apps = new FakeApps();

        var result = await new UninstallRun(apps, trash, this.Protected()).RunAsync(plan);

        var admin = Assert.Single(apps.AdminCalls);
        Assert.Equal(app.Path, admin[0]);
        Assert.Equal(new[] { daemon, sharedSupport }.Order(), admin.Skip(1).Order());
        Assert.Equal(new[] { support, prefs }.Order(), trash.Calls[1].Order());
        Assert.Equal(UninstallStop.None, result.Stopped);
    }

    [Fact]
    public async Task DecliningTheAdministratorForTheAppTouchesNothingElse()
    {
        var app = this.Bundle();
        var (plan, _, _, _, _) = this.Planned(app, app);
        var trash = new FakeTrash();
        trash.Refuse.Add(app.Path!);
        var apps = new FakeApps { Admin = AdminTrashOutcome.Cancelled };

        var result = await new UninstallRun(apps, trash, this.Protected()).RunAsync(plan);

        Assert.Equal(UninstallStop.AppLeft, result.Stopped);
        Assert.True(result.AdminDeclined);
        Assert.Single(trash.Calls);
    }

    [Fact]
    public async Task ResettingTakesOnlyTheDataAndWhatThePersonCantMoveIsLeft()
    {
        var app = this.Bundle();
        var (plan, support, prefs, _, _) = this.Planned(null, app);
        var trash = new FakeTrash();
        trash.Refuse.Add(prefs);
        var apps = new FakeApps { Admin = AdminTrashOutcome.Cancelled };

        var result = await new UninstallRun(apps, trash, this.Protected()).RunAsync(plan);

        Assert.DoesNotContain(trash.Calls.SelectMany(c => c), p => p == app.Path);
        Assert.Contains(support, trash.Calls.SelectMany(c => c));
        Assert.Contains(prefs, result.Left);
        Assert.True(result.AdminDeclined);
        Assert.Equal(UninstallStop.None, result.Stopped);
    }

    [Fact]
    public async Task WhatsProtectedIsRefusedAgainJustBeforeItGoes()
    {
        var app = this.Bundle();
        var (plan, support, _, _, _) = this.Planned(null, null);
        // Since it was listed, the folder has come to hold a project's history.
        Directory.CreateDirectory(Path.Combine(support, "repo", ".git"));
        var trash = new FakeTrash();

        var result = await new UninstallRun(new FakeApps(), trash, this.Protected()).RunAsync(plan);

        Assert.Contains(support, result.Refused);
        Assert.DoesNotContain(support, trash.Calls.SelectMany(c => c));
    }

    [Fact]
    public async Task AnAppSomewhereProtectedIsRefusedWhole()
    {
        var app = this.Bundle("System");
        var (plan, _, _, _, _) = this.Planned(app, app);
        var trash = new FakeTrash();
        var apps = new FakeApps();

        var result = await new UninstallRun(apps, trash, this.Protected(Path.Combine(this.root, "System"))).RunAsync(plan);

        Assert.Equal(UninstallStop.AppRefused, result.Stopped);
        Assert.Empty(trash.Calls);
        Assert.Empty(apps.Asked);
    }

    // The list

    [Fact]
    public void TheListLeavesOutTheSystemsAppsAndNotchoAndFilters()
    {
        var now = new DateTimeOffset(2026, 12, 29, 12, 0, 0, TimeSpan.Zero);
        InstalledApp App(string name, int monthsAgo, long bytes, AppArchitecture arch = AppArchitecture.Universal, bool system = false, string? id = null)
            => new($"/Applications/{name}.app", name, "1", id ?? $"com.test.{name}", null, $"/Applications/{name}.app", bytes, now.AddMonths(-monthsAgo).AddDays(-1), null, arch, system);
        InstalledApp[] apps =
        [
            App("Zebra", 0, 10),
            App("Alpha", 4, 30),
            App("Mid", 7, 20, AppArchitecture.Intel),
            App("Old", 13, 5),
            App("Safari", 13, 5, system: true),
            App("Notcho", 13, 5, id: "net.shiny.notch")
        ];

        Assert.Equal(["Alpha", "Mid", "Old", "Zebra"], AppList.Arrange(apps, AppFilter.All, AppSort.Name, null, now).Select(a => a.Name));
        Assert.Equal(["Alpha", "Mid", "Zebra", "Old"], AppList.Arrange(apps, AppFilter.All, AppSort.Size, null, now).Select(a => a.Name));
        Assert.Equal(["Old", "Mid", "Alpha", "Zebra"], AppList.Arrange(apps, AppFilter.All, AppSort.LastOpened, null, now).Select(a => a.Name));
        Assert.Equal(["Alpha", "Mid", "Old"], AppList.Arrange(apps, AppFilter.Unused3, AppSort.Name, null, now).Select(a => a.Name));
        Assert.Equal(["Mid", "Old"], AppList.Arrange(apps, AppFilter.Unused6, AppSort.Name, null, now).Select(a => a.Name));
        Assert.Equal(["Old"], AppList.Arrange(apps, AppFilter.Unused12, AppSort.Name, null, now).Select(a => a.Name));
        Assert.Equal(["Mid"], AppList.Arrange(apps, AppFilter.Intel, AppSort.Name, null, now).Select(a => a.Name));
        Assert.Equal(["Zebra"], AppList.Arrange(apps, AppFilter.All, AppSort.Name, "zeb", now).Select(a => a.Name));
    }

    // The Mac's Intel-only check

    static byte[] Thin(int cpu) => [0xCF, 0xFA, 0xED, 0xFE, (byte)cpu, 0x00, 0x00, 0x01, 0x00, 0x00, 0x00, 0x00];

    static byte[] Fat(params int[] cpus)
    {
        var bytes = new List<byte> { 0xCA, 0xFE, 0xBA, 0xBE, 0, 0, 0, (byte)cpus.Length };
        foreach (var cpu in cpus)
        {
            // cputype (big-endian), then cpusubtype, offset, size and align: 20 bytes.
            bytes.AddRange([(byte)(cpu >> 24), (byte)(cpu >> 16), (byte)(cpu >> 8), (byte)cpu]);
            bytes.AddRange(new byte[16]);
        }
        return [.. bytes];
    }

    const int Arm64 = 0x0100000C;
    const int X86_64 = 0x01000007;
    const int I386 = 7;

    [Fact]
    public void MachOHeadersSayWhichProcessorsAnAppRunsOn()
    {
        Assert.Equal(AppArchitecture.AppleSilicon, MachOHeader.Read(Thin(0x0C)));
        Assert.Equal(AppArchitecture.Intel, MachOHeader.Read(Thin(0x07)));
        Assert.Equal(AppArchitecture.Universal, MachOHeader.Read(Fat(X86_64, Arm64)));
        Assert.Equal(AppArchitecture.Intel, MachOHeader.Read(Fat(X86_64, I386)));
        Assert.Equal(AppArchitecture.AppleSilicon, MachOHeader.Read(Fat(Arm64)));
        // A Java class file starts with the same magic, then its version where a universal header counts its slices.
        Assert.Equal(AppArchitecture.Unknown, MachOHeader.Read([0xCA, 0xFE, 0xBA, 0xBE, 0x00, 0x00, 0x00, 0x34, 0, 0, 0, 0]));
        Assert.Equal(AppArchitecture.Unknown, MachOHeader.Read("#!/bin/sh\n"u8));
        Assert.Equal(AppArchitecture.Unknown, MachOHeader.Read([0xCA, 0xFE]));
    }

    [Fact]
    public void AUniversal64BitHeaderIsReadToo()
    {
        var bytes = new List<byte> { 0xCA, 0xFE, 0xBA, 0xBF, 0, 0, 0, 1 };
        bytes.AddRange([0x01, 0x00, 0x00, 0x07]);
        bytes.AddRange(new byte[28]);

        Assert.Equal(AppArchitecture.Intel, MachOHeader.Read([.. bytes]));
    }

    // Spotlight's answers

    [Fact]
    public void SpotlightsAnswersAreRead()
    {
        var info = MacAppQueries.ParseMdls("2026-12-29 17:56:19 +0000\0" + "985096192\0(null)\0" + "36601856", 2);
        Assert.NotNull(info);
        Assert.Equal(new DateTimeOffset(2026, 12, 29, 17, 56, 19, TimeSpan.Zero), info[0].LastUsed);
        Assert.Equal(985096192, info[0].Bytes);
        Assert.Null(info[1].LastUsed);
        Assert.Null(MacAppQueries.ParseMdls("one\0two\0three", 2));

        var ids = MacAppQueries.ParseBundleIds("/Applications/Safari.app   kMDItemCFBundleIdentifier = com.apple.Safari\0/Applications/A B.app   kMDItemCFBundleIdentifier = com.ab.app\0/x.app   kMDItemCFBundleIdentifier = (null)\0");
        Assert.Equal(new[] { "com.ab.app", "com.apple.Safari" }, ids.Order());
    }

    // Windows' Uninstall keys

    static UninstallKey Key(string hive, string name, params (string Name, object? Value)[] values)
        => new(hive, name, values.ToDictionary(v => v.Name, v => v.Value, StringComparer.OrdinalIgnoreCase));

    [Fact]
    public void WindowsUninstallKeysAreReadIntoPrograms()
    {
        UninstallKey[] keys =
        [
            Key("HKLM", "{11111111-2222}", ("DisplayName", "Acme Widget"), ("DisplayVersion", "2.1"), ("Publisher", "Acme, Inc."),
                ("UninstallString", "MsiExec.exe /X{11111111-2222}"), ("EstimatedSize", 2048), ("InstallDate", "20250314"),
                ("InstallLocation", "\"C:\\Program Files\\Acme\\Widget\\\"")),
            // The same program in the 32-bit view.
            Key("HKLM32", "{11111111-2222}", ("DisplayName", "Acme Widget"), ("DisplayVersion", "2.1"), ("Publisher", "Acme, Inc."), ("UninstallString", "x")),
            Key("HKCU", "Tool", ("DisplayName", "Tool"), ("UninstallString", "\"C:\\Users\\me\\Tool\\uninstall.exe\" --remove"), ("EstimatedSize", "10")),
            Key("HKLM", "Runtime", ("DisplayName", "A Runtime"), ("UninstallString", "x.exe"), ("SystemComponent", 1)),
            Key("HKLM", "KB123", ("DisplayName", "Update for Acme Widget"), ("UninstallString", "x.exe"), ("ParentKeyName", "{11111111-2222}")),
            Key("HKLM", "Hotfix", ("DisplayName", "Hotfix"), ("UninstallString", "x.exe"), ("ReleaseType", "Hotfix")),
            Key("HKLM", "Nameless", ("UninstallString", "x.exe")),
            Key("HKLM", "NoUninstaller", ("DisplayName", "Leftover entry"))
        ];

        var programs = WindowsUninstallKeys.Read(keys);

        Assert.Equal(["Acme Widget", "Tool", "A Runtime"], programs.Select(p => p.Name));
        var widget = programs[0];
        Assert.Equal("HKLM\\{11111111-2222}", widget.Id);
        Assert.Equal("2.1", widget.Version);
        Assert.Equal("Acme, Inc.", widget.Publisher);
        Assert.Equal(2048 * 1024, widget.Bytes);
        Assert.Equal(new DateTimeOffset(2025, 3, 14, 0, 0, 0, TimeSpan.Zero), widget.Installed);
        Assert.Equal("C:\\Program Files\\Acme\\Widget", widget.Path);
        Assert.False(widget.IsSystem);
        Assert.Equal(10 * 1024, programs[1].Bytes);
        Assert.Null(programs[1].Path);
        Assert.True(programs[2].IsSystem);
        Assert.False(AppList.IsOffered(programs[2]));
    }

    [Theory]
    [InlineData("MsiExec.exe /X{1234}", "MsiExec.exe", "/X{1234}")]
    [InlineData("\"C:\\Program Files\\Acme\\uninst.exe\" /S --all", "C:\\Program Files\\Acme\\uninst.exe", "/S --all")]
    [InlineData("C:\\Program Files\\Acme Tool\\uninstall.exe /quiet", "C:\\Program Files\\Acme Tool\\uninstall.exe", "/quiet")]
    [InlineData("C:\\Tools\\remove.exe", "C:\\Tools\\remove.exe", "")]
    [InlineData("rundll32 setupapi.dll,InstallHinfSection", "rundll32", "setupapi.dll,InstallHinfSection")]
    public void UninstallCommandsSplitIntoTheProgramAndItsArguments(string command, string file, string arguments)
    {
        var split = WindowsUninstallKeys.SplitCommand(command);

        Assert.NotNull(split);
        Assert.Equal((file, arguments), split.Value);
    }
}
