using System.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using Notcho.Platform;
using Notcho.Services;

namespace Notcho.Core.Tests;

/// <summary>
/// The duplicate finder against folders made for each test: the three stages (size, the first 4 KB, the whole file), what
/// it never looks in (links, packages, hidden folders, protected places), hard links and clones counted as freeing nothing,
/// the rule that a group is never emptied, and every file checked again before it goes to a Trash that's a fake.
/// </summary>
public sealed class DuplicatesTests : IDisposable
{
    // The tests make real files, which the file system stamps with the computer's clock.
    static readonly TimeProvider Clock = TestClock.FromFiles();

    const int Mb = 1024 * 1024;

    readonly string root = Path.Combine(Path.GetTempPath(), "notcho-duplicates-" + Guid.NewGuid().ToString("N"));

    /// <summary>Nothing of the test folders is protected; a folder named <c>system</c> in them stands for the system's own.</summary>
    readonly ProtectedPlaces places;

    public DuplicatesTests()
    {
        Directory.CreateDirectory(this.root);
        this.places = new ProtectedPlaces(OperatingSystem.IsWindows() ? DevOsKind.Windows : OperatingSystem.IsLinux() ? DevOsKind.Linux : DevOsKind.MacOS,
            Path.Combine(this.root, "no-home"), [Path.Combine(this.root, "system")], [], []);
    }

    public void Dispose()
    {
        // Only ever the folder this test made.
        if (Directory.Exists(this.root) && this.root.StartsWith(Path.GetTempPath(), StringComparison.Ordinal))
            Directory.Delete(this.root, true);
    }

    string Write(string relative, byte[] bytes, DateTime? modified = null)
    {
        var path = Path.Combine(this.root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, bytes);
        if (modified is { } at)
            File.SetLastWriteTimeUtc(path, at);
        return Path.GetFullPath(path);
    }

    static byte[] Random(int size, int seed)
    {
        var bytes = new byte[size];
        new Random(seed).NextBytes(bytes);
        return bytes;
    }

    DuplicateScan Find(IFileIdentities? identities = null, long minimum = Mb, List<DuplicateProgress>? progress = null)
    {
        var finder = new DuplicateFinder(this.places, identities, threads: 2);
        return finder.Find([this.root], minimum, Clock.GetUtcNow(), p =>
        {
            if (progress != null)
            {
                lock (progress)
                    progress.Add(p);
            }
        }, CancellationToken.None);
    }

    static IReadOnlyList<string> Names(DuplicateGroup group) => group.Files.Select(f => Path.GetFileName(f.Path)).Order().ToList();

    [Fact]
    public void OnlyFilesTheSameAllTheWayThroughAreDuplicates()
    {
        var original = Random(2 * Mb, 1);
        this.Write("a/original.bin", original);
        this.Write("b/copy.bin", original);
        // The same size, but different from the first byte.
        this.Write("c/other.bin", Random(2 * Mb, 2));
        // The same size and the same first 4 KB, different after: only the whole hash tells it apart.
        var late = (byte[])original.Clone();
        late[^1] ^= 0xff;
        this.Write("d/late.bin", late);
        // A size of its own: never read.
        this.Write("e/longer.bin", Random(2 * Mb + 1, 3));
        // Too small to be looked at, even with a twin.
        this.Write("f/small.bin", Random(1000, 4));
        this.Write("g/small.bin", Random(1000, 4));
        var progress = new List<DuplicateProgress>();

        var scan = this.Find(progress: progress);

        var group = Assert.Single(scan.Groups);
        Assert.Equal(["copy.bin", "original.bin"], Names(group));
        Assert.Equal(2L * Mb, group.Size);
        Assert.Equal(5, scan.Looked);
        // The beginnings of the four of the same size were compared, and only the three alike at the start read whole.
        Assert.Equal(4, progress.Where(p => p.Stage == DuplicateStage.Comparing).Max(p => p.Of));
        Assert.Equal(3L * 2 * Mb, progress.Where(p => p.Stage == DuplicateStage.Hashing).Max(p => p.Of));
    }

    [Fact]
    public void ASmallFileIsMatchedByItsBeginningAlone()
    {
        var bytes = Random(3000, 5);
        this.Write("one/note.txt", bytes);
        this.Write("two/note.txt", bytes);
        this.Write("three/note.txt", Random(3000, 6));

        var scan = this.Find(minimum: 1);

        var group = Assert.Single(scan.Groups);
        Assert.Equal(2, group.Files.Count);
    }

    [Fact]
    public void AStoppedScanThrows()
    {
        this.Write("a/x.bin", Random(Mb, 7));
        using var stop = new CancellationTokenSource();
        stop.Cancel();
        var finder = new DuplicateFinder(this.places, null);

        Assert.ThrowsAny<OperationCanceledException>(() => finder.Find([this.root], Mb, Clock.GetUtcNow(), null, stop.Token));
    }

    [Fact]
    public void PackagesHiddenFoldersAndToolsFoldersAreNeverLookedIn()
    {
        var bytes = Random(Mb, 8);
        this.Write("plain/keep.bin", bytes);
        this.Write("Thing.app/Contents/Resources/inside.bin", bytes);
        this.Write("Photos Library.photoslibrary/originals/inside.bin", bytes);
        this.Write("Movie.fcpbundle/inside.bin", bytes);
        this.Write("Odd.widget/Contents/Info.plist", [1, 2, 3]);
        this.Write("Odd.widget/inside.bin", bytes);
        this.Write("project/node_modules/pkg/inside.bin", bytes);
        this.Write("project/.git/objects/inside.bin", bytes);
        this.Write(".hidden/inside.bin", bytes);
        this.Write("plain/.hidden.bin", bytes);
        this.Write("system/inside.bin", bytes);

        var scan = this.Find();

        Assert.Empty(scan.Groups);
        Assert.Equal(1, scan.Looked);
    }

    [Fact]
    public void LinksAreNeverFollowed()
    {
        Links.SkipUnlessAllowed(this.root);
        var bytes = Random(Mb, 9);
        var real = this.Write("real/file.bin", bytes);
        this.Write("elsewhere/twin.bin", bytes);
        Directory.CreateDirectory(Path.Combine(this.root, "links"));
        File.CreateSymbolicLink(Path.Combine(this.root, "links", "file-link.bin"), real);
        Directory.CreateSymbolicLink(Path.Combine(this.root, "links", "folder-link"), Path.Combine(this.root, "real"));

        var scan = this.Find();

        // The file and its twin, never the link to it, nor the file again through the linked folder.
        var group = Assert.Single(scan.Groups);
        Assert.Equal(["file.bin", "twin.bin"], Names(group));
        Assert.DoesNotContain(group.Files, f => f.Path.Contains("links", StringComparison.Ordinal));
    }

    [Fact]
    public void APickedFolderThatsALinkIsntWalked()
    {
        Links.SkipUnlessAllowed(this.root);
        var bytes = Random(Mb, 10);
        this.Write("real/a.bin", bytes);
        this.Write("real/b.bin", bytes);
        var link = Path.Combine(this.root, "link");
        Directory.CreateSymbolicLink(link, Path.Combine(this.root, "real"));
        var finder = new DuplicateFinder(this.places, null);

        var scan = finder.Find([link], Mb, Clock.GetUtcNow(), null, CancellationToken.None);

        Assert.Empty(scan.Groups);
    }

    [Fact]
    public void FoldersInsideOthersAreWalkedOnce()
    {
        var bytes = Random(Mb, 11);
        this.Write("a/x.bin", bytes);
        this.Write("a/b/y.bin", bytes);
        var finder = new DuplicateFinder(this.places, null);

        var scan = finder.Find([this.root, Path.Combine(this.root, "a"), Path.Combine(this.root, "a", "b")], Mb, Clock.GetUtcNow(), null, CancellationToken.None);

        Assert.Equal(2, Assert.Single(scan.Groups).Files.Count);
    }

    /// <summary>Hard links really made on disk, told apart by a head's identities as the fake here says.</summary>
    [Fact]
    public void HardLinksFreeNothing()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Made with ln.");
        var bytes = Random(Mb, 12);
        var old = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var original = this.Write("a/original.bin", bytes, old);
        var link = Path.Combine(this.root, "b", "link.bin");
        Directory.CreateDirectory(Path.GetDirectoryName(link)!);
        Run("/bin/ln", original, link);
        var copy = this.Write("c/copy.bin", bytes, old.AddDays(1));
        var identities = new FakeIdentities
        {
            [original] = new FileIdentity(1, 10, 2),
            [link] = new FileIdentity(1, 10, 2),
            [copy] = new FileIdentity(1, 11, 1)
        };

        var scan = this.Find(identities);

        var group = Assert.Single(scan.Groups);
        Assert.Equal(3, group.Files.Count);
        Assert.True(group.Files.Single(f => f.Path == link).Shared);
        Assert.False(group.Files.Single(f => f.Path == copy).Shared);
        // The link shares the oldest's space, so only the copy is selected, and it frees one copy's size.
        Assert.Equal([copy], DuplicateRules.Duplicates(group, DuplicateKeep.Oldest));
        Assert.Equal(Mb, DuplicateRules.Saving(group, DuplicateKeep.Oldest));
        Assert.Equal(0, DuplicateRules.Freed(group, new HashSet<string> { link }));
        Assert.Equal(Mb, DuplicateRules.Freed(group, new HashSet<string> { original, link }));
    }

    [Fact]
    public void ALinkTheScanDidntSeeMeansNothingIsFreed()
    {
        var bytes = Random(Mb, 13);
        var a = this.Write("a/a.bin", bytes);
        var b = this.Write("b/b.bin", bytes);
        // b has a second name somewhere not looked in.
        var identities = new FakeIdentities { [a] = new FileIdentity(1, 1, 1), [b] = new FileIdentity(1, 2, 2) };

        var group = Assert.Single(this.Find(identities).Groups);

        var other = group.Files.Single(f => f.Path == b);
        Assert.True(other.Elsewhere);
        Assert.Equal(0, DuplicateRules.Freed(group, new HashSet<string> { b }));
    }

    [Fact]
    public void ClonesFreeNothing()
    {
        var bytes = Random(Mb, 14);
        var old = new DateTime(2021, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var a = this.Write("a/a.bin", bytes, old);
        var clone = this.Write("b/clone.bin", bytes, old.AddDays(1));
        var copy = this.Write("c/copy.bin", bytes, old.AddDays(2));
        var identities = new FakeIdentities(clones: true)
        {
            [a] = new FileIdentity(1, 1, 1, Stream: 1, StreamShares: 2),
            [clone] = new FileIdentity(1, 2, 1, Stream: 1, StreamShares: 2),
            [copy] = new FileIdentity(1, 3, 1, Stream: 3, StreamShares: 1)
        };

        var scan = this.Find(identities);

        var group = Assert.Single(scan.Groups);
        Assert.True(scan.DetectsClones);
        Assert.True(group.Files.Single(f => f.Path == clone).Shared);
        Assert.Equal([copy], DuplicateRules.Duplicates(group, DuplicateKeep.Oldest));
        Assert.Equal(0, DuplicateRules.Freed(group, new HashSet<string> { clone }));
    }

    [Fact]
    public void NamesOfOneFileAloneAtTheirSizeAreAGroupThatFreesNothing()
    {
        var bytes = Random(Mb, 15);
        var a = this.Write("a/a.bin", bytes);
        var b = this.Write("b/b.bin", bytes);
        var identities = new FakeIdentities { [a] = new FileIdentity(1, 1, 2), [b] = new FileIdentity(1, 1, 2) };

        var group = Assert.Single(this.Find(identities).Groups);

        Assert.Equal(0, DuplicateRules.Saving(group, DuplicateKeep.Oldest));
        Assert.Empty(DuplicateRules.Duplicates(group, DuplicateKeep.Oldest));
    }

    static DuplicateGroup Group(params (string Path, int Day)[] files) => new("g", 100,
        files.Select(f => new DuplicateFile(f.Path, 100, new DateTime(2024, 1, f.Day, 0, 0, 0, DateTimeKind.Utc), "p:" + f.Path)).ToList());

    [Fact]
    public void TheOldestOrTheShortestPathIsKept()
    {
        var group = Group(("/x/deep/folder/a", 1), ("/x/b", 2), ("/x/deep/c", 3));

        Assert.Equal("/x/deep/folder/a", DuplicateRules.Keeper(group, DuplicateKeep.Oldest).Path);
        Assert.Equal("/x/b", DuplicateRules.Keeper(group, DuplicateKeep.ShortestPath).Path);
        Assert.Equal(["/x/b", "/x/deep/c"], DuplicateRules.Duplicates(group, DuplicateKeep.Oldest).Order());
    }

    [Fact]
    public void AGroupIsNeverEmptied()
    {
        var group = Group(("/a", 1), ("/b", 2), ("/c", 3));
        var selected = new HashSet<string>();

        Assert.True(DuplicateRules.Toggle(group, selected, "/a"));
        Assert.True(DuplicateRules.Toggle(group, selected, "/b"));
        // The last one left is refused.
        Assert.False(DuplicateRules.Toggle(group, selected, "/c"));
        Assert.Equal(["/a", "/b"], selected.Order());
        Assert.True(DuplicateRules.KeepsOne(group, selected));
        // A file of another group changes nothing.
        Assert.False(DuplicateRules.Toggle(group, selected, "/elsewhere"));

        // However a whole group came to be selected, what goes keeps the rule's copy, and frees nothing for it.
        var all = new HashSet<string> { "/a", "/b", "/c" };
        Assert.Equal(0, DuplicateRules.Freed(group, all));
        var safe = DuplicateRules.Enforce([group], all, DuplicateKeep.Oldest);
        Assert.Equal(["/b", "/c"], safe.Order());
        Assert.Equal(200, DuplicateRules.Freed(group, safe));
    }

    [Fact]
    public void SelectAllKeepsOneOfEachGroup()
    {
        var first = Group(("/a", 1), ("/b", 2));
        var second = Group(("/c", 3), ("/d", 1), ("/e", 2)) with { Id = "h" };

        var selected = DuplicateRules.SelectAll([first, second], DuplicateKeep.Oldest);

        Assert.Equal(["/b", "/c", "/e"], selected.Order());
        Assert.Equal(300, DuplicateRules.Freed([first, second], selected));
    }

    [Fact]
    public void AWholeGroupSelectedNeverAllGoesToTheTrash()
    {
        var bytes = Random(Mb, 16);
        this.Write("a/a.bin", bytes, new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        this.Write("b/b.bin", bytes, new DateTime(2021, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        var scan = this.Find();
        var group = Assert.Single(scan.Groups);

        var plan = DuplicateTrash.Plan(scan, group.Files.Select(f => f.Path), DuplicateKeep.Oldest, this.places);

        Assert.Equal("b.bin", Path.GetFileName(Assert.Single(plan.Go)));
        Assert.Equal(Mb, plan.Freed);
    }

    [Fact]
    public void AFileChangedSinceTheScanStays()
    {
        var bytes = Random(Mb, 17);
        var a = this.Write("a/a.bin", bytes, new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        var b = this.Write("b/b.bin", bytes, new DateTime(2021, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        var c = this.Write("c/c.bin", bytes, new DateTime(2022, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        var scan = this.Find();
        // Written to since: the same size, a new time.
        File.SetLastWriteTimeUtc(b, new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        // Made longer since.
        File.AppendAllText(c, "more");

        var plan = DuplicateTrash.Plan(scan, [b, c], DuplicateKeep.Oldest, this.places);

        Assert.Empty(plan.Go);
        Assert.Equal(2, plan.Changed);
        Assert.Equal(0, plan.Freed);
        Assert.True(File.Exists(a));
    }

    [Fact]
    public void NothingGoesWhenTheCopyKeptHasGone()
    {
        var bytes = Random(Mb, 18);
        var a = this.Write("a/a.bin", bytes, new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        var b = this.Write("b/b.bin", bytes, new DateTime(2021, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        var scan = this.Find();
        File.Delete(a);

        var plan = DuplicateTrash.Plan(scan, [b], DuplicateKeep.Oldest, this.places);

        Assert.Empty(plan.Go);
        Assert.Equal(1, plan.Changed);
    }

    [Fact]
    public void AProtectedPlaceIsRefused()
    {
        var bytes = Random(Mb, 19);
        var a = this.Write("a/a.bin", bytes, new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        var b = this.Write("b/b.bin", bytes, new DateTime(2021, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        var scan = this.Find();
        // Protected since the scan: b's folder is now one of the system's.
        var stricter = new ProtectedPlaces(OperatingSystem.IsWindows() ? DevOsKind.Windows : OperatingSystem.IsLinux() ? DevOsKind.Linux : DevOsKind.MacOS,
            Path.Combine(this.root, "no-home"), [Path.GetDirectoryName(b)!], [], []);

        var plan = DuplicateTrash.Plan(scan, [b], DuplicateKeep.Oldest, stricter);

        Assert.Empty(plan.Go);
        Assert.Equal(1, plan.Refused);
        Assert.True(File.Exists(a));
    }

    [Fact]
    public void ASecretIsNeverOfferedNorTrashed()
    {
        var bytes = Random(Mb, 20);
        this.Write("a/Docker.raw", bytes);
        this.Write("b/Docker.raw", bytes);
        this.Write("c/kubeconfig", bytes);

        Assert.Empty(this.Find().Groups);
    }

    [Fact]
    public async Task TheServiceTrashesOnlyWhatPassesAndShowsTheRest()
    {
        var bytes = Random(Mb, 21);
        var a = this.Write("a/a.bin", bytes, new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        var b = this.Write("b/b.bin", bytes, new DateTime(2021, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        var c = this.Write("c/c.bin", bytes, new DateTime(2022, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        var other = Random(Mb, 22);
        var d = this.Write("d/d.bin", other, new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        var e = this.Write("e/e.bin", other, new DateTime(2021, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        var settings = new DuplicatesSettings();
        settings.Bind(new DrawTests.MemorySettings());
        settings.DuplicatesFolders = [this.root];
        var trash = new FakeTrash();
        var service = new DuplicatesService(settings, [trash], [], [], new Inline(), TimeProvider.System, NullLogger<DuplicatesService>.Instance, places: this.places);

        await service.ScanAsync();
        Assert.Equal(2, service.Last!.Groups.Count);
        service.SelectAll();
        Assert.Equal([b, c, e], service.Selected.Order());
        Assert.Equal(3L * Mb, service.SelectedFrees);
        // c changes after the scan.
        File.AppendAllText(c, "more");
        service.AskToTrash();
        Assert.True(service.Confirming);
        await service.ConfirmAsync();

        Assert.Equal([b, e], trash.Moved.Order());
        Assert.Equal(new DuplicateTrashOutcome(2, 2L * Mb, 1, 0), service.LastTrash);
        // What went is gone from the list: a's group still has c (changed, so left), d's has nothing left to compare.
        var left = Assert.Single(service.Last!.Groups);
        Assert.Equal([a, c], left.Files.Select(f => f.Path).Order());
        Assert.Equal([c], service.Selected);
    }

    [Fact]
    public async Task NothingIsOfferedForTheTrashWhereThereIsNone()
    {
        var bytes = Random(Mb, 23);
        this.Write("a/a.bin", bytes);
        this.Write("b/b.bin", bytes);
        var settings = new DuplicatesSettings();
        settings.Bind(new DrawTests.MemorySettings());
        settings.DuplicatesFolders = [this.root];
        var service = new DuplicatesService(settings, [new FakeTrash(canTrash: false)], [], [], new Inline(), TimeProvider.System, NullLogger<DuplicatesService>.Instance, places: this.places);

        await service.ScanAsync();
        service.SelectAll();
        service.AskToTrash();

        Assert.False(service.CanTrash);
        Assert.False(service.Confirming);
    }

    static void Run(string file, params string[] args)
    {
        var info = new ProcessStartInfo(file) { UseShellExecute = false };
        foreach (var arg in args)
            info.ArgumentList.Add(arg);
        using var process = Process.Start(info)!;
        process.WaitForExit();
        Assert.Equal(0, process.ExitCode);
    }

    /// <summary>Identities as a test says they are, by path; any other file has none.</summary>
    sealed class FakeIdentities(bool clones = false) : Dictionary<string, FileIdentity>, IFileIdentities
    {
        public bool DetectsClones => clones;

        public FileIdentity? Read(string path) => this.TryGetValue(path, out var id) ? id : null;
    }

    /// <summary>A Trash that only notes what it was given: nothing on this computer is ever moved or deleted.</summary>
    sealed class FakeTrash(bool canTrash = true) : IFileActions
    {
        public List<string> Moved { get; } = [];

        public bool CanTrash => canTrash;

        public Task<TrashResult> MoveToTrashAsync(IReadOnlyList<string> paths)
        {
            this.Moved.AddRange(paths);
            return Task.FromResult(new TrashResult(paths.Count, []));
        }

        public void Copy(IReadOnlyList<string> paths) { }
        public void Reveal(IReadOnlyList<string> paths) { }
        public string FileManagerName => "Files";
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
