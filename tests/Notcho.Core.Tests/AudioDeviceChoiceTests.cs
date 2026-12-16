using Notcho.Services;
using Shiny.Audio;

namespace Notcho.Core.Tests;

/// <summary>
/// The microphones and speakers picked in Settings are a preference order, kept as setting lines and handed to
/// Shiny.Audio whole: the first one connected is used, the system's default when none is, and a picked device keeps
/// its place (and its name) while it's unplugged.
/// </summary>
public sealed class AudioDeviceChoiceTests
{
    static readonly AudioDevice BuiltIn = new("built-in", "MacBook Pro Microphone", AudioDeviceIo.Input, AudioDeviceType.BuiltInMic, true);
    static readonly AudioDevice Usb = new("usb", "Yeti", AudioDeviceIo.Input, AudioDeviceType.Usb, false);
    static readonly AudioDevice AirPods = new("airpods", "AirPods", AudioDeviceIo.Input, AudioDeviceType.Bluetooth, false);

    static PickedDevice Picked(AudioDevice device) => new(device.Id, device.Name);

    [Fact]
    public void NothingPicked_IsTheDefault()
        => Assert.Null(AudioDeviceChoice.Pick([], [BuiltIn, Usb]));

    [Fact]
    public void TheFirstPicked_IsUsed()
        => Assert.Equal("usb", AudioDeviceChoice.Pick([Picked(Usb), Picked(AirPods)], [BuiltIn, Usb, AirPods])?.Id);

    [Fact]
    public void TheFirstPickedUnplugged_FallsToTheNext()
        => Assert.Equal("airpods", AudioDeviceChoice.Pick([Picked(Usb), Picked(AirPods)], [BuiltIn, AirPods])?.Id);

    [Fact]
    public void NonePickedConnected_IsTheDefault()
        => Assert.Null(AudioDeviceChoice.Pick([Picked(Usb), Picked(AirPods)], [BuiltIn]));

    [Fact]
    public void TheLibraryIsHandedEveryPick_InOrder_ConnectedOrNot()
    {
        var devices = AudioDeviceChoice.ToDevices([Picked(Usb), Picked(AirPods)], AudioDeviceIo.Output);
        Assert.Equal(["usb", "airpods"], devices.Select(d => d.Id));
        Assert.All(devices, d => Assert.Equal(AudioDeviceIo.Output, d.Io));
        // The library's own rule lands where Settings says it will.
        Assert.Equal("airpods", AudioDevicePreference.FirstConnected(devices, [BuiltIn, AirPods])?.Id);
    }

    [Fact]
    public void TurningOn_AddsLast_AndOff_KeepsTheRestInOrder()
    {
        var picked = AudioDeviceChoice.Turn([], Usb.Id, Usb.Name, true);
        picked = AudioDeviceChoice.Turn(picked, AirPods.Id, AirPods.Name, true);
        picked = AudioDeviceChoice.Turn(picked, BuiltIn.Id, BuiltIn.Name, true);
        Assert.Equal(["usb", "airpods", "built-in"], picked.Select(d => d.Id));

        picked = AudioDeviceChoice.Turn(picked, AirPods.Id, AirPods.Name, false);
        Assert.Equal(["usb", "built-in"], picked.Select(d => d.Id));
    }

    [Fact]
    public void TurningOnOnePicked_KeepsItsPlace()
    {
        var picked = AudioDeviceChoice.Turn([Picked(Usb), Picked(AirPods)], Usb.Id, "Yeti X", true);
        Assert.Equal(["usb", "airpods"], picked.Select(d => d.Id));
        Assert.Equal("Yeti X", picked[0].Name);
    }

    [Fact]
    public void MovingUp_SwapsWithTheOneBefore_AndTheFirstStays()
    {
        IReadOnlyList<PickedDevice> picked = [Picked(Usb), Picked(AirPods), Picked(BuiltIn)];
        Assert.Equal(["usb", "built-in", "airpods"], AudioDeviceChoice.MoveUp(picked, "built-in").Select(d => d.Id));
        Assert.Equal(["usb", "airpods", "built-in"], AudioDeviceChoice.MoveUp(picked, "usb").Select(d => d.Id));
        Assert.Equal(["usb", "airpods", "built-in"], AudioDeviceChoice.MoveUp(picked, "gone").Select(d => d.Id));
    }

    [Fact]
    public void TheSettingsLines_ReadBack()
    {
        IReadOnlyList<PickedDevice> picked = [Picked(Usb), new("odd|id", "Name | with bar")];
        var read = AudioDeviceChoice.Read(AudioDeviceChoice.Write(picked));
        Assert.Equal(["usb", "odd|id"], read.Select(d => d.Id));
        Assert.Equal("Yeti", read[0].Name);
        Assert.Equal("Name   with bar", read[1].Name);
    }

    [Fact]
    public void Reading_SkipsBlanksAndRepeats()
    {
        var read = AudioDeviceChoice.Read(["", "usb|Yeti", "usb|Yeti again", "airpods|AirPods", "|nameless"]);
        Assert.Equal(["usb", "airpods"], read.Select(d => d.Id));
    }

    [Fact]
    public void Rows_PutThePickedFirst_InOrder_ThenTheRest()
    {
        var rows = AudioDeviceChoice.Rows([Picked(AirPods), Picked(Usb)], [BuiltIn, Usb]);

        Assert.Equal(["airpods", "usb", "built-in"], rows.Select(r => r.Id));
        Assert.Equal([0, 1, -1], rows.Select(r => r.Rank));
        Assert.False(rows[0].IsConnected);
        Assert.Equal("AirPods", rows[0].Name);
        Assert.True(rows[1].IsInUse);
        Assert.False(rows[2].IsInUse);
        Assert.True(rows[2].IsDefault);
    }

    [Fact]
    public void Rows_WithNonePickedConnected_MarkTheDefaultInUse()
    {
        var rows = AudioDeviceChoice.Rows([Picked(AirPods)], [BuiltIn, Usb]);
        Assert.Equal(["airpods", "built-in", "usb"], rows.Select(r => r.Id));
        Assert.Equal([false, true, false], rows.Select(r => r.IsInUse));
    }
}
