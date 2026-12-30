using System.Diagnostics;
using Notcho.Platform;
using Notcho.Services;

namespace Notcho.Core.Tests;

/// <summary>
/// The disk map's pure parts, on a temporary folder tree made for each test and deleted after it: the allocated sizes
/// summed up the tree, a file with two names counted once, links never followed, folders that can't be read counted as
/// such, the smaller files of a big folder gathered, the kinds summed, the breadcrumbs, the squarified treemap, and Move to
/// Trash only through a fake that touches nothing, never for a protected place.
/// </summary>
public sealed class DiskMapTests : IDisposable
{
    readonly string root = Path.Combine(Path.GetTempPath(), "notcho-diskmap-" + Guid.NewGuid().ToString("N"));

    public DiskMapTests() => Directory.CreateDirectory(this.root);

    public void Dispose()
    {
        // Put back anything a test made unreadable, so the folder can go.
        if (!OperatingSystem.IsWindows())
        {
            foreach (var folder in Directory.EnumerateDirectories(this.root, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint }))
                File.SetUnixFileMode(folder, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
        Directory.Delete(this.root, recursive: true);
    }

    string Write(string relative, int bytes)
    {
        var path = Path.Combine(this.root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, new byte[bytes]);
        return path;
    }

    static long Allocated(string path) => FileAllocation.Read(path)?.Allocated ?? new FileInfo(path).Length;

    static MapNode Child(MapNode folder, string name) => folder.Children.Single(c => c.Name == name);

    [Fact]
    public void EveryFolderIsTheSumOfWhatItHolds()
    {
        var a = this.Write("a/one.bin", 10_000);
        var b = this.Write("a/deep/two.bin", 50_000);
        var c = this.Write("b/three.bin", 3_000);
        var d = this.Write("four.bin", 100);

        var map = new MapScanner().Scan(this.root, CancellationToken.None);

        Assert.Equal(4, map.Items);
        Assert.Equal(Allocated(a) + Allocated(b) + Allocated(c) + Allocated(d), map.Bytes);
        var folderA = Child(map, "a");
        Assert.Equal(Allocated(a) + Allocated(b), folderA.Bytes);
        Assert.Equal(2, folderA.Items);
        Assert.Equal(Allocated(b), Child(folderA, "deep").Bytes);
        // Biggest first.
        Assert.Equal(map.Children.OrderByDescending(n => n.Bytes).Select(n => n.Name), map.Children.Select(n => n.Name));
        Assert.Equal(Path.Combine(this.root, "a", "deep"), Child(folderA, "deep").Path);
    }

    [Fact]
    public void SizesAreWhatTheDiskAllocatesNotTheLength()
    {
        if (OperatingSystem.IsWindows())
            return;
        // A sparse file: long, with almost nothing written, so it takes far less than its length.
        var sparse = Path.Combine(this.root, "sparse.bin");
        using (var stream = File.Create(sparse))
        {
            stream.SetLength(64L * 1024 * 1024);
            stream.Position = stream.Length - 1;
            stream.WriteByte(1);
        }
        var measured = FileAllocation.Read(sparse);

        Assert.NotNull(measured);
        Assert.True(measured.Value.Allocated < 64L * 1024 * 1024, $"allocated {measured.Value.Allocated}");
        Assert.Equal(measured.Value.Allocated, new MapScanner().Scan(this.root, CancellationToken.None).Bytes);
    }

    [Fact]
    public void AFileWithTwoNamesCountsOnce()
    {
        if (OperatingSystem.IsWindows())
            return;
        var first = this.Write("a/big.bin", 200_000);
        Directory.CreateDirectory(Path.Combine(this.root, "b"));
        var second = Path.Combine(this.root, "b", "same.bin");
        using (var ln = Process.Start(new ProcessStartInfo("ln", [first, second]) { UseShellExecute = false })!)
            ln.WaitForExit();
        Assert.True(File.Exists(second));

        var map = new MapScanner().Scan(this.root, CancellationToken.None);

        Assert.Equal(1, map.Items);
        Assert.Equal(Allocated(first), map.Bytes);
    }

    [Fact]
    public void HardLinksAreToldApartByDiskAndNumber()
    {
        this.Write("one.bin", 1);
        this.Write("two.bin", 1);
        this.Write("three.bin", 1);
        // one and two are the same file; three has a single name, so it's never compared.
        FileMeasure? Measure(string path) => Path.GetFileName(path) switch
        {
            "one.bin" or "two.bin" => new FileMeasure(4096, 7, 42, 2),
            "three.bin" => new FileMeasure(4096, 7, 42, 1),
            _ => new FileMeasure(0, 7, 1, 1)
        };

        var map = new MapScanner(Measure).Scan(this.root, CancellationToken.None);

        Assert.Equal(2, map.Items);
        Assert.Equal(8192, map.Bytes);
    }

    [Fact]
    public void LinksAreNeverFollowed()
    {
        Links.SkipUnlessAllowed(this.root);
        var outside = Path.Combine(this.root, "outside");
        this.Write("outside/huge.bin", 500_000);
        var mapped = Path.Combine(this.root, "mapped");
        this.Write("mapped/small.bin", 10);
        Directory.CreateSymbolicLink(Path.Combine(mapped, "to-outside"), outside);
        File.CreateSymbolicLink(Path.Combine(mapped, "to-huge.bin"), Path.Combine(outside, "huge.bin"));

        var map = new MapScanner().Scan(mapped, CancellationToken.None);

        Assert.Equal(1, map.Items);
        Assert.Single(map.Children);
        Assert.Equal("small.bin", map.Children[0].Name);
    }

    [Fact]
    public void AFolderThatCantBeReadIsCountedNeverGuessed()
    {
        if (OperatingSystem.IsWindows())
            return;
        this.Write("open/file.bin", 1000);
        this.Write("closed/secret.bin", 1000);
        File.SetUnixFileMode(Path.Combine(this.root, "closed"), UnixFileMode.None);

        var map = new MapScanner().Scan(this.root, CancellationToken.None);

        var closed = Child(map, "closed");
        Assert.True(closed.CantRead);
        Assert.Equal(0, closed.Bytes);
        Assert.Equal(1, map.Unreadable);
        Assert.Equal(1, map.Items);
    }

    [Fact]
    public void AFoldersSmallerFilesAreOneRow()
    {
        foreach (var i in Enumerable.Range(0, MapNode.KeptFiles + 6))
            this.Write($"many/{i:000}.bin", 100 + i);
        static FileMeasure? Measure(string path) => File.Exists(path) ? new FileMeasure(new FileInfo(path).Length, 1, 1, 1) : new FileMeasure(0, 1, 1, 1);

        var many = Child(new MapScanner(Measure).Scan(this.root, CancellationToken.None), "many");

        Assert.Equal(MapNode.KeptFiles + 1, many.Children.Count);
        var rest = many.Children[^1];
        Assert.True(rest.IsRest);
        Assert.Equal(6, rest.Items);
        // The six smallest: 100 to 105 bytes.
        Assert.Equal(Enumerable.Range(100, 6).Sum(), rest.Bytes);
        Assert.Equal(MapNode.KeptFiles + 6, many.Items);
        Assert.Equal(many.Path, rest.Path);
    }

    [Fact]
    public void KindsAreSummedUpTheTree()
    {
        this.Write("media/film.mp4", 1000);
        this.Write("media/song.FLAC", 300);
        this.Write("media/notes.txt", 20);
        this.Write("media/backup.zip", 50);
        this.Write("Tool.app/Contents/Resources/icon.png", 400);
        this.Write("photo.heic", 70);
        static FileMeasure? Measure(string path) => File.Exists(path) ? new FileMeasure(new FileInfo(path).Length, 1, 1, 1) : new FileMeasure(0, 1, 1, 1);

        var map = new MapScanner(Measure).Scan(this.root, CancellationToken.None);

        Assert.Equal(1000, map.BytesOf(MapKind.Videos));
        Assert.Equal(300, map.BytesOf(MapKind.Audio));
        Assert.Equal(20, map.BytesOf(MapKind.Documents));
        Assert.Equal(50, map.BytesOf(MapKind.Archives));
        // A picture inside an app is the app's.
        Assert.Equal(400, map.BytesOf(MapKind.Apps));
        Assert.Equal(70, map.BytesOf(MapKind.Photos));
        Assert.Equal(1000, Child(map, "media").BytesOf(MapKind.Videos));
        Assert.Equal(0, Child(map, "media").BytesOf(MapKind.Photos));
        Assert.Equal(map.Bytes, map.BytesOf(null));
    }

    [Fact]
    public void AStoppedScanStops()
    {
        this.Write("a/file.bin", 10);
        using var stop = new CancellationTokenSource();
        stop.Cancel();

        Assert.ThrowsAny<OperationCanceledException>(() => new MapScanner().Scan(this.root, stop.Token));
    }

    [Fact]
    public void RemovingARowTakesItOutOfEveryFolderAbove()
    {
        this.Write("a/b/clip.mov", 500);
        this.Write("a/keep.bin", 100);
        static FileMeasure? Measure(string path) => File.Exists(path) ? new FileMeasure(new FileInfo(path).Length, 1, 1, 1) : new FileMeasure(0, 1, 1, 1);
        var map = new MapScanner(Measure).Scan(this.root, CancellationToken.None);
        var b = Child(Child(map, "a"), "b");

        Assert.True(b.Remove());

        Assert.Equal(100, map.Bytes);
        Assert.Equal(1, map.Items);
        Assert.Equal(0, map.BytesOf(MapKind.Videos));
        Assert.DoesNotContain(Child(map, "a").Children, c => c.Name == "b");
        Assert.False(map.Remove());
    }

    [Fact]
    public void TheBreadcrumbsKeepTheTopAndTheLastFew()
    {
        this.Write("a/b/c/d/e/f.bin", 1);
        var map = new MapScanner().Scan(this.root, CancellationToken.None);
        var e = Child(Child(Child(Child(Child(map, "a"), "b"), "c"), "d"), "e");

        Assert.Equal([map], MapTrail.Of(map));
        Assert.Equal(["a", "b"], MapTrail.Of(Child(Child(map, "a"), "b")).Skip(1).Select(n => n!.Name));
        var trail = MapTrail.Of(e, 4);
        Assert.Equal(4, trail.Count);
        Assert.Same(map, trail[0]);
        Assert.Null(trail[1]);
        Assert.Equal(["d", "e"], trail.Skip(2).Select(n => n!.Name));
    }

    [Fact]
    public void TheTreemapGivesEachItsShare()
    {
        double[] values = [60, 30, 20, 10, 6, 4, 0];
        var bounds = new MapRect(0, 0, 600, 90);

        var blocks = Treemap.Layout(values, bounds);

        Assert.Equal(values.Length, blocks.Count);
        var total = values.Sum();
        foreach (var (value, block) in values.Zip(blocks))
        {
            Assert.Equal(bounds.Area * value / total, block.Area, 3);
            Assert.True(block.X >= -1e-9 && block.Y >= -1e-9 && block.Right <= bounds.Width + 1e-9 && block.Bottom <= bounds.Height + 1e-9);
        }
        var drawn = blocks.Where(b => b.Area > 0).ToList();
        foreach (var (first, i) in drawn.Select((b, i) => (b, i)))
        {
            foreach (var second in drawn.Skip(i + 1))
            {
                var overlap = Math.Max(0, Math.Min(first.Right, second.Right) - Math.Max(first.X, second.X)) * Math.Max(0, Math.Min(first.Bottom, second.Bottom) - Math.Max(first.Y, second.Y));
                Assert.True(overlap < 1e-6, $"{first} overlaps {second}");
            }
        }
    }

    [Fact]
    public void EqualSharesOfASquareAreSquares()
    {
        var blocks = Treemap.Layout([1, 1, 1, 1], new MapRect(0, 0, 100, 100));

        Assert.All(blocks, b =>
        {
            Assert.Equal(50, b.Width, 6);
            Assert.Equal(50, b.Height, 6);
        });
    }

    [Fact]
    public void ATreemapOfNothingIsEmpty() => Assert.All(Treemap.Layout([0, 0], new MapRect(0, 0, 10, 10)), b => Assert.Equal(0, b.Area));

    [Fact]
    public void TheMacsDataVolumeIsNamedAsTheSystemNamesIt()
    {
        string[] firmlinks = ["Users", "Applications", "usr/local"];

        Assert.Equal("/Users/sam/Movies", MapPlaces.AsShown("/System/Volumes/Data/Users/sam/Movies", firmlinks));
        Assert.Equal("/usr/local/bin", MapPlaces.AsShown("/System/Volumes/Data/usr/local/bin", firmlinks));
        // Not under a firmlink: it has no other name, so it stays (and the system's own folder protects it).
        Assert.Equal("/System/Volumes/Data/.Spotlight-V100", MapPlaces.AsShown("/System/Volumes/Data/.Spotlight-V100", firmlinks));
        Assert.Equal("/System/Volumes/Data/usr/libexec", MapPlaces.AsShown("/System/Volumes/Data/usr/libexec", firmlinks));
        Assert.Equal("/Users/sam", MapPlaces.AsShown("/Users/sam", firmlinks));
    }

    // ---------------------------------------------------------------------------------------------
    // Move to Trash, through a fake: nothing real is ever moved
    // ---------------------------------------------------------------------------------------------

    /// <summary>Protected places with only the names protected: the temporary folder is nobody's home or system.</summary>
    static readonly ProtectedPlaces Places = new(DevOsKind.MacOS, "/nobody-home", [], [], []);

    MapNode Tree()
    {
        this.Write("project/.ssh/id_ed25519", 400);
        this.Write("project/movie.mov", 9000);
        this.Write("other.bin", 10);
        static FileMeasure? Measure(string path) => File.Exists(path) ? new FileMeasure(new FileInfo(path).Length, 1, 1, 1) : new FileMeasure(0, 1, 1, 1);
        return new MapScanner(Measure).Scan(this.root, CancellationToken.None);
    }

    [Fact]
    public async Task AProtectedRowIsNeverOfferedNorMoved()
    {
        var map = this.Tree();
        var files = new FakeFiles(canTrash: true);
        var trash = new MapTrash(Places, files);
        var keys = Child(Child(map, "project"), ".ssh");

        Assert.Equal(ProtectedReason.Secret, trash.Why(keys));
        Assert.False(trash.Offers(keys));
        Assert.Equal(MapTrashOutcome.Refused, await trash.TrashAsync(keys));
        Assert.Empty(files.Asked);
        Assert.True(Directory.Exists(keys.Path));
        // And so is everything in it.
        Assert.Equal(ProtectedReason.Secret, trash.Why(keys.Children[0]));
    }

    [Fact]
    public async Task AMovedRowIsTakenOffTheMap()
    {
        var map = this.Tree();
        var files = new FakeFiles(canTrash: true);
        var trash = new MapTrash(Places, files);
        var movie = Child(Child(map, "project"), "movie.mov");
        var before = map.Bytes;

        Assert.True(trash.Offers(movie));
        Assert.Equal(MapTrashOutcome.Moved, await trash.TrashAsync(movie));

        Assert.Equal([Path.Combine(this.root, "project", "movie.mov")], files.Asked);
        Assert.Equal(before - 9000, map.Bytes);
        Assert.DoesNotContain(Child(map, "project").Children, c => c.Name == "movie.mov");
        // The fake moved nothing: the file is still there.
        Assert.True(File.Exists(Path.Combine(this.root, "project", "movie.mov")));
    }

    [Fact]
    public async Task ARowTheSystemLeftStaysOnTheMap()
    {
        var map = this.Tree();
        var files = new FakeFiles(canTrash: true, leaves: true);
        var trash = new MapTrash(Places, files);
        var other = Child(map, "other.bin");

        Assert.Equal(MapTrashOutcome.Left, await trash.TrashAsync(other));
        Assert.Contains(map.Children, c => c.Name == "other.bin");
    }

    [Fact]
    public async Task WithoutATrashNothingIsOffered()
    {
        var map = this.Tree();
        var files = new FakeFiles(canTrash: false);
        var trash = new MapTrash(Places, files);
        var other = Child(map, "other.bin");

        Assert.False(trash.Offers(other));
        Assert.False(trash.Offers(map));
        Assert.Equal(MapTrashOutcome.NotOffered, await trash.TrashAsync(other));
        Assert.Equal(MapTrashOutcome.NotOffered, await new MapTrash(Places, null).TrashAsync(other));
        Assert.Empty(files.Asked);
    }

    [Fact]
    public void TheTopAndAFoldersSmallerFilesAreNeverOffered()
    {
        foreach (var i in Enumerable.Range(0, MapNode.KeptFiles + 1))
            this.Write($"many/{i:000}.bin", 1);
        var map = new MapScanner().Scan(this.root, CancellationToken.None);
        var trash = new MapTrash(Places, new FakeFiles(canTrash: true));

        Assert.False(trash.Offers(map));
        Assert.False(trash.Offers(Child(map, "many").Children.Single(c => c.IsRest)));
    }

    /// <summary>File actions that only write down what they were asked, and say they moved it (or left it).</summary>
    sealed class FakeFiles(bool canTrash, bool leaves = false) : IFileActions
    {
        public List<string> Asked { get; } = [];

        public bool CanTrash => canTrash;

        public Task<TrashResult> MoveToTrashAsync(IReadOnlyList<string> paths)
        {
            this.Asked.AddRange(paths);
            return Task.FromResult(leaves ? new TrashResult(0, paths) : new TrashResult(paths.Count, []));
        }

        public void Copy(IReadOnlyList<string> paths) { }

        public void Reveal(IReadOnlyList<string> paths) { }

        public string FileManagerName => "Files";

        public void Open(string path) { }

        public string? ShareName => null;

        public string ShareSymbol => "";

        public void Share(IReadOnlyList<string> paths) { }
    }
}
