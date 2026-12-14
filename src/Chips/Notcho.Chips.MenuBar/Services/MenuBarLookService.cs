using Shiny;
using Notcho.Chips;
using Notcho.Platform;

namespace Notcho.Services;

/// <summary>A look Settings offers in one click. Ids are the swatch-style automation ids: never renamed.</summary>
/// <param name="ForLightText">Reads well under the menu bar's light text (dark colours); false for dark text.</param>
public sealed record MenuBarPreset(string Id, string From, string To, MenuBarFill Fill, double Opacity, MenuBarShape Shape, string Border, bool Shadow, bool ForLightText);

/// <summary>
/// The colour behind the menu bar, from Settings: drawn by the head's <see cref="IMenuBarLook"/> as soon as anything about it
/// changes, and taken away when Notcho quits. Also says whether the look will read well under the text macOS draws.
/// </summary>
[Singleton]
public sealed class MenuBarLookService : IChipLifecycle
{
    const string Subtle = "#40FFFFFF";

    /// <summary>Settings' presets: dark ones for light text first, then light ones for dark text.</summary>
    public static readonly IReadOnlyList<MenuBarPreset> Presets =
    [
        // No backdrop at all: the wallpaper through the menu bar.
        new("Clear", "#000000", "#000000", MenuBarFill.Clear, 1, MenuBarShape.Full, "", false, true),
        // Dark glass hugging the menus and the status items.
        new("Glass", "#000000", "#000000", MenuBarFill.Glass, 0.55, MenuBarShape.Fit, Subtle, false, true),
        new("Black", "#000000", "#000000", MenuBarFill.Colour, 1, MenuBarShape.Full, "", false, true),
        new("Midnight", "#0B1D3A", "#1E3A6B", MenuBarFill.Gradient, 0.92, MenuBarShape.Rounded, Subtle, true, true),
        new("Aurora", "#0E8A80", "#6A2BB0", MenuBarFill.Gradient, 0.9, MenuBarShape.Split, Subtle, true, true),
        new("Sunset", "#D9590B", "#B0245A", MenuBarFill.Gradient, 0.9, MenuBarShape.Fit, "", true, true),
        new("Nacho", "#D99A0B", "#C62A1F", MenuBarFill.Gradient, 0.9, MenuBarShape.Rounded, Subtle, true, true),
        new("Graphite", "#2C2C2E", "#2C2C2E", MenuBarFill.Colour, 0.85, MenuBarShape.Full, "", false, true),
        new("Frost", "#FFFFFF", "#FFFFFF", MenuBarFill.Glass, 0.25, MenuBarShape.Fit, "#33000000", false, false),
        new("Paper", "#F2F2F7", "#F2F2F7", MenuBarFill.Colour, 0.92, MenuBarShape.Rounded, "#26000000", true, false),
        new("Peach", "#FFD8A8", "#FFF1E0", MenuBarFill.Gradient, 0.92, MenuBarShape.Split, "", true, false)
    ];

    /// <summary>The colours Settings offers: the notch's deep ones, then light ones for when the menu bar's text is dark.</summary>
    public static readonly IReadOnlyList<(string Name, Color Color)> Swatches =
    [
        .. NotchFill.Swatches.Select(s => (s.Name, s.Color)),
        ("White", Colors.White),
        ("Silver", Color.FromArgb("#D1D1D6")),
        ("Peach", Color.FromArgb("#FFD8A8")),
        ("Mint", Color.FromArgb("#C7F0D8")),
        ("Sky", Color.FromArgb("#CDE7FF")),
        ("Lavender", Color.FromArgb("#E5D9FF"))
    ];

    readonly IMenuBarLook? look;
    readonly MenuBarSettings settings;
    bool started;

    public MenuBarLookService(IEnumerable<IMenuBarLook> looks, MenuBarSettings settings)
    {
        this.look = looks.FirstOrDefault();
        this.settings = settings;
    }

    /// <summary>The head can colour the menu bar (macOS).</summary>
    public bool IsSupported => this.look != null;

    /// <summary>The menu bar's text is light now (null until known): macOS picks it from the wallpaper.</summary>
    public bool? TextIsLight => this.look?.TextIsLight;

    /// <summary>The menu bar's text colour changed.</summary>
    public event EventHandler? TextChanged;

    public Task StartAsync(CancellationToken ct)
    {
        if (this.started || this.look == null)
            return Task.CompletedTask;
        this.started = true;
        this.look.TextChanged += (_, _) => this.TextChanged?.Invoke(this, EventArgs.Empty);
        this.settings.Changed += (_, name) =>
        {
            if (name.StartsWith("MenuBarLook", StringComparison.Ordinal))
                this.Apply();
        };
        this.Apply();
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken ct)
    {
        this.look?.Show(null);
        return Task.CompletedTask;
    }

    void Apply() => this.look?.Show(this.settings.MenuBarLookOn ? this.Current : null);

    /// <summary>The look as Settings has it now.</summary>
    public MenuBarLook Current
    {
        get
        {
            var s = this.settings;
            var fill = this.Fill;
            var from = Parse(s.MenuBarLookFrom, Colors.Black);
            var to = fill == MenuBarFill.Gradient ? Parse(s.MenuBarLookTo, from) : from;
            var shape = Enum.TryParse<MenuBarShape>(s.MenuBarLookShape, out var parsed) ? parsed : MenuBarShape.Fit;
            Color? border = NotchFill.TryColor(s.MenuBarLookBorder, out var b) && s.MenuBarLookBorder.Length > 0 ? b : null;
            return new MenuBarLook(from, to, Math.Clamp(s.MenuBarLookOpacity, 0.2, 1), shape, border, s.MenuBarLookShadow, fill == MenuBarFill.Glass, fill == MenuBarFill.Clear);
        }
    }

    /// <summary>What the look is drawn with, as Settings has it.</summary>
    public MenuBarFill Fill => Enum.TryParse<MenuBarFill>(this.settings.MenuBarLookFill, out var fill) ? fill : MenuBarFill.Glass;

    static Color Parse(string hex, Color fallback) => NotchFill.TryColor(hex, out var color) ? color : fallback;

    /// <summary>Sets every part of the look from a preset, and turns it on.</summary>
    public void Use(MenuBarPreset preset)
    {
        var s = this.settings;
        s.MenuBarLookFrom = preset.From;
        s.MenuBarLookTo = preset.To;
        s.MenuBarLookFill = preset.Fill.ToString();
        s.MenuBarLookOpacity = preset.Opacity;
        s.MenuBarLookShape = preset.Shape.ToString();
        s.MenuBarLookBorder = preset.Border;
        s.MenuBarLookShadow = preset.Shadow;
        s.MenuBarLookOn = true;
    }

    /// <summary>The preset the look matches now, if it matches one.</summary>
    public MenuBarPreset? Matching
    {
        get
        {
            var s = this.settings;
            // Clear has nothing else to match: its colours, shape and the rest are left as they were.
            if (this.Fill == MenuBarFill.Clear)
                return Presets.FirstOrDefault(p => p.Fill == MenuBarFill.Clear);
            return Presets.FirstOrDefault(p =>
                Same(p.From, s.MenuBarLookFrom) && p.Fill == this.Fill && (p.Fill != MenuBarFill.Gradient || Same(p.To, s.MenuBarLookTo))
                && Math.Abs(p.Opacity - s.MenuBarLookOpacity) < 0.01 && p.Shape.ToString() == s.MenuBarLookShape
                && String.Equals(p.Border, s.MenuBarLookBorder, StringComparison.OrdinalIgnoreCase) && p.Shadow == s.MenuBarLookShadow);
        }
    }

    static bool Same(string a, string b) => String.Equals(a.TrimStart('#'), b.TrimStart('#'), StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The look fights the menu bar's text: light colours under light text, or dark ones under dark text, solid enough to
    /// matter. Null when the text colour isn't known yet.
    /// </summary>
    public bool? IsHardToRead
    {
        get
        {
            if (this.TextIsLight is not { } light)
                return null;
            var look = this.Current;
            // Clear is the wallpaper, which macOS picks the text's colour for.
            if (look.Clear)
                return false;
            // Glass blurs what's behind it, and a light tint under half shows mostly that.
            if (look.Opacity < 0.5)
                return false;
            var lightest = Math.Max(Luminance(look.From), Luminance(look.To));
            var darkest = Math.Min(Luminance(look.From), Luminance(look.To));
            return light ? lightest > 0.5 : darkest < 0.35;
        }
    }

    /// <summary>A colour's relative luminance (WCAG), 0 for black to 1 for white.</summary>
    public static double Luminance(Color c)
    {
        static double Channel(float v) => v <= 0.03928 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
        return 0.2126 * Channel(c.Red) + 0.7152 * Channel(c.Green) + 0.0722 * Channel(c.Blue);
    }
}
