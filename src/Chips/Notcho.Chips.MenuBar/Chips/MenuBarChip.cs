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
        chip.Item<AppMenuItem>();
        chip.Item<MenuBarExtrasItem>();
    }
}

/// <summary>
/// The front app's menus on the top plate, which covers the real ones. Large is all of their titles, each over its own; medium
/// is the app's icon and name and small its icon, which open them all from one menu. The head catches the clicks.
/// </summary>
sealed class AppMenuItem : NotchItem
{
    const double IconSize = 18;

    readonly ISystemMenus? menus;
    readonly MenuBarChipLocalized l;
    readonly HashSet<string> showingOn = [];

    public AppMenuItem(IEnumerable<ISystemMenus> menus, INotches notches, MenuBarChipLocalized l)
    {
        this.menus = menus.FirstOrDefault();
        this.l = l;
        this.menus?.Changed += (_, _) => this.RaiseChanged();
        // A popout and an app's menu open at once would lie over each other.
        this.menus?.Opening += (_, _) => notches.FoldAway();
    }

    public override string Id => "AppMenu";
    public override string Name => this.l.AppMenu;
    public override string Symbol => "filemenu.and.selection";
    public override Color Color => Ui.Teal;
    public override bool IsAvailable => this.menus != null;
    public override int? TopPlateOrder => 27;
    public override WidgetSize? StandsInAt => WidgetSize.Large;
    public override bool IsPinnedWhenLarge => true;

    public override string Key => this.menus?.App is { } app
        ? $"{app.Name}|{app.DisplayId}|{String.Join(',', app.Menus.Select(m => $"{m.Title}@{m.X:0.#}+{m.Width:0.#}"))}"
        : "";

    public override WidgetPin? PinOn(string? displayId)
        => this.menus?.App is { Menus.Count: > 0 } app && app.IsOn(displayId) ? new WidgetPin(app.Menus[0].X, app.Menus[^1].X + app.Menus[^1].Width - app.Menus[0].X) : null;

    public override PeekPart? Widget(PeekKit kit, WidgetSize size)
    {
        if (this.menus?.App is not { } app)
            return base.Widget(kit, size);
        if (size == WidgetSize.Large)
            return Titles(app);
        var icon = app.Icon is { } png
            ? new PeekPart(new Image { Source = TabParts.FromBytes(png), WidthRequest = IconSize, HeightRequest = IconSize, Aspect = Aspect.AspectFit, VerticalOptions = LayoutOptions.Center }, IconSize)
            : PeekKit.GlyphPart(this.Symbol, this.Color);
        if (size == WidgetSize.Small)
            return icon;
        var width = Math.Min(PeekKit.TextWidth(app.Name), 140);
        var name = PeekKit.Text(app.Name, PeekKit.RightTextSize, Ui.Text, width);
        name.LineBreakMode = LineBreakMode.TailTruncation;
        name.VerticalOptions = LayoutOptions.Center;
        return PeekKit.Beside(icon, new PeekPart(name, width));
    }

    /// <summary>Each title in the middle of where the real one is.</summary>
    static PeekPart? Titles(SystemMenuApp app)
    {
        const double Height = 22;
        if (app.Menus.Count == 0)
            return null;
        var from = app.Menus[0].X;
        var width = app.Menus[^1].X + app.Menus[^1].Width - from;
        var row = new AbsoluteLayout { WidthRequest = width, HeightRequest = Height };
        foreach (var menu in app.Menus)
        {
            View title;
            if (menu.IsSystem)
                title = new Image { Source = Ui.SymbolSource("apple.logo", 14, Ui.Text), Aspect = Aspect.AspectFit, HeightRequest = 16, WidthRequest = 16, HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center };
            else
            {
                var label = Ui.Label(menu.Title, 13, bold: menu.IsApp, width: menu.Width).Centered();
                label.LineBreakMode = LineBreakMode.NoWrap;
                label.VerticalOptions = LayoutOptions.Center;
                title = label;
            }
            var cell = new Grid { InputTransparent = true, Children = { title } };
            AbsoluteLayout.SetLayoutBounds(cell, new Rect(menu.X - from, 0, menu.Width, Height));
            row.Children.Add(cell);
        }
        return new PeekPart(row, width);
    }

    /// <summary>The head has the click.</summary>
    public override bool WidgetPressed() => true;

    public override void WidgetPlaced(string? displayId, WidgetPlace? place)
    {
        if (place == null)
            this.showingOn.Remove(displayId ?? "");
        else
            this.showingOn.Add(displayId ?? "");
        this.menus?.Catch(displayId, place?.Frame, place?.Size == WidgetSize.Large, place?.PointerChanged);
        this.menus?.Watch(this.showingOn.Count > 0);
    }
}

/// <summary>The menu bar's status items on the top plate, which covers them: a symbol whose popout is the tab that lists and opens them.</summary>
sealed class MenuBarExtrasItem(MenuBarService menuBar, MenuBarChipLocalized l) : NotchItem
{
    public override string Id => "MenuBarExtras";
    public override string Name => l.StatusItems;
    public override string Symbol => "menubar.rectangle";
    public override Color Color => Ui.Teal;
    public override string Tab => MenuBarService.TabId;
    public override bool IsAvailable => menuBar.IsSupported;
    public override int? TopPlateOrder => 28;
    public override WidgetSize? StandsInAt => WidgetSize.Small;

    public override PeekPart? Widget(PeekKit kit, WidgetSize size) => size == WidgetSize.Small ? PeekKit.GlyphPart("chevron.down.circle", Ui.Text) : null;

    public override void WidgetPlaced(string? displayId, WidgetPlace? place) => menuBar.SetOnPlate(displayId, place != null);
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
            Id = "menubar.toggle", Name = this.l.ShowHiddenKey, Group = this.l.MenuBar, Look = Look("eye", "eye", Blue, stateful: true),
            Run = (_, _) => Done(this.menuBar.Toggle),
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
