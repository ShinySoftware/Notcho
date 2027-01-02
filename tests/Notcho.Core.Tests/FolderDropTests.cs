using Notcho.Services;

namespace Notcho.Core.Tests;

public sealed class FolderDropTests
{
    static string P(params string[] parts) => Path.Combine([Path.GetPathRoot(Path.GetTempPath())!, .. parts]);

    [Fact]
    public void TheRowsAreHereTheLastPlaceTheFoldersInsideAndANewOne()
    {
        var here = P("Users", "me", "Work");
        var rows = FolderDrop.Rows(here, [P("Users", "me", "Work", "zeta"), P("Users", "me", "Work", ".git"), P("Users", "me", "Work", "Alpha")], P("Users", "me", "Invoices"));
        Assert.Equal([FolderRowKind.Here, FolderRowKind.Last, FolderRowKind.Inside, FolderRowKind.Inside, FolderRowKind.NewFolder], rows.Select(r => r.Kind).ToList());
        Assert.Equal("Alpha", Path.GetFileName(rows[2].Path));
        // The last place isn't offered again when it's where the pointer is.
        Assert.DoesNotContain(FolderDrop.Rows(here, [], here), r => r.Kind == FolderRowKind.Last);
    }

    [Fact]
    public void ADroppedFileNeverGoesOverOneThatsThere()
    {
        var folder = P("x");
        var taken = new HashSet<string> { Path.Combine(folder, "Report.pdf"), Path.Combine(folder, "Report 2.pdf"), Path.Combine(folder, "v1.2") };
        Assert.Equal(Path.Combine(folder, "Report 3.pdf"), FolderDrop.Target(folder, "Report.pdf", taken.Contains));
        Assert.Equal(Path.Combine(folder, "Notes.txt"), FolderDrop.Target(folder, "Notes.txt", taken.Contains));
        Assert.Equal(Path.Combine(folder, "v1.2 2"), FolderDrop.Target(folder, "v1.2", taken.Contains, isFolder: true));
    }

    [Fact]
    public void ItMovesOnTheSameDiskAndIsCopiedToAnother()
    {
        string[] roots = ["/", "/Volumes/Backup"];
        Assert.True(FolderDrop.Moves("/Users/me/a.txt", "/Users/me/Work", roots));
        Assert.False(FolderDrop.Moves("/Users/me/a.txt", "/Volumes/Backup/Work", roots));
    }

    [Fact]
    public void EachKindRemembersWhereItWentLast()
    {
        var lines = FolderDrop.Remember(["pdf|/old", ".png|/pics"], ".pdf", "/invoices");
        Assert.Equal("/invoices", FolderDrop.LastFor(lines, ".pdf"));
        Assert.Equal("/pics", FolderDrop.LastFor(lines, ".png"));
        Assert.Equal(".pdf", FolderDrop.KindOf("/a/B.PDF", isFolder: false));
        Assert.Equal("folder", FolderDrop.KindOf("/a/B", isFolder: true));
    }
}
