using System.Globalization;
using Shiny;
using Notcho.Platform;

namespace Notcho.Linux;

/// <summary>
/// USB HID devices through the kernel's hidraw nodes: listed from <c>/sys/class/hidraw/*/device/uevent</c> (its
/// <c>HID_ID</c>, <c>HID_NAME</c> and <c>HID_UNIQ</c>), and written to by writing the report to <c>/dev/hidrawN</c>, its
/// id first. The nodes belong to root unless a udev rule gives them to the user (Settings ▸ Lights says which), so a write
/// without one throws <see cref="UnauthorizedAccessException"/>.
/// </summary>
[Singleton]
sealed class LinuxHidDevices : IHidDevices
{
    const string Classes = "/sys/class/hidraw";

    public bool IsSupported => Directory.Exists(Classes);

    public IReadOnlyList<HidDeviceInfo> Devices(ushort vendorId, ushort usagePage)
    {
        if (!this.IsSupported)
            return [];
        try
        {
            return Directory.GetDirectories(Classes)
                .Order(StringComparer.Ordinal)
                .Select(node => Describe(node, vendorId, usagePage))
                .OfType<HidDeviceInfo>()
                .ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    /// <summary>The device behind a hidraw node, or null when it's another vendor's or its descriptor says another usage page.</summary>
    static HidDeviceInfo? Describe(string node, ushort vendorId, ushort usagePage)
    {
        var uevent = Read(Path.Combine(node, "device", "uevent"));
        if (uevent == null)
            return null;
        var values = Parse(uevent);
        if (!values.TryGetValue("HID_ID", out var id) || ParseId(id) is not { } ids || ids.Vendor != vendorId)
            return null;
        if (!DescribesUsagePage(Path.Combine(node, "device", "report_descriptor"), usagePage))
            return null;
        return new HidDeviceInfo(
            Path.Combine("/dev", Path.GetFileName(node)),
            ids.Vendor,
            ids.Product,
            values.GetValueOrDefault("HID_UNIQ") is { Length: > 0 } serial ? serial : null,
            values.GetValueOrDefault("HID_NAME") is { Length: > 0 } name ? name : null);
    }

    /// <summary>A uevent's lines, KEY=value.</summary>
    internal static Dictionary<string, string> Parse(string uevent) => uevent
        .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .Select(line => line.Split('=', 2))
        .Where(parts => parts.Length == 2)
        .GroupBy(parts => parts[0])
        .ToDictionary(g => g.Key, g => g.First()[1].Trim());

    /// <summary>"0003:0000046D:0000C900" (bus, vendor, product, in hex) as the vendor and product.</summary>
    internal static (ushort Vendor, ushort Product)? ParseId(string hidId)
    {
        var parts = hidId.Split(':');
        if (parts.Length != 3
            || !UInt32.TryParse(parts[1], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var vendor)
            || !UInt32.TryParse(parts[2], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var product))
            return null;
        return ((ushort)vendor, (ushort)product);
    }

    /// <summary>
    /// Whether the report descriptor declares the usage page (its Usage Page item: 0x06 and the page, low byte first).
    /// True when the descriptor can't be read, so a device isn't lost over it.
    /// </summary>
    static bool DescribesUsagePage(string path, ushort usagePage)
    {
        byte[] descriptor;
        try
        {
            descriptor = File.ReadAllBytes(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return true;
        }
        ReadOnlySpan<byte> item = [0x06, (byte)usagePage, (byte)(usagePage >> 8)];
        return descriptor.AsSpan().IndexOf(item) >= 0;
    }

    public void Write(string path, ReadOnlySpan<byte> report)
    {
        if (!path.StartsWith("/dev/hidraw", StringComparison.Ordinal))
            throw new IOException($"No HID device at {path}");
        try
        {
            using var device = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite, bufferSize: 0);
            device.Write(report);
        }
        catch (FileNotFoundException ex)
        {
            throw new IOException("The device isn't plugged in", ex);
        }
    }

    static string? Read(string path)
    {
        try
        {
            return File.ReadAllText(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
