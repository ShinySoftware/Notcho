using Shiny.Audio;

namespace Notcho.Services;

/// <summary>
/// A microphone or speaker picked in Settings, kept by the system's id for it with the name it had, so a picked device
/// that isn't plugged in can still be shown (and unpicked) by name.
/// </summary>
/// <param name="Id">The system's id for the device: a CoreAudio UID, a Windows endpoint id, a PulseAudio name.</param>
/// <param name="Name">What the system called it when it was last seen.</param>
public sealed record PickedDevice(string Id, string Name);

/// <summary>One row of a Settings device list: a device connected now, a picked one that isn't, or both.</summary>
/// <param name="Id">The device's id.</param>
/// <param name="Name">Its name: the system's now when it's connected, else the one kept when it was picked.</param>
/// <param name="Rank">Its place in the preference order, from 0, or -1 when it isn't picked.</param>
/// <param name="IsConnected">It's plugged in now.</param>
/// <param name="IsDefault">It's the system's default now.</param>
/// <param name="IsInUse">It's the one that would be used now (see <see cref="AudioDeviceChoice.Pick"/>).</param>
public sealed record DeviceRow(string Id, string Name, int Rank, bool IsConnected, bool IsDefault, bool IsInUse)
{
    /// <summary>The device is one of those picked.</summary>
    public bool IsPicked => this.Rank >= 0;
}

/// <summary>
/// The microphones Notcho listens to and the speakers it speaks through, as Settings keeps them: none or more picked,
/// in order of preference, as setting lines (<c>id|name</c>). Shiny.Audio does the choosing, by one rule for both
/// (<see cref="AudioDevicePreference"/>: the first connected, else the system default); this keeps the list, turns it
/// into the devices the library is handed, and says which one that rule lands on, for Settings to show.
/// </summary>
public static class AudioDeviceChoice
{
    const char Separator = '|';

    /// <summary>
    /// The picked devices from the setting's lines (<c>id|name</c>), skipping blank ones and keeping only the first of
    /// an id. The name is after the last separator, so an id with one in it still reads back whole.
    /// </summary>
    public static IReadOnlyList<PickedDevice> Read(IEnumerable<string> lines) => lines
        .Where(line => line.Length > 0)
        .Select(line =>
        {
            var at = line.LastIndexOf(Separator);
            return at < 0 ? new PickedDevice(line, line) : new PickedDevice(line[..at], line[(at + 1)..]);
        })
        .Where(d => d.Id.Length > 0)
        .DistinctBy(d => d.Id)
        .ToList();

    /// <summary>The setting's lines for the picked devices, in order.</summary>
    public static string[] Write(IEnumerable<PickedDevice> picked)
        => picked.Select(d => d.Id + Separator + d.Name.Replace(Separator, ' ')).ToArray();

    /// <summary>
    /// The picked devices as Shiny.Audio takes them (<c>InputDevices</c>, <c>OutputDevices</c>), in order, connected
    /// or not: the library picks the first that's connected when it starts. Only the id matters to it.
    /// </summary>
    public static IReadOnlyList<AudioDevice> ToDevices(IReadOnlyList<PickedDevice> picked, AudioDeviceIo io)
        => picked.Select(d => new AudioDevice(d.Id, d.Name, io, AudioDeviceType.Unknown, false)).ToList();

    /// <summary>
    /// The device that would be used: the first picked one that's connected now, or null for the system's default.
    /// The library's own rule, so what Settings shows is what's used.
    /// </summary>
    public static AudioDevice? Pick(IReadOnlyList<PickedDevice> picked, IReadOnlyList<AudioDevice> connected)
        => AudioDevicePreference.FirstConnected(ToDevices(picked, AudioDeviceIo.Input), connected);

    /// <summary>
    /// The list with a device turned on (added last, as the least preferred) or off (taken out, the rest keeping their
    /// order). Turning on one already picked keeps its place, with the name it has now.
    /// </summary>
    public static IReadOnlyList<PickedDevice> Turn(IReadOnlyList<PickedDevice> picked, string id, string name, bool on)
    {
        if (!on)
            return picked.Where(d => d.Id != id).ToList();
        if (picked.Any(d => d.Id == id))
            return picked.Select(d => d.Id == id ? d with { Name = name } : d).ToList();
        return [.. picked, new PickedDevice(id, name)];
    }

    /// <summary>The list with a picked device moved one place earlier: preferred over the one before it.</summary>
    public static IReadOnlyList<PickedDevice> MoveUp(IReadOnlyList<PickedDevice> picked, string id)
    {
        var list = picked.ToList();
        var at = list.FindIndex(d => d.Id == id);
        if (at > 0)
            (list[at - 1], list[at]) = (list[at], list[at - 1]);
        return list;
    }

    /// <summary>
    /// Settings' rows: the picked devices first, in order, whether connected or not, then the rest of those connected in
    /// the system's order. The one that would be used is marked; with nothing picked connected, that's the default.
    /// </summary>
    public static IReadOnlyList<DeviceRow> Rows(IReadOnlyList<PickedDevice> picked, IReadOnlyList<AudioDevice> connected)
    {
        var inUse = Pick(picked, connected) ?? connected.FirstOrDefault(d => d.IsCurrent);
        var pickedRows = picked.Select((p, rank) =>
        {
            var device = connected.FirstOrDefault(d => d.Id == p.Id);
            return new DeviceRow(p.Id, device?.Name ?? p.Name, rank, device != null, device?.IsCurrent == true, device != null && device.Id == inUse?.Id);
        });
        var others = connected
            .Where(d => picked.All(p => p.Id != d.Id))
            .DistinctBy(d => d.Id)
            .Select(d => new DeviceRow(d.Id, d.Name, -1, true, d.IsCurrent, d.Id == inUse?.Id));
        return pickedRows.Concat(others).ToList();
    }
}
