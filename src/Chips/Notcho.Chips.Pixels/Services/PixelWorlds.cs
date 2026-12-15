using Notcho.Pixels;
using Shiny;

namespace Notcho.Services;

/// <summary>
/// The scenes running, one for each place Pixel Pals is shown (its tab, the desktop), kept here rather than in a view so
/// that a cat asleep on the rug is still asleep when the notch opens again. A new theme starts a new scene.
/// </summary>
[Singleton]
public sealed class PixelWorlds(PixelsSettings settings)
{
    readonly Dictionary<string, PixelScene> scenes = new();

    /// <summary>The scene for a place, in the theme chosen now.</summary>
    internal PixelScene For(string place)
    {
        var theme = PixelsSettings.Showing(settings.PixelsTheme, DateTime.Now);
        if (this.scenes.TryGetValue(place, out var scene) && scene.Theme == theme)
            return scene;
        var made = Create(theme, place.GetHashCode());
        this.scenes[place] = made;
        return made;
    }

    /// <summary>Each scene running, how many frames it's been moved on and drawn: for DevFlow.</summary>
    public string Describe() => String.Join(" ", this.scenes.Select(kv => $"{kv.Key}:{kv.Value.Theme} updates={kv.Value.Updates} renders={kv.Value.Renders}"));

    internal static PixelScene Create(PixelTheme theme, int seed) => theme switch
    {
        PixelTheme.Town => new TownScene(seed),
        PixelTheme.Camp => new CampScene(seed),
        PixelTheme.Notcho => new NotchoScene(seed, festive: false),
        PixelTheme.Christmas => new NotchoScene(seed, festive: true),
        _ => new RoomScene(seed)
    };
}
