using System.Runtime.InteropServices;
using Shiny;
using Notcho.Platform;

namespace Notcho.Windows;

/// <summary>
/// Every active sound endpoint through Core Audio (the MMDevice API): its friendly name from its property store, its level
/// and mute from its IAudioEndpointVolume, and the defaults. Making one the default has no documented API: it goes through
/// IPolicyConfig, the undocumented interface the Sound control panel itself uses (and every tool that switches devices),
/// for the console, multimedia and communications roles at once, as the control panel's Set Default does. Changes are
/// heard from a notification client (devices, defaults) and a volume callback on every endpoint, only while something
/// listens here. Every call is safe on any thread: the MMDevice objects are free-threaded.
/// </summary>
[Singleton]
sealed class WindowsSoundDevices : ISoundDevices
{
    const int ClsCtxAll = 23;
    const int DeviceStateActive = 1;
    const int StgmRead = 0;
    const ushort VtLpwstr = 31;
    static readonly Guid AudioEndpointVolumeId = typeof(IAudioEndpointVolume).GUID;
    /// <summary>PKEY_Device_FriendlyName: "Speakers (Realtek(R) Audio)", as the Sound settings name it.</summary>
    static readonly PropertyKey FriendlyName = new() { FormatId = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), PropertyId = 14 };

    readonly Lock gate = new();
    /// <summary>
    /// Made on first use, which is on a hub thread (the multithreaded apartment), not the UI thread where this singleton may
    /// be built: there, every call from the hub would be marshalled back to the UI thread.
    /// </summary>
    readonly Lazy<IMMDeviceEnumerator> enumerators = new(() => (IMMDeviceEnumerator)new MMDeviceEnumerator());
    readonly DeviceCallback deviceCallback;
    readonly VolumeCallback volumeCallback;
    /// <summary>The endpoints with the volume callback on them while listening, by id.</summary>
    readonly Dictionary<string, IAudioEndpointVolume> listened = [];
    EventHandler? changed;

    public WindowsSoundDevices()
    {
        this.volumeCallback = new VolumeCallback(this.Raise);
        this.deviceCallback = new DeviceCallback(() =>
        {
            // A device came, went or became the default: the volume callbacks follow, off Windows' notification thread.
            ThreadPool.QueueUserWorkItem(_ =>
            {
                lock (this.gate)
                {
                    if (this.changed != null)
                        this.Resync();
                }
                this.Raise();
            });
        });
    }

    public bool IsSupported => true;

    public IReadOnlyList<SoundDeviceInfo> Devices()
    {
        var list = new List<SoundDeviceInfo>();
        foreach (var direction in new[] { AudioDirection.Output, AudioDirection.Input })
        {
            var defaultId = this.DefaultId(direction);
            foreach (var device in this.Active(direction))
            {
                try
                {
                    if (device.GetId(out var id) == 0 && id != null)
                    {
                        var (volume, muted) = Level(device);
                        list.Add(new SoundDeviceInfo(id, Name(device) ?? id, direction, id == defaultId, volume, volume != null, muted));
                    }
                }
                finally
                {
                    Marshal.ReleaseComObject(device);
                }
            }
        }
        return list;
    }

    public void SetDefault(string id, AudioDirection direction)
    {
        var policy = (IPolicyConfig)new PolicyConfigClient();
        try
        {
            foreach (var role in new[] { ERole.Console, ERole.Multimedia, ERole.Communications })
                policy.SetDefaultEndpoint(id, role);
        }
        finally
        {
            Marshal.ReleaseComObject(policy);
        }
    }

    public void SetVolume(string id, AudioDirection direction, float volume)
        => this.WithVolume(id, endpoint =>
        {
            var context = Guid.Empty;
            endpoint.SetMasterVolumeLevelScalar(Math.Clamp(volume, 0f, 1f), ref context);
        });

    public void SetMuted(string id, AudioDirection direction, bool muted)
        => this.WithVolume(id, endpoint =>
        {
            var context = Guid.Empty;
            endpoint.SetMute(muted, ref context);
        });

    public event EventHandler? Changed
    {
        add
        {
            lock (this.gate)
            {
                var first = this.changed == null;
                this.changed += value;
                if (first && this.changed != null)
                {
                    this.Enumerator.RegisterEndpointNotificationCallback(this.deviceCallback);
                    this.Resync();
                }
            }
        }
        remove
        {
            lock (this.gate)
            {
                this.changed -= value;
                if (this.changed != null)
                    return;
                this.Enumerator.UnregisterEndpointNotificationCallback(this.deviceCallback);
                foreach (var endpoint in this.listened.Values)
                    Release(endpoint, this.volumeCallback);
                this.listened.Clear();
            }
        }
    }

    IMMDeviceEnumerator Enumerator => this.enumerators.Value;

    void Raise() => this.changed?.Invoke(this, EventArgs.Empty);

    /// <summary>The active endpoints one way, each to be released by the caller.</summary>
    List<IMMDevice> Active(AudioDirection direction)
    {
        var devices = new List<IMMDevice>();
        if (this.Enumerator.EnumAudioEndpoints(Flow(direction), DeviceStateActive, out var collection) != 0 || collection == null)
            return devices;
        try
        {
            if (collection.GetCount(out var count) != 0)
                return devices;
            for (uint i = 0; i < count; i++)
            {
                if (collection.Item(i, out var device) == 0 && device != null)
                    devices.Add(device);
            }
        }
        finally
        {
            Marshal.ReleaseComObject(collection);
        }
        return devices;
    }

    string? DefaultId(AudioDirection direction)
    {
        if (this.Enumerator.GetDefaultAudioEndpoint(Flow(direction), ERole.Multimedia, out var device) != 0 || device == null)
            return null;
        try
        {
            return device.GetId(out var id) == 0 ? id : null;
        }
        finally
        {
            Marshal.ReleaseComObject(device);
        }
    }

    static EDataFlow Flow(AudioDirection direction) => direction == AudioDirection.Output ? EDataFlow.Render : EDataFlow.Capture;

    /// <summary>The endpoint's friendly name, from its property store.</summary>
    static string? Name(IMMDevice device)
    {
        if (device.OpenPropertyStore(StgmRead, out var store) != 0 || store == null)
            return null;
        try
        {
            var key = FriendlyName;
            if (store.GetValue(ref key, out var value) != 0)
                return null;
            try
            {
                return value.Type == VtLpwstr ? Marshal.PtrToStringUni(value.Pointer) : null;
            }
            finally
            {
                PropVariantClear(ref value);
            }
        }
        finally
        {
            Marshal.ReleaseComObject(store);
        }
    }

    /// <summary>The endpoint's level and mute; no level when it has no volume control at all.</summary>
    static (float? Volume, bool Muted) Level(IMMDevice device)
    {
        if (Activate(device) is not { } endpoint)
            return (null, false);
        try
        {
            var volume = endpoint.GetMasterVolumeLevelScalar(out var level) == 0 ? level : (float?)null;
            var muted = endpoint.GetMute(out var mute) == 0 && mute;
            return (volume, muted);
        }
        finally
        {
            Marshal.ReleaseComObject(endpoint);
        }
    }

    static IAudioEndpointVolume? Activate(IMMDevice device)
    {
        var iid = AudioEndpointVolumeId;
        if (device.Activate(ref iid, ClsCtxAll, IntPtr.Zero, out var activated) == 0 && activated is IAudioEndpointVolume volume)
            return volume;
        if (activated != null && Marshal.IsComObject(activated))
            Marshal.ReleaseComObject(activated);
        return null;
    }

    /// <summary>Runs something on the endpoint with this id, if it's still there.</summary>
    void WithVolume(string id, Action<IAudioEndpointVolume> act)
    {
        if (this.Enumerator.GetDevice(id, out var device) != 0 || device == null)
            return;
        try
        {
            if (Activate(device) is { } endpoint)
            {
                try
                {
                    act(endpoint);
                }
                finally
                {
                    Marshal.ReleaseComObject(endpoint);
                }
            }
        }
        finally
        {
            Marshal.ReleaseComObject(device);
        }
    }

    /// <summary>The volume callback on every active endpoint, and off the ones that went. Under the gate.</summary>
    void Resync()
    {
        var now = new Dictionary<string, IMMDevice>();
        foreach (var device in this.Active(AudioDirection.Output).Concat(this.Active(AudioDirection.Input)))
        {
            if (device.GetId(out var id) == 0 && id != null && !now.ContainsKey(id))
                now[id] = device;
            else
                Marshal.ReleaseComObject(device);
        }
        foreach (var gone in this.listened.Keys.Where(id => !now.ContainsKey(id)).ToList())
        {
            Release(this.listened[gone], this.volumeCallback);
            this.listened.Remove(gone);
        }
        foreach (var (id, device) in now)
        {
            if (!this.listened.ContainsKey(id) && Activate(device) is { } endpoint)
            {
                endpoint.RegisterControlChangeNotify(this.volumeCallback);
                this.listened[id] = endpoint;
            }
            Marshal.ReleaseComObject(device);
        }
    }

    static void Release(IAudioEndpointVolume endpoint, VolumeCallback callback)
    {
        try
        {
            endpoint.UnregisterControlChangeNotify(callback);
        }
        catch (COMException)
        {
            // The device went first.
        }
        Marshal.ReleaseComObject(endpoint);
    }

    // ---------------------------------------------------------------------------------------------
    // COM
    // ---------------------------------------------------------------------------------------------

    [DllImport("ole32.dll")]
    static extern int PropVariantClear(ref PropVariant value);

    enum EDataFlow
    {
        Render,
        Capture,
        All
    }

    enum ERole
    {
        Console,
        Multimedia,
        Communications
    }

    [StructLayout(LayoutKind.Sequential)]
    struct PropertyKey
    {
        public Guid FormatId;
        public int PropertyId;
    }

    /// <summary>A PROPVARIANT, as far as a string in it goes: its type, then (on 64-bit, 8 bytes in) the pointer.</summary>
    [StructLayout(LayoutKind.Explicit, Size = 24)]
    struct PropVariant
    {
        [FieldOffset(0)] public ushort Type;
        [FieldOffset(8)] public IntPtr Pointer;
    }

    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    class MMDeviceEnumerator;

    [ComImport, Guid("870AF99C-171D-4F9E-AF0D-E63DF40C2BC9")]
    class PolicyConfigClient;

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(EDataFlow dataFlow, int stateMask, out IMMDeviceCollection devices);
        [PreserveSig] int GetDefaultAudioEndpoint(EDataFlow dataFlow, ERole role, out IMMDevice endpoint);
        [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice device);
        [PreserveSig] int RegisterEndpointNotificationCallback(IMMNotificationClient client);
        [PreserveSig] int UnregisterEndpointNotificationCallback(IMMNotificationClient client);
    }

    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceCollection
    {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int Item(uint index, out IMMDevice device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid iid, int clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object instance);
        [PreserveSig] int OpenPropertyStore(int access, out IPropertyStore properties);
        [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
        [PreserveSig] int GetState(out int state);
    }

    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IPropertyStore
    {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int GetAt(uint index, out PropertyKey key);
        [PreserveSig] int GetValue(ref PropertyKey key, out PropVariant value);
        [PreserveSig] int SetValue(ref PropertyKey key, ref PropVariant value);
        [PreserveSig] int Commit();
    }

    [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioEndpointVolume
    {
        [PreserveSig] int RegisterControlChangeNotify(IAudioEndpointVolumeCallback notify);
        [PreserveSig] int UnregisterControlChangeNotify(IAudioEndpointVolumeCallback notify);
        [PreserveSig] int GetChannelCount(out uint count);
        [PreserveSig] int SetMasterVolumeLevel(float levelDb, ref Guid eventContext);
        [PreserveSig] int SetMasterVolumeLevelScalar(float level, ref Guid eventContext);
        [PreserveSig] int GetMasterVolumeLevel(out float levelDb);
        [PreserveSig] int GetMasterVolumeLevelScalar(out float level);
        [PreserveSig] int SetChannelVolumeLevel(uint channel, float levelDb, ref Guid eventContext);
        [PreserveSig] int SetChannelVolumeLevelScalar(uint channel, float level, ref Guid eventContext);
        [PreserveSig] int GetChannelVolumeLevel(uint channel, out float levelDb);
        [PreserveSig] int GetChannelVolumeLevelScalar(uint channel, out float level);
        [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid eventContext);
        [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
        [PreserveSig] int GetVolumeStepInfo(out uint step, out uint stepCount);
        [PreserveSig] int VolumeStepUp(ref Guid eventContext);
        [PreserveSig] int VolumeStepDown(ref Guid eventContext);
        [PreserveSig] int QueryHardwareSupport(out uint mask);
        [PreserveSig] int GetVolumeRange(out float minDb, out float maxDb, out float incrementDb);
    }

    [ComImport, Guid("657804FA-D6AD-4496-8A60-352752AF4F89"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioEndpointVolumeCallback
    {
        [PreserveSig] int OnNotify(IntPtr notifyData);
    }

    [ComImport, Guid("7991EEC9-7E89-4D85-8390-6C703CEC60C0"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMNotificationClient
    {
        [PreserveSig] int OnDeviceStateChanged([MarshalAs(UnmanagedType.LPWStr)] string deviceId, int newState);
        [PreserveSig] int OnDeviceAdded([MarshalAs(UnmanagedType.LPWStr)] string deviceId);
        [PreserveSig] int OnDeviceRemoved([MarshalAs(UnmanagedType.LPWStr)] string deviceId);
        [PreserveSig] int OnDefaultDeviceChanged(EDataFlow flow, ERole role, [MarshalAs(UnmanagedType.LPWStr)] string? defaultDeviceId);
        [PreserveSig] int OnPropertyValueChanged([MarshalAs(UnmanagedType.LPWStr)] string deviceId, PropertyKey key);
    }

    /// <summary>
    /// IPolicyConfig (Windows 7 and later): undocumented, so declared in its vtable order with the methods not used here
    /// left as bare pointers. Only <see cref="SetDefaultEndpoint"/> is called.
    /// </summary>
    [ComImport, Guid("F8679F50-850A-41CF-9C72-430F290290C8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IPolicyConfig
    {
        [PreserveSig] int GetMixFormat([MarshalAs(UnmanagedType.LPWStr)] string deviceId, out IntPtr format);
        [PreserveSig] int GetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string deviceId, int defaultFormat, out IntPtr format);
        [PreserveSig] int ResetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string deviceId);
        [PreserveSig] int SetDeviceFormat([MarshalAs(UnmanagedType.LPWStr)] string deviceId, IntPtr endpointFormat, IntPtr mixFormat);
        [PreserveSig] int GetProcessingPeriod([MarshalAs(UnmanagedType.LPWStr)] string deviceId, int defaultPeriod, out long defaultPeriodOut, out long minimumPeriod);
        [PreserveSig] int SetProcessingPeriod([MarshalAs(UnmanagedType.LPWStr)] string deviceId, ref long period);
        [PreserveSig] int GetShareMode([MarshalAs(UnmanagedType.LPWStr)] string deviceId, IntPtr mode);
        [PreserveSig] int SetShareMode([MarshalAs(UnmanagedType.LPWStr)] string deviceId, IntPtr mode);
        [PreserveSig] int GetPropertyValue([MarshalAs(UnmanagedType.LPWStr)] string deviceId, int store, IntPtr key, IntPtr value);
        [PreserveSig] int SetPropertyValue([MarshalAs(UnmanagedType.LPWStr)] string deviceId, int store, IntPtr key, IntPtr value);
        [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string deviceId, ERole role);
        [PreserveSig] int SetEndpointVisibility([MarshalAs(UnmanagedType.LPWStr)] string deviceId, int visible);
    }

    /// <summary>A level or mute changed on an endpoint, from anywhere. Arrives on an audio thread.</summary>
    [ComVisible(true)]
    sealed class VolumeCallback(Action changed) : IAudioEndpointVolumeCallback
    {
        public int OnNotify(IntPtr notifyData)
        {
            changed();
            return 0;
        }
    }

    /// <summary>A device came, went, changed state or became a default. Arrives on Windows' notification thread.</summary>
    [ComVisible(true)]
    sealed class DeviceCallback(Action changed) : IMMNotificationClient
    {
        public int OnDeviceStateChanged(string deviceId, int newState)
        {
            changed();
            return 0;
        }

        public int OnDeviceAdded(string deviceId)
        {
            changed();
            return 0;
        }

        public int OnDeviceRemoved(string deviceId)
        {
            changed();
            return 0;
        }

        public int OnDefaultDeviceChanged(EDataFlow flow, ERole role, string? defaultDeviceId)
        {
            // One per role; the multimedia one is the default shown.
            if (role == ERole.Multimedia)
                changed();
            return 0;
        }

        /// <summary>Property changes (a renamed device among them) come often and mostly mean nothing here.</summary>
        public int OnPropertyValueChanged(string deviceId, PropertyKey key) => 0;
    }
}
