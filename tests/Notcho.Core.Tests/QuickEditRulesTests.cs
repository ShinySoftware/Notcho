using Notcho.Services;

namespace Notcho.Core.Tests;

public sealed class QuickEditRulesTests
{
    [Fact]
    public void OnlyOnePictureHasItsTextCopiedAndOnlyWhereTextIsRead()
    {
        Assert.True(QuickEditRules.CopiesText(["/a/shot.PNG"], readsFileText: true));
        Assert.False(QuickEditRules.CopiesText(["/a/shot.png"], readsFileText: false));
        Assert.False(QuickEditRules.CopiesText(["/a/one.png", "/a/two.png"], readsFileText: true));
        Assert.False(QuickEditRules.CopiesText(["/a/notes.pdf"], readsFileText: true));
    }

    [Fact]
    public void WhatsPickedIsWhatsThereOnceAndNamedByItsFileOrItsCount()
    {
        var usable = QuickEditRules.Usable(["/a/x.txt", "", "/a/x.txt", "/a/gone.txt", "/a/y.txt"], p => p != "/a/gone.txt");
        Assert.Equal(["/a/x.txt", "/a/y.txt"], usable);
        Assert.Equal("x.txt", QuickEditRules.Picked([Path.Combine("a", "x.txt")], n => $"{n} items"));
        Assert.Equal("2 items", QuickEditRules.Picked(usable, n => $"{n} items"));
    }
}
