using System.Globalization;
using System.Text.RegularExpressions;
using Shiny;
using Notcho.Platform;

namespace Notcho.Linux;

/// <summary>
/// Monitors' brightness and contrast over DDC/CI through <c>ddcutil</c>, when it's installed and the user
/// can open the I2C buses (the <c>i2c</c> group, or ddcutil's udev rule), and resolution through
/// <c>xrandr</c> on X11. A laptop's own panel (eDP, LVDS, DSI) has no DDC/CI; its brightness is the
/// backlight (see <see cref="LinuxBrightnessControl"/>).
/// </summary>
/// <remarks>
/// <para>
/// On Wayland there's no common way for an app to change the resolution: each compositor has its own (GNOME's
/// over D-Bus, wlroots' output management, KDE's kscreen), so the tab says to use the desktop's settings.
/// The monitors are then the DRM connectors under <c>/sys/class/drm</c>, which are the names GTK gives them.
/// </para>
/// <para>
/// xrandr's changes last the session, and a desktop that keeps its own monitor configuration may put its
/// own back at the next login, so keeping a resolution is the same call as trying it.
/// </para>
/// </remarks>
[Singleton]
sealed partial class LinuxDisplayControls : IDisplayControls
{
    static readonly TimeSpan DdcTimeout = TimeSpan.FromSeconds(8);
    static readonly TimeSpan XrandrTimeout = TimeSpan.FromSeconds(5);

    readonly IBrightnessControl backlight;
    readonly object sync = new();
    /// <summary>The I2C bus of each monitor that answered DDC/CI, and the maximum of each of its controls.</summary>
    readonly Dictionary<string, (int Bus, int BrightnessMax, int ContrastMax)> ddc = new();

    public LinuxDisplayControls(IBrightnessControl backlight) => this.backlight = backlight;

    /// <summary>A connected output: its connector, whether it's the primary, and its modes (none under Wayland).</summary>
    sealed record Output(string Connector, bool Primary, List<DisplayMode> Modes);

    /// <summary>A monitor ddcutil found: its bus, its DRM connector where ddcutil says, and its model.</summary>
    sealed record DdcDisplay(int Bus, string? Connector, string? Model);

    static bool IsWayland
        => !String.IsNullOrEmpty(Environment.GetEnvironmentVariable("WAYLAND_DISPLAY")) ||
           String.Equals(Environment.GetEnvironmentVariable("XDG_SESSION_TYPE"), "wayland", StringComparison.OrdinalIgnoreCase);

    public IReadOnlyList<MonitorInfo> GetMonitors()
    {
        lock (this.sync)
        {
            this.ddc.Clear();
            var wayland = IsWayland;
            var outputs = wayland ? DrmOutputs() : XrandrOutputs();
            var ddcutil = Command.Read(DdcTimeout, "ddcutil", "detect", "--brief");
            var found = ddcutil == null ? [] : ParseDetect(ddcutil);
            var matched = Match(outputs.Where(o => !IsPanel(o.Connector)).ToList(), found);
            var hasBacklight = this.backlight.Brightness != null;

            return outputs
                .Select(o => this.Describe(o, matched.GetValueOrDefault(o.Connector), ddcutil != null, hasBacklight, wayland))
                .OrderByDescending(m => m.IsPrimary)
                .ToList();
        }
    }

    MonitorInfo Describe(Output output, DdcDisplay? display, bool hasDdcutil, bool hasBacklight, bool wayland)
    {
        var resolutionNote = wayland
            ? "Set the resolution in your desktop's display settings on Wayland"
            : output.Modes.Count > 1 ? null : "This monitor offers one resolution";
        var modes = wayland ? [] : output.Modes;

        if (IsPanel(output.Connector))
        {
            return new MonitorInfo(output.Connector, "Built-in Display", true, output.Primary,
                hasBacklight ? BrightnessVia.System : BrightnessVia.None, false, null, null,
                hasBacklight ? null : "No backlight control found", "Built-in displays have no contrast control",
                modes, resolutionNote);
        }

        var name = display?.Model ?? output.Connector;
        if (display == null)
        {
            var reason = !hasDdcutil ? "Install ddcutil for brightness and contrast" : "This monitor doesn't answer DDC/CI";
            return new MonitorInfo(output.Connector, name, false, output.Primary, BrightnessVia.None, false, null, null,
                reason, reason, modes, resolutionNote);
        }

        var values = Command.Read(DdcTimeout, "ddcutil", "--bus", Text(display.Bus), "--brief", "getvcp", "10", "12");
        var brightness = values == null ? null : Value(values, "10");
        var contrast = values == null ? null : Value(values, "12");
        this.ddc[output.Connector] = (display.Bus, brightness?.Max ?? 0, contrast?.Max ?? 0);
        const string silent = "This monitor doesn't answer DDC/CI";
        return new MonitorInfo(output.Connector, name, false, output.Primary,
            brightness != null ? BrightnessVia.Monitor : BrightnessVia.None, contrast != null,
            brightness is { } b ? (float)b.Current / b.Max : null,
            contrast is { } c ? (float)c.Current / c.Max : null,
            brightness != null ? null : silent, contrast != null ? null : silent,
            modes, resolutionNote);
    }

    public bool SetBrightness(string id, float value) => this.SetVcp(id, "10", value, d => d.BrightnessMax);

    public bool SetContrast(string id, float value) => this.SetVcp(id, "12", value, d => d.ContrastMax);

    bool SetVcp(string id, string code, float value, Func<(int Bus, int BrightnessMax, int ContrastMax), int> maximum)
    {
        (int Bus, int BrightnessMax, int ContrastMax) target;
        lock (this.sync)
        {
            if (!this.ddc.TryGetValue(id, out target) || maximum(target) <= 0)
                return false;
        }
        var raw = (int)Math.Round(Math.Clamp(value, 0f, 1f) * maximum(target));
        return Command.Read(DdcTimeout, "ddcutil", "--bus", Text(target.Bus), "setvcp", code, Text(raw)) != null;
    }

    /// <summary>The xrandr mode of that size and rate on the output, by its own name, at that rate.</summary>
    public bool SetMode(string id, DisplayMode mode, bool keep)
    {
        if (IsWayland)
            return false;

        var query = Command.Read(XrandrTimeout, "xrandr", "--query");
        var name = query == null ? null : XrandrModeName(query, id, mode);
        return name != null && Command.Read(XrandrTimeout, "xrandr", "--output", id, "--mode", name, "--rate", mode.RefreshRate.ToString("0.00", CultureInfo.InvariantCulture)) != null;
    }

    // ---------------------------------------------------------------------------------------------
    // Outputs
    // ---------------------------------------------------------------------------------------------

    /// <summary>A laptop's own panel, by its connector type.</summary>
    static bool IsPanel(string connector)
        => connector.StartsWith("eDP", StringComparison.OrdinalIgnoreCase) ||
           connector.StartsWith("LVDS", StringComparison.OrdinalIgnoreCase) ||
           connector.StartsWith("DSI", StringComparison.OrdinalIgnoreCase);

    /// <summary>Connected outputs and their modes from <c>xrandr --query</c>.</summary>
    static List<Output> XrandrOutputs()
    {
        var query = Command.Read(XrandrTimeout, "xrandr", "--query");
        return query == null ? DrmOutputs() : ParseXrandr(query).Select(o => new Output(o.Name, o.Primary, o.Modes.Select(m => m.Mode).ToList())).ToList();
    }

    /// <summary>Connected DRM connectors: <c>/sys/class/drm/card1-HDMI-A-1</c> is HDMI-A-1.</summary>
    static List<Output> DrmOutputs()
    {
        try
        {
            return Directory.Exists("/sys/class/drm")
                ? Directory.GetDirectories("/sys/class/drm", "card*-*")
                    .Where(d => ReadText(Path.Combine(d, "status")) == "connected")
                    .Select(d => DrmConnector().Match(Path.GetFileName(d)))
                    .Where(m => m.Success)
                    .Select(m => new Output(m.Groups[1].Value, false, []))
                    .OrderBy(o => o.Connector, StringComparer.Ordinal)
                    .ToList()
                : [];
        }
        catch
        {
            return [];
        }
    }

    sealed record XrandrOutput(string Name, bool Primary, List<(string Name, DisplayMode Mode)> Modes);

    /// <summary>
    /// <c>HDMI-1 connected primary 1920x1080+0+0 …</c>, then a line per size: <c>1920x1080  60.00*+  74.97</c>,
    /// where <c>*</c> is the current rate and <c>+</c> the monitor's preferred (native) mode. Interlaced modes are left out.
    /// </summary>
    static List<XrandrOutput> ParseXrandr(string query)
    {
        var outputs = new List<XrandrOutput>();
        XrandrOutput? output = null;
        foreach (var line in query.Split('\n'))
        {
            var head = OutputLine().Match(line);
            var mode = ModeLine().Match(line);
            if (head.Success)
            {
                output = head.Groups[2].Value == "connected" ? new XrandrOutput(head.Groups[1].Value, head.Groups[3].Success, []) : null;
                if (output != null)
                    outputs.Add(output);
            }
            else if (output != null && mode.Success)
            {
                output.Modes.AddRange(ParseRates(mode));
            }
            else if (!line.StartsWith(' '))
            {
                output = null;
            }
        }
        return outputs;
    }

    static IEnumerable<(string Name, DisplayMode Mode)> ParseRates(Match line)
    {
        var name = line.Groups[1].Value;
        var width = Int32.Parse(line.Groups[2].Value, CultureInfo.InvariantCulture);
        var height = Int32.Parse(line.Groups[3].Value, CultureInfo.InvariantCulture);

        // "60.00*+", "59.94", and sometimes "60.00 +" with the mark a token of its own.
        var rates = new List<(double Rate, bool Current, bool Preferred)>();
        foreach (var token in line.Groups[4].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var rate = RateToken().Match(token);
            if (rate.Success)
                rates.Add((Double.Parse(rate.Groups[1].Value, CultureInfo.InvariantCulture), rate.Groups[2].Value.Contains('*'), rate.Groups[2].Value.Contains('+')));
            else if (rates.Count > 0)
                rates[^1] = (rates[^1].Rate, rates[^1].Current || token.Contains('*'), rates[^1].Preferred || token.Contains('+'));
        }

        var preferred = rates.Any(r => r.Preferred);
        return rates.Select(r => (name, new DisplayMode(width, height, width, height, r.Rate, r.Current, preferred, false)));
    }

    static string? XrandrModeName(string query, string output, DisplayMode mode)
        => ParseXrandr(query)
            .Where(o => o.Name == output)
            .SelectMany(o => o.Modes)
            .Where(m => m.Mode.SameAs(mode))
            .OrderBy(m => Math.Abs(m.Mode.RefreshRate - mode.RefreshRate))
            .Select(m => m.Name)
            .FirstOrDefault();

    // ---------------------------------------------------------------------------------------------
    // ddcutil
    // ---------------------------------------------------------------------------------------------

    /// <summary>
    /// <c>ddcutil detect --brief</c>: a block per display, "Display 1" then its <c>I2C bus: /dev/i2c-6</c>,
    /// <c>DRM connector: card1-DP-1</c> (ddcutil 1.2 and later) and <c>Monitor: DEL:DELL U2720Q:serial</c>.
    /// "Invalid display" blocks (a panel without DDC/CI) are left out.
    /// </summary>
    static List<DdcDisplay> ParseDetect(string output)
    {
        var displays = new List<DdcDisplay>();
        var blocks = Regex.Split(output, @"(?m)^(?=\S)");
        foreach (var block in blocks.Where(b => b.StartsWith("Display ", StringComparison.Ordinal)))
        {
            var bus = I2cBus().Match(block);
            var connector = DdcConnector().Match(block);
            var model = DdcMonitor().Match(block);
            if (bus.Success)
            {
                var name = model.Success ? model.Groups[1].Value.Trim() : null;
                displays.Add(new DdcDisplay(
                    Int32.Parse(bus.Groups[1].Value, CultureInfo.InvariantCulture),
                    connector.Success ? connector.Groups[1].Value : null,
                    String.IsNullOrWhiteSpace(name) ? null : name));
            }
        }
        return displays;
    }

    /// <summary>
    /// Which DDC display is which output. xrandr and DRM name connectors differently by driver (HDMI-1 and
    /// HDMI-A-1; amdgpu's DisplayPort-0 is DRM's DP-1), so names are compared as a type and a number, then
    /// as the only one of a type, then as the only one left.
    /// </summary>
    static Dictionary<string, DdcDisplay> Match(List<Output> outputs, List<DdcDisplay> displays)
    {
        var result = new Dictionary<string, DdcDisplay>();
        var unclaimed = new List<DdcDisplay>(displays);

        void Claim(Func<Output, DdcDisplay, bool> same)
        {
            foreach (var output in outputs.Where(o => !result.ContainsKey(o.Connector)))
            {
                var candidates = unclaimed.Where(d => d.Connector != null && same(output, d)).ToList();
                if (candidates.Count == 1)
                {
                    result[output.Connector] = candidates[0];
                    unclaimed.Remove(candidates[0]);
                }
            }
        }

        Claim((o, d) => Kind(o.Connector) == Kind(d.Connector!));
        Claim((o, d) => Kind(o.Connector).Type == Kind(d.Connector!).Type);

        var left = outputs.Where(o => !result.ContainsKey(o.Connector)).ToList();
        if (left.Count == 1 && unclaimed.Count == 1)
            result[left[0].Connector] = unclaimed[0];
        return result;
    }

    /// <summary>A connector as a type and a number: HDMI-A-1 and HDMI-1 are both (HDMI, 1).</summary>
    static (string Type, int Number) Kind(string connector)
    {
        var match = ConnectorKind().Match(connector);
        if (!match.Success)
            return (connector, 0);

        var type = match.Groups[1].Value.ToUpperInvariant() switch
        {
            "HDMI-A" or "HDMI" => "HDMI",
            "DISPLAYPORT" or "DP" => "DP",
            "DVI-D" or "DVI-I" or "DVI" => "DVI",
            var other => other
        };
        return (type, Int32.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture));
    }

    /// <summary>"VCP 10 C 50 100": the current value then the maximum. "VCP 12 ERR" when it isn't supported.</summary>
    static (int Current, int Max)? Value(string output, string code)
    {
        var match = Regex.Match(output, $@"VCP\s+{code}\s+C\s+(\d+)\s+(\d+)", RegexOptions.IgnoreCase);
        if (!match.Success)
            return null;
        var current = Int32.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
        var max = Int32.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture);
        return max > 0 ? (Math.Min(current, max), max) : null;
    }

    static string Text(int number) => number.ToString(CultureInfo.InvariantCulture);

    static string? ReadText(string path)
    {
        try
        {
            return File.ReadAllText(path).Trim();
        }
        catch
        {
            return null;
        }
    }

    [GeneratedRegex(@"^card\d+-(.+)$")]
    private static partial Regex DrmConnector();

    [GeneratedRegex(@"^(\S+) (connected|disconnected)( primary)?")]
    private static partial Regex OutputLine();

    [GeneratedRegex(@"^\s+((\d+)x(\d+)(?![\di])\S*)\s+(.*)$")]
    private static partial Regex ModeLine();

    [GeneratedRegex(@"^(\d+(?:\.\d+)?)([*+]*)$")]
    private static partial Regex RateToken();

    [GeneratedRegex(@"I2C bus:\s+/dev/i2c-(\d+)")]
    private static partial Regex I2cBus();

    [GeneratedRegex(@"DRM connector:\s+card\d+-(\S+)")]
    private static partial Regex DdcConnector();

    [GeneratedRegex(@"Monitor:\s+[^:\n]*:([^:\n]*)")]
    private static partial Regex DdcMonitor();

    [GeneratedRegex(@"^([A-Za-z]+(?:-[A-Za-z])?)-?(\d+)$")]
    private static partial Regex ConnectorKind();
}
