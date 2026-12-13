using System.Collections.Concurrent;
using Notcho.Platform;

namespace Notcho.Lighting.Litra;

/// <summary>The Litra models Notcho knows, each with its own brightness range and its own byte in the reports.</summary>
public enum LitraModel
{
    Glow,
    Beam,
    BeamLx
}

/// <summary>
/// Logitech's Litra lights on USB (Litra Glow, Litra Beam, and the front of the Litra Beam LX), written to directly as HID
/// output reports through <see cref="IHidDevices"/>, as Logitech G HUB does. The reports are the ones the open-source
/// litra-rs documents: twenty bytes, report 0x11, then the model's byte and the command. White only: on and off, a brightness
/// in lumens (each model has its own range) and a white from 2700 K to 6500 K in steps of 100 K. Nothing is read back from
/// the light: what was last sent to it is its state, so a light changed with its own buttons or in G HUB shows wrong until
/// the next key.
/// </summary>
public sealed class LitraLightProvider : ILightProvider
{
    public const string ProviderId = "litra";

    /// <summary>Logitech's USB vendor id.</summary>
    public const ushort VendorId = 0x046D;

    /// <summary>The vendor-defined usage page of the collection a Litra takes its commands on.</summary>
    public const ushort UsagePage = 0xFF43;

    public const int MinimumKelvin = 2700;
    public const int MaximumKelvin = 6500;

    const LightCapabilities Capabilities = LightCapabilities.OnOff | LightCapabilities.Brightness | LightCapabilities.ColorTemperature;

    readonly IHidDevices? hid;
    readonly TimeProvider time;
    readonly ConcurrentDictionary<string, LightState> sent = new();
    /// <summary>Where each light was plugged in at the last look, by id: written to without listing every device again.</summary>
    readonly ConcurrentDictionary<string, string> paths = new();

    public LitraLightProvider(IHidDevices? hid, TimeProvider? time = null)
    {
        this.hid = hid;
        this.time = time ?? TimeProvider.System;
    }

    public string Id => ProviderId;
    public string DisplayName => "Logitech Litra";

    /// <summary>A head that can write to HID devices; there's nothing to pair.</summary>
    public bool IsConfigured => this.hid is { IsSupported: true };

    /// <summary>The model a product id means, or null for one that isn't a Litra Notcho knows.</summary>
    internal static LitraModel? ModelOf(ushort productId) => productId switch
    {
        0xC900 => LitraModel.Glow,
        0xC901 or 0xB901 => LitraModel.Beam,
        0xC903 => LitraModel.BeamLx,
        _ => null
    };

    /// <summary>What a model is called, for a light with no product name of its own.</summary>
    internal static string NameOf(LitraModel model) => model switch
    {
        LitraModel.Glow => "Litra Glow",
        LitraModel.Beam => "Litra Beam",
        _ => "Litra Beam LX"
    };

    /// <summary>The model a stored light is, from the model name it was found with.</summary>
    internal static LitraModel ModelOf(Light light) => light.Model switch
    {
        "Litra Glow" => LitraModel.Glow,
        "Litra Beam LX" => LitraModel.BeamLx,
        _ => LitraModel.Beam
    };

    /// <summary>The dimmest and brightest a model goes, in lumens.</summary>
    internal static (int Minimum, int Maximum) Lumens(LitraModel model) => model == LitraModel.Glow ? (20, 250) : (30, 400);

    /// <summary>A brightness of 0..1 as the model's lumens: 0 its dimmest (still on), 1 its brightest.</summary>
    internal static int ToLumens(LitraModel model, double brightness)
    {
        var (minimum, maximum) = Lumens(model);
        return (int)Math.Round(minimum + Math.Clamp(brightness, 0, 1) * (maximum - minimum));
    }

    /// <summary>A white as the Litra takes it: within 2700 to 6500 K, to the nearest 100 K (it refuses any other).</summary>
    internal static int ToKelvin(int kelvin) => (int)Math.Round(Math.Clamp(kelvin, MinimumKelvin, MaximumKelvin) / 100.0, MidpointRounding.AwayFromZero) * 100;

    /// <summary>The report that turns the light on or off.</summary>
    internal static byte[] OnReport(LitraModel model, bool on) => Report(model, 0x1C, on ? (byte)1 : (byte)0, 0);

    /// <summary>The report that sets the light's brightness, in lumens, high byte first.</summary>
    internal static byte[] BrightnessReport(LitraModel model, int lumens)
    {
        var (minimum, maximum) = Lumens(model);
        var value = Math.Clamp(lumens, minimum, maximum);
        return Report(model, 0x4C, (byte)(value >> 8), (byte)value);
    }

    /// <summary>The report that sets the light's white, in kelvin, high byte first.</summary>
    internal static byte[] TemperatureReport(LitraModel model, int kelvin)
    {
        var value = ToKelvin(kelvin);
        return Report(model, 0x9C, (byte)(value >> 8), (byte)value);
    }

    /// <summary>
    /// Twenty bytes: report 0x11, 0xFF, the model's feature (0x04 on the Glow and Beam, 0x06 for the Beam LX's front),
    /// the command, then its two bytes of value and nought after.
    /// </summary>
    static byte[] Report(LitraModel model, byte command, byte first, byte second)
    {
        var report = new byte[20];
        report[0] = 0x11;
        report[1] = 0xFF;
        report[2] = model == LitraModel.BeamLx ? (byte)0x06 : (byte)0x04;
        report[3] = command;
        report[4] = first;
        report[5] = second;
        return report;
    }

    /// <summary>
    /// The reports a command makes, in the order they're sent: on first (a light that's off takes nothing else), then its
    /// brightness and white, and off last. A colour is left out, as Hue leaves it out for a light without one.
    /// </summary>
    internal static IReadOnlyList<byte[]> ReportsFor(LitraModel model, LightCommand command)
    {
        var reports = new List<byte[]>();
        if (command.On == true)
            reports.Add(OnReport(model, true));
        if (command.Brightness is { } brightness)
            reports.Add(BrightnessReport(model, ToLumens(model, brightness)));
        if (command.Color == null && command.ColorTemperatureKelvin is { } kelvin)
            reports.Add(TemperatureReport(model, kelvin));
        if (command.On == false)
            reports.Add(OnReport(model, false));
        return reports;
    }

    /// <summary>Every Litra plugged in now, each by its serial number (or, without one, where it's plugged in).</summary>
    public Task<IReadOnlyList<Light>> GetLightsAsync(CancellationToken ct = default) => Task.FromResult(this.List());

    IReadOnlyList<Light> List()
    {
        if (!this.IsConfigured)
            return [];

        var lights = this.hid!.Devices(VendorId, UsagePage)
            .Select(d => (Device: d, Model: ModelOf(d.ProductId)))
            .Where(d => d.Model != null)
            .GroupBy(d => d.Device.Serial ?? d.Device.Path)
            .Select(g => g.First())
            .Select(d => new Light(
                ProviderId,
                d.Device.Serial ?? d.Device.Path,
                d.Device.Name is { Length: > 0 } name ? name : NameOf(d.Model!.Value),
                Capabilities,
                NameOf(d.Model!.Value),
                Address: d.Device.Path))
            .OrderBy(l => l.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
        this.paths.Clear();
        foreach (var light in lights)
            this.paths[light.Id] = light.Address!;
        return lights;
    }

    /// <summary>
    /// Sends the command's reports. A write that fails looks for the light again (it may have been plugged in elsewhere)
    /// and tries once more; throws when it isn't plugged in or won't take them.
    /// </summary>
    public Task SetAsync(Light light, LightCommand command, CancellationToken ct = default)
    {
        if (!this.IsConfigured)
            throw new InvalidOperationException($"{light.Name} can't be reached from this computer");
        var reports = ReportsFor(ModelOf(light), command);
        var path = this.paths.GetValueOrDefault(light.Id) ?? light.Address;
        try
        {
            this.WriteAll(path, light, reports);
        }
        catch (IOException)
        {
            this.List();
            var again = this.paths.GetValueOrDefault(light.Id) ?? throw new InvalidOperationException($"{light.Name} isn't plugged in");
            this.WriteAll(again, light, reports);
        }
        var before = this.sent.GetValueOrDefault(light.Key) ?? new LightState(false, 1);
        this.sent[light.Key] = before with
        {
            On = command.On ?? (command.Brightness != null || command.ColorTemperatureKelvin != null || before.On),
            Brightness = command.Brightness is { } b ? Math.Clamp(b, 0, 1) : before.Brightness,
            ColorTemperatureKelvin = command.Color == null && command.ColorTemperatureKelvin is { } k ? ToKelvin(k) : before.ColorTemperatureKelvin
        };
        return Task.CompletedTask;
    }

    void WriteAll(string? path, Light light, IReadOnlyList<byte[]> reports)
    {
        if (path == null)
            throw new IOException($"{light.Name} isn't plugged in");
        foreach (var report in reports)
            this.hid!.Write(path, report);
    }

    /// <summary>What was last sent to the light (nothing is read back), unreachable when it wasn't plugged in at the last look.</summary>
    public Task<LightSnapshot> CaptureAsync(Light light, CancellationToken ct = default)
    {
        var state = this.StateOf(light) ?? new LightState(false, 1, Reachable: this.paths.ContainsKey(light.Id));
        return Task.FromResult(new LightSnapshot(light, state, null, this.time.GetUtcNow()));
    }

    /// <summary>Sends the captured state back: its white and brightness, then on or off.</summary>
    public Task RestoreAsync(LightSnapshot snapshot, CancellationToken ct = default)
    {
        var state = snapshot.State;
        var command = state.On
            ? new LightCommand { On = true, Brightness = state.Brightness, ColorTemperatureKelvin = state.ColorTemperatureKelvin }
            : LightCommand.Off();
        return this.SetAsync(snapshot.Light, command, ct);
    }

    /// <summary>What was last sent to the light, and whether it was plugged in at the last look; null before anything was sent.</summary>
    public LightState? StateOf(Light light)
        => this.sent.TryGetValue(light.Key, out var state) ? state with { Reachable = this.paths.ContainsKey(light.Id) } : null;
}
