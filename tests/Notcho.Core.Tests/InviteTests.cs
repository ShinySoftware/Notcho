using Notcho.Platform;
using Notcho.Services;

namespace Notcho.Core.Tests;

/// <summary>The audience view's invite screen without a window: which displays it covers, and which address it gives out.</summary>
public class InviteTests
{
    static ShowDisplay Display(string id, bool builtIn) => new(id, id, builtIn, new Rect(0, 0, 1920, 1080));

    static string Ids(IReadOnlyList<ShowDisplay> displays) => String.Join(",", displays.Select(d => d.Id));

    static readonly ShowDisplay Laptop = Display("laptop", true);
    static readonly ShowDisplay Projector = Display("projector", false);
    static readonly ShowDisplay Lobby = Display("lobby", false);

    [Fact]
    public void NothingChosenTakesTheExternalDisplayElseTheOnlyOne()
    {
        Assert.Equal("projector", Ids(InvitePlan.Displays([Laptop, Projector], [])));
        Assert.Equal("laptop", Ids(InvitePlan.Displays([Laptop], [])));
        Assert.Equal("projector", Ids(InvitePlan.Displays([Projector, Lobby], [])));
        Assert.Empty(InvitePlan.Displays([], ["projector"]));
    }

    [Fact]
    public void EveryChosenDisplayConnectedInTheOrderChosen()
    {
        Assert.Equal("lobby,projector", Ids(InvitePlan.Displays([Laptop, Projector, Lobby], ["lobby", "projector"])));
        // The laptop too, when it's chosen: nothing stops an invite on the presenter's own screen.
        Assert.Equal("laptop", Ids(InvitePlan.Displays([Laptop, Projector], ["laptop"])));
        // One unplugged: the rest; all unplugged: automatic, never nowhere.
        Assert.Equal("lobby", Ids(InvitePlan.Displays([Laptop, Lobby], ["projector", "lobby"])));
        Assert.Equal("projector", Ids(InvitePlan.Displays([Laptop, Projector], ["tv"])));
        Assert.Equal("projector", Ids(InvitePlan.Displays([Laptop, Projector], ["projector", "projector"])));
    }

    [Fact]
    public void ADisplayIsToggledOnAndOff()
    {
        var chosen = InvitePlan.Toggle([], "lobby");
        Assert.Equal(["lobby"], chosen);
        chosen = InvitePlan.Toggle(chosen, "projector");
        Assert.Equal(["lobby", "projector"], chosen);
        Assert.Equal(["projector"], InvitePlan.Toggle(chosen, "lobby"));
        Assert.Empty(InvitePlan.Toggle(["lobby"], "lobby"));
    }

    [Fact]
    public void ThePublicLinkIsGivenOutWhileItsOpen()
    {
        Assert.Equal("https://talk.example/", InvitePlan.Address("https://talk.example/", "http://192.168.1.5:47960/"));
        Assert.Equal("http://192.168.1.5:47960/", InvitePlan.Address(null, "http://192.168.1.5:47960/"));
        Assert.Equal("http://192.168.1.5:47960/", InvitePlan.Address("", "http://192.168.1.5:47960/"));
        Assert.Null(InvitePlan.Address(null, null));
    }

    [Fact]
    public void TheDisplaysChosenAreThisComputersOwn()
    {
        var settings = new DesktopSettings();
        settings.Bind(new DrawTests.MemorySettings());
        Assert.Empty(settings.PresentationInviteDisplays);
        settings.PresentationInviteDisplays = ["lobby", "projector"];
        Assert.Equal(["lobby", "projector"], settings.PresentationInviteDisplays);
        Assert.Contains(nameof(DesktopSettings.PresentationInviteDisplays), settings.MachineKeys);
    }
}
