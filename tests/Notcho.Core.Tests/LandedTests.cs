using Notcho.Services;

namespace Notcho.Core.Tests;

public sealed class LandedTests
{
    static readonly TimeZoneInfo Paris = TimeZoneInfo.CreateCustomTimeZone("Test+1", TimeSpan.FromHours(1), "Test+1", "Test+1");
    // 2 January 2027, 09:30 in the test's zone.
    static readonly DateTimeOffset Now = new(2027, 1, 2, 8, 30, 0, TimeSpan.Zero);
    static readonly string Home = Path.Combine(Path.GetTempPath(), "home");

    static LandedFile File(string name, DateTimeOffset at) => new(Path.Combine(Home, "Shots", name), CaptureFiles.KindOf(name), at);

    [Fact]
    public void KeptComeFirstThenEachDayNewestFirst()
    {
        var today = File("Screenshot a.png", Now.AddHours(-1));
        var earlierToday = File("Screenshot b.png", Now.AddHours(-8));
        var yesterday = File("Screen Recording c.mov", Now.AddDays(-1));
        var old = File("Screenshot d.png", Now.AddDays(-5));
        var kept = File("Screenshot e.gif", Now.AddDays(-30));
        var groups = LandedRules.Arrange([old, today, yesterday, kept, earlierToday], new HashSet<string> { kept.Path }, Now, Paris);

        Assert.Equal([LandedDay.Kept, LandedDay.Today, LandedDay.Yesterday, LandedDay.Earlier], groups.Select(g => g.Day).ToList());
        Assert.Equal([kept], groups[0].Files);
        Assert.Equal([today, earlierToday], groups[1].Files);
        Assert.Equal(new DateOnly(2026, 12, 28), groups[3].Date);
    }

    [Fact]
    public void TheDayIsTheComputersOwn()
    {
        // 23:30 UTC on the 1st is half past midnight on the 2nd an hour east.
        var late = File("Screenshot late.png", new DateTimeOffset(2027, 1, 1, 23, 30, 0, TimeSpan.Zero));
        var groups = LandedRules.Arrange([late], new HashSet<string>(), Now, Paris);
        Assert.Equal(LandedDay.Today, groups.Single().Day);
    }

    [Fact]
    public void AtMostSoManyAreShownTheKeptAmongThem()
    {
        var files = Enumerable.Range(0, LandedRules.MostShown + 20).Select(i => File($"Screenshot {i}.png", Now.AddMinutes(-i))).ToList();
        var oldest = files[^1];
        var groups = LandedRules.Arrange(files, new HashSet<string> { oldest.Path }, Now, Paris);
        Assert.Equal(LandedRules.MostShown, groups.Sum(g => g.Files.Count));
        Assert.Equal(oldest, groups[0].Files.Single());
    }

    [Fact]
    public void InAFolderOfItsOwnEveryPictureAndMovieIsACapture()
    {
        var none = new HashSet<string>();
        Assert.True(LandedRules.IsCapture(Path.Combine(Home, "Shots", "holiday.jpg"), false, none));
        Assert.True(LandedRules.IsCapture(Path.Combine(Home, "Shots", "demo.MOV"), false, none));
        Assert.False(LandedRules.IsCapture(Path.Combine(Home, "Shots", "notes.txt"), false, none));
        Assert.False(LandedRules.IsCapture(Path.Combine(Home, "Shots", ".DS_Store"), false, none));
        Assert.False(LandedRules.IsCapture(Path.Combine(Home, "Shots", "._hidden.png"), false, none));
    }

    [Fact]
    public void OnTheDesktopOnlyWhatsNamedAsACaptureIs()
    {
        var desktop = Path.Combine(Home, "Desktop");
        Assert.True(LandedRules.IsSharedFolder(desktop, Home));
        Assert.True(LandedRules.IsSharedFolder(Home, Home));
        Assert.False(LandedRules.IsSharedFolder(Path.Combine(Home, "Pictures", "Screenshots"), Home));

        var none = new HashSet<string>();
        Assert.True(LandedRules.IsCapture(Path.Combine(desktop, "Screenshot 2027-01-02 at 09.30.00.png"), true, none));
        Assert.True(LandedRules.IsCapture(Path.Combine(desktop, "Capture d’écran 2027-01-02 à 09.30.00.png"), true, none));
        Assert.True(LandedRules.IsCapture(Path.Combine(desktop, "Captura de pantalla 2027-01-02.png"), true, none));
        Assert.False(LandedRules.IsCapture(Path.Combine(desktop, "logo.png"), true, none));
        // One of Notcho's latest always is, whatever it's called.
        var renamed = Path.Combine(desktop, "logo.png");
        Assert.True(LandedRules.IsCapture(renamed, true, new HashSet<string> { renamed }));
    }

    [Fact]
    public void AKeptFileThatsGoneDropsOff()
    {
        var here = Path.Combine(Home, "Shots", "a.png");
        var gone = Path.Combine(Home, "Shots", "b.png");
        Assert.Equal([here], LandedRules.Prune([gone, here], new HashSet<string> { here }));
    }
}
