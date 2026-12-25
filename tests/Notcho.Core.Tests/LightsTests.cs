using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging.Abstractions;
using Notcho.Chips;
using Notcho.Lighting;
using Notcho.Lighting.Elgato;
using Notcho.Lighting.Govee;
using Notcho.Lighting.Hue;
using Notcho.Lighting.Litra;
using Notcho.Platform;
using Notcho.Services;
using Shiny.Net.Discovery;

namespace Notcho.Core.Tests;

/// <summary>
/// The Lights chip: what it keeps of the lights found, the Deck's targets, and what each light is told: Hue's and Govee's
/// bodies, Elgato's HTTP API (against a fake handler) and Litra's HID reports (against fake HID devices), and the service
/// finding and driving Litras through them.
/// </summary>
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

    // ---------------------------------------------------------------------------------------------
    // Elgato
    // ---------------------------------------------------------------------------------------------

    static readonly Light KeyLight = new("elgato", "CW01", "Desk", LightCapabilities.OnOff | LightCapabilities.Brightness | LightCapabilities.ColorTemperature, "Elgato Key Light", Address: "192.168.1.50:9123");
    static readonly Light LightStrip = KeyLight with { Id = "LS01", Name = "Strip", Capabilities = KeyLight.Capabilities | LightCapabilities.Color, Model = "Elgato Light Strip" };

    [Theory]
    [InlineData(7000, 143)]
    [InlineData(6500, 154)]
    [InlineData(4000, 250)]
    [InlineData(2900, 344)]
    [InlineData(2200, 344)]
    [InlineData(10000, 143)]
    public void ElgatosWhiteIsInMiredsWithinWhatTheLightTakes(int kelvin, int mired)
        => Assert.Equal(mired, ElgatoLightProvider.ToMired(kelvin));

    [Theory]
    [InlineData(143, 7000)]
    [InlineData(250, 4000)]
    [InlineData(344, 2900)]
    [InlineData(400, 2900)]
    public void ElgatosMiredsReadAsKelvinToTheNearestFifty(int mired, int kelvin)
        => Assert.Equal(kelvin, ElgatoLightProvider.ToKelvin(mired));

    [Fact]
    public void ElgatoIsSentOnlyWhatTheCommandSetsInItsLightsJson()
    {
        var white = ElgatoLightProvider.BuildBody(KeyLight, LightCommand.White(4000, 0.78));
        Assert.Equal(1, white["numberOfLights"]!.GetValue<int>());
        var light = white["lights"]![0]!.AsObject();
        Assert.Equal(1, light["on"]!.GetValue<int>());
        Assert.Equal(78, light["brightness"]!.GetValue<int>());
        Assert.Equal(250, light["temperature"]!.GetValue<int>());

        var off = ElgatoLightProvider.BuildBody(KeyLight, LightCommand.Off())["lights"]![0]!.AsObject();
        Assert.Equal(["on"], off.Select(kv => kv.Key));
        Assert.Equal(0, off["on"]!.GetValue<int>());

        // The dimmest that still lights, never nought; a colour is left out on a white light, as Hue leaves it out.
        var red = ElgatoLightProvider.BuildBody(KeyLight, LightCommand.Rgb(RgbColor.Red, 0))["lights"]![0]!.AsObject();
        Assert.Equal(3, red["brightness"]!.GetValue<int>());
        Assert.False(red.ContainsKey("hue"));
        Assert.False(red.ContainsKey("temperature"));

        // A Light Strip takes it as a hue and a saturation.
        var strip = ElgatoLightProvider.BuildBody(LightStrip, LightCommand.Rgb(new RgbColor(0, 0, 255)))["lights"]![0]!.AsObject();
        Assert.Equal(240, strip["hue"]!.GetValue<double>());
        Assert.Equal(100, strip["saturation"]!.GetValue<double>());
    }

    [Fact]
    public void ElgatosReportedStateIsNormalised()
    {
        var state = ElgatoLightProvider.StateOf(JsonNode.Parse("""{"numberOfLights":1,"lights":[{"on":1,"brightness":25,"temperature":166}]}"""))!;
        Assert.True(state.On);
        Assert.Equal(0.25, state.Brightness);
        Assert.Equal(6000, state.ColorTemperatureKelvin);
        Assert.Null(state.Color);

        var strip = ElgatoLightProvider.StateOf(JsonNode.Parse("""{"numberOfLights":1,"lights":[{"on":0,"brightness":50,"hue":120.0,"saturation":100.0}]}"""))!;
        Assert.False(strip.On);
        Assert.Equal(RgbColor.Green, strip.Color);
        Assert.Null(ElgatoLightProvider.StateOf(JsonNode.Parse("""{"numberOfLights":0,"lights":[]}""")));
    }

    [Fact]
    public async Task ElgatoFindsATypedLightAndTalksToItsApi()
    {
        var handler = new FakeElgato();
        using var http = new HttpClient(handler);
        var elgato = new ElgatoLightProvider(http) { ManualAddresses = ["192.168.1.50", "192.168.1.99"] };

        var light = Assert.Single(await elgato.GetLightsAsync());
        Assert.Equal("elgato:CW01", light.Key);
        Assert.Equal("Desk", light.Name);
        Assert.Equal("Elgato Key Light", light.Model);
        Assert.Equal("192.168.1.50:9123", light.Address);
        Assert.False(light.Supports(LightCapabilities.Color));
        Assert.True(light.Supports(LightCapabilities.ColorTemperature));

        await elgato.SetAsync(light, LightCommand.White(2900, 0.5));
        var (method, url, body) = handler.Requests.Last();
        Assert.Equal(HttpMethod.Put, method);
        Assert.Equal("http://192.168.1.50:9123/elgato/lights", url);
        Assert.Equal("""{"numberOfLights":1,"lights":[{"on":1,"brightness":50,"temperature":344}]}""", body);

        var snapshot = await elgato.CaptureAsync(light);
        Assert.True(snapshot.State.On);
        Assert.Equal(2900, snapshot.State.ColorTemperatureKelvin);

        // A light that doesn't answer is unreachable, not a failure.
        var gone = await elgato.CaptureAsync(light with { Address = "192.168.1.99" });
        Assert.False(gone.State.Reachable);
    }

    /// <summary>One Key Light at 192.168.1.50 that keeps what it's sent; nothing answers anywhere else.</summary>
    sealed class FakeElgato : HttpMessageHandler
    {
        JsonObject state = JsonNode.Parse("""{"on":0,"brightness":20,"temperature":200}""")!.AsObject();

        public List<(HttpMethod Method, string Url, string? Body)> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content == null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            var url = request.RequestUri!.ToString();
            this.Requests.Add((request.Method, url, body));
            if (!url.StartsWith("http://192.168.1.50:9123/elgato/", StringComparison.Ordinal))
                throw new HttpRequestException("No route to host");

            if (url.EndsWith("accessory-info", StringComparison.Ordinal))
                return Json("""{"productName":"Elgato Key Light","serialNumber":"CW01","displayName":"Desk","features":["lights"]}""");
            if (request.Method == HttpMethod.Put)
            {
                foreach (var (key, value) in JsonNode.Parse(body!)!["lights"]![0]!.AsObject())
                    this.state[key] = value?.DeepClone();
            }
            return Json(new JsonObject { ["numberOfLights"] = 1, ["lights"] = new JsonArray(this.state.DeepClone()) }.ToJsonString());
        }

        static HttpResponseMessage Json(string json) => new(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
    }

    // ---------------------------------------------------------------------------------------------
    // Litra
    // ---------------------------------------------------------------------------------------------

    [Fact]
    public void LitraReportsAreLitraRsBytesPerModel()
    {
        Assert.Equal(Report(0x04, 0x1C, 0x01, 0x00), LitraLightProvider.OnReport(LitraModel.Glow, true));
        Assert.Equal(Report(0x04, 0x1C, 0x00, 0x00), LitraLightProvider.OnReport(LitraModel.Beam, false));
        Assert.Equal(Report(0x06, 0x1C, 0x01, 0x00), LitraLightProvider.OnReport(LitraModel.BeamLx, true));

        // 250 lumens is 0x00FA, high byte first.
        Assert.Equal(Report(0x04, 0x4C, 0x00, 0xFA), LitraLightProvider.BrightnessReport(LitraModel.Glow, 250));
        Assert.Equal(Report(0x06, 0x4C, 0x01, 0x90), LitraLightProvider.BrightnessReport(LitraModel.BeamLx, 400));

        // 4000 K is 0x0FA0.
        Assert.Equal(Report(0x04, 0x9C, 0x0F, 0xA0), LitraLightProvider.TemperatureReport(LitraModel.Beam, 4000));
        Assert.Equal(Report(0x06, 0x9C, 0x0F, 0xA0), LitraLightProvider.TemperatureReport(LitraModel.BeamLx, 4000));

        static byte[] Report(byte feature, byte command, byte first, byte second)
        {
            var report = new byte[20];
            report[0] = 0x11;
            report[1] = 0xFF;
            report[2] = feature;
            report[3] = command;
            report[4] = first;
            report[5] = second;
            return report;
        }
    }

    [Fact]
    public void LitraBrightnessIsTheModelsLumensAndItsWhiteIsWithinItsRange()
    {
        Assert.Equal(20, LitraLightProvider.ToLumens(LitraModel.Glow, 0));
        Assert.Equal(250, LitraLightProvider.ToLumens(LitraModel.Glow, 1));
        Assert.Equal(135, LitraLightProvider.ToLumens(LitraModel.Glow, 0.5));
        Assert.Equal(30, LitraLightProvider.ToLumens(LitraModel.Beam, -1));
        Assert.Equal(400, LitraLightProvider.ToLumens(LitraModel.BeamLx, 2));

        // A brightness report outside the model's range is brought into it, never sent as it is.
        Assert.Equal([0x00, 0xFA], LitraLightProvider.BrightnessReport(LitraModel.Glow, 400)[4..6]);
        Assert.Equal([0x00, 0x14], LitraLightProvider.BrightnessReport(LitraModel.Glow, 1)[4..6]);

        Assert.Equal(2700, LitraLightProvider.ToKelvin(2200));
        Assert.Equal(6500, LitraLightProvider.ToKelvin(9000));
        Assert.Equal(4000, LitraLightProvider.ToKelvin(4040));
        Assert.Equal(5100, LitraLightProvider.ToKelvin(5050));
    }

    [Fact]
    public void ALitraIsTurnedOnFirstAndOffLastAndNeverSentAColour()
    {
        var on = LitraLightProvider.ReportsFor(LitraModel.Glow, LightCommand.White(3000, 1));
        Assert.Equal([0x1C, 0x4C, 0x9C], on.Select(r => r[3]));

        var off = LitraLightProvider.ReportsFor(LitraModel.Glow, new LightCommand { On = false, Brightness = 0.2 });
        Assert.Equal([0x4C, 0x1C], off.Select(r => r[3]));

        var colour = LitraLightProvider.ReportsFor(LitraModel.Beam, LightCommand.Rgb(RgbColor.Red, 0.5));
        Assert.Equal([0x1C, 0x4C], colour.Select(r => r[3]));
    }

    [Fact]
    public async Task LitrasAreFoundByModelAndSerialAndKeepWhatWasSent()
    {
        var hid = new FakeHid();
        hid.Plug(new HidDeviceInfo("/dev/hidraw3", 0x046D, 0xC900, "SER1", "Litra Glow"));
        hid.Plug(new HidDeviceInfo("/dev/hidraw4", 0x046D, 0xC52B, null, "Unifying Receiver"));
        hid.Plug(new HidDeviceInfo("/dev/hidraw5", 0x046D, 0xC903, null, null));
        var litra = new LitraLightProvider(hid);

        var lights = await litra.GetLightsAsync();
        // By name; the Beam LX without a serial is known by where it's plugged in, and named for its model.
        Assert.Equal(["litra:/dev/hidraw5", "litra:SER1"], lights.Select(l => l.Key));
        Assert.Equal("Litra Beam LX", lights[0].Name);
        Assert.All(lights, l => Assert.False(l.Supports(LightCapabilities.Color)));

        var glow = lights[1];
        Assert.Null(litra.StateOf(glow));
        await litra.SetAsync(glow, LightCommand.White(4000, 0.5));
        Assert.Equal(3, hid.Written.Count);
        Assert.All(hid.Written, w => Assert.Equal("/dev/hidraw3", w.Path));
        Assert.Equal(new LightState(true, 0.5, null, 4000), litra.StateOf(glow));

        // Plugged in again elsewhere: the next write finds it by its serial.
        hid.Unplug("/dev/hidraw3");
        hid.Plug(new HidDeviceInfo("/dev/hidraw7", 0x046D, 0xC900, "SER1", "Litra Glow"));
        await litra.SetAsync(glow, LightCommand.Off());
        Assert.Equal("/dev/hidraw7", hid.Written.Last().Path);
        Assert.False(litra.StateOf(glow)!.On);

        hid.Unplug("/dev/hidraw7");
        await Assert.ThrowsAsync<InvalidOperationException>(() => litra.SetAsync(glow, LightCommand.Off()));
    }

    // ---------------------------------------------------------------------------------------------
    // The service, with Litras on fake HID devices
    // ---------------------------------------------------------------------------------------------

    [Fact]
    public async Task TheServiceFindsLitrasAndDrivesThemFromTheDecksKeys()
    {
        var hid = new FakeHid();
        hid.Plug(new HidDeviceInfo("/dev/hidraw3", 0x046D, 0xC901, "BEAM1", "Litra Beam"));
        var (service, settings) = NewService(hid);

        await service.SearchAsync();
        var beam = Assert.Single(service.Lights);
        Assert.Equal("litra:BEAM1", beam.Key);
        Assert.Equal([beam], settings.LightsKnown);

        await service.SetAsync(LightsService.All, LightCommand.White(3000, 1));
        Assert.True(service.IsOn(LightsService.All));
        Assert.Equal(3000, service.Kelvin(beam.Key));
        Assert.Equal(Report(0x9C, 3000), hid.Written.Last().Report[4..6]);

        // A colour key on a white light turns it on at its brightness, and it isn't said to be showing the colour.
        await service.SetAsync(beam.Key, LightCommand.Rgb(RgbColor.Red, 0.5));
        Assert.Null(service.StateOf(beam)!.Color);
        Assert.Equal(3000, service.StateOf(beam)!.ColorTemperatureKelvin);

        await service.ToggleAsync(beam.Key);
        Assert.False(service.IsOn(beam.Key));
        Assert.Equal(0x1C, hid.Written.Last().Report[3]);
        Assert.Equal(0x00, hid.Written.Last().Report[4]);

        // Unplugged: gone at the next look, without a search.
        hid.Unplug("/dev/hidraw3");
        await service.NoticeLitrasAsync();
        Assert.Empty(service.Lights);

        settings.LightsLitraOn = false;
        hid.Plug(new HidDeviceInfo("/dev/hidraw3", 0x046D, 0xC901, "BEAM1", "Litra Beam"));
        await service.SearchAsync();
        Assert.Empty(service.Lights);
        service.Dispose();

        static byte[] Report(byte command, int value) => [(byte)(value >> 8), (byte)value];
    }

    [Fact]
    public void ACommandKeepsOnlyWhatTheLightCanShow()
    {
        var beam = new Light("litra", "B", "Beam", LightCapabilities.OnOff | LightCapabilities.Brightness | LightCapabilities.ColorTemperature);
        var red = LightCommand.Rgb(RgbColor.Red, 0.4);
        Assert.Equal(new LightCommand { On = true, Brightness = 0.4 }, LightsService.ForLight(beam, red));
        Assert.Same(red, LightsService.ForLight(Lamp, red));
    }

    [Fact]
    public void AnElgatoFoundByMdnsIsItsIpv4AddressAndPort()
    {
        var service = new MdnsService
        {
            InstanceName = "Key Light",
            ServiceType = ElgatoLightProvider.ServiceType,
            HostName = "keylight.local",
            Port = 9123,
            Addresses = [IPAddress.Parse("fe80::1"), IPAddress.Parse("192.168.1.50")]
        };
        Assert.Equal("192.168.1.50:9123", LightsService.ElgatoAddress(service));
    }

    // ---------------------------------------------------------------------------------------------
    // Any colour, any white: ranges, keys old and new, Hue's scenes, and the sample lights
    // ---------------------------------------------------------------------------------------------

    [Fact]
    public void AWhiteIsKeptToWhatEachLightTakes()
    {
        var beam = new Light("litra", "B", "Beam", LightCapabilities.OnOff | LightCapabilities.Brightness | LightCapabilities.ColorTemperature);
        var key = new Light("elgato", "K", "Key Light", LightCapabilities.OnOff | LightCapabilities.Brightness | LightCapabilities.ColorTemperature);
        Assert.Equal(2700, LightsService.ForLight(beam, LightCommand.White(2000)).ColorTemperatureKelvin);
        Assert.Equal(7000, LightsService.ForLight(key, LightCommand.White(9000)).ColorTemperatureKelvin);
        Assert.Equal(9000, LightsService.ForLight(Strip, LightCommand.White(9000)).ColorTemperatureKelvin);
        Assert.Equal(2000, LightsService.ForLight(Lamp, LightCommand.White(1500)).ColorTemperatureKelvin);
        // In range, or a colour: the command as it was.
        var white = LightCommand.White(4000);
        Assert.Same(white, LightsService.ForLight(beam, white));

        // A room's range covers each of its lights that takes a white; a room of none has the usual one.
        Assert.Equal((2000, 9000), LightRange.Kelvin([Lamp, Strip]));
        Assert.Equal((2700, 7000), LightRange.Kelvin([beam, key]));
        Assert.Equal((LightRange.DefaultMinimumKelvin, LightRange.DefaultMaximumKelvin), LightRange.Kelvin([Ceiling]));
    }

    [Theory]
    [InlineData(null, "#FF8000")]
    [InlineData("#FF8000", "#FF8000")]
    [InlineData("#0040FF", "#0040FF")]
    [InlineData("#12ab9c", "#12AB9C")]
    [InlineData("f00", "#FF0000")]
    [InlineData("tomato", "#FF8000")]
    public void AColourKeyTakesItsOldNamedColoursAndAnyOther(string? stored, string colour)
        => Assert.Equal(colour, LightsDeckActions.ColourOf(KeyWith(("color", stored))).ToHex());

    [Theory]
    [InlineData(null, 4000)]
    [InlineData("2700", 2700)]
    [InlineData("6500", 6500)]
    [InlineData("3333", 3300)]
    [InlineData("3350", 3400)]
    [InlineData("9000", 6500)]
    [InlineData("100", 2000)]
    [InlineData("warm", 4000)]
    public void AWhiteKeyTakesItsOldNamedWhitesAndAnyOtherInRange(string? stored, int kelvin)
        => Assert.Equal(kelvin, LightsDeckActions.KelvinOf(KeyWith(("kelvin", stored))));

    [Fact]
    public void ALightSceneKeySetsItsLookAtItsBrightnessFadedTo()
    {
        var (service, settings) = NewService(new FakeHid());
        var actions = new LightsDeckActions(service, NewMusic(service, settings, new ComputerSound([], TimeProvider.System, NullLogger<ComputerSound>.Instance)), new LightsDeckActionsLocalized(Strings.For<LightsDeckActions>()));

        Assert.Equal(LightCommand.White(4000, 1), actions.SceneCommand(KeyWith()));
        Assert.Equal(LightCommand.White(3000, 0.4, TimeSpan.FromSeconds(5)), actions.SceneCommand(KeyWith(("kelvin", "3000"), ("brightness", "40"), ("fade", "5"))));
        Assert.Equal(LightCommand.Rgb(new RgbColor(0x12, 0x34, 0x56), 0.2), actions.SceneCommand(KeyWith(("look", "color"), ("color", "#123456"), ("brightness", "20"))));
        Assert.Equal(LightCommand.Dim(0.7), actions.SceneCommand(KeyWith(("look", "dim"), ("brightness", "70"))));
        // The fade is kept to a minute.
        Assert.Equal(LightCommand.Off(TimeSpan.FromSeconds(60)), actions.SceneCommand(KeyWith(("look", "off"), ("fade", "600"))));

        // The colour key's parameter is a colour now, with the eight named ones as its swatches; the white key's a number.
        var colour = actions.Actions.Single(a => a.Id == "lights.color").Parameters.Single(p => p.Name == "color");
        Assert.Equal(Notcho.Services.Deck.DeckParameterKind.Colour, colour.Kind);
        Assert.Equal(8, colour.Choices().Count);
        var white = actions.Actions.Single(a => a.Id == "lights.white").Parameters.Single(p => p.Name == "kelvin");
        Assert.Equal(Notcho.Services.Deck.DeckParameterKind.Number, white.Kind);
        Assert.Equal(["2700", "4000", "5000", "6500"], white.Choices().Select(c => c.Value));
        Assert.Contains(actions.Actions, a => a.Id == "lights.huescene");
        service.Dispose();
    }

    [Fact]
    public void OnlyTheHueAppsOwnScenesAreOfferedEachWithItsRoom()
    {
        var groups = new Dictionary<string, HueGroupDto>
        {
            ["1"] = new() { Name = "Living room", Type = "Room" },
            ["2"] = new() { Name = "Upstairs", Type = "Zone" },
            ["3"] = new() { Name = "TV area", Type = "Entertainment" }
        };
        var scenes = new Dictionary<string, HueSceneDto>
        {
            ["a"] = new() { Name = "Relax", Type = "GroupScene", Group = "1" },
            ["b"] = new() { Name = "Bright", Type = "GroupScene", Group = "2" },
            ["c"] = new() { Name = "Made by an app", Type = "GroupScene", Group = "1", Recycle = true },
            ["d"] = new() { Name = "Old", Type = "LightScene" },
            ["e"] = new() { Name = "Sync", Type = "GroupScene", Group = "3" },
            ["f"] = new() { Name = "Gone", Type = "GroupScene", Group = "9" }
        };
        Assert.Equal([new HueScene("a", "Relax", "Living room"), new HueScene("b", "Bright", "Upstairs")], HueLightProvider.Scenes(scenes, groups));
    }

    [Fact]
    public async Task SampleLightsAreDrivenLikeRealOnesAndNeverSaved()
    {
        var (service, settings) = NewService(new FakeHid());
        await service.ShowSamplesAsync();
        Assert.Equal(6, service.Lights.Count);
        Assert.True(service.HasSetup);
        Assert.Empty(settings.LightsKnown);
        Assert.Equal(["Relax", "Movie night", "Concentrate", "Nightlight"], service.Scenes.Select(s => s.Name));

        // A room: each of its lights, a white kept to each.
        await service.SetAsync(LightsService.RoomPrefix + "office", LightCommand.White(3000, 0.5));
        var office = service.Resolve(LightsService.RoomPrefix + "Office");
        Assert.Equal(2, office.Count);
        Assert.All(office, l => Assert.Equal(0.5, service.StateOf(l)!.Brightness));
        Assert.Equal(3000, service.Kelvin(LightsService.RoomPrefix + "Office"));

        await service.SetAsync("sample:tv", LightCommand.Rgb(RgbColor.Green, 0.9));
        Assert.Equal(RgbColor.Green, service.Colour("sample:tv"));

        await service.RecallSceneAsync("sample:focus");
        Assert.Equal(5500, service.Kelvin(LightsService.RoomPrefix + "Office"));

        // Found lights saved later still leave the samples out.
        settings.LightsLitraOn = false;
        await service.SearchAsync();
        Assert.Empty(settings.LightsKnown);
        Assert.Equal(6, service.Lights.Count);
        service.Dispose();
    }

    static Notcho.Deck.DeckKey KeyWith(params (string Name, string? Value)[] parameters) => new()
    {
        Id = "k",
        ActionId = "lights.scene",
        Parameters = parameters.Where(p => p.Value != null).ToDictionary(p => p.Name, p => p.Value!)
    };

    internal static (LightsService Service, LightsSettings Settings) NewService(IHidDevices hid)
    {
        var settings = new LightsSettings();
        settings.Bind(new DrawTests.MemorySettings());
        // Nothing on the network in a test: Govee and Elgato off, and no Hue bridge.
        settings.LightsGoveeOn = false;
        settings.LightsElgatoOn = false;
        var secrets = new Secrets(new NoSecrets(), new FakeSecureStore());
        var service = new LightsService(settings, secrets, [hid], [], new Inline(), TimeProvider.System, NullLogger<LightsService>.Instance,
            new LightsServiceLocalized(Strings.For<LightsService>()));
        return (service, settings);
    }

    /// <summary>The lights following the music, over <paramref name="sound"/>, with no player and no presentation mode.</summary>
    internal static LightsMusicSync NewMusic(LightsService service, LightsSettings settings, ComputerSound sound)
        => new(service, settings, sound, [], [], new Inline(), NullLogger<LightsMusicSync>.Instance, new LightsMusicSyncLocalized(Strings.For<LightsMusicSync>()));

    /// <summary>USB HID devices plugged in and out by the test, every write kept.</summary>
    internal sealed class FakeHid : IHidDevices
    {
        readonly List<HidDeviceInfo> plugged = [];

        public List<(string Path, byte[] Report)> Written { get; } = [];

        public bool IsSupported => true;

        public void Plug(HidDeviceInfo device) => this.plugged.Add(device);

        public void Unplug(string path) => this.plugged.RemoveAll(d => d.Path == path);

        public IReadOnlyList<HidDeviceInfo> Devices(ushort vendorId, ushort usagePage) => this.plugged.Where(d => d.VendorId == vendorId).ToList();

        public void Write(string path, ReadOnlySpan<byte> report)
        {
            if (this.plugged.All(d => d.Path != path))
                throw new IOException("The device isn't plugged in");
            this.Written.Add((path, report.ToArray()));
        }
    }

    sealed class NoSecrets : ISecretsBackend
    {
        public IReadOnlyDictionary<string, string> LoadSecrets() => new Dictionary<string, string>();

        public void SaveSecret(string key, string value) { }
    }

    sealed class Inline : IDispatcher
    {
        public bool IsDispatchRequired => false;

        public bool Dispatch(Action action)
        {
            action();
            return true;
        }

        public bool DispatchDelayed(TimeSpan delay, Action action) => true;

        public IDispatcherTimer CreateTimer() => throw new NotSupportedException();
    }
}
