using System.Runtime.InteropServices;
using Foundation;
using ObjCRuntime;
using Notcho.Platform;

namespace Notcho.Native;

/// <summary>
/// CoreAudio: every sound device, each way it goes (a headset is an output and an input), with its name, level and mute,
/// the defaults, and word when any of it changes. The phone's Sound page. A device is named by its UID, which stays the
/// same while it's plugged in and across launches, where its object id may not. Every call here is safe on any thread.
/// </summary>
static unsafe class CoreAudioDevices
{
    const string CoreAudioLib = "/System/Library/Frameworks/CoreAudio.framework/CoreAudio";
    const string AudioToolboxLib = "/System/Library/Frameworks/AudioToolbox.framework/AudioToolbox";
    const uint SystemObject = 1;

    static readonly uint Devices = FourCC("dev#");
    static readonly uint DefaultInputDevice = FourCC("dIn ");
    static readonly uint DefaultOutputDevice = FourCC("dOut");
    static readonly uint DeviceUid = FourCC("uid ");
    static readonly uint ObjectName = FourCC("lnam");
    static readonly uint Streams = FourCC("stm#");
    static readonly uint IsHidden = FourCC("hidn");
    static readonly uint VirtualMainVolume = FourCC("vmvc");
    static readonly uint Mute = FourCC("mute");
    static readonly uint ScopeGlobal = FourCC("glob");
    static readonly uint ScopeInput = FourCC("inpt");
    static readonly uint ScopeOutput = FourCC("outp");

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
    static extern int AudioObjectGetPropertyDataSize(uint objectId, ref PropertyAddress address, uint qualifierSize, IntPtr qualifier, out uint dataSize);

    [DllImport(CoreAudioLib)]
    static extern int AudioObjectGetPropertyData(uint objectId, ref PropertyAddress address, uint qualifierSize, IntPtr qualifier, ref uint dataSize, void* data);

    [DllImport(CoreAudioLib)]
    static extern int AudioObjectSetPropertyData(uint objectId, ref PropertyAddress address, uint qualifierSize, IntPtr qualifier, uint dataSize, void* data);

    // The "virtual main" volume is a property the AudioHardwareService layer makes over a device's channels, so it works on
    // devices that only have a level per channel (the built-in speakers and microphone).
    [DllImport(AudioToolboxLib)]
    static extern byte AudioHardwareServiceHasProperty(uint objectId, ref PropertyAddress address);

    [DllImport(AudioToolboxLib)]
    static extern int AudioHardwareServiceIsPropertySettable(uint objectId, ref PropertyAddress address, out byte settable);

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

    static readonly Lock gate = new();
    /// <summary>The devices with listeners on them now, so a device that comes gets them and one that went has them taken off.</summary>
    static readonly HashSet<uint> listened = [];
    static Action? changed;
    /// <summary>A resync of the listeners is waiting to run, so a burst of callbacks queues one.</summary>
    static int resyncQueued;

    static uint FourCC(string s) => (uint)((s[0] << 24) | (s[1] << 16) | (s[2] << 8) | s[3]);

    static PropertyAddress Address(uint selector, uint scope) => new() { Selector = selector, Scope = scope, Element = 0 };

    static uint Scope(AudioDirection direction) => direction == AudioDirection.Output ? ScopeOutput : ScopeInput;

    /// <summary>Every device's object id, hidden ones too.</summary>
    static uint[] DeviceIds()
    {
        var address = Address(Devices, ScopeGlobal);
        if (AudioObjectGetPropertyDataSize(SystemObject, ref address, 0, IntPtr.Zero, out var size) != 0 || size == 0)
            return [];
        var ids = new uint[size / sizeof(uint)];
        fixed (uint* data = ids)
        {
            if (AudioObjectGetPropertyData(SystemObject, ref address, 0, IntPtr.Zero, ref size, data) != 0)
                return [];
        }
        return ids[..(int)(size / sizeof(uint))];
    }

    static uint Default(AudioDirection direction)
    {
        var address = Address(direction == AudioDirection.Output ? DefaultOutputDevice : DefaultInputDevice, ScopeGlobal);
        uint size = sizeof(uint);
        uint device = 0;
        return AudioObjectGetPropertyData(SystemObject, ref address, 0, IntPtr.Zero, ref size, &device) == 0 ? device : 0;
    }

    /// <summary>A string property, which CoreAudio hands over retained: released here once read.</summary>
    static string? Text(uint device, uint selector)
    {
        var address = Address(selector, ScopeGlobal);
        uint size = (uint)IntPtr.Size;
        IntPtr value = IntPtr.Zero;
        if (AudioObjectGetPropertyData(device, ref address, 0, IntPtr.Zero, ref size, &value) != 0 || value == IntPtr.Zero)
            return null;
        using var text = Runtime.GetNSObject<NSString>(value, true);
        return text?.ToString();
    }

    static bool Hidden(uint device)
    {
        var address = Address(IsHidden, ScopeGlobal);
        if (AudioObjectHasProperty(device, ref address) == 0)
            return false;
        uint size = sizeof(uint);
        uint hidden = 0;
        return AudioObjectGetPropertyData(device, ref address, 0, IntPtr.Zero, ref size, &hidden) == 0 && hidden != 0;
    }

    /// <summary>The device has streams that way: it plays (output) or records (input).</summary>
    static bool Goes(uint device, AudioDirection direction)
    {
        var address = Address(Streams, Scope(direction));
        return AudioObjectGetPropertyDataSize(device, ref address, 0, IntPtr.Zero, out var size) == 0 && size > 0;
    }

    static float? Volume(uint device, AudioDirection direction)
    {
        var address = Address(VirtualMainVolume, Scope(direction));
        if (AudioHardwareServiceHasProperty(device, ref address) == 0)
            return null;
        uint size = sizeof(float);
        return AudioHardwareServiceGetPropertyData(device, ref address, 0, IntPtr.Zero, ref size, out var volume) == 0 ? volume : null;
    }

    /// <summary>The device has a mute of its own that can be set, that way.</summary>
    static bool CanMute(uint device, AudioDirection direction)
    {
        var address = Address(Mute, Scope(direction));
        return AudioObjectHasProperty(device, ref address) != 0
            && AudioObjectIsPropertySettable(device, ref address, out var settable) == 0
            && settable != 0;
    }

    static bool Muted(uint device, AudioDirection direction)
    {
        var address = Address(Mute, Scope(direction));
        uint size = sizeof(uint);
        uint muted = 0;
        return AudioObjectGetPropertyData(device, ref address, 0, IntPtr.Zero, ref size, &muted) == 0 && muted != 0;
    }

    /// <summary>Every device people see in System Settings ▸ Sound, each way it goes.</summary>
    public static IReadOnlyList<SoundDeviceInfo> List()
    {
        var output = Default(AudioDirection.Output);
        var input = Default(AudioDirection.Input);
        var list = new List<SoundDeviceInfo>();
        foreach (var device in DeviceIds().Where(d => !Hidden(d)))
        {
            var uid = Text(device, DeviceUid);
            if (uid != null)
            {
                var name = Text(device, ObjectName) is { Length: > 0 } named ? named : uid;
                foreach (var direction in new[] { AudioDirection.Output, AudioDirection.Input }.Where(d => Goes(device, d)))
                {
                    var canMute = CanMute(device, direction);
                    var isDefault = device == (direction == AudioDirection.Output ? output : input);
                    list.Add(new SoundDeviceInfo(uid, name, direction, isDefault, Volume(device, direction), canMute, canMute && Muted(device, direction)));
                }
            }
        }
        return list;
    }

    /// <summary>The object id of the device with this UID that goes that way, or 0 when it's gone.</summary>
    static uint Find(string uid, AudioDirection direction)
        => DeviceIds().FirstOrDefault(d => Goes(d, direction) && Text(d, DeviceUid) == uid);

    public static void SetDefault(string uid, AudioDirection direction)
    {
        var device = Find(uid, direction);
        if (device == 0)
            return;
        var address = Address(direction == AudioDirection.Output ? DefaultOutputDevice : DefaultInputDevice, ScopeGlobal);
        AudioObjectSetPropertyData(SystemObject, ref address, 0, IntPtr.Zero, sizeof(uint), &device);
    }

    public static void SetVolume(string uid, AudioDirection direction, float volume)
    {
        var device = Find(uid, direction);
        if (device == 0)
            return;
        var address = Address(VirtualMainVolume, Scope(direction));
        if (AudioHardwareServiceIsPropertySettable(device, ref address, out var settable) != 0 || settable == 0)
            return;
        volume = Math.Clamp(volume, 0f, 1f);
        AudioHardwareServiceSetPropertyData(device, ref address, 0, IntPtr.Zero, sizeof(float), ref volume);
    }

    public static void SetMuted(string uid, AudioDirection direction, bool muted)
    {
        var device = Find(uid, direction);
        if (device == 0 || !CanMute(device, direction))
            return;
        var address = Address(Mute, Scope(direction));
        uint value = muted ? 1u : 0u;
        AudioObjectSetPropertyData(device, ref address, 0, IntPtr.Zero, sizeof(uint), &value);
    }

    /// <summary>
    /// Calls <paramref name="onChange"/> when a device comes or goes, a default moves, or any device's level or mute changes:
    /// listeners rather than a poll. It arrives on a CoreAudio thread.
    /// </summary>
    public static void Observe(Action onChange)
    {
        lock (gate)
        {
            var first = changed == null;
            changed = onChange;
            if (!first)
                return;
            foreach (var selector in new[] { Devices, DefaultInputDevice, DefaultOutputDevice })
            {
                var address = Address(selector, ScopeGlobal);
                AudioObjectAddPropertyListener(SystemObject, ref address, &OnSystemChanged, IntPtr.Zero);
            }
            Resync();
        }
    }

    /// <summary>Stops listening: every listener comes off.</summary>
    public static void StopObserving()
    {
        lock (gate)
        {
            if (changed == null)
                return;
            changed = null;
            foreach (var selector in new[] { Devices, DefaultInputDevice, DefaultOutputDevice })
            {
                var address = Address(selector, ScopeGlobal);
                AudioObjectRemovePropertyListener(SystemObject, ref address, &OnSystemChanged, IntPtr.Zero);
            }
            foreach (var device in listened)
                Listen(device, false);
            listened.Clear();
        }
    }

    /// <summary>Listeners on the level and mute of every device there is now, and off the ones that went. Under the gate.</summary>
    static void Resync()
    {
        var now = DeviceIds().ToHashSet();
        foreach (var gone in listened.Where(d => !now.Contains(d)).ToList())
        {
            Listen(gone, false);
            listened.Remove(gone);
        }
        foreach (var added in now.Where(d => !listened.Contains(d)).ToList())
        {
            Listen(added, true);
            listened.Add(added);
        }
    }

    static void Listen(uint device, bool add)
    {
        foreach (var scope in new[] { ScopeOutput, ScopeInput })
        {
            var volume = Address(VirtualMainVolume, scope);
            var mute = Address(Mute, scope);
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
    }

    /// <summary>The device list or a default moved: the listeners follow, off CoreAudio's thread, then the change is told.</summary>
    [UnmanagedCallersOnly]
    static int OnSystemChanged(uint objectId, uint count, PropertyAddress* addresses, IntPtr clientData)
    {
        try
        {
            if (Interlocked.Exchange(ref resyncQueued, 1) == 0)
            {
                ThreadPool.QueueUserWorkItem(_ =>
                {
                    Interlocked.Exchange(ref resyncQueued, 0);
                    lock (gate)
                    {
                        if (changed != null)
                            Resync();
                    }
                    changed?.Invoke();
                });
            }
        }
        catch
        {
            // Nothing from a callback may escape into native code.
        }
        return 0;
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
