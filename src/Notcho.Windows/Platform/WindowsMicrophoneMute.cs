using System.Runtime.InteropServices;
using Shiny;
using Notcho.Platform;

namespace Notcho.Windows;

/// <summary>
/// Core Audio: the default capture endpoints' mute, through IAudioEndpointVolume.SetMute, which every app hears as
/// silence. Windows has two defaults for recording (the default device, and the default communications device that
/// meeting apps use), and both are muted together when they differ. Muted here, a new default device (a headset plugged
/// in) is muted too, so a meeting doesn't hear you because the microphone changed.
/// </summary>
[Singleton]
sealed class WindowsMicrophoneMute : IMicrophoneMute
{
    static readonly Guid AudioEndpointVolumeId = typeof(IAudioEndpointVolume).GUID;
    const int ClsCtxAll = 23;
    const uint MbOk = 0x0;
    const uint MbIconAsterisk = 0x40;

    readonly IMMDeviceEnumerator enumerator = (IMMDeviceEnumerator)new MMDeviceEnumerator();
    readonly VolumeCallback volumeCallback;
    readonly DeviceCallback deviceCallback;
    /// <summary>The default capture endpoints held now, by id: the default device and the communications one, once each.</summary>
    readonly Dictionary<string, IAudioEndpointVolume> endpoints = [];
    EventHandler? changed;
    bool observing;
    /// <summary>Windows said a default capture device changed (on its own thread): they're asked for again on the next read.</summary>
    volatile bool defaultChanged = true;
    /// <summary>Notcho muted the microphone and nothing has unmuted it since: a new default device is muted too.</summary>
    bool held;

    public WindowsMicrophoneMute()
    {
        this.volumeCallback = new VolumeCallback(() => this.changed?.Invoke(this, EventArgs.Empty));
        this.deviceCallback = new DeviceCallback(() =>
        {
            this.defaultChanged = true;
            this.changed?.Invoke(this, EventArgs.Empty);
        });
    }

    public bool? IsMuted
    {
        get
        {
            this.Follow();
            if (this.endpoints.Count == 0)
                return null;
            var muted = this.endpoints.Values.All(e => e.GetMute(out var m) == 0 && m);
            // Unmuted from elsewhere (the sound settings, a headset's button): a new device isn't muted for it any more.
            if (!muted)
                this.held = false;
            return muted;
        }
    }

    public void SetMuted(bool muted)
    {
        this.held = muted;
        this.Follow();
        this.Apply(muted);
    }

    public event EventHandler? Changed
    {
        add
        {
            this.changed += value;
            // Registered once: a second registration would tell every device change twice.
            if (this.observing)
                return;
            this.observing = true;
            this.enumerator.RegisterEndpointNotificationCallback(this.deviceCallback);
            // The endpoints already held (read before observing) get their volume callbacks now.
            this.defaultChanged = true;
            this.ReleaseEndpoints();
            this.Follow();
        }
        remove => this.changed -= value;
    }

    public void PlayCue(bool muted) => MessageBeep(muted ? MbOk : MbIconAsterisk);

    void Apply(bool muted)
    {
        var context = Guid.Empty;
        foreach (var endpoint in this.endpoints.Values)
            endpoint.SetMute(muted, ref context);
    }

    /// <summary>
    /// Moves to the default capture endpoints, and their callbacks with them, if they have changed, muting a new one
    /// while Notcho holds the microphone muted. Observed, they're only asked for again once Windows says they changed.
    /// </summary>
    void Follow()
    {
        if (this.observing && !this.defaultChanged && this.endpoints.Count > 0)
            return;
        this.defaultChanged = false;

        var ids = new[] { ERole.Console, ERole.Communications }
            .Select(this.DefaultId)
            .OfType<string>()
            .Distinct()
            .ToList();
        if (ids.Count == this.endpoints.Count && ids.All(this.endpoints.ContainsKey))
            return;

        this.ReleaseEndpoints();
        foreach (var id in ids)
        {
            var endpoint = this.Activate(id);
            if (endpoint != null)
                this.endpoints[id] = endpoint;
        }
        if (this.held)
            this.Apply(true);
    }

    string? DefaultId(ERole role)
    {
        IMMDevice? device = null;
        try
        {
            if (this.enumerator.GetDefaultAudioEndpoint(EDataFlow.Capture, role, out device) != 0 || device == null)
                return null;
            return device.GetId(out var id) == 0 ? id : null;
        }
        catch (COMException)
        {
            return null;
        }
        finally
        {
            if (device != null)
                Marshal.ReleaseComObject(device);
        }
    }

    IAudioEndpointVolume? Activate(string id)
    {
        IMMDevice? device = null;
        try
        {
            if (this.enumerator.GetDevice(id, out device) != 0 || device == null)
                return null;
            var iid = AudioEndpointVolumeId;
            if (device.Activate(ref iid, ClsCtxAll, IntPtr.Zero, out var activated) == 0 && activated is IAudioEndpointVolume volume)
            {
                if (this.observing)
                    volume.RegisterControlChangeNotify(this.volumeCallback);
                return volume;
            }
            if (activated != null && Marshal.IsComObject(activated))
                Marshal.ReleaseComObject(activated);
            return null;
        }
        catch (COMException)
        {
            return null;
        }
        finally
        {
            // The endpoint holds its own reference to the device.
            if (device != null)
                Marshal.ReleaseComObject(device);
        }
    }

    void ReleaseEndpoints()
    {
        foreach (var endpoint in this.endpoints.Values)
        {
            try
            {
                endpoint.UnregisterControlChangeNotify(this.volumeCallback);
            }
            catch (COMException) { }
            Marshal.ReleaseComObject(endpoint);
        }
        this.endpoints.Clear();
    }

    [DllImport("user32.dll")]
    static extern bool MessageBeep(uint type);

    // ---------------------------------------------------------------------------------------------
    // COM (as WindowsAudioControl declares it, for the capture side)
    // ---------------------------------------------------------------------------------------------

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

    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    class MMDeviceEnumerator;

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(EDataFlow dataFlow, int stateMask, out IntPtr devices);
        [PreserveSig] int GetDefaultAudioEndpoint(EDataFlow dataFlow, ERole role, out IMMDevice endpoint);
        [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice device);
        [PreserveSig] int RegisterEndpointNotificationCallback(IMMNotificationClient client);
        [PreserveSig] int UnregisterEndpointNotificationCallback(IMMNotificationClient client);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid iid, int clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object instance);
        [PreserveSig] int OpenPropertyStore(int access, out IntPtr properties);
        [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
        [PreserveSig] int GetState(out int state);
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

    /// <summary>Mute changed, from the sound settings, a headset or another app. Arrives on an audio thread.</summary>
    [ComVisible(true)]
    sealed class VolumeCallback(Action changed) : IAudioEndpointVolumeCallback
    {
        public int OnNotify(IntPtr notifyData)
        {
            changed();
            return 0;
        }
    }

    /// <summary>A new default capture device, for recording or for calls. The reader follows it on the main thread.</summary>
    [ComVisible(true)]
    sealed class DeviceCallback(Action changed) : IMMNotificationClient
    {
        public int OnDeviceStateChanged(string deviceId, int newState) => 0;
        public int OnDeviceAdded(string deviceId) => 0;
        public int OnDeviceRemoved(string deviceId) => 0;
        public int OnPropertyValueChanged(string deviceId, PropertyKey key) => 0;

        public int OnDefaultDeviceChanged(EDataFlow flow, ERole role, string? defaultDeviceId)
        {
            if (flow == EDataFlow.Capture)
                changed();
            return 0;
        }
    }
}
