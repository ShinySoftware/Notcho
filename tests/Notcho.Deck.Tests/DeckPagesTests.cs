using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Notcho.Deck.Web;

namespace Notcho.Deck.Tests;

/// <summary>The phone app's pages: their order in the bar, which one opens, and which ones the computer shows.</summary>
public class DeckPagesTests
{
    sealed class Page : ComponentBase;

    static DeckPages Registry(params (string Id, int Order, string[] Modules)[] pages)
    {
        var services = new ServiceCollection();
        foreach (var (id, order, modules) in pages)
            services.AddDeckPage<Page>(p =>
            {
                p.Id = id;
                p.Order = order;
                p.Modules = modules;
            });
        return services.BuildServiceProvider().GetRequiredService<DeckPages>();
    }

    // As Program.cs registers them, deliberately out of order.
    static DeckPages Today() => Registry(("gamepad", 30, ["gamepad"]), ("deck", 10, []), ("remote", 20, ["remote"]));

    [Fact]
    public void OrderedByOrderNotByRegistration()
        => Assert.Equal(["deck", "remote", "gamepad"], Today().All.Select(p => p.Id));

    [Fact]
    public void TheAskedPageWinsOverTheSavedOne()
        => Assert.Equal("gamepad", Today().Choose(null, "gamepad", "remote")?.Id);

    [Fact]
    public void TheSavedPageWhenNoneIsAsked()
        => Assert.Equal("remote", Today().Choose(null, null, "remote")?.Id);

    [Theory]
    [InlineData("Deck", "deck")]
    [InlineData("Remote", "remote")]
    [InlineData("Gamepad", "gamepad")]
    public void NamesSavedBeforePagesHadIdsStillOpenTheirPage(string saved, string expected)
        => Assert.Equal(expected, Today().Choose(null, null, saved)?.Id);

    [Fact]
    public void AnUnknownPageIsPassedOver()
        => Assert.Equal("remote", Today().Choose(null, "nope", "remote")?.Id);

    [Fact]
    public void APhoneLastOnTheRetiredJogPageOpensTheDeck()
        => Assert.Equal("deck", Today().Choose(null, null, "jog")?.Id);

    [Fact]
    public void TheFirstPageWhenNothingIsAskedOrSaved()
        => Assert.Equal("deck", Today().Choose(null, null, null)?.Id);

    [Fact]
    public void EveryPageIsShownUntilTheComputerSays()
        => Assert.Equal(3, Today().Shown(null).Count);

    [Fact]
    public void AHiddenPageFallsBackToTheFirstShown()
    {
        var registry = Today();
        Assert.Equal(["deck", "gamepad"], registry.Shown(["gamepad"]).Select(p => p.Id));
        Assert.Equal("deck", registry.Choose(["gamepad"], "remote")?.Id);
    }

    [Fact]
    public void APageWithoutModulesIsAlwaysShown()
        => Assert.Equal("deck", Today().Choose([], "deck")?.Id);

    [Fact]
    public void APageWithTwoModulesIsShownWhenEitherIs()
    {
        var registry = Registry(("deck", 10, []), ("prompter", 40, ["teleprompter", "presenter"]));
        Assert.Equal("prompter", registry.Choose(["presenter"], "prompter")?.Id);
        Assert.Equal("prompter", registry.Choose(["teleprompter"], "prompter")?.Id);
        Assert.Equal("deck", registry.Choose([], "prompter")?.Id);
    }

    [Fact]
    public void TwoPagesWithOneIdAreRefused()
        => Assert.Throws<InvalidOperationException>(() => Registry(("deck", 10, []), ("Deck", 20, [])));
}
