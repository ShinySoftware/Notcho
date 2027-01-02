using Notcho.Pages;
using Notcho.Platform;
using Notcho.Services;
using Notcho.Services.Deck;
using Notcho.Views;
using static Notcho.Services.Deck.DeckKit;

namespace Notcho.Chips;

/// <summary>Menu Bar: the dividers that hide status items, its tab of every status item, its page, its key and its deck keys. macOS only.</summary>
public sealed class MenuBarChip : NotchoChip
{
    public override string Id => "menubar";

    public override void Configure(ChipBuilder chip)
    {
        chip.Services.AddMenuBarChipServices();
        chip.Services.AddStronglyTypedLocalizations();
        chip.Settings<MenuBarSettings>();
        chip.Tab<MenuBarTab>(t =>
        {
            t.Id = MenuBarService.TabId;
            t.Symbol = "menubar.rectangle";
            t.Name = sp => sp.GetRequiredService<MenuBarChipLocalized>().MenuBar;
            t.Keywords = sp => sp.GetRequiredService<MenuBarChipLocalized>().MenuBarKeywords;
            t.About = sp => sp.GetRequiredService<MenuBarChipLocalized>().MenuBarAbout;
            t.Group = TabGroup.System;
            t.GroupOrder = 5;
            t.IsAvailable = sp => sp.GetRequiredService<MenuBarService>().IsSupported;
            // What's hidden is seen again each time the tab opens, with its pictures as they are now.
            t.OnOpen = sp => _ = sp.GetRequiredService<MenuBarService>().RefreshAsync(CancellationToken.None);
            t.RebuildOn<MenuBarService>((s, h) => s.Changed += h, (s, h) => s.Changed -= h);
            t.RefreshWhileShown<MenuBarService>();
        });
        chip.SettingsPage<MenuBarPage>();
        chip.Lifecycle<MenuBarService>();
        chip.Lifecycle<MenuBarLookService>();
        chip.DeckActions<MenuBarDeckActions>();
        chip.PressMigration<MenuBarPressMigration>();
    }
}

/// <summary>Menu Bar's keys. Ids are saved in deck layouts: never renamed.</summary>
sealed class MenuBarDeckActions : IDeckActionSource
{
    readonly MenuBarService menuBar;
    readonly MenuBarChipLocalized l;
    readonly IReadOnlyList<DeckAction> actions;

    public MenuBarDeckActions(MenuBarService menuBar, MenuBarChipLocalized l)
    {
        this.menuBar = menuBar;
        this.l = l;
        this.actions = menuBar.IsSupported ? this.Build().ToList() : [];
        menuBar.Changed += (_, _) => this.Changed?.Invoke(this, EventArgs.Empty);
    }

    public int Order => 85;

    public event EventHandler? Changed;

    public IEnumerable<DeckAction> Actions => this.actions;

    public IEnumerable<DeckDialAction> Dials => [];

    IEnumerable<DeckAction> Build()
    {
        yield return new DeckAction
        {
            Id = MenuBarService.ToggleId, Name = this.l.ShowHiddenKey, Group = this.l.MenuBar, Look = Look("eye", "eye", Blue, stateful: true),
            Run = (_, _) => Done(this.menuBar.Toggle),
            // A key takes it on its way up, with nothing pressed between (so right ⌘ held for ⌘C shows nothing), and only
            // while the items are hidden, as the menu bar's key always did.
            PressStyle = _ => DeckPressStyle.TapOnUp,
            Pressable = _ => this.menuBar.IsEnabledInSettings,
            State = _ => new DeckActionState(this.menuBar.Reveal != MenuBarReveal.None, null),
            Describe = _ => this.l.MenuBar
        };
        yield return new DeckAction
        {
            Id = "menubar.all", Name = this.l.ShowAllKey, Group = this.l.MenuBar, Look = Look("expand", "collapse", Orange, stateful: true),
            Run = (_, _) => Done(this.menuBar.ToggleAll),
            State = _ => new DeckActionState(this.menuBar.Reveal == MenuBarReveal.All, null),
            Describe = _ => this.l.MenuBar
        };
    }
}

/// <summary>The menu bar's key (<see cref="MenuBarSettings.MenuBarKey"/>, off unless one was picked) as a binding of <c>menubar.toggle</c>.</summary>
sealed class MenuBarPressMigration(MenuBarSettings settings) : IPressMigration
{
    public string ChipId => "menubar";

    public IReadOnlyList<string> Settings => [nameof(MenuBarSettings.MenuBarKey)];

    public IEnumerable<MovedBinding> Move(PressKeysHere here)
    {
        var key = KeyBinding.Find(settings.MenuBarKey);
        settings.MenuBarKey = "";
        return key != null && here.Keys.Contains(key.Name) ? [MovedBinding.ForKey(key.Name, MenuBarService.ToggleId)] : [];
    }
}
