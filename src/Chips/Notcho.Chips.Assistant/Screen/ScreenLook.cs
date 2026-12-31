using System.Text.Json.Nodes;
using Notcho.Platform;

namespace Notcho.Screen;

/// <summary>
/// What <c>screen_look</c> tells the model besides the picture: the picture's size, the app in front and its window,
/// the pointer, and the window's controls, every place in the picture's own pixels, so what the model reads off the
/// picture and what it's told agree. Built from nodes (no reflection, for NativeAOT); pure, so it's tested.
/// </summary>
static class ScreenLook
{
    /// <summary>The most controls listed: past this, a window's controls cost more than they help.</summary>
    public const int MostControls = 150;

    /// <summary>The longest a control's label or value is given, in characters.</summary>
    public const int LongestText = 80;

    /// <summary>
    /// The look's description as JSON. <paramref name="pictureFollows"/> says the picture comes in the next message
    /// rather than with this result, for a service that can't take one in a tool's result; without
    /// <paramref name="withPicture"/> there's no picture at all (a check saw it instead), only what it showed.
    /// </summary>
    public static string Describe(ScreenFrame frame, IReadOnlyList<ScreenElement> elements, bool pictureFollows, bool withPicture = true)
    {
        var look = new JsonObject
        {
            ["picture"] = new JsonObject
            {
                ["width"] = frame.Width,
                ["height"] = frame.Height,
                ["note"] = !withPicture
                    ? "No picture comes with this look. Places are pixels of the screen's picture, from its top-left."
                    : pictureFollows
                        ? "The picture of the screen comes in the next message. Places are its pixels, from its top-left."
                        : "Places are pixels of the picture, from its top-left."
            }
        };
        if (frame.Window is { } window)
        {
            var app = new JsonObject { ["name"] = window.App };
            if (!String.IsNullOrWhiteSpace(window.Title))
                app["window_title"] = Cut(window.Title);
            if (window.Frame.Width > 0 && ScreenMap.ToPicture(frame, window.Frame) is { } box)
                app["window"] = Box(box);
            look["app"] = app;
        }
        if (frame.Pointer is { } pointer)
        {
            var (x, y) = ScreenMap.ToPicture(frame, pointer);
            if (ScreenMap.InPicture(frame, x, y))
                look["pointer"] = new JsonObject { ["x"] = Math.Round(x), ["y"] = Math.Round(y) };
        }

        // A control the system gives no place for (Linux under Wayland) is still listed, to be used by its id; one with a
        // place off the picture isn't.
        var controls = new JsonArray();
        foreach (var (element, box) in elements
            .Select(e => (Element: e, Box: e.Frame.Width > 0 ? ScreenMap.ToPicture(frame, e.Frame) : null))
            .Where(e => e.Box != null || e.Element.Frame.Width <= 0)
            .Take(MostControls))
            controls.Add((JsonNode)Control(element, box));
        if (controls.Count > 0)
            look["controls"] = controls;
        return look.ToJsonString();
    }

    /// <summary>A control: its id, role, label and value (never a secure field's), whether it can be used, and where it is.</summary>
    static JsonObject Control(ScreenElement element, CaptureRect? place)
    {
        var control = new JsonObject { ["id"] = element.Id, ["role"] = element.Role };
        if (element.Secure)
        {
            control["secure"] = true;
        }
        else
        {
            if (element.Label is { } label)
                control["label"] = Cut(label);
            if (element.Value is { } value)
                control["value"] = Cut(value);
        }
        if (!element.Enabled)
            control["enabled"] = false;
        if (place is not { } box)
            return control;
        control["x"] = Math.Round(box.X);
        control["y"] = Math.Round(box.Y);
        control["width"] = Math.Round(box.Width);
        control["height"] = Math.Round(box.Height);
        return control;
    }

    static JsonObject Box(CaptureRect box) => new()
    {
        ["x"] = Math.Round(box.X),
        ["y"] = Math.Round(box.Y),
        ["width"] = Math.Round(box.Width),
        ["height"] = Math.Round(box.Height)
    };

    static string Cut(string text)
    {
        var line = text.ReplaceLineEndings(" ").Trim();
        return line.Length > LongestText ? line[..LongestText] + "…" : line;
    }
}
