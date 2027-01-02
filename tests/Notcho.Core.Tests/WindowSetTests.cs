using Notcho.Platform;
using Notcho.Services;

namespace Notcho.Core.Tests;

public sealed class WindowSetTests
{
    static SnapWindow W(string id, string app, string? path, double x) => new(id, app, new Rect(x, 40, 800, 600)) { AppPath = path };

    [Fact]
    public void EachWindowIsKeptByItsPlaceAmongItsAppsWindows()
    {
        var set = WindowSetRules.Capture("Work", [W("1", "Mail", "/A/Mail.app", 0), W("2", "Code", "/A/Code.app", 100), W("3", "Mail", "/A/Mail.app", 200)]);
        Assert.Equal([0, 0, 1], set.Windows.Select(w => w.Index).ToList());
        Assert.Equal(200, set.Windows[2].Frame.X);
    }

    [Fact]
    public void OpeningPutsEachOpenWindowWhereItsOneWas()
    {
        var set = WindowSetRules.Capture("Work", [W("1", "Mail", "/A/Mail.app", 0), W("2", "Code", "/A/Code.app", 100), W("3", "Mail", "/A/Mail.app", 200)]);
        // Later, in another order, Code with a window more.
        var open = new[] { W("9", "Code", "/A/Code.app", 500), W("8", "Mail", "/A/Mail.app", 600), W("7", "Code", "/A/Code.app", 700), W("6", "Mail", "/A/Mail.app", 800) };
        var plan = WindowSetRules.Plan(set, open);
        Assert.Equal([("8", 0.0), ("9", 100.0), ("6", 200.0)], plan.Moves.Select(m => (m.Window.Id, m.Frame.X)).ToList());
        Assert.Empty(plan.Missing);
        Assert.Empty(plan.Launch);
    }

    [Fact]
    public void AnAppThatsQuitIsOpenedOnce()
    {
        var set = WindowSetRules.Capture("Work", [W("1", "Mail", "/A/Mail.app", 0), W("2", "Mail", "/A/Mail.app", 100), W("3", "Notes", null, 200)]);
        var plan = WindowSetRules.Plan(set, []);
        Assert.Equal(3, plan.Missing.Count);
        // Notes' path wasn't known: it's left, as there's nothing to open it by.
        Assert.Equal(["/A/Mail.app"], plan.Launch);
    }

    [Fact]
    public void AnAppIsToldApartByWhereItIsNotItsName()
    {
        var set = WindowSetRules.Capture("Two", [W("1", "Code", "/A/Code.app", 0)]);
        var plan = WindowSetRules.Plan(set, [W("2", "Code", "/B/Code.app", 300)]);
        Assert.Empty(plan.Moves);
        Assert.Equal(["/A/Code.app"], plan.Launch);
    }

    [Fact]
    public void ASetIsWrittenAndReadBackWhateverItsNamesHold()
    {
        var set = WindowSetRules.Capture("Deep | work; now\tplease", [W("1", "Mail|Pro", "/Apps/My Mail;1.app", 12.5), W("2", "Notes", null, -1440)]);
        var back = WindowSetRules.Read(WindowSetRules.Write(set));
        Assert.NotNull(back);
        Assert.Equal(set.Name, back.Name);
        Assert.Equal(set.Windows, back.Windows);
        Assert.Null(WindowSetRules.Read("no tab here"));
    }

    [Fact]
    public void JoinedWindowsAreKeptJoinedAndAnOlderLineReadsAsNone()
    {
        var set = WindowSetRules.Capture("Joined", [W("1", "Mail", "/A/Mail.app", 0), W("2", "Code", "/A/Code.app", 600), W("3", "Notes", null, 900)], id => id == "3" ? -1 : 0);
        var back = WindowSetRules.Read(WindowSetRules.Write(set))!;
        Assert.Equal([0, 0, -1], back.Windows.Select(w => w.Joined).ToList());
        var plan = WindowSetRules.Plan(back, [W("9", "Code", "/A/Code.app", 10), W("8", "Mail", "/A/Mail.app", 20)]);
        Assert.Equal([0, 0], plan.Moves.Select(m => m.Joined).ToList());
        var older = WindowSetRules.Read("Old\tMail|%2FA%2FMail.app|0|0|0|800|600")!;
        Assert.Equal(-1, older.Windows[0].Joined);
    }

    [Fact]
    public void NamesAreNeverTwice()
    {
        var sets = new[] { new WindowSet("Set 1", []), new WindowSet("Work", []) };
        Assert.Equal("Set 2", WindowSetRules.NextName(sets, n => $"Set {n}"));
        Assert.Equal("work 2", WindowSetRules.CleanName(" work ", sets));
        Assert.Equal("Work", WindowSetRules.CleanName("Work", sets, keeping: "Work"));
        Assert.Null(WindowSetRules.CleanName("  ", sets));
    }
}
