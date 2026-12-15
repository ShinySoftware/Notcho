using Notcho.Services;

namespace Notcho.Core.Tests;

/// <summary>
/// The files the Assistant takes and as what: images, PDFs and text files by their extension, nothing else; what's too
/// big; which images are made smaller before they're sent; which files are screenshots; and a photo asked of the
/// Mirror going to whoever asked, once.
/// </summary>
public sealed class AssistantAttachmentTests
{
    [Theory]
    [InlineData("a.png", "image/png")]
    [InlineData("a.JPG", "image/jpeg")]
    [InlineData("a.heic", "image/heic")]
    [InlineData("a.pdf", "application/pdf")]
    [InlineData("notes.md", "text/markdown")]
    [InlineData("Program.cs", "text/x-csharp")]
    [InlineData("data.json", "application/json")]
    [InlineData("logo.svg", "image/svg+xml")]
    [InlineData("movie.mov", null)]
    [InlineData("archive.zip", null)]
    [InlineData("README", null)]
    public void MediaTypeOf_GoesByTheExtension(string path, string? expected)
        => Assert.Equal(expected, AttachmentFiles.MediaTypeOf(path));

    [Fact]
    public void Svg_IsSentAsText()
    {
        Assert.False(AttachmentFiles.IsImage("image/svg+xml"));
        Assert.True(AttachmentFiles.IsImage("image/png"));
    }

    [Fact]
    public void Check_TurnsAwayWhatItCantSend()
    {
        Assert.Equal(AttachmentProblem.NotSupported, AttachmentFiles.Check(null, 10));
        Assert.Equal(AttachmentProblem.TooBig, AttachmentFiles.Check("application/pdf", AttachmentFiles.MaxBytes + 1));
        Assert.Equal(AttachmentProblem.TooBig, AttachmentFiles.Check("text/plain", AttachmentFiles.MaxTextBytes + 1));
        Assert.Equal(AttachmentProblem.None, AttachmentFiles.Check("image/png", AttachmentFiles.MaxTextBytes + 1));
        Assert.Equal(AttachmentProblem.None, AttachmentFiles.Check("application/pdf", 1000));
    }

    [Fact]
    public void NeedsShrinking_OnlyWhatTheServicesWontTake()
    {
        Assert.False(AttachmentFiles.NeedsShrinking("image/png", 100_000, 1600, 1000));
        Assert.True(AttachmentFiles.NeedsShrinking("image/heic", 100_000, 1600, 1000));
        Assert.True(AttachmentFiles.NeedsShrinking("image/png", AttachmentFiles.MaxImageBytes + 1, 1600, 1000));
        Assert.True(AttachmentFiles.NeedsShrinking("image/jpeg", 100_000, 4032, 3024));
    }

    [Fact]
    public void Renamed_KeepsTheName()
        => Assert.Equal("IMG_0001.jpg", AttachmentFiles.Renamed("IMG_0001.HEIC", ".jpg"));

    [Fact]
    public void Screenshots_AreNotchosAndTheSystemsNewestFirst()
    {
        var now = DateTime.UtcNow;
        var files = new List<(string, DateTime, bool)>
        {
            ("/d/Screenshot 2026-12-01 at 10.00.00.png", now.AddDays(-2), false),
            ("/d/Capture d’écran 2026-12-02.png", now.AddDays(-1), false),
            ("/d/holiday.png", now, false),
            ("/d/Notcho Capture.png", now.AddHours(-1), true),
            ("/d/Notcho Recording.mov", now, true),
            ("/d/Screenshot notes.txt", now, false)
        };
        Assert.Equal(
            ["/d/Notcho Capture.png", "/d/Capture d’écran 2026-12-02.png", "/d/Screenshot 2026-12-01 at 10.00.00.png"],
            AttachmentFiles.Screenshots(files, 6));
        Assert.Single(AttachmentFiles.Screenshots(files, 1));
    }

    [Fact]
    public void APhoto_GoesToWhoAskedOnce()
    {
        var requests = new PhotoRequests();
        string? got = null;
        requests.Ask(new PhotoRequest("the Assistant", "Assistant", p => got = p));

        var request = requests.Deliver("/p/selfie.jpg");

        Assert.Equal("Assistant", request?.ReturnTab);
        Assert.Equal("/p/selfie.jpg", got);
        Assert.Null(requests.Pending);
        Assert.Null(requests.Deliver("/p/another.jpg"));
    }

    [Fact]
    public void ACancelledRequest_LeavesThePhotoToTheCamera()
    {
        var requests = new PhotoRequests();
        var taken = false;
        requests.Ask(new PhotoRequest("the Assistant", "Assistant", _ => taken = true));
        requests.Cancel();

        Assert.Null(requests.Deliver("/p/selfie.jpg"));
        Assert.False(taken);
    }
}
