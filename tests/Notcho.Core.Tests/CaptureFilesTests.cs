using Notcho.Services;

namespace Notcho.Core.Tests;

public class CaptureFilesTests
{
    static readonly DateTime When = new(2026, 12, 3, 14, 5, 9);
    const string Home = "/Users/me";

    [Fact]
    public void Names_AreMacOSsOwn()
    {
        Assert.Equal("Screenshot 2026-12-03 at 14.05.09.png", CaptureFiles.ScreenshotName(When));
        Assert.Equal("Screen Recording 2026-12-03 at 14.05.09.mov", CaptureFiles.RecordingName(When, ".mov"));
        Assert.Equal("Screen Recording 2026-12-03 at 14.05.09.gif", CaptureFiles.RecordingName(When, ".gif"));
    }

    [Fact]
    public void Unique_NumbersANameThatsTaken()
    {
        var taken = new HashSet<string> { Path.Combine("/d", "a.png"), Path.Combine("/d", "a (2).png") };

        Assert.Equal(Path.Combine("/d", "b.png"), CaptureFiles.Unique("/d", "b.png", taken.Contains));
        Assert.Equal(Path.Combine("/d", "a (3).png"), CaptureFiles.Unique("/d", "a.png", taken.Contains));
    }

    [Fact]
    public void Folder_TheChosenOne_WhileItsThere()
    {
        var there = new HashSet<string> { "/Volumes/Shots", "/Users/me/Pictures/Screens", "/Users/me/Desktop" };

        Assert.Equal("/Volumes/Shots", CaptureFiles.Folder("/Volumes/Shots", "/Users/me/Pictures/Screens", Home, there.Contains));
    }

    [Fact]
    public void Folder_ElseTheSystemsScreenshotFolder_WithTheHomeFolderExpanded()
    {
        var there = new HashSet<string> { Path.Combine(Home, "Pictures/Screens"), Path.Combine(Home, "Desktop") };

        Assert.Equal(Path.Combine(Home, "Pictures/Screens"), CaptureFiles.Folder("/Volumes/Unplugged", "~/Pictures/Screens", Home, there.Contains));
        Assert.Equal(Path.Combine(Home, "Pictures/Screens"), CaptureFiles.Folder("", "~/Pictures/Screens", Home, there.Contains));
    }

    [Fact]
    public void Folder_ElseTheDesktop_ElsePicturesNotcho()
    {
        var desktop = Path.Combine(Home, "Desktop");

        Assert.Equal(desktop, CaptureFiles.Folder(null, null, Home, p => p == desktop));
        Assert.Equal(Path.Combine(Home, "Pictures", "Notcho"), CaptureFiles.Folder(null, "/gone", Home, _ => false));
    }

    [Theory]
    [InlineData("~", "/Users/me")]
    [InlineData("~/Desktop", "/Users/me/Desktop")]
    [InlineData("/Volumes/Shots", "/Volumes/Shots")]
    public void Expand_TheHomeFolder(string folder, string expanded)
        => Assert.Equal(expanded.Replace('/', Path.DirectorySeparatorChar), CaptureFiles.Expand(folder, Home).Replace('/', Path.DirectorySeparatorChar));

    [Theory]
    [InlineData("a.png", CaptureKind.Screenshot)]
    [InlineData("a.PNG", CaptureKind.Screenshot)]
    [InlineData("a.gif", CaptureKind.Gif)]
    [InlineData("a.mov", CaptureKind.Movie)]
    [InlineData("a.mp4", CaptureKind.Movie)]
    public void KindOf_TheExtension(string path, CaptureKind kind) => Assert.Equal(kind, CaptureFiles.KindOf(path));

    [Fact]
    public void FolderName_IsTheLastPart()
        => Assert.Equal("Desktop", CaptureFiles.FolderName(Path.Combine(Home, "Desktop")));
}
