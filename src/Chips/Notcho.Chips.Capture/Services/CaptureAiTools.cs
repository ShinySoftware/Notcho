using System.Text.Json.Nodes;
using Microsoft.Extensions.AI;
using Notcho.Chips;
using Notcho.Platform;
using Notcho.Views;

namespace Notcho.Services;

/// <summary>
/// The Assistant's screenshot tool, <c>capture_screenshot</c>: a writing tool (it saves a file), so it's given only with
/// writing allowed for Capture in Settings ▸ Assistant. It takes the screenshot through <see cref="CaptureService"/> as
/// the quick tools do (the panel folded away, an area dragged out by the person, the display clicked to take it where
/// the head holds a pick lit), so Capture's own settings apply: where it's saved, the pointer, the delay, and the Capture
/// tab opening on it. The window in front is taken without pointing at it. The tool waits for the file and answers with
/// its name and folder.
/// </summary>
/// <remarks>
/// Never while presentation mode is on, never while Capture is busy, and never asking for Screen Recording itself: a tool
/// call isn't the person, so without it the answer says where to allow it. Nothing a call carries goes into
/// <see cref="Usage"/> but the scope and the outcome. Written by hand (a schema and a function), as NativeAOT can't
/// make tools from methods.
/// </remarks>
sealed class CaptureAiTools(
    CaptureService capture,
    INotches notches,
    IDispatcher dispatcher,
    IEnumerable<IPresentationMode> presentation,
    CaptureAiToolsLocalized l) : IAiToolSource
{
    /// <summary>The source's id, the chip's: stored with the Assistant's switches, never renamed.</summary>
    public const string SourceId = "capture";

    public const string ScreenshotTool = "capture_screenshot";

    /// <summary>The scopes the model names, and what Capture calls each.</summary>
    static readonly IReadOnlyDictionary<string, CaptureScope> Scopes = new Dictionary<string, CaptureScope>(StringComparer.OrdinalIgnoreCase)
    {
        ["screen"] = CaptureScope.Screen,
        ["window"] = CaptureScope.Window,
        ["area"] = CaptureScope.Area
    };

    readonly IPresentationMode? presentation = presentation.FirstOrDefault();

    public string Id => SourceId;
    public string Name => l.Name;
    public string Description => l.Description;
    public string Symbol => "camera.viewfinder";
    public Color Tint => Ui.Blue;
    public bool HasWriteTools => true;

    /// <summary>The head takes screenshots, and nobody's presenting. Screen Recording isn't needed here: the tool says how to allow it.</summary>
    public bool IsAvailable => capture.IsAvailable && this.presentation?.IsOn != true;

    public string? Unavailable => !capture.IsAvailable ? null : this.presentation?.IsOn == true ? l.UnavailablePresenting : null;

    public string? Instructions =>
        "Take a screenshot with capture_screenshot only when the user asks for one, never to see the screen for yourself " +
        "(that's screen_look, where it's on). Pick the scope from what they said: the window they're in, the whole screen, " +
        "or an area, which they drag out themselves (ask which when it isn't clear). Once it's taken, say where it went: " +
        "the file's name and folder, and that the Capture tab shows it to copy, put in the File Tray or open. If it's called " +
        "off, or can't be taken, say so in a few words.";

    /// <summary>Its tools as Settings ▸ Assistant ▸ Tools lists them, each with a choice of its own.</summary>
    public IReadOnlyList<AiToolInfo> Describe() =>
    [
        new("capture_screenshot", l.CaptureScreenshotTool, l.CaptureScreenshotToolAbout, Writes: true)
    ];

    public IEnumerable<AITool> GetTools(bool write)
    {
        if (!write)
            yield break;
        yield return AiToolKit.Tool(ScreenshotTool,
            "Takes a screenshot as the user's own Capture button would, saved where Capture saves them. scope is window (the " +
            "window in front, taken at once), screen (the display, which the user may click to take) or area (the user drags " +
            "out the area themselves: this waits for them, and comes back cancelled if they press Esc). The Notch panel folds " +
            "away first, so it isn't in the shot. Answers with the file's name and folder. To see what's in it, use screen_look.",
            """{"type":"object","properties":{"scope":{"type":"string","enum":["window","screen","area"],"description":"What to take"},"copy":{"type":"boolean","description":"Also put the picture on the clipboard, when the user asked for it"},"tray":{"type":"boolean","description":"Also put the file in the File Tray, when the user asked for it"}},"required":["scope"]}""",
            (args, ct) => this.TakeAsync(AiToolKit.Text(args, "scope"), AiToolKit.Flag(args, "copy"), AiToolKit.Flag(args, "tray"), ct));
    }

    async Task<string> TakeAsync(string? asked, bool copy, bool tray, CancellationToken ct)
    {
        if (asked == null || !Scopes.TryGetValue(asked, out var scope))
            return No("scope", "Say window, screen or area.");
        var named = asked.ToLowerInvariant();
        var answer = await dispatcher.DispatchAsync(() => this.ShootAsync(scope, named, copy, tray, ct));
        Usage.Action("capture.screenshot", ("from", "assistant"), ("scope", named), ("result", answer.Outcome));
        return answer.Json.ToJsonString();
    }

    /// <summary>On the main thread, where Capture changes: everything checked, then the screenshot, waited for.</summary>
    async Task<(string Outcome, JsonObject Json)> ShootAsync(CaptureScope scope, string named, bool copy, bool tray, CancellationToken ct)
    {
        if (this.presentation?.IsOn == true)
            return Refused("presenting", l.UnavailablePresenting);
        if (!capture.IsAvailable || !capture.Supports(CaptureMode.Screenshot, scope))
            return Refused("unsupported", l.CantTakeHere);
        if (capture.IsBusy)
            return Refused("busy", l.Busy);
        if (capture.Permission != CapturePermission.Granted)
            return Refused("permission", l.NeedsPermissionFormat(capture.PermissionSettingsName ?? l.ScreenRecording));

        CaptureWindow? window = null;
        if (scope == CaptureScope.Window)
        {
            window = await capture.FrontWindowAsync();
            if (window == null)
                return Refused("no_window", l.NoWindow);
        }

        string? path;
        // The turn stopped while the person is still dragging: the pick is called off, as Esc would.
        using (ct.Register(() => dispatcher.Dispatch(() => _ = capture.StopAsync())))
            path = await capture.StartAsync(scope, notches.FoldAway, window, CaptureMode.Screenshot);

        if (path == null)
            return capture.Message is { } failed
                ? Refused("failed", l.FailedFormat(failed))
                : Refused("cancelled", l.Cancelled);

        var file = capture.Recent.FirstOrDefault(f => f.Path == path) ?? new CaptureFile(path, CaptureKind.Screenshot);
        // Copying says what went wrong in Capture's message, which was cleared as this capture began.
        if (copy)
            capture.Copy(file);
        var copied = copy && capture.Message == null;
        if (tray)
            capture.AddToTray(file);
        var json = new JsonObject
        {
            ["taken"] = true,
            ["scope"] = named,
            ["name"] = Path.GetFileName(path),
            ["folder"] = Path.GetDirectoryName(path),
            ["on_capture_tab"] = true,
            ["on_clipboard"] = copied,
            ["in_tray"] = tray
        };
        return ("taken", json);
    }

    static (string Outcome, JsonObject Json) Refused(string reason, string message)
        => (reason, new JsonObject { ["taken"] = false, ["reason"] = reason, ["message"] = message });

    static string No(string reason, string message) => Refused(reason, message).Json.ToJsonString();
}
