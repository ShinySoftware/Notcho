using Notcho.Pixels;
using Notcho.Services;

namespace Notcho.Views;

/// <summary>
/// The scene across the tab, with the themes under it and, where the computer can, where it sits on the desktop. The
/// scene is the tab's own (not the desktop's), carried on from where it was when the notch last folded.
/// </summary>
sealed class PixelsTab : VerticalStackLayout, IDisposable
{
    const int PixelScale = 3;

    readonly PixelSceneView scene;

    public PixelsTab(PixelWorlds worlds, PixelsSettings settings, PixelsWindows windows, PixelsTabLocalized l)
    {
        this.Spacing = 10;
        this.scene = new PixelSceneView(worlds.For("tab"), PixelScale, (int)Ui.ContentWidth);
        this.scene.AutomationId = "PixelsScene";
        this.Children.Add(this.scene);

        View Theme(string name, PixelTheme theme, string symbol)
            => Ui.Chip(name, () => settings.PixelsTheme = theme, selected: PixelsSettings.Showing(settings.PixelsTheme, DateTime.Now) == theme, tint: Ui.Green, symbol: symbol);
        var themes = new HorizontalStackLayout
        {
            Spacing = 8,
            Children =
            {
                Theme(l.Notcho, PixelTheme.Notcho, "music.note"),
                Theme(l.Room, PixelTheme.Room, "house.fill"),
                Theme(l.Town, PixelTheme.Town, "map.fill"),
                Theme(l.Camp, PixelTheme.Camp, "moon.stars.fill"),
                Theme(l.Starship, PixelTheme.Starship, "display"),
                Theme(l.Hangar, PixelTheme.Hangar, "globe")
            }
        };
        if (PixelsSettings.IsOffered(PixelTheme.Christmas, DateTime.Now))
            themes.Children.Add(Theme(l.Christmas, PixelTheme.Christmas, "star.fill"));
        this.Children.Add(themes);

        this.Children.Add(TabSettings.Card(
        [
            TabSettings.Switch(l.Chatter, "text.bubble", Ui.Teal, settings.PixelsChatter, on => settings.PixelsChatter = on),
            TabSettings.Switch(l.Mentions, "bell.fill", Ui.Orange, settings.PixelsMentions, on => settings.PixelsMentions = on)
        ]));

        if (!windows.IsSupported)
            return;
        View Place(string name, PixelPlacement placement)
            => Ui.Chip(name, () => settings.PixelsPlacement = placement, selected: settings.PixelsPlacement == placement, tint: Ui.Blue);
        var caption = Ui.Caption(l.OnTheDesktop);
        caption.VerticalOptions = LayoutOptions.Center;
        this.Children.Add(new HorizontalStackLayout
        {
            Spacing = 8,
            Children =
            {
                caption,
                Place(l.Off, PixelPlacement.Off),
                Place(l.Widget, PixelPlacement.Widget),
                Place(l.Strip, PixelPlacement.Strip),
                Place(l.Panel, PixelPlacement.Panel)
            }
        });
    }

    public void Dispose() => this.scene.Dispose();
}
