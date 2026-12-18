using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using Shiny;
using Notcho.Platform;
using static Notcho.Windows.CoreAudio;

namespace Notcho.Windows;

/// <summary>
/// Every active sound endpoint through Core Audio (the MMDevice API): its friendly name from its property store, its level
/// and mute from its IAudioEndpointVolume, and the defaults. Making one the default has no documented API: it goes through
/// IPolicyConfig, the undocumented interface the Sound control panel itself uses (and every tool that switches devices),
/// for the console, multimedia and communications roles at once, as the control panel's Set Default does. Changes are
/// heard from a notification client (devices, defaults) and a volume callback on every endpoint, only while something
/// listens here. Every call is safe on any thread: the MMDevice objects are free-threaded. Source-generated COM
/// (<see cref="CoreAudio"/>), so it runs under NativeAOT.
/// </summary>
[Singleton]
sealed partial class WindowsSoundDevices : ISoundDevices
{
    const int DeviceStateActive = 1;
    const int StgmRead = 0;
    const ushort VtLpwstr = 31;
    /// <summary>PKEY_Device_FriendlyName: "Speakers (Realtek(R) Audio)", as the Sound settings name it.</summary>
    static readonly PropertyKey FriendlyName = new() { FormatId = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), PropertyId = 14 };

    readonly Lock gate = new();
    /// <summary>
    /// Made on first use, which is on a hub thread (the multithreaded apartment), not the UI thread where this singleton may
    /// be built: there, every call from the hub would be marshalled back to the UI thread.
    /// </summary>
    readonly Lazy<IMMDeviceEnumerator> enumerators = new(NewEnumerator);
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
                    ComInterop.Release(device);
                }
            }
        }
        return list;
    }

    public void SetDefault(string id, AudioDirection direction)
    {
        var policy = ComInterop.Create<IPolicyConfig>(PolicyConfigClientClass, PolicyConfigId);
        try
        {
            foreach (var role in new[] { ERole.Console, ERole.Multimedia, ERole.Communications })
                policy.SetDefaultEndpoint(id, role);
        }
        finally
        {
            ComInterop.Release(policy);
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
            ComInterop.Release(collection);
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
            ComInterop.Release(device);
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
            ComInterop.Release(store);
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
            ComInterop.Release(endpoint);
        }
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
                    ComInterop.Release(endpoint);
                }
            }
        }
        finally
        {
            ComInterop.Release(device);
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
                ComInterop.Release(device);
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
            ComInterop.Release(device);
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
        ComInterop.Release(endpoint);
    }

    /// <summary>A level or mute changed on an endpoint, from anywhere. Arrives on an audio thread.</summary>
    [GeneratedComClass]
    internal sealed partial class VolumeCallback(Action changed) : IAudioEndpointVolumeCallback
    {
        public int OnNotify(IntPtr notifyData)
        {
            changed();
            return 0;
        }
    }

    /// <summary>A device came, went, changed state or became a default. Arrives on Windows' notification thread.</summary>
    [GeneratedComClass]
    internal sealed partial class DeviceCallback(Action changed) : IMMNotificationClient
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
