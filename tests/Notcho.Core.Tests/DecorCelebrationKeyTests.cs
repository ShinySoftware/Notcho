using Microsoft.Extensions.Logging.Abstractions;
using Notcho.Chips;
using Notcho.Decor;
using Notcho.Deck;
using Notcho.Platform;
using Notcho.Services;
using Notcho.Services.Deck;

namespace Notcho.Core.Tests;

/// <summary>
/// Decorations' celebration keys on the Deck: each plays its own celebration when pressed, while presenting too, on the
/// slide show's display while one runs, and isn't offered where the computer can't play it; and the keys they had here are handed to Draw once.
/// </summary>
public sealed class DecorCelebrationKeyTests
{
    sealed class Screen(bool canCelebrate = true) : IScreenDecor
    {
        public List<(DecorCelebration Celebration, IReadOnlyList<string>? Displays)> Played { get; } = [];
        public bool CanFall => true;
        public bool CanCelebrate => canCelebrate;
        public void Show(DecorScene scene) { }
        public void Hide() { }
        public void Celebrate(DecorCelebration celebration, IReadOnlyList<string>? displays) => this.Played.Add((celebration, displays));
    }

    sealed class Presenting : IPresentationMode
    {
        public bool IsOn { get; set; }
        public string Summary => "";
        public string ModeName => "";
        public IReadOnlyList<string> Done => [];
        public IReadOnlyList<string> Problems => [];
        public void Toggle() => this.IsOn = !this.IsOn;
        public event EventHandler? Changed { add { } remove { } }
    }

    sealed class Shows : ISlideShows
    {
        public ShowDisplay? Showing { get; set; }
        public ShowDisplay? Screen => this.Showing;
        public PresenterShow? Current => null;
        public OpenDeck? Open => null;
        public void Start(int? slide = null, bool? windowed = null) { }
        public void End() { }
        public void Next() { }
        public void Previous() { }
        public void GoTo(int slide) { }
        public void SetScreen(ShowScreen screen) { }
        public void PauseTimer(bool paused) { }
        public void ResetTimer() { }
        public event EventHandler? Changed { add { } remove { } }
    }

    sealed class Inline : IDispatcher
    {
        public bool IsDispatchRequired => false;

        public bool Dispatch(Action action)
        {
            action();
            return true;
        }

        public bool DispatchDelayed(TimeSpan delay, Action action) => true;

        public IDispatcherTimer CreateTimer() => throw new NotSupportedException();
    }

    static (DecorDeckActions Keys, DecorService Decor, DecorSettings Settings) Make(Screen screen, Presenting presenting, Shows shows)
    {
        var settings = new DecorSettings();
        settings.Bind(new DrawTests.MemorySettings());
        var decor = new DecorService([screen], [presenting], [], [shows], settings, new Celebrations(), TimeProvider.System, new Inline(), NullLogger<DecorService>.Instance);
        return (new DecorDeckActions(decor, settings, new DecorChipLocalized(Strings.For<DecorChip>())), decor, settings);
    }

    [Theory]
    [InlineData("decor.confetti", DecorCelebrationKind.Confetti)]
    [InlineData("decor.nachos", DecorCelebrationKind.Nachos)]
    [InlineData("decor.fireworks", DecorCelebrationKind.Fireworks)]
    public async Task EachKeyPlaysItsCelebrationWhilePresentingOverTheSlideShow(string id, DecorCelebrationKind kind)
    {
        var screen = new Screen();
        var presenting = new Presenting { IsOn = true };
        var shows = new Shows { Showing = new ShowDisplay("projector", "Projector", false, new Rect(0, 0, 1920, 1080)) };
        var (keys, decor, settings) = Make(screen, presenting, shows);
        var key = keys.Actions.Single(a => a.Id == id);
        Assert.True(key.IsAvailable);
        Assert.False(String.IsNullOrWhiteSpace(key.Name));

        await key.Run(new DeckKey { Id = "k", ActionId = id }, CancellationToken.None);

        var (played, displays) = Assert.Single(screen.Played);
        Assert.Equal(kind, decor.LastPlayed?.Kind);
        Assert.Equal(DecorThemes.Celebration(kind, settings, still: false).GetType(), played.GetType());
        // Over the slide show, on its display, though the decorations themselves step aside while presenting.
        Assert.Equal(["projector"], displays);
        Assert.True(decor.SteppedAside);
    }

    [Fact]
    public async Task WithoutASlideShowItPlaysWhereTheDecorationsGo()
    {
        var screen = new Screen();
        var (keys, _, settings) = Make(screen, new Presenting(), new Shows());
        settings.DecorDisplays = ["left"];
        await keys.Actions.Single(a => a.Id == "decor.nachos").Run(new DeckKey { Id = "k", ActionId = "decor.nachos" }, CancellationToken.None);
        Assert.Equal(["left"], Assert.Single(screen.Played).Displays);
        settings.DecorAllDisplays = true;
        await keys.Actions.Single(a => a.Id == "decor.nachos").Run(new DeckKey { Id = "k", ActionId = "decor.nachos" }, CancellationToken.None);
        Assert.Null(screen.Played[^1].Displays);
    }

    [Fact]
    public void AKeyIsOfferedOnlyWhereItCanPlay()
    {
        var (keys, _, _) = Make(new Screen(), new Presenting(), new Shows());
        Assert.All(keys.Actions.Where(a => a.Id is "decor.confetti" or "decor.nachos" or "decor.fireworks"), a => Assert.True(a.IsAvailable));

        var (none, _, _) = Make(new Screen(canCelebrate: false), new Presenting(), new Shows());
        Assert.All(none.Actions.Where(a => a.Id is "decor.confetti" or "decor.nachos" or "decor.fireworks"), a => Assert.False(a.IsAvailable));
    }

    [Fact]
    public void TheOldKeysAreGivenUpOnce_ToBeMadeDrawsTools()
    {
        var screen = new Screen();
        var (_, decor, settings) = Make(screen, new Presenting(), new Shows());
        settings.SetKey(DecorCelebrationKind.Nachos, "F13");
        settings.SetKey(DecorCelebrationKind.Fireworks, "F14");
        ICelebrationPlayer player = decor;
        Assert.True(player.CanPlay);
        Assert.Equal([(DecorCelebrationKind.Nachos, "F13"), (DecorCelebrationKind.Fireworks, "F14")], player.GiveUpKeys());
        Assert.Empty(player.GiveUpKeys());
        Assert.Equal("", settings.DecorNachosKey);

        player.Play(DecorCelebrationKind.Confetti);
        Assert.Equal(DecorCelebrationKind.Confetti, decor.LastPlayed?.Kind);
        Assert.Single(screen.Played);
    }

    [Fact]
    public void EveryCelebrationKeyHasItsOwnIconAndName()
    {
        var (keys, _, _) = Make(new Screen(), new Presenting(), new Shows());
        var celebrations = keys.Actions.Where(a => a.Id is "decor.confetti" or "decor.nachos" or "decor.fireworks").ToList();
        Assert.Equal(3, celebrations.Count);
        Assert.Equal(3, celebrations.Select(a => a.Look.Icon).Distinct().Count());
        Assert.Equal(3, celebrations.Select(a => a.Name).Distinct().Count());
        Assert.All(celebrations, a => Assert.Equal(keys.Actions.First().Group, a.Group));
    }
}
