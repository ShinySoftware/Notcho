using System.Text;
using System.Text.Json.Nodes;
using Notcho.Lighting;
using Notcho.Lighting.Govee;
using Notcho.Lighting.Hue;
using Notcho.Services;

namespace Notcho.Core.Tests;

/// <summary>The Lights chip: what it keeps of the lights found, the Deck's targets, and what each light is told.</summary>
public class LightsTests
{
    static readonly Light Lamp = new("hue", "1", "Lamp", LightCapabilities.OnOff | LightCapabilities.Brightness | LightCapabilities.Color | LightCapabilities.ColorTemperature | LightCapabilities.Transitions, "Hue go", "Living room");
    static readonly Light Ceiling = new("hue", "2", "Ceiling", LightCapabilities.OnOff | LightCapabilities.Brightness | LightCapabilities.Transitions, null, "Kitchen");
    static readonly Light Strip = new("govee", "AA:BB:CC", "Strip", LightCapabilities.OnOff | LightCapabilities.Brightness | LightCapabilities.Color, "H6159", "living room", "192.168.1.40");
    static readonly IReadOnlyList<Light> All = [Lamp, Ceiling, Strip];

    [Fact]
    public void AFoundLightIsKeptWholeAndABadLineIsLeftOut()
    {
        Assert.Equal(Strip, LightsSettings.Parse(LightsSettings.Format(Strip)));
        Assert.Equal(Ceiling, LightsSettings.Parse(LightsSettings.Format(Ceiling)));
        Assert.Null(LightsSettings.Parse("hue|1|only three"));

        // A name with the separator in it doesn't break the line.
        var piped = Lamp with { Name = "Lamp | desk" };
        Assert.Equal("Lamp   desk", LightsSettings.Parse(LightsSettings.Format(piped))!.Name);
    }

    [Fact]
    public void ATargetMeansEveryLightARoomIgnoringCaseOrOneLight()
    {
        Assert.Equal(3, LightsService.Resolve(All, LightsService.All).Count);
        Assert.Equal(3, LightsService.Resolve(All, null).Count);
        Assert.Equal([Lamp, Strip], LightsService.Resolve(All, LightsService.RoomPrefix + "Living room"));
        Assert.Equal([Ceiling], LightsService.Resolve(All, "hue:2"));
        Assert.Empty(LightsService.Resolve(All, "hue:9"));
    }

    [Fact]
    public void ATargetIsOnWhenAnyReachableLightIsAndUnknownUntilOneIsRead()
    {
        Assert.Null(LightsService.AnyOn([]));
        Assert.False(LightsService.AnyOn([new LightState(false, 1), new LightState(true, 1, Reachable: false)]));
        Assert.True(LightsService.AnyOn([new LightState(false, 1), new LightState(true, 0.4)]));
    }

    [Fact]
    public void ACommandLandsOnWhatTheLightWasDoing()
    {
        var off = new LightState(false, 0.3, ColorTemperatureKelvin: 2700);

        var dimmed = LightsService.Apply(off, LightCommand.Dim(0.8));
        Assert.True(dimmed.On);
        Assert.Equal(0.8, dimmed.Brightness);
        Assert.Equal(2700, dimmed.ColorTemperatureKelvin);

        var red = LightsService.Apply(dimmed, LightCommand.Rgb(RgbColor.Red));
        Assert.Equal(RgbColor.Red, red.Color);
        Assert.Null(red.ColorTemperatureKelvin);

        var white = LightsService.Apply(red, LightCommand.White(4000, 0.5));
        Assert.Null(white.Color);
        Assert.Equal(4000, white.ColorTemperatureKelvin);

        var dark = LightsService.Apply(white, LightCommand.Off());
        Assert.False(dark.On);
        Assert.Equal(0.5, dark.Brightness);
    }

    [Fact]
    public void HueIsToldOnlyWhatTheLightCanDo()
    {
        var body = HueLightProvider.BuildStateBody(Ceiling, LightCommand.Rgb(RgbColor.Red, 0.5));
        Assert.True(body["on"]!.GetValue<bool>());
        Assert.Equal(127, body["bri"]!.GetValue<int>());
        Assert.False(body.ContainsKey("xy"));

        var white = HueLightProvider.BuildStateBody(Lamp, LightCommand.White(4000));
        Assert.Equal(250, white["ct"]!.GetValue<int>());
    }

    [Fact]
    public void HuesReportedStateIsNormalised()
    {
        var state = HueLightProvider.StateOf(new HueLightStateDto { On = true, Bri = 127, ColorMode = "ct", Ct = 370, Reachable = false });
        Assert.True(state.On);
        Assert.Equal(0.5, state.Brightness, 2);
        Assert.Equal(2703, state.ColorTemperatureKelvin);
        Assert.False(state.Reachable);
    }

    [Fact]
    public void GoveesColourMessageIsItsLanJson()
    {
        var message = JsonNode.Parse(Encoding.UTF8.GetString(GoveeLightProvider.ColorMessage(new RgbColor(255, 128, 0), 0)))!;
        Assert.Equal("colorwc", message["msg"]!["cmd"]!.GetValue<string>());
        Assert.Equal(128, message["msg"]!["data"]!["color"]!["g"]!.GetValue<int>());
        Assert.Equal(1, GoveeLightProvider.ToGoveeBrightness(0));
        Assert.Equal(100, GoveeLightProvider.ToGoveeBrightness(1));
    }
}
