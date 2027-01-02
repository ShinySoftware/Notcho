using System.Runtime.CompilerServices;
using Microsoft.Maui.Controls.Shapes;

namespace Notcho.Views;

/// <summary>How a surface's words are drawn over its fill.</summary>
public enum TextLook
{
    /// <summary>As every view draws them: light on dark.</summary>
    Plain,

    /// <summary>Light, with a shadow under each line so it reads over anything behind a clear fill.</summary>
    Shadowed,

    /// <summary>Ink on cream, titles in a serif: light Paper.</summary>
    Ink
}

/// <summary>
/// Dresses what a surface holds for its fill, without any view knowing: every view draws light on dark
/// (<see cref="Ui.Text"/>, <see cref="Ui.Secondary"/>, <see cref="Ui.Raised"/> and the rest), so a look that needs otherwise
/// walks what's there, follows what's added (<see cref="Element.DescendantAdded"/>) and what's restyled in place (a label's
/// colour, a symbol's tint), and maps the dark palette to its own. Started by <see cref="Ui.Paint"/> for every surface; a
/// surface painted again with another look is dressed afresh, and back to plain undoes it.
/// </summary>
public static class SurfaceText
{
    /// <summary>The serif for light Paper's titles, by the name each system knows it by.</summary>
    static readonly string Serif = OperatingSystem.IsLinux() ? "Serif" : "Georgia";

    static readonly Color Ink = Color.FromArgb("#2B2118");

    /// <summary>The dark palette and light Paper's for it, text and surfaces alike.</summary>
    static readonly (Color Dark, Color Light)[] Palette =
    [
        (Colors.White, Ink),
        (Ui.Secondary, Ink.WithAlpha(0.62f)),
        (Ui.Tertiary, Ink.WithAlpha(0.38f)),
        (Ui.Surface, Color.FromArgb("#EDE4D5")),
        (Ui.Raised, Color.FromArgb("#E4D9C6")),
        (Ui.Separator, Color.FromArgb("#D2C4AE"))
    ];

    static readonly Shadow TextShadow = new() { Brush = Colors.Black, Offset = new Point(0, 1), Radius = 3, Opacity = 0.75f };

    sealed class Followed
    {
        public TextLook Look;
        public bool Hooked;
    }

    static readonly ConditionalWeakTable<Element, Followed> Roots = new();
    static readonly ConditionalWeakTable<Element, object> Watched = new();

    /// <summary>A title: large enough and bold, so a serif suits it.</summary>
    static bool IsTitle(Label label) => label.FontSize >= 15 && label.FontAttributes.HasFlag(FontAttributes.Bold);

    /// <summary>Dresses <paramref name="root"/> and everything in it for <paramref name="look"/>, and keeps doing so as it changes.</summary>
    public static void Follow(Element root, TextLook look)
    {
        var state = Roots.GetValue(root, _ => new Followed());
        if (state.Look == look && state.Hooked)
            return;
        var was = state.Look;
        state.Look = look;
        if (!state.Hooked)
        {
            state.Hooked = true;
            root.DescendantAdded += (_, e) => Dress(e.Element, state);
        }
        if (was != look || look != TextLook.Plain)
            Walk(root, state);
    }

    static void Walk(Element element, Followed state)
    {
        Dress(element, state);
        foreach (var child in ((IVisualTreeElement)element).GetVisualChildren().OfType<Element>())
            Walk(child, state);
    }

    static void Dress(Element element, Followed state)
    {
        if (state.Look == TextLook.Plain && !Watched.TryGetValue(element, out _))
            return;
        if (!Watched.TryGetValue(element, out _) && element is Label or Image or Border or Layout or BoxView)
        {
            Watched.Add(element, state);
            element.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName is nameof(Label.TextColor) or nameof(VisualElement.BackgroundColor) or nameof(Element.StyleId) or nameof(Shape.Stroke))
                    Restyle(element, state.Look);
            };
        }
        Restyle(element, state.Look);
    }

    /// <summary>One view's colours, shadow and font for the look; setting them again raises nothing new, as a mapped colour maps to itself.</summary>
    static void Restyle(Element element, TextLook look)
    {
        var ink = look == TextLook.Ink;
        if (element is Label label)
        {
            if (Mapped(label.TextColor, ink) is { } colour)
                label.TextColor = colour;
            var shadow = look == TextLook.Shadowed ? TextShadow : null;
            if (!ReferenceEquals(label.Shadow, shadow))
                label.Shadow = shadow!;
            if (IsTitle(label))
            {
                var family = ink ? Serif : null;
                if (label.FontFamily != family)
                    label.FontFamily = family;
            }
        }
        if (element is VisualElement visual && Mapped(visual.BackgroundColor, ink) is { } background)
            visual.BackgroundColor = background;
        if (element is Shape shape && shape.Stroke is SolidColorBrush { Color: var stroke } && Mapped(stroke, ink) is { } line)
            shape.Stroke = new SolidColorBrush(line);
        if (element is Border border && border.Stroke is SolidColorBrush { Color: var edge } && Mapped(edge, ink) is { } outline)
            border.Stroke = new SolidColorBrush(outline);
        if (element is Image image && image.StyleId is { } key && Symbol(key) is { } symbol && Mapped(symbol.Colour, ink) is { } tint)
            image.SetSymbol(symbol.Name, symbol.Size, tint, symbol.Multicolor);
    }

    /// <summary>The look's colour for one of the other palette's, or null when it's neither's (an accent, a picture's colour).</summary>
    public static Color? Mapped(Color? colour, bool ink)
    {
        if (colour == null)
            return null;
        foreach (var (dark, light) in Palette)
        {
            if (ink && Same(colour, dark))
                return light;
            if (!ink && Same(colour, light))
                return dark;
        }
        return null;
    }

    static bool Same(Color a, Color b)
        => Math.Abs(a.Red - b.Red) < 0.004 && Math.Abs(a.Green - b.Green) < 0.004 && Math.Abs(a.Blue - b.Blue) < 0.004 && Math.Abs(a.Alpha - b.Alpha) < 0.004;

    /// <summary>A symbol's name, size, tint and colouring, read back from the key <see cref="Ui.SetSymbol(Image, string, double, Color?, bool)"/> keeps.</summary>
    static (string Name, double Size, Color Colour, bool Multicolor)? Symbol(string key)
    {
        var parts = key.Split('|');
        // The size was written in the person's culture, the colour as #AARRGGBB.
        if (parts.Length != 4 || !System.Double.TryParse(parts[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.CurrentCulture, out var size))
            return null;
        if (parts[2] is not { Length: 9 } hex || hex[0] != '#')
            return null;
        return (parts[0], size, Color.FromArgb(hex), parts[3] == "True");
    }
}
