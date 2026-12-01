using System.Globalization;

namespace Notcho.Deck;

/// <summary>A face with every fallback applied: what's actually drawn.</summary>
/// <param name="Icon">A Motion Icons name; null when the face shows an image instead (or nothing).</param>
/// <param name="Image">On the computer, a file path; on the wire, an image id the phone fetches.</param>
public sealed record ResolvedFace(string? Icon, string? Image, string IconColor, string BackgroundColor, string? Label);

/// <summary>What an action brings to its keys' looks when the user hasn't set them.</summary>
/// <param name="Icon">The icon when nothing is chosen.</param>
/// <param name="ActiveIcon">The icon while on (a crossed speaker for mute), if it has one.</param>
/// <param name="Accent">The icon colour while on, #RRGGBB.</param>
/// <param name="Stateful">Whether the action has an on state at all. Stateless ones (Next, Open URL) are never Active.</param>
public sealed record ActionLook(string Icon, string? ActiveIcon, string Accent, bool Stateful);

/// <summary>The one rule for turning a key's faces into what's drawn, used for the notch and for the phone.</summary>
public static class KeyFaces
{
    public const string DefaultIconColor = "#FFFFFF";
    public const string DefaultBackground = DeckStyle.KeyColor;

    /// <summary>How much lighter the Pressed face's background is than the face it was pressed from, by default.</summary>
    public const double PressedLighten = 0.15;

    /// <summary>
    /// The face to draw. Fields fall back one by one: an unset Inactive field takes the action's default; an
    /// unset Active field takes the Inactive one (the icon taking the action's "on" icon, the icon colour the
    /// action's accent); an unset Pressed field takes the face it was pressed from, its background lightened.
    /// </summary>
    /// <param name="label">The key's own label.</param>
    /// <param name="active">Whether the action is on now. Ignored for stateless actions.</param>
    public static ResolvedFace Resolve(KeyFace inactive, KeyFace? active, KeyFace? pressed, string? label, ActionLook look, KeyState state, bool isActive = false)
    {
        var resting = ResolveInactive(inactive, label, look);
        var current = look.Stateful && (state == KeyState.Active || (state == KeyState.Pressed && isActive))
            ? ResolveActive(resting, inactive, active, look)
            : resting;

        if (state != KeyState.Pressed)
            return current;

        var p = pressed ?? KeyFace.Empty;
        return new ResolvedFace(
            p.Image != null ? null : p.Icon ?? current.Icon,
            p.Image ?? (p.Icon != null ? null : current.Image),
            p.IconColor ?? current.IconColor,
            p.BackgroundColor ?? Lighten(current.BackgroundColor, PressedLighten),
            p.Label ?? current.Label);
    }

    static ResolvedFace ResolveInactive(KeyFace face, string? label, ActionLook look)
        => new(
            face.Image != null ? null : face.Icon ?? look.Icon,
            face.Image,
            face.IconColor ?? DefaultIconColor,
            face.BackgroundColor ?? DefaultBackground,
            face.Label ?? label);

    static ResolvedFace ResolveActive(ResolvedFace resting, KeyFace inactive, KeyFace? active, ActionLook look)
    {
        var a = active ?? KeyFace.Empty;
        string? icon;
        string? image;
        if (a.Image != null)
        {
            (icon, image) = (null, a.Image);
        }
        else if (a.Icon != null)
        {
            (icon, image) = (a.Icon, null);
        }
        else
        {
            // An icon (or picture) the user chose for Inactive stays; only the action's own default icon
            // is swapped for its "on" one.
            icon = resting.Image != null ? null : inactive.Icon == null ? look.ActiveIcon ?? resting.Icon : resting.Icon;
            image = resting.Image;
        }

        return new ResolvedFace(
            icon,
            image,
            a.IconColor ?? look.Accent,
            a.BackgroundColor ?? resting.BackgroundColor,
            a.Label ?? resting.Label);
    }

    // ---------------------------------------------------------------------------------------------
    // Colours
    // ---------------------------------------------------------------------------------------------

    /// <summary>Whether the text is a #RRGGBB colour.</summary>
    public static bool IsColor(string? text)
        => text is { Length: 7 } && text[0] == '#' && Int32.TryParse(text.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out _);

    /// <summary>"#rgb", "rrggbb" or "#RRGGBB" as #RRGGBB, or null when it isn't a colour.</summary>
    public static string? NormalizeColor(string? text)
    {
        var t = text?.Trim().TrimStart('#') ?? "";
        if (t.Length == 3)
            t = String.Concat(t.Select(c => $"{c}{c}"));
        var hex = "#" + t.ToUpperInvariant();
        return IsColor(hex) ? hex : null;
    }

    public static (byte R, byte G, byte B) Rgb(string color)
    {
        var value = IsColor(color) ? Int32.Parse(color.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture) : 0;
        return ((byte)(value >> 16), (byte)(value >> 8), (byte)value);
    }

    public static string Hex(byte r, byte g, byte b) => $"#{r:X2}{g:X2}{b:X2}";

    /// <summary>Mixes the colour toward white by <paramref name="amount"/> (0..1).</summary>
    public static string Lighten(string color, double amount)
    {
        var (r, g, b) = Rgb(color);
        byte Mix(byte c) => (byte)Math.Round(c + (255 - c) * amount);
        return Hex(Mix(r), Mix(g), Mix(b));
    }

    /// <summary>Mixes the colour toward black by <paramref name="amount"/> (0..1).</summary>
    public static string Darken(string color, double amount)
    {
        var (r, g, b) = Rgb(color);
        byte Mix(byte c) => (byte)Math.Round(c * (1 - amount));
        return Hex(Mix(r), Mix(g), Mix(b));
    }
}
