namespace Notcho.Platform;

/// <summary>One USB HID device (or, on Windows, one of its top-level collections) as the system lists it.</summary>
/// <param name="Path">
/// Where the head opens it to write: a <c>/dev/hidraw</c> node on Linux, a device interface path on Windows, the IOKit
/// registry entry (<c>DevSrvsID:&lt;id&gt;</c>) on macOS. Stable while it stays plugged in; it may change when it's plugged in again.
/// </param>
/// <param name="ProductId">The product id, which says the model.</param>
/// <param name="Serial">Its serial number, when it has one: what tells two of the same model apart across plugging in again.</param>
/// <param name="Name">The product name the device gives, when it gives one.</param>
public sealed record HidDeviceInfo(string Path, ushort VendorId, ushort ProductId, string? Serial, string? Name);

/// <summary>
/// USB HID devices, for the ones Notcho talks to itself (Logitech's Litra lights): listing them by vendor and writing them
/// output reports. One per head that can; a head without one registers none, and those lights are never looked for. Every
/// member may be called from any thread, and each write opens the device and closes it again, so a light unplugged between
/// two keys is only a failed write.
/// </summary>
public interface IHidDevices
{
    /// <summary>Whether this computer can list and write HID devices at all. Read once; doesn't change.</summary>
    bool IsSupported { get; }

    /// <summary>
    /// The devices from <paramref name="vendorId"/> plugged in now with a collection on <paramref name="usagePage"/>, the
    /// one a device's own commands go to. A head that can't tell a device's usage pages lists it anyway. Empty when none
    /// can be read.
    /// </summary>
    IReadOnlyList<HidDeviceInfo> Devices(ushort vendorId, ushort usagePage);

    /// <summary>
    /// Writes one output report to the device at <paramref name="path"/>. The first byte is the report's id, as HID
    /// reports are numbered. Throws <see cref="IOException"/> when the device is gone or refuses it, and
    /// <see cref="UnauthorizedAccessException"/> when the system won't let Notcho open it (Linux without its udev rule).
    /// </summary>
    void Write(string path, ReadOnlySpan<byte> report);
}
