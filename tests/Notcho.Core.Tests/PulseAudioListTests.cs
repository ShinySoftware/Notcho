using Notcho.Platform;

namespace Notcho.Core.Tests;

/// <summary>What <c>pactl</c> prints, read into the Linux head's sound devices (PipeWire's pipewire-pulse, <c>LC_ALL=C</c>).</summary>
public sealed class PulseAudioListTests
{
    const string Sinks = """
        Sink #48
        	State: SUSPENDED
        	Name: alsa_output.pci-0000_00_1f.3.analog-stereo
        	Description: Built-in Audio Analog Stereo
        	Driver: PipeWire
        	Sample Specification: s32le 2ch 48000Hz
        	Channel Map: front-left,front-right
        	Owner Module: 4294967295
        	Mute: no
        	Volume: front-left: 26214 /  40% / -23.88 dB,   front-right: 32768 /  50% / -18.06 dB
        	        balance 0.10
        	Base Volume: 65536 / 100% / 0.00 dB
        	Monitor Source: alsa_output.pci-0000_00_1f.3.analog-stereo.monitor
        	Latency: 0 usec, configured 0 usec
        	Flags: HARDWARE HW_MUTE_CTRL HW_VOLUME_CTRL DECIBEL_VOLUME LATENCY
        	Properties:
        		device.description = "Built-in Audio Analog Stereo"
        		node.name = "alsa_output.pci-0000_00_1f.3.analog-stereo"
        	Ports:
        		analog-output-speaker: Speakers (type: Speaker, priority: 10000, availability unknown)
        	Active Port: analog-output-speaker

        Sink #73
        	State: RUNNING
        	Name: bluez_output.AA_BB_CC_DD_EE_FF.1
        	Description: WH-1000XM4
        	Mute: yes
        	Volume: front-left: 98304 / 150% / 10.57 dB,   front-right: 98304 / 150% / 10.57 dB
        	Base Volume: 65536 / 100% / 0.00 dB
        """;

    const string Sources = """
        Source #49
        	State: SUSPENDED
        	Name: alsa_output.pci-0000_00_1f.3.analog-stereo.monitor
        	Description: Monitor of Built-in Audio Analog Stereo
        	Mute: no
        	Volume: front-left: 65536 / 100% / 0.00 dB,   front-right: 65536 / 100% / 0.00 dB
        	Monitor of Sink: alsa_output.pci-0000_00_1f.3.analog-stereo
        Source #50
        	State: SUSPENDED
        	Name: alsa_input.pci-0000_00_1f.3.analog-stereo
        	Description: Built-in Audio Analog Stereo
        	Mute: yes
        	Volume: front-left: 45875 /  70% / -9.29 dB,   front-right: 45875 /  70% / -9.29 dB
        	Monitor of Sink: n/a
        """;

    const string Info = """
        Server String: /run/user/1000/pulse/native
        Library Protocol Version: 35
        Server Name: PulseAudio (on PipeWire 1.0.5)
        Default Sink: bluez_output.AA_BB_CC_DD_EE_FF.1
        Default Source: alsa_input.pci-0000_00_1f.3.analog-stereo
        Tile Size: 65472
        """;

    [Fact]
    public void SinksAreReadWithTheirLoudestChannel()
    {
        var sinks = PulseAudioList.Parse(Sinks, AudioDirection.Output, "bluez_output.AA_BB_CC_DD_EE_FF.1");
        Assert.Equal(2, sinks.Count);

        var builtIn = sinks[0];
        Assert.Equal("alsa_output.pci-0000_00_1f.3.analog-stereo", builtIn.Id);
        Assert.Equal("Built-in Audio Analog Stereo", builtIn.Name);
        Assert.Equal(AudioDirection.Output, builtIn.Direction);
        Assert.False(builtIn.IsDefault);
        Assert.Equal(0.5f, builtIn.Volume);
        Assert.True(builtIn.CanMute);
        Assert.False(builtIn.IsMuted);

        // Past 100% is all the way up.
        var headphones = sinks[1];
        Assert.True(headphones.IsDefault);
        Assert.True(headphones.IsMuted);
        Assert.Equal(1f, headphones.Volume);
    }

    [Fact]
    public void AMonitorIsNotAMicrophone()
    {
        var sources = PulseAudioList.Parse(Sources, AudioDirection.Input, "alsa_input.pci-0000_00_1f.3.analog-stereo");
        var microphone = Assert.Single(sources);
        Assert.Equal("alsa_input.pci-0000_00_1f.3.analog-stereo", microphone.Id);
        Assert.Equal(0.7f, microphone.Volume);
        Assert.True(microphone.IsMuted);
        Assert.True(microphone.IsDefault);
        Assert.Equal(AudioDirection.Input, microphone.Direction);
    }

    [Fact]
    public void ASinkListingSaysNothingAboutSources()
        => Assert.Empty(PulseAudioList.Parse(Sinks, AudioDirection.Input, null));

    [Fact]
    public void NothingToReadIsNoDevices()
    {
        Assert.Empty(PulseAudioList.Parse("", AudioDirection.Output, null));
        Assert.Empty(PulseAudioList.Parse("Sink #1\n\tState: RUNNING\n", AudioDirection.Output, null));
    }

    [Fact]
    public void TheDefaultsComeFromTheServerInfo()
    {
        Assert.Equal(("bluez_output.AA_BB_CC_DD_EE_FF.1", "alsa_input.pci-0000_00_1f.3.analog-stereo"), PulseAudioList.Defaults(Info));
        Assert.Equal((null, null), PulseAudioList.Defaults("Server Name: PulseAudio\nDefault Sink: \n"));
    }

    [Theory]
    [InlineData("Event 'change' on sink #48", true)]
    [InlineData("Event 'new' on source #91", true)]
    [InlineData("Event 'remove' on card #60", true)]
    [InlineData("Event 'change' on server #4294967295", true)]
    [InlineData("Event 'change' on sink-input #102", false)]
    [InlineData("Event 'new' on source-output #7", false)]
    [InlineData("Event 'change' on client #33", false)]
    public void OnlyTheDevicesAndTheServerCount(string line, bool matters)
        => Assert.Equal(matters, PulseAudioList.Matters(line));

    [Theory]
    [InlineData(0.4f, "40%")]
    [InlineData(1.7f, "100%")]
    [InlineData(-0.2f, "0%")]
    [InlineData(0.555f, "56%")]
    public void ALevelIsAWholePercentage(float volume, string expected)
        => Assert.Equal(expected, PulseAudioList.Percent(volume));
}
