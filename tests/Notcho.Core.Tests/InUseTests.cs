using Notcho.Platform;
using Notcho.Services;

namespace Notcho.Core.Tests;

/// <summary>
/// In Use's shared arithmetic: an open path is in what was asked about only when it's under it (not when it only starts
/// with its name), lsof's machine-readable output is read with working folders marked, and open files become one holder
/// per process.
/// </summary>
public sealed class InUseTests
{
    [Theory]
    [InlineData("/Volumes/Disk", "/Volumes/Disk", true)]
    [InlineData("/Volumes/Disk", "/Volumes/Disk/Photos/a.jpg", true)]
    [InlineData("/Volumes/Disk/", "/Volumes/Disk/a.jpg", true)]
    [InlineData("/Volumes/Disk", "/Volumes/Disk 2/a.jpg", false)]
    [InlineData("/Volumes/Disk", "/Volumes/Dis", false)]
    [InlineData("/", "/etc/hosts", true)]
    [InlineData(@"C:\", @"C:\Users\a.txt", true)]
    [InlineData(@"C:\Work", @"C:\Work\a.txt", true)]
    [InlineData(@"C:\Work", @"C:\Workshop\a.txt", false)]
    public void HoldsWhatIsUnderIt(string target, string open, bool holds)
        => Assert.Equal(holds, FileHolding.Holds(target, open, StringComparison.Ordinal));

    [Fact]
    public void HoldsIgnoresCaseWhenAsked()
    {
        Assert.True(FileHolding.Holds("/Volumes/disk", "/Volumes/Disk/a", StringComparison.OrdinalIgnoreCase));
        Assert.False(FileHolding.Holds("/media/disk", "/media/Disk/a", StringComparison.Ordinal));
    }

    [Fact]
    public void ReadsLsofOutput()
    {
        const string output = "p101\ncTerminal\nfcwd\nn/Volumes/Disk\np202\ncPreview\nf12r\nn/Volumes/Disk/a.pdf\nf13r\nn/Volumes/Disk/b.pdf\nf14u\nnlocalhost:443\n";
        var files = FileHolding.ParseLsof(output).ToList();

        Assert.Equal(3, files.Count);
        Assert.Equal(new OpenFile(101, "Terminal", "/Volumes/Disk", true), files[0]);
        Assert.Equal(new OpenFile(202, "Preview", "/Volumes/Disk/a.pdf", false), files[1]);
        Assert.Equal(new OpenFile(202, "Preview", "/Volumes/Disk/b.pdf", false), files[2]);
    }

    [Fact]
    public void GathersOneHolderPerProcess()
    {
        var holders = FileHolding.Gather(
        [
            new OpenFile(7, "zsh", "/media/usb", true),
            new OpenFile(9, "vlc", "/media/usb/film.mkv", false),
            new OpenFile(7, "zsh", "/media/usb/notes.txt", false),
            new OpenFile(9, "vlc", "/media/usb/film.mkv", false)
        ]);

        Assert.Equal(2, holders.Count);
        Assert.Equal(7, holders[0].Pid);
        Assert.True(holders[0].WorkingFolder);
        Assert.Equal(["/media/usb", "/media/usb/notes.txt"], holders[0].Paths);
        Assert.False(holders[1].WorkingFolder);
        Assert.Equal(["/media/usb/film.mkv"], holders[1].Paths);
    }

    [Fact]
    public void ADiskIsTheSameFolderWithOrWithoutItsSeparator()
    {
        Assert.True(InUseService.SamePath("/Volumes/Disk", "/Volumes/Disk/"));
        Assert.False(InUseService.SamePath("/Volumes/Disk", "/Volumes/Disk 2"));
    }
}
