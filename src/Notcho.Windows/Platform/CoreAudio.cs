using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace Notcho.Windows;

/// <summary>
/// Core Audio's COM interfaces (the MMDevice API, endpoint volume and the Sound control panel's IPolicyConfig), declared
/// once for <see cref="WindowsAudioControl"/> and <see cref="WindowsSoundDevices"/> as source-generated COM so they run
/// under NativeAOT (see <see cref="ComInterop"/>). Only the methods Notcho calls are typed; the rest keep their vtable
/// slot. A device or endpoint handed out is a unique wrapper, let go of with <see cref="ComInterop.Release"/>.
/// </summary>
static partial class CoreAudio
{
    public static readonly Guid MMDeviceEnumeratorClass = new("BCDE0395-E52F-467C-8E3D-C4579291692E");
    public static readonly Guid MMDeviceEnumeratorId = new("A95664D2-9614-4F35-A746-DE8DB63617E6");
    public static readonly Guid PolicyConfigClientClass = new("870AF99C-171D-4F9E-AF0D-E63DF40C2BC9");
    public static readonly Guid PolicyConfigId = new("F8679F50-850A-41CF-9C72-430F290290C8");
    public static readonly Guid AudioEndpointVolumeId = new("5CDF2C82-841E-4546-9722-0CF74078229A");
    public static readonly Guid AudioClientId = new("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2");
    public static readonly Guid AudioCaptureClientId = new("C8ADBD64-E71E-48A0-A4DE-185C395CD317");

    /// <summary>A new device enumerator, to be let go of with <see cref="ComInterop.Release"/>.</summary>
    public static IMMDeviceEnumerator NewEnumerator() => ComInterop.Create<IMMDeviceEnumerator>(MMDeviceEnumeratorClass, MMDeviceEnumeratorId);

    /// <summary>The device's volume control, or null when it has none; to be let go of with <see cref="ComInterop.Release"/>.</summary>
    public static IAudioEndpointVolume? Activate(IMMDevice device)
    {
        var iid = AudioEndpointVolumeId;
        return device.Activate(ref iid, ComInterop.ClsCtxAll, IntPtr.Zero, out var activated) == 0
            ? ComInterop.Take<IAudioEndpointVolume>(activated)
            : null;
    }

    internal enum EDataFlow
    {
        Render,
        Capture,
        All
    }

    internal enum ERole
    {
        Console,
        Multimedia,
        Communications
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct PropertyKey
    {
        public Guid FormatId;
        public int PropertyId;
    }

    /// <summary>A PROPVARIANT, as far as a string in it goes: its type, then (on 64-bit, 8 bytes in) the pointer.</summary>
    [StructLayout(LayoutKind.Explicit, Size = 24)]
    internal struct PropVariant
    {
        [FieldOffset(0)] public ushort Type;
        [FieldOffset(8)] public IntPtr Pointer;
    }

    [LibraryImport("ole32.dll")]
    internal static partial int PropVariantClear(ref PropVariant value);

    [GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16)]
    [Guid("A95664D2-9614-4F35-A746-DE8DB63617E6")]
    internal partial interface IMMDeviceEnumerator
    {
        [PreserveSig]
        int EnumAudioEndpoints(EDataFlow dataFlow, int stateMask, [MarshalUsing(typeof(UniqueComInterfaceMarshaller<IMMDeviceCollection>))] out IMMDeviceCollection? devices);

        [PreserveSig]
        int GetDefaultAudioEndpoint(EDataFlow dataFlow, ERole role, [MarshalUsing(typeof(UniqueComInterfaceMarshaller<IMMDevice>))] out IMMDevice? endpoint);

        [PreserveSig]
        int GetDevice(string id, [MarshalUsing(typeof(UniqueComInterfaceMarshaller<IMMDevice>))] out IMMDevice? device);

        [PreserveSig]
        int RegisterEndpointNotificationCallback(IMMNotificationClient client);

        [PreserveSig]
        int UnregisterEndpointNotificationCallback(IMMNotificationClient client);
    }

    [GeneratedComInterface]
    [Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E")]
    internal partial interface IMMDeviceCollection
    {
        [PreserveSig]
        int GetCount(out uint count);

        [PreserveSig]
        int Item(uint index, [MarshalUsing(typeof(UniqueComInterfaceMarshaller<IMMDevice>))] out IMMDevice? device);
    }

    [GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16)]
    [Guid("D666063F-1587-4E43-81F1-B948E807363F")]
    internal partial interface IMMDevice
    {
        /// <summary>The interface asked for, as a pointer this side owns: wrap it with <see cref="ComInterop.Take{T}"/>.</summary>
        [PreserveSig]
        int Activate(ref Guid iid, int clsCtx, IntPtr activationParams, out IntPtr instance);

        [PreserveSig]
        int OpenPropertyStore(int access, [MarshalUsing(typeof(UniqueComInterfaceMarshaller<IPropertyStore>))] out IPropertyStore? properties);

        [PreserveSig]
        int GetId(out string? id);

        [PreserveSig]
        int GetState(out int state);
    }

    [GeneratedComInterface]
    [Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99")]
    internal partial interface IPropertyStore
    {
        [PreserveSig]
        int GetCount(out uint count);

        [PreserveSig]
        int GetAt(uint index, out PropertyKey key);

        [PreserveSig]
        int GetValue(ref PropertyKey key, out PropVariant value);

        [PreserveSig]
        int SetValue(ref PropertyKey key, ref PropVariant value);

        [PreserveSig]
        int Commit();
    }

    [GeneratedComInterface]
    [Guid("5CDF2C82-841E-4546-9722-0CF74078229A")]
    internal partial interface IAudioEndpointVolume
    {
        [PreserveSig]
        int RegisterControlChangeNotify(IAudioEndpointVolumeCallback notify);

        [PreserveSig]
        int UnregisterControlChangeNotify(IAudioEndpointVolumeCallback notify);

        [PreserveSig]
        int GetChannelCount(out uint count);

        [PreserveSig]
        int SetMasterVolumeLevel(float levelDb, ref Guid eventContext);

        [PreserveSig]
        int SetMasterVolumeLevelScalar(float level, ref Guid eventContext);

        [PreserveSig]
        int GetMasterVolumeLevel(out float levelDb);

        [PreserveSig]
        int GetMasterVolumeLevelScalar(out float level);

        [PreserveSig]
        int SetChannelVolumeLevel(uint channel, float levelDb, ref Guid eventContext);

        [PreserveSig]
        int SetChannelVolumeLevelScalar(uint channel, float level, ref Guid eventContext);

        [PreserveSig]
        int GetChannelVolumeLevel(uint channel, out float levelDb);

        [PreserveSig]
        int GetChannelVolumeLevelScalar(uint channel, out float level);

        [PreserveSig]
        int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid eventContext);

        [PreserveSig]
        int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);

        [PreserveSig]
        int GetVolumeStepInfo(out uint step, out uint stepCount);

        [PreserveSig]
        int VolumeStepUp(ref Guid eventContext);

        [PreserveSig]
        int VolumeStepDown(ref Guid eventContext);

        [PreserveSig]
        int QueryHardwareSupport(out uint mask);

        [PreserveSig]
        int GetVolumeRange(out float minDb, out float maxDb, out float incrementDb);
    }

    [GeneratedComInterface]
    [Guid("657804FA-D6AD-4496-8A60-352752AF4F89")]
    internal partial interface IAudioEndpointVolumeCallback
    {
        [PreserveSig]
        int OnNotify(IntPtr notifyData);
    }

    [GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16)]
    [Guid("7991EEC9-7E89-4D85-8390-6C703CEC60C0")]
    internal partial interface IMMNotificationClient
    {
        [PreserveSig]
        int OnDeviceStateChanged(string deviceId, int newState);

        [PreserveSig]
        int OnDeviceAdded(string deviceId);

        [PreserveSig]
        int OnDeviceRemoved(string deviceId);

        [PreserveSig]
        int OnDefaultDeviceChanged(EDataFlow flow, ERole role, string? defaultDeviceId);

        [PreserveSig]
        int OnPropertyValueChanged(string deviceId, PropertyKey key);
    }

    /// <summary>
    /// IPolicyConfig (Windows 7 and later): undocumented, so declared in its vtable order with the methods not used here
    /// left as bare pointers. Only <see cref="SetDefaultEndpoint"/> is called.
    /// </summary>
    [GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16)]
    [Guid("F8679F50-850A-41CF-9C72-430F290290C8")]
    internal partial interface IPolicyConfig
    {
        [PreserveSig]
        int GetMixFormat(string deviceId, out IntPtr format);

        [PreserveSig]
        int GetDeviceFormat(string deviceId, int defaultFormat, out IntPtr format);

        [PreserveSig]
        int ResetDeviceFormat(string deviceId);

        [PreserveSig]
        int SetDeviceFormat(string deviceId, IntPtr endpointFormat, IntPtr mixFormat);

        [PreserveSig]
        int GetProcessingPeriod(string deviceId, int defaultPeriod, out long defaultPeriodOut, out long minimumPeriod);

        [PreserveSig]
        int SetProcessingPeriod(string deviceId, ref long period);

        [PreserveSig]
        int GetShareMode(string deviceId, IntPtr mode);

        [PreserveSig]
        int SetShareMode(string deviceId, IntPtr mode);

        [PreserveSig]
        int GetPropertyValue(string deviceId, int store, IntPtr key, IntPtr value);

        [PreserveSig]
        int SetPropertyValue(string deviceId, int store, IntPtr key, IntPtr value);

        [PreserveSig]
        int SetDefaultEndpoint(string deviceId, ERole role);

        [PreserveSig]
        int SetEndpointVisibility(string deviceId, int visible);
    }
    /// <summary>
    /// A stream to or from an endpoint: for <see cref="WindowsComputerSound"/>, a loopback capture of what the default
    /// output plays. Every method is declared, in order, as the capture uses the last of them.
    /// </summary>
    [GeneratedComInterface]
    [Guid("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2")]
    internal partial interface IAudioClient
    {
        [PreserveSig]
        int Initialize(int shareMode, int streamFlags, long bufferDuration, long periodicity, IntPtr format, IntPtr audioSessionGuid);

        [PreserveSig]
        int GetBufferSize(out uint frames);

        [PreserveSig]
        int GetStreamLatency(out long latency);

        [PreserveSig]
        int GetCurrentPadding(out uint frames);

        [PreserveSig]
        int IsFormatSupported(int shareMode, IntPtr format, out IntPtr closestMatch);

        /// <summary>The engine's own format, a WAVEFORMATEX(TENSIBLE) to free with CoTaskMemFree.</summary>
        [PreserveSig]
        int GetMixFormat(out IntPtr format);

        [PreserveSig]
        int GetDevicePeriod(out long defaultPeriod, out long minimumPeriod);

        [PreserveSig]
        int Start();

        [PreserveSig]
        int Stop();

        [PreserveSig]
        int Reset();

        [PreserveSig]
        int SetEventHandle(IntPtr eventHandle);

        /// <summary>A service of the stream, as a pointer this side owns: wrap it with <see cref="ComInterop.Take{T}"/>.</summary>
        [PreserveSig]
        int GetService(ref Guid iid, out IntPtr service);
    }

    [GeneratedComInterface]
    [Guid("C8ADBD64-E71E-48A0-A4DE-185C395CD317")]
    internal partial interface IAudioCaptureClient
    {
        [PreserveSig]
        int GetBuffer(out IntPtr data, out uint frames, out uint flags, out ulong devicePosition, out ulong performanceCounterPosition);

        [PreserveSig]
        int ReleaseBuffer(uint frames);

        [PreserveSig]
        int GetNextPacketSize(out uint frames);
    }
}
