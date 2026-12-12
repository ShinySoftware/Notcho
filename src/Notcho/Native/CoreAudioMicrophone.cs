using System.Runtime.InteropServices;

namespace Notcho.Native;

/// <summary>
/// CoreAudio: the default input device's mute, for the meeting mute key. A device with a mute of its own (most headsets
/// and interfaces) is muted with it; one without (the built-in microphone) is turned down to nothing and back up to the
/// level it had, which every app hears as silence all the same. Muted here, a new default device (AirPods put in) is
/// muted too, so a meeting doesn't hear you because the microphone changed.
/// </summary>
static unsafe class CoreAudioMicrophone
{
    const string CoreAudioLib = "/System/Library/Frameworks/CoreAudio.framework/CoreAudio";
    const string AudioToolboxLib = "/System/Library/Frameworks/AudioToolbox.framework/AudioToolbox";
    const uint SystemObject = 1;
    /// <summary>Below this a level is nothing: what a microphone turned down to mute it reads.</summary>
    const float Silent = 0.001f;
    /// <summary>The level put back when the one before muting isn't known (Notcho quit while muted).</summary>
    const float DefaultLevel = 0.75f;

    static readonly uint DefaultInputDevice = FourCC("dIn ");
    static readonly uint VirtualMainVolume = FourCC("vmvc");
    static readonly uint Mute = FourCC("mute");
    static readonly uint ScopeGlobal = FourCC("glob");
    static readonly uint ScopeInput = FourCC("inpt");

    [StructLayout(LayoutKind.Sequential)]
    struct PropertyAddress
    {
        public uint Selector;
        public uint Scope;
        public uint Element;
    }

    [DllImport(CoreAudioLib)]
    static extern byte AudioObjectHasProperty(uint objectId, ref PropertyAddress address);

    [DllImport(CoreAudioLib)]
    static extern int AudioObjectIsPropertySettable(uint objectId, ref PropertyAddress address, out byte settable);

    [DllImport(CoreAudioLib)]
    static extern int AudioObjectGetPropertyData(uint objectId, ref PropertyAddress address, uint qualifierSize, IntPtr qualifier, ref uint dataSize, out uint data);

    [DllImport(CoreAudioLib)]
    static extern int AudioObjectSetPropertyData(uint objectId, ref PropertyAddress address, uint qualifierSize, IntPtr qualifier, uint dataSize, ref uint data);

    [DllImport(AudioToolboxLib)]
    static extern int AudioHardwareServiceGetPropertyData(uint objectId, ref PropertyAddress address, uint qualifierSize, IntPtr qualifier, ref uint dataSize, out float data);

    [DllImport(AudioToolboxLib)]
    static extern int AudioHardwareServiceSetPropertyData(uint objectId, ref PropertyAddress address, uint qualifierSize, IntPtr qualifier, uint dataSize, ref float data);

    [DllImport(CoreAudioLib)]
    static extern int AudioObjectAddPropertyListener(uint objectId, ref PropertyAddress address, delegate* unmanaged<uint, uint, PropertyAddress*, IntPtr, int> listener, IntPtr clientData);

    [DllImport(CoreAudioLib)]
    static extern int AudioObjectRemovePropertyListener(uint objectId, ref PropertyAddress address, delegate* unmanaged<uint, uint, PropertyAddress*, IntPtr, int> listener, IntPtr clientData);

    [DllImport(AudioToolboxLib)]
    static extern int AudioHardwareServiceAddPropertyListener(uint objectId, ref PropertyAddress address, delegate* unmanaged<uint, uint, PropertyAddress*, IntPtr, int> listener, IntPtr clientData);

    [DllImport(AudioToolboxLib)]
    static extern int AudioHardwareServiceRemovePropertyListener(uint objectId, ref PropertyAddress address, delegate* unmanaged<uint, uint, PropertyAddress*, IntPtr, int> listener, IntPtr clientData);

    static Action? changed;
    static bool observing;
    static uint observedDevice;
    /// <summary>Notcho muted the microphone and nothing has unmuted it since: a new default device is muted too.</summary>
    static bool held;
    /// <summary>The level a microphone without a mute of its own had before it was turned down, to put back.</summary>
    static float? levelBeforeMute;

    static uint FourCC(string s) => (uint)((s[0] << 24) | (s[1] << 16) | (s[2] << 8) | s[3]);

    static PropertyAddress MuteAddress => new() { Selector = Mute, Scope = ScopeInput, Element = 0 };

    static PropertyAddress VolumeAddress => new() { Selector = VirtualMainVolume, Scope = ScopeInput, Element = 0 };

    static uint Device()
    {
        var address = new PropertyAddress { Selector = DefaultInputDevice, Scope = ScopeGlobal, Element = 0 };
        uint size = sizeof(uint);
        return AudioObjectGetPropertyData(SystemObject, ref address, 0, IntPtr.Zero, ref size, out var device) == 0 ? device : 0;
    }

    /// <summary>The device has a mute of its own that can be set: muted with it rather than turned down.</summary>
    static bool HasMute(uint device)
    {
        var address = MuteAddress;
        return AudioObjectHasProperty(device, ref address) != 0
            && AudioObjectIsPropertySettable(device, ref address, out var settable) == 0
            && settable != 0;
    }

    static float? Level(uint device)
    {
        var address = VolumeAddress;
        uint size = sizeof(float);
        return AudioHardwareServiceGetPropertyData(device, ref address, 0, IntPtr.Zero, ref size, out var level) == 0 ? level : null;
    }

    static void SetLevel(uint device, float level)
    {
        var address = VolumeAddress;
        level = Math.Clamp(level, 0f, 1f);
        AudioHardwareServiceSetPropertyData(device, ref address, 0, IntPtr.Zero, sizeof(float), ref level);
    }

    static bool? IsMuted(uint device)
    {
        if (device == 0)
            return null;
        if (HasMute(device))
        {
            var address = MuteAddress;
            uint size = sizeof(uint);
            return AudioObjectGetPropertyData(device, ref address, 0, IntPtr.Zero, ref size, out var muted) == 0 ? muted != 0 : null;
        }
        // No mute of its own: muted is turned down to nothing. No level either, and there's nothing to mute it with.
        return Level(device) is { } level ? level < Silent : null;
    }

    /// <summary>The default microphone is muted (or turned down to nothing); null when there's none, or no way to mute it.</summary>
    public static bool? IsMuted() => IsMuted(Device());

    public static void SetMuted(bool muted)
    {
        held = muted;
        Apply(Device(), muted);
    }

    static void Apply(uint device, bool muted)
    {
        if (device == 0)
            return;
        if (HasMute(device))
        {
            var address = MuteAddress;
            uint value = muted ? 1u : 0u;
            AudioObjectSetPropertyData(device, ref address, 0, IntPtr.Zero, sizeof(uint), ref value);
            return;
        }

        var level = Level(device);
        if (level == null)
            return;
        if (muted)
        {
            // Turned down already (muted twice): the level from before the first is the one to keep.
            if (level.Value >= Silent)
                levelBeforeMute = level.Value;
            SetLevel(device, 0f);
        }
        else if (level.Value < Silent)
        {
            SetLevel(device, levelBeforeMute is > Silent and var before ? before : DefaultLevel);
            levelBeforeMute = null;
        }
    }

    /// <summary>
    /// Calls <paramref name="onChange"/> when the default input device changes, or its mute or level does: listeners rather
    /// than a poll. It arrives on a CoreAudio thread; the handler hops to the main thread and calls <see cref="Follow"/>.
    /// </summary>
    public static void Observe(Action onChange)
    {
        changed = onChange;
        if (observing)
            return;
        observing = true;
        var address = new PropertyAddress { Selector = DefaultInputDevice, Scope = ScopeGlobal, Element = 0 };
        AudioObjectAddPropertyListener(SystemObject, ref address, &OnPropertyChanged, IntPtr.Zero);
        Follow();
    }

    /// <summary>
    /// Moves the listeners to the default input device if it has changed, muting the new one while Notcho holds the
    /// microphone muted; on the same device, an unmute from elsewhere lets go of that hold.
    /// </summary>
    public static void Follow()
    {
        var device = Device();
        if (device == observedDevice)
        {
            if (held && IsMuted(device) == false)
                held = false;
            return;
        }

        if (observedDevice != 0)
            Listen(observedDevice, false);
        observedDevice = device;
        if (device == 0)
            return;
        Listen(device, true);
        if (held)
        {
            // Another device's level means nothing here.
            levelBeforeMute = null;
            Apply(device, true);
        }
    }

    static void Listen(uint device, bool add)
    {
        var volume = VolumeAddress;
        var mute = MuteAddress;
        if (add)
        {
            AudioHardwareServiceAddPropertyListener(device, ref volume, &OnPropertyChanged, IntPtr.Zero);
            AudioObjectAddPropertyListener(device, ref mute, &OnPropertyChanged, IntPtr.Zero);
        }
        else
        {
            AudioHardwareServiceRemovePropertyListener(device, ref volume, &OnPropertyChanged, IntPtr.Zero);
            AudioObjectRemovePropertyListener(device, ref mute, &OnPropertyChanged, IntPtr.Zero);
        }
    }

    [UnmanagedCallersOnly]
    static int OnPropertyChanged(uint objectId, uint count, PropertyAddress* addresses, IntPtr clientData)
    {
        try
        {
            changed?.Invoke();
        }
        catch
        {
            // Nothing from a callback may escape into native code.
        }
        return 0;
    }
}
