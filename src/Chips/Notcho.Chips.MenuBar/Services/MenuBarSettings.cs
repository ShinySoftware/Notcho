namespace Notcho.Services;

/// <summary>What the menu bar's look is drawn with.</summary>
public enum MenuBarFill
{
    /// <summary>One colour.</summary>
    Colour,
    /// <summary>From one colour on the left to another on the right.</summary>
    Gradient,
    /// <summary>macOS's own glass, tinted with the colour.</summary>
    Glass,
    /// <summary>No colour: the wallpaper shows through the menu bar, as if it had no backdrop.</summary>
    Clear
}

/// <summary>Menu Bar's settings.</summary>
public sealed class MenuBarSettings : ChipSettings
{
    /// <summary>Notcho's dividers are in the menu bar, hiding what's left of them.</summary>
    public bool MenuBarEnabled
    {
        get => this.Bool(nameof(this.MenuBarEnabled), false);
        set => this.Set(nameof(this.MenuBarEnabled), value);
    }

    /// <summary>The arrow right of the dividers that shows and hides the items; off, the key, the notch and the deck still do.</summary>
    public bool MenuBarShowArrow
    {
        get => this.Bool(nameof(this.MenuBarShowArrow), true);
        set => this.Set(nameof(this.MenuBarShowArrow), value);
    }

    /// <summary>Seconds before shown items hide again; 0 leaves them shown until asked.</summary>
    public double MenuBarRehideSeconds
    {
        get => this.Double(nameof(this.MenuBarRehideSeconds), 10);
        set => this.Set(nameof(this.MenuBarRehideSeconds), value);
    }

    /// <summary>The key (a <see cref="KeyBinding"/> name) whose tap shows and hides the items; empty when there's none.</summary>
    public string MenuBarKey
    {
        get => this.Text(nameof(this.MenuBarKey)) ?? "";
        set => this.Set(nameof(this.MenuBarKey), value);
    }

    /// <summary>The space between status items, in points; -1 leaves macOS's own.</summary>
    public double MenuBarSpacing
    {
        get => this.Double(nameof(this.MenuBarSpacing), -1);
        set => this.Set(nameof(this.MenuBarSpacing), value);
    }

    /// <summary>A colour is drawn behind the menu bar.</summary>
    public bool MenuBarLookOn
    {
        get => this.Bool(nameof(this.MenuBarLookOn), false);
        set => this.Set(nameof(this.MenuBarLookOn), value);
    }

    /// <summary>The colour behind the menu bar, a gradient's left end, or the glass's tint (hex).</summary>
    public string MenuBarLookFrom
    {
        get => this.Text(nameof(this.MenuBarLookFrom)) ?? "#000000";
        set => this.Set(nameof(this.MenuBarLookFrom), value);
    }

    /// <summary>A gradient's right end (hex).</summary>
    public string MenuBarLookTo
    {
        get => this.Text(nameof(this.MenuBarLookTo)) ?? "#6A2BB0";
        set => this.Set(nameof(this.MenuBarLookTo), value);
    }

    /// <summary>A <see cref="MenuBarFill"/> name: one colour, a gradient across the menu bar, macOS's glass, or clear.</summary>
    public string MenuBarLookFill
    {
        get => this.Text(nameof(this.MenuBarLookFill)) ?? nameof(MenuBarFill.Glass);
        set => this.Set(nameof(this.MenuBarLookFill), value);
    }

    /// <summary>How much of the colour shows, 0.2 to 1.</summary>
    public double MenuBarLookOpacity
    {
        get => this.Double(nameof(this.MenuBarLookOpacity), 0.55);
        set => this.Set(nameof(this.MenuBarLookOpacity), value);
    }

    /// <summary>A <see cref="Platform.MenuBarShape"/> name.</summary>
    public string MenuBarLookShape
    {
        get => this.Text(nameof(this.MenuBarLookShape)) ?? nameof(Platform.MenuBarShape.Fit);
        set => this.Set(nameof(this.MenuBarLookShape), value);
    }

    /// <summary>The border's colour (hex, with alpha), or empty for none.</summary>
    public string MenuBarLookBorder
    {
        get => this.Text(nameof(this.MenuBarLookBorder)) ?? "#40FFFFFF";
        set => this.Set(nameof(this.MenuBarLookBorder), value);
    }

    /// <summary>A shadow falls below the colour.</summary>
    public bool MenuBarLookShadow
    {
        get => this.Bool(nameof(this.MenuBarLookShadow), false);
        set => this.Set(nameof(this.MenuBarLookShadow), value);
    }
}
