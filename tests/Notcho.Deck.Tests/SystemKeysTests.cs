using Microsoft.Extensions.Time.Testing;
using Notcho.Chips;
using Notcho.Deck;
using Notcho.Platform;
using Notcho.Services.Deck;

namespace Notcho.Deck.Tests;

/// <summary>
/// The Deck's system keys: dark mode on and off, light or dark as a key says, and locking the screen, driven through
/// fakes of the head's appearance and lock (the real ones would change this computer). Hidden where the head has
/// neither, never asking the system more than every couple of seconds, and a lock that didn't happen said so.
/// </summary>
public sealed class SystemKeysTests
{
    [Fact]
    public void TheKeys_HaveTheirSavedIds_OnceEach()
    {
        var (deck, _, _, _) = Make();

        var ids = deck.Actions.Select(a => a.Id).ToList();

        Assert.Equal(["appearance.toggle", "appearance.set", "system.lock"], ids);
        Assert.Equal(ids.Count, ids.Distinct().Count());
        Assert.Equal("appearance", SystemDeckActions.AppearanceParameter);
        Assert.All(deck.Actions, a => Assert.False(a.NeedsScripts));
    }

    [Fact]
    public void AHeadWithNeither_HidesEveryKey()
    {
        var deck = new SystemDeckActions([], [], new FakeTimeProvider(), Localized());

        Assert.All(deck.Actions, a => Assert.False(a.IsAvailable));
    }

    [Fact]
    public void ADesktopThatCantBeSet_HidesTheAppearanceKeys_ButNotLock()
    {
        var (deck, appearance, _, _) = Make();
        appearance.CanSet = false;

        Assert.False(Action(deck, SystemDeckActions.ToggleId).IsAvailable);
        Assert.False(Action(deck, SystemDeckActions.SetId).IsAvailable);
        Assert.True(Action(deck, SystemDeckActions.LockId).IsAvailable);
    }

    [Fact]
    public void ALockThatIsntThere_HidesLock()
    {
        var (deck, _, screenLock, _) = Make();
        screenLock.Supported = false;

        Assert.False(Action(deck, SystemDeckActions.LockId).IsAvailable);
        Assert.True(Action(deck, SystemDeckActions.ToggleId).IsAvailable);
    }

    [Fact]
    public async Task TheToggle_IsLitInDarkMode_AndEachPressTurnsItOver()
    {
        var (deck, appearance, _, _) = Make(DesktopAppearance.Light);
        var toggle = Action(deck, SystemDeckActions.ToggleId);
        var key = Key(SystemDeckActions.ToggleId);
        var changes = 0;
        deck.Changed += (_, _) => changes++;

        Assert.True(toggle.Look.Stateful);
        Assert.False(toggle.State(key).IsActive);

        await toggle.Run(key, CancellationToken.None);
        Assert.Equal(DesktopAppearance.Dark, appearance.Current);
        Assert.True(toggle.State(key).IsActive);

        await toggle.Run(key, CancellationToken.None);
        Assert.Equal(DesktopAppearance.Light, appearance.Current);
        Assert.False(toggle.State(key).IsActive);
        Assert.Equal(2, changes);
    }

    [Fact]
    public async Task TheToggle_ReadsTheSystemAfresh_WhenPressed()
    {
        var (deck, appearance, _, _) = Make(DesktopAppearance.Light);
        var toggle = Action(deck, SystemDeckActions.ToggleId);
        var key = Key(SystemDeckActions.ToggleId);
        Assert.False(toggle.State(key).IsActive);

        // Turned dark by hand a moment after the key last looked: a press makes it light, not dark again.
        appearance.Current = DesktopAppearance.Dark;
        await toggle.Run(key, CancellationToken.None);

        Assert.Equal(DesktopAppearance.Light, appearance.Current);
    }

    [Fact]
    public void TheState_IsReadAtMostEveryCoupleOfSeconds()
    {
        var (deck, appearance, _, clock) = Make(DesktopAppearance.Light);
        var toggle = Action(deck, SystemDeckActions.ToggleId);
        var key = Key(SystemDeckActions.ToggleId);

        foreach (var _ in Enumerable.Range(0, 5))
            toggle.State(key);
        Assert.Equal(1, appearance.Reads);

        // Changed by hand: shown once the last reading is old enough.
        appearance.Current = DesktopAppearance.Dark;
        Assert.False(toggle.State(key).IsActive);
        clock.Advance(TimeSpan.FromSeconds(2));
        Assert.True(toggle.State(key).IsActive);
        Assert.Equal(2, appearance.Reads);
    }

    [Fact]
    public void Auto_IsLitWhileItShowsDark()
    {
        var (deck, appearance, _, _) = Make(DesktopAppearance.Auto);
        appearance.DarkUnderAuto = true;

        Assert.True(Action(deck, SystemDeckActions.ToggleId).State(Key(SystemDeckActions.ToggleId)).IsActive);
    }

    [Fact]
    public void ADesktopWithoutAuto_IsDarkOnlyInDarkMode()
    {
        IDesktopAppearance light = new PlainAppearance(DesktopAppearance.Light);
        IDesktopAppearance dark = new PlainAppearance(DesktopAppearance.Dark);
        IDesktopAppearance unread = new PlainAppearance(null);

        Assert.False(light.IsDark);
        Assert.True(dark.IsDark);
        Assert.Null(unread.IsDark);
    }

    [Theory]
    [InlineData("Light", DesktopAppearance.Light)]
    [InlineData("Dark", DesktopAppearance.Dark)]
    [InlineData(null, DesktopAppearance.Dark)]
    [InlineData("Sepia", DesktopAppearance.Dark)]
    public async Task TheSetKey_SetsWhatItSays_AndIsLitWhileTheSystemIsThat(string? stored, DesktopAppearance expected)
    {
        var (deck, appearance, _, clock) = Make(expected == DesktopAppearance.Dark ? DesktopAppearance.Light : DesktopAppearance.Dark);
        var set = Action(deck, SystemDeckActions.SetId);
        var key = Key(SystemDeckActions.SetId, stored);
        Assert.False(set.State(key).IsActive);

        await set.Run(key, CancellationToken.None);

        Assert.Equal(expected, appearance.Current);
        Assert.True(set.State(key).IsActive);
        Assert.Equal(expected == DesktopAppearance.Light ? "Light" : "Dark", set.Describe(key));

        // Pressed again, it stays as it is.
        clock.Advance(TimeSpan.FromSeconds(5));
        await set.Run(key, CancellationToken.None);
        Assert.Equal(expected, appearance.Current);
    }

    [Fact]
    public void TheSetKey_OffersLightAndDark_DarkFirstPicked()
    {
        var (deck, _, _, _) = Make();
        var parameter = Assert.Single(Action(deck, SystemDeckActions.SetId).Parameters);

        Assert.Equal(DeckParameterKind.Choice, parameter.Kind);
        Assert.Equal("Dark", parameter.Default);
        Assert.Equal(["Light", "Dark"], parameter.Choices().Select(c => c.Value));
    }

    [Fact]
    public async Task ASystemThatWontChange_SaysWhy()
    {
        var (deck, appearance, _, _) = Make(DesktopAppearance.Light);
        appearance.Refusal = "Allow Notcho to control System Events.";

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => Action(deck, SystemDeckActions.ToggleId).Run(Key(SystemDeckActions.ToggleId), CancellationToken.None));

        Assert.Equal("Allow Notcho to control System Events.", error.Message);
    }

    [Fact]
    public async Task Lock_LocksOncePerPress()
    {
        var (deck, _, screenLock, _) = Make();
        var action = Action(deck, SystemDeckActions.LockId);

        await action.Run(Key(SystemDeckActions.LockId), CancellationToken.None);

        Assert.Equal(1, screenLock.Locks);
        Assert.False(action.Look.Stateful);
        Assert.Equal("Lock", action.Describe(Key(SystemDeckActions.LockId)));
    }

    [Fact]
    public async Task ALockThatDidntHappen_IsShownAsAnError()
    {
        var (deck, _, screenLock, _) = Make();
        screenLock.Works = false;

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => Action(deck, SystemDeckActions.LockId).Run(Key(SystemDeckActions.LockId), CancellationToken.None));

        Assert.Equal("The computer didn't lock.", error.Message);
    }

    // ---------------------------------------------------------------------------------------------
    // Fakes
    // ---------------------------------------------------------------------------------------------

    static (SystemDeckActions Deck, FakeAppearance Appearance, FakeLock Lock, FakeTimeProvider Clock) Make(DesktopAppearance start = DesktopAppearance.Light)
    {
        var appearance = new FakeAppearance { Current = start };
        var screenLock = new FakeLock();
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 14, 9, 0, 0, TimeSpan.Zero));
        return (new SystemDeckActions([appearance], [screenLock], clock, Localized()), appearance, screenLock, clock);
    }

    static SystemDeckActionsLocalized Localized() => new(Strings.For<SystemDeckActions>());

    static DeckAction Action(SystemDeckActions deck, string id) => deck.Actions.Single(a => a.Id == id);

    static DeckKey Key(string actionId, string? appearance = null) => new()
    {
        Id = "k1",
        ActionId = actionId,
        Parameters = appearance == null ? new Dictionary<string, string>() : new Dictionary<string, string> { [SystemDeckActions.AppearanceParameter] = appearance }
    };

    /// <summary>A desktop's appearance in memory, counting how often it's read, with macOS's Auto showing either.</summary>
    sealed class FakeAppearance : IDesktopAppearance
    {
        public DesktopAppearance Current { get; set; }

        public bool DarkUnderAuto { get; set; }

        public bool CanSet { get; set; } = true;

        public string? Refusal { get; set; }

        public int Reads { get; private set; }

        public bool CanSetAppearance => this.CanSet;

        public DesktopAppearance? Appearance => this.Current;

        public bool? IsDark
        {
            get
            {
                this.Reads++;
                return this.Current == DesktopAppearance.Auto ? this.DarkUnderAuto : this.Current == DesktopAppearance.Dark;
            }
        }

        public void SetAppearance(DesktopAppearance appearance)
        {
            if (this.Refusal is { } refusal)
                throw new InvalidOperationException(refusal);
            this.Current = appearance;
        }
    }

    /// <summary>A desktop without Auto, which leaves <see cref="IDesktopAppearance.IsDark"/> to the interface.</summary>
    sealed class PlainAppearance(DesktopAppearance? appearance) : IDesktopAppearance
    {
        public bool CanSetAppearance => true;

        public DesktopAppearance? Appearance => appearance;

        public void SetAppearance(DesktopAppearance value)
        {
        }
    }

    /// <summary>A lock that counts its presses, and can be made to refuse.</summary>
    sealed class FakeLock : IScreenLock
    {
        public bool Supported { get; set; } = true;

        public bool Works { get; set; } = true;

        public int Locks { get; private set; }

        public bool IsSupported => this.Supported;

        public bool Lock()
        {
            this.Locks++;
            return this.Works;
        }
    }
}
