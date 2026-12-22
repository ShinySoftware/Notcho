using Notcho.Chips;

namespace Notcho.Services;

/// <summary>What a breadcrumb says happened.</summary>
public enum CrumbKind
{
    /// <summary>A screen shown: a tab, a page of Settings, a window.</summary>
    Navigation,

    /// <summary>Something the person did: a button pressed, a switch turned, a choice picked.</summary>
    Action,

    /// <summary>Notcho or the computer changing state on its own: the notch opening, presentation mode, the displays.</summary>
    Lifecycle
}

/// <summary>One thing that happened, for the trail sent with the next error or crash.</summary>
/// <param name="Category">A short, fixed name for the kind of thing (<c>ui.click</c>, <c>ui.toggle</c>, <c>notch</c>).</param>
/// <param name="Message">What happened, in ids: never what's on screen, typed or worked on.</param>
/// <param name="Data">A few small values that say more, as ids or numbers.</param>
public readonly record struct Crumb(CrumbKind Kind, string Category, string Message, IReadOnlyDictionary<string, string>? Data = null);

/// <summary>
/// The trail of what led up to an error or a crash: the screens shown, what was pressed, turned and picked, and what changed
/// by itself, said through here so no feature knows where it goes. The feedback library listens (<see cref="Listen"/>) and
/// keeps the last of them with Glint, sent only with an error or a crash report; with nobody listening every call is next
/// to free. Screens and actions said to <see cref="Usage"/> are on the trail too, whether or not usage data is shared.
/// </summary>
/// <remarks>
/// A breadcrumb names things by id, as <see cref="Usage"/> does: a control by the name it's given (<see cref="Named{T}"/>),
/// its tour's name or its symbol, never its text, which may be a file's or a contact's name; a choice by its place in the
/// row. The shared controls (<c>Ui.Pressable</c>, <c>Ui.Chip</c>, Settings' switches, steppers, sliders and choices, a
/// tab's own settings) say themselves what was done with them, so a feature needs to do nothing for its buttons; one with a
/// control of its own says it with <see cref="Pressed"/>, <see cref="Toggled"/> or <see cref="Picked"/>.
/// </remarks>
public static class Breadcrumbs
{
    /// <summary>The longest name kept: an id is far shorter, so anything longer wasn't one.</summary>
    const int MaxName = 60;

    /// <summary>The name a control goes by in breadcrumbs: an id (<c>tray.send-to</c>), never its text.</summary>
    public static readonly BindableProperty NameProperty = BindableProperty.CreateAttached("Name", typeof(string), typeof(Breadcrumbs), null);

    /// <summary>A control's SF Symbol, kept by the shared controls that draw one, for its name when it has no other.</summary>
    internal static readonly BindableProperty SymbolProperty = BindableProperty.CreateAttached("Symbol", typeof(string), typeof(Breadcrumbs), null);

    static volatile Action<Crumb>? sink;

    public static string? GetName(BindableObject view) => (string?)view.GetValue(NameProperty);

    public static void SetName(BindableObject view, string? value) => view.SetValue(NameProperty, value);

    /// <summary>Names a control for breadcrumbs, and hands it back for building inline: <c>button.Named("tray.clear")</c>.</summary>
    public static T Named<T>(this T view, string name) where T : BindableObject
    {
        SetName(view, name);
        return view;
    }

    /// <summary>Whether anybody is listening: what's costly to work out for a breadcrumb can be skipped without.</summary>
    public static bool IsListening => sink != null;

    /// <summary>Where breadcrumbs go from now on (the feedback library's), or null for nowhere.</summary>
    public static void Listen(Action<Crumb>? to) => sink = to;

    /// <summary>Something happened. Never throws, and costs nothing with nobody listening.</summary>
    public static void Add(CrumbKind kind, string category, string message, params ReadOnlySpan<(string Key, string? Value)> data)
    {
        if (sink is not { } to)
            return;
        Dictionary<string, string>? values = null;
        foreach (var (key, value) in data)
        {
            if (value != null)
                (values ??= [])[key] = value;
        }
        Send(to, new Crumb(kind, category, message, values));
    }

    /// <summary>A control was pressed: named by its own name, its tour's or its symbol's, else by what kind it is.</summary>
    /// <param name="symbol">The control's SF Symbol, when it has one: an id that says what it's for.</param>
    public static void Pressed(BindableObject? control, string? symbol = null)
    {
        if (sink == null)
            return;
        Add(CrumbKind.Action, "ui.click", $"Pressed {NameOf(control, symbol)}");
    }

    /// <summary>
    /// Something of a feature's own was tapped (a day in the calendar, a thumbnail), by an id it names it with
    /// (<c>calendar.day</c>), never what was tapped on.
    /// </summary>
    public static void Tapped(string name, params ReadOnlySpan<(string Key, string? Value)> data)
    {
        if (sink == null)
            return;
        Add(CrumbKind.Action, "ui.click", $"Pressed {name}", data);
    }

    /// <summary>A switch was turned, named as <see cref="Pressed"/> names a control.</summary>
    public static void Toggled(BindableObject? control, bool on, string? symbol = null)
    {
        if (sink == null)
            return;
        Add(CrumbKind.Action, "ui.toggle", $"Switched {(on ? "on" : "off")} {NameOf(control, symbol)}");
    }

    /// <summary>One of a row of choices was picked: by its place in the row, as a choice's words may be the person's.</summary>
    public static void Picked(BindableObject? control, int index, string? symbol = null)
    {
        if (sink == null)
            return;
        Add(CrumbKind.Action, "ui.select", $"Picked in {NameOf(control, symbol, "a row of choices")}", ("index", index.ToString(System.Globalization.CultureInfo.InvariantCulture)));
    }

    /// <summary>A number was set (a stepper, a slider let go of).</summary>
    public static void Set(BindableObject? control, double value, string? symbol = null)
    {
        if (sink == null)
            return;
        Add(CrumbKind.Action, "ui.change", $"Set {NameOf(control, symbol)}", ("value", value.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)));
    }

    /// <summary>
    /// What a control goes by: the nearest name given for breadcrumbs or a tour, on it or around it (a chip inside a card
    /// named for its feature), then its symbol, then what kind of control it is. Never its text.
    /// </summary>
    /// <param name="kind">What to call it when it has no name: else what kind of control it is.</param>
    internal static string NameOf(BindableObject? control, string? symbol, string? kind = null)
    {
        var element = control as Element;
        for (var (e, depth) = (element, 0); e != null && depth < 4; (e, depth) = (e.Parent, depth + 1))
        {
            var name = GetName(e) ?? Tours.GetName(e);
            if (Fits(name))
                return name!;
        }
        var own = symbol ?? (control as BindableObject)?.GetValue(SymbolProperty) as string;
        if (Fits(own))
            return own!;
        if (kind != null)
            return kind;
        return control switch
        {
            null => "a control",
            Switch => "a switch",
            Stepper => "a stepper",
            Slider => "a slider",
            Border => "a button",
            _ => $"a {control.GetType().Name.ToLowerInvariant()}"
        };
    }

    static bool Fits(string? name) => !String.IsNullOrWhiteSpace(name) && name.Length <= MaxName;

    static void Send(Action<Crumb> to, Crumb crumb)
    {
        try
        {
            to(crumb);
        }
        catch (Exception)
        {
            // A breadcrumb lost, never the press that made it.
        }
    }
}
