using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using Shiny;
using Notcho.Platform;
using static Notcho.Windows.CoreAudio;

namespace Notcho.Windows;

/// <summary>
/// Core Audio: the default render endpoint's master volume and mute, with a volume callback on it and a
/// notification client that moves the callback when the default device changes (headphones in). Source-generated COM
/// (<see cref="CoreAudio"/>), so it runs under NativeAOT.
/// </summary>
[Singleton]
sealed partial class WindowsAudioControl : IAudioControl
{
    readonly IMMDeviceEnumerator enumerator = NewEnumerator();
    readonly VolumeCallback volumeCallback;
    readonly DeviceCallback deviceCallback;
    IAudioEndpointVolume? endpoint;
    string? endpointId;
    Action? changed;
    bool observing;
    /// <summary>Windows said the default device changed (on its own thread): it's asked for again on the next read.</summary>
    volatile bool defaultChanged = true;

    public WindowsAudioControl()
    {
        this.volumeCallback = new VolumeCallback(() => this.changed?.Invoke());
        this.deviceCallback = new DeviceCallback(() =>
        {
            this.defaultChanged = true;
            this.changed?.Invoke();
        });
    }

    public float? Volume
    {
        get
        {
            // Read after every change, on the main thread: where a new default device gets the callback.
            this.FollowDefaultDevice();
            if (this.endpoint == null)
                return null;
            try
            {
                Marshal.ThrowExceptionForHR(this.endpoint.GetMasterVolumeLevelScalar(out var level));
                return level;
            }
            catch (COMException)
            {
                return null;
            }
        }
    }

    public bool IsMuted
    {
        get
        {
            this.FollowDefaultDevice();
            return this.endpoint != null && this.endpoint.GetMute(out var muted) == 0 && muted;
        }
    }

    public void SetVolume(float value)
    {
        this.FollowDefaultDevice();
        if (this.endpoint == null)
            return;

        value = Math.Clamp(value, 0f, 1f);
        var context = Guid.Empty;
        this.endpoint.SetMasterVolumeLevelScalar(value, ref context);
        if (value > 0 && this.IsMuted)
            this.SetMuted(false);
    }

    public void SetMuted(bool muted)
    {
        this.FollowDefaultDevice();
        var context = Guid.Empty;
        this.endpoint?.SetMute(muted, ref context);
    }

    public void Observe(Action onChange)
    {
        this.changed = onChange;
        // Registered once: a second registration would tell every device change twice.
        if (this.observing)
            return;
        this.observing = true;
        this.enumerator.RegisterEndpointNotificationCallback(this.deviceCallback);
        // The endpoint already held (read before observing) gets its volume callback now.
        this.defaultChanged = true;
        this.ReleaseEndpoint();
        this.FollowDefaultDevice();
    }

    /// <summary>
    /// Moves to the default render endpoint, and its volume callback with it, if it has changed. Observed, the default
    /// device is only asked for again once Windows says it changed, rather than on every read and set; each device
    /// asked for is released, as is an endpoint left behind.
    /// </summary>
    void FollowDefaultDevice()
    {
        if (this.observing && !this.defaultChanged && this.endpoint != null)
            return;
        this.defaultChanged = false;

        IMMDevice? device = null;
        string? id = null;
        try
        {
            try
            {
                if (this.enumerator.GetDefaultAudioEndpoint(EDataFlow.Render, ERole.Multimedia, out device) == 0 && device != null)
                    device.GetId(out id);
            }
            catch (COMException)
            {
            }

            if (id == this.endpointId && this.endpoint != null)
                return;

            this.ReleaseEndpoint();
            this.endpointId = id;
            if (device == null)
                return;

            if (Activate(device) is { } volume)
            {
                this.endpoint = volume;
                if (this.changed != null)
                    volume.RegisterControlChangeNotify(this.volumeCallback);
            }
        }
        finally
        {
            // The endpoint holds its own reference to the device.
            ComInterop.Release(device);
        }
    }

    void ReleaseEndpoint()
    {
        if (this.endpoint == null)
            return;
        try
        {
            this.endpoint.UnregisterControlChangeNotify(this.volumeCallback);
        }
        catch (COMException) { }
        ComInterop.Release(this.endpoint);
        this.endpoint = null;
        this.endpointId = null;
    }

    /// <summary>Volume or mute changed, from the keys, the flyout or the mixer. Arrives on an audio thread.</summary>
    [GeneratedComClass]
    internal sealed partial class VolumeCallback(Action changed) : IAudioEndpointVolumeCallback
    {
        public int OnNotify(IntPtr notifyData)
        {
            changed();
            return 0;
        }
    }

    /// <summary>A new default output device. The reader follows it on the main thread.</summary>
    [GeneratedComClass]
    internal sealed partial class DeviceCallback(Action changed) : IMMNotificationClient
    {
        public int OnDeviceStateChanged(string deviceId, int newState) => 0;
        public int OnDeviceAdded(string deviceId) => 0;
        public int OnDeviceRemoved(string deviceId) => 0;
        public int OnPropertyValueChanged(string deviceId, PropertyKey key) => 0;

        public int OnDefaultDeviceChanged(EDataFlow flow, ERole role, string? defaultDeviceId)
        {
            if (flow == EDataFlow.Render && role == ERole.Multimedia)
                changed();
            return 0;
        }
    }
}
