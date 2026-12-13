using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using Shiny;
using Notcho.Platform;

namespace Notcho.Windows;

/// <summary>
/// USB HID devices through SetupAPI and hid.dll, as hidapi's Windows backend does it: every present HID interface from
/// <c>SetupDiGetClassDevs</c>, each opened for nothing but questions to read its vendor and product
/// (<c>HidD_GetAttributes</c>), its usage page (<c>HidP_GetCaps</c>) and its strings, and written to with <c>WriteFile</c>
/// on a handle opened for writing, the report padded to the collection's output report length. Windows gives each
/// top-level collection its own path, so the usage page picks the one a device's commands go to. No permission is needed.
/// </summary>
[Singleton]
sealed partial class WindowsHidDevices : IHidDevices
{
    const int DigcfPresent = 0x02;
    const int DigcfDeviceInterface = 0x10;
    const uint GenericWrite = 0x40000000;
    const uint FileShareRead = 0x01;
    const uint FileShareWrite = 0x02;
    const uint OpenExisting = 3;
    const int HidpStatusSuccess = 0x00110000;
    const int ErrorAccessDenied = 5;
    static readonly IntPtr InvalidHandle = -1;

    public bool IsSupported => true;

    public IReadOnlyList<HidDeviceInfo> Devices(ushort vendorId, ushort usagePage)
    {
        var devices = new List<HidDeviceInfo>();
        HidD_GetHidGuid(out var hidGuid);
        var set = SetupDiGetClassDevsW(ref hidGuid, IntPtr.Zero, IntPtr.Zero, DigcfPresent | DigcfDeviceInterface);
        if (set == IntPtr.Zero || set == InvalidHandle)
            return devices;
        try
        {
            var data = new SpDeviceInterfaceData { Size = Marshal.SizeOf<SpDeviceInterfaceData>() };
            for (uint index = 0; SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref hidGuid, index, ref data); index++)
            {
                var path = DevicePath(set, ref data);
                var device = path == null ? null : Describe(path, vendorId, usagePage);
                if (device != null)
                    devices.Add(device);
            }
        }
        finally
        {
            SetupDiDestroyDeviceInfoList(set);
        }
        return devices;
    }

    /// <summary>An interface's device path, from its detail: a size, then the path as UTF-16 from the fourth byte.</summary>
    static string? DevicePath(IntPtr set, ref SpDeviceInterfaceData data)
    {
        SetupDiGetDeviceInterfaceDetailW(set, ref data, IntPtr.Zero, 0, out var needed, IntPtr.Zero);
        if (needed <= 0)
            return null;
        var detail = Marshal.AllocHGlobal(needed);
        try
        {
            // cbSize is the fixed part's size: 8 on 64-bit (a DWORD and one WCHAR, padded), 6 on 32-bit.
            Marshal.WriteInt32(detail, IntPtr.Size == 8 ? 8 : 6);
            if (!SetupDiGetDeviceInterfaceDetailW(set, ref data, detail, needed, out _, IntPtr.Zero))
                return null;
            return Marshal.PtrToStringUni(detail + 4);
        }
        finally
        {
            Marshal.FreeHGlobal(detail);
        }
    }

    /// <summary>The device at a path, or null when it's another vendor's, another collection, or can't be asked.</summary>
    static HidDeviceInfo? Describe(string path, ushort vendorId, ushort usagePage)
    {
        using var handle = CreateFileW(path, 0, FileShareRead | FileShareWrite, IntPtr.Zero, OpenExisting, 0, IntPtr.Zero);
        if (handle.IsInvalid)
            return null;
        var attributes = new HiddAttributes { Size = Marshal.SizeOf<HiddAttributes>() };
        if (!HidD_GetAttributes(handle, ref attributes) || attributes.VendorId != vendorId)
            return null;
        if (Capabilities(handle) is not { } caps || caps.UsagePage != usagePage)
            return null;
        return new HidDeviceInfo(path, attributes.VendorId, attributes.ProductId, Text(handle, serial: true), Text(handle, serial: false));
    }

    static HidpCaps? Capabilities(SafeFileHandle handle)
    {
        if (!HidD_GetPreparsedData(handle, out var preparsed))
            return null;
        try
        {
            return HidP_GetCaps(preparsed, out var caps) == HidpStatusSuccess ? caps : null;
        }
        finally
        {
            HidD_FreePreparsedData(preparsed);
        }
    }

    static unsafe string? Text(SafeFileHandle handle, bool serial)
    {
        // 126 characters and a terminator: what USB string descriptors can hold.
        var buffer = stackalloc char[127];
        var read = serial ? HidD_GetSerialNumberString(handle, buffer, 254) : HidD_GetProductString(handle, buffer, 254);
        if (!read)
            return null;
        var text = new string(buffer).Trim();
        return text.Length > 0 ? text : null;
    }

    public unsafe void Write(string path, ReadOnlySpan<byte> report)
    {
        using var handle = CreateFileW(path, GenericWrite, FileShareRead | FileShareWrite, IntPtr.Zero, OpenExisting, 0, IntPtr.Zero);
        if (handle.IsInvalid)
            throw Failure(Marshal.GetLastPInvokeError(), "open");

        // WriteFile wants exactly the collection's output report length: the report padded with noughts (or cut) to it.
        var length = Capabilities(handle)?.OutputReportByteLength is { } size and > 0 ? size : report.Length;
        var buffer = new byte[length];
        report[..Math.Min(report.Length, length)].CopyTo(buffer);
        fixed (byte* bytes = buffer)
        {
            if (!WriteFile(handle, bytes, buffer.Length, out var written, IntPtr.Zero) || written != buffer.Length)
                throw Failure(Marshal.GetLastPInvokeError(), "write to");
        }
    }

    static Exception Failure(int error, string doing) => error == ErrorAccessDenied
        ? new UnauthorizedAccessException($"Windows won't let Notcho {doing} the device")
        : new IOException($"Couldn't {doing} the device (error {error})");

    [StructLayout(LayoutKind.Sequential)]
    struct SpDeviceInterfaceData
    {
        public int Size;
        public Guid InterfaceClassGuid;
        public int Flags;
        public IntPtr Reserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct HiddAttributes
    {
        public int Size;
        public ushort VendorId;
        public ushort ProductId;
        public ushort VersionNumber;
    }

    [StructLayout(LayoutKind.Sequential)]
    unsafe struct HidpCaps
    {
        public ushort Usage;
        public ushort UsagePage;
        public ushort InputReportByteLength;
        public ushort OutputReportByteLength;
        public ushort FeatureReportByteLength;
        public fixed ushort Reserved[17];
        public fixed ushort Counts[10];
    }

    [LibraryImport("hid.dll")]
    private static partial void HidD_GetHidGuid(out Guid hidGuid);

    [LibraryImport("hid.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool HidD_GetAttributes(SafeFileHandle device, ref HiddAttributes attributes);

    [LibraryImport("hid.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool HidD_GetPreparsedData(SafeFileHandle device, out IntPtr preparsed);

    [LibraryImport("hid.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool HidD_FreePreparsedData(IntPtr preparsed);

    [LibraryImport("hid.dll")]
    private static partial int HidP_GetCaps(IntPtr preparsed, out HidpCaps caps);

    [LibraryImport("hid.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool HidD_GetSerialNumberString(SafeFileHandle device, char* buffer, int length);

    [LibraryImport("hid.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool HidD_GetProductString(SafeFileHandle device, char* buffer, int length);

    [LibraryImport("setupapi.dll", SetLastError = true)]
    private static partial IntPtr SetupDiGetClassDevsW(ref Guid classGuid, IntPtr enumerator, IntPtr parent, int flags);

    [LibraryImport("setupapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetupDiEnumDeviceInterfaces(IntPtr set, IntPtr deviceInfo, ref Guid classGuid, uint index, ref SpDeviceInterfaceData data);

    [LibraryImport("setupapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetupDiGetDeviceInterfaceDetailW(IntPtr set, ref SpDeviceInterfaceData data, IntPtr detail, int detailSize, out int requiredSize, IntPtr deviceInfo);

    [LibraryImport("setupapi.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetupDiDestroyDeviceInfoList(IntPtr set);

    [LibraryImport("kernel32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial SafeFileHandle CreateFileW(string fileName, uint access, uint share, IntPtr security, uint creation, uint flags, IntPtr template);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool WriteFile(SafeFileHandle file, byte* buffer, int length, out int written, IntPtr overlapped);
}
