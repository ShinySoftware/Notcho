using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using Shiny;
using Shiny.Maui.Controls.Camera;
using Notcho.Platform;

namespace Notcho.Windows;

/// <summary>
/// A webcam's own brightness, through DirectShow's <c>IAMVideoProcAmp</c> on its capture filter. The
/// driver keeps the setting, so Teams and browsers see the change. Cameras without the control (most
/// virtual ones) have none.
/// </summary>
/// <remarks>
/// The camera view names a camera by its device interface path from Windows.Devices.Enumeration; DirectShow
/// knows the same device by a path that differs only in the interface class at the end (and in case), so
/// the two are matched on everything before it. Source-generated COM (see <see cref="ComInterop"/>), so it runs under
/// NativeAOT.
/// </remarks>
[Singleton]
sealed partial class WindowsCameraControls : ICameraControls
{
    const int VideoProcAmpBrightness = 0;
    const int VideoProcAmpFlagsManual = 2;

    static readonly Guid SystemDeviceEnumClass = new("62BE5D10-60EB-11d0-BD3B-00A0C911CE86");
    static readonly Guid CreateDevEnumId = new("29840822-5B84-11D0-BD3B-00A0C911CE86");
    static readonly Guid VideoInputDeviceCategory = new("860BB310-5D01-11d0-BD3B-00A0C911CE86");
    static readonly Guid PropertyBagId = new("55272A00-42CB-11CE-8135-00AA004BB851");
    static readonly Guid BaseFilterId = new("56a86895-0ad4-11ce-b03a-0020af0ba770");

    /// <summary>Looked up once per camera (a miss included): slider drags call in many times a second.</summary>
    readonly Dictionary<string, IAMVideoProcAmp?> cameras = new();

    public CameraBrightness? GetBrightness(CameraInfo camera)
    {
        try
        {
            if (this.Find(camera) is not { } amp)
                return null;

            if (amp.GetRange(VideoProcAmpBrightness, out var min, out var max, out _, out var standard, out _) != 0 || max <= min)
                return null;
            if (amp.Get(VideoProcAmpBrightness, out var current, out _) != 0)
                return null;

            return new CameraBrightness(min, max, standard, current);
        }
        catch
        {
            return null;
        }
    }

    public bool SetBrightness(CameraInfo camera, double value)
    {
        try
        {
            return this.Find(camera) is { } amp && amp.Set(VideoProcAmpBrightness, (int)Math.Round(value), VideoProcAmpFlagsManual) == 0;
        }
        catch
        {
            return false;
        }
    }

    IAMVideoProcAmp? Find(CameraInfo camera)
    {
        if (!this.cameras.TryGetValue(camera.Id, out var amp))
        {
            amp = Open(camera.Id);
            this.cameras[camera.Id] = amp;
        }
        return amp;
    }

    static IAMVideoProcAmp? Open(string cameraId)
    {
        var wanted = DeviceKey(cameraId);
        var devices = ComInterop.Create<ICreateDevEnum>(SystemDeviceEnumClass, CreateDevEnumId);
        try
        {
            var category = VideoInputDeviceCategory;
            // S_FALSE (1) means the category is empty.
            if (devices.CreateClassEnumerator(ref category, out var monikers, 0) != 0 || monikers == null)
                return null;
            try
            {
                while (monikers.Next(1, out var pointer, IntPtr.Zero) == 0)
                {
                    var moniker = ComInterop.Take<IMoniker>(pointer);
                    try
                    {
                        if (moniker != null && Bind(moniker, wanted) is { } amp)
                            return amp;
                    }
                    catch
                    {
                        // A device that won't bind is one without the control, as far as the mirror is concerned.
                    }
                    finally
                    {
                        ComInterop.Release(moniker);
                    }
                }
                return null;
            }
            finally
            {
                ComInterop.Release(monikers);
            }
        }
        finally
        {
            ComInterop.Release(devices);
        }
    }

    /// <summary>The camera's video controls if this moniker is the camera wanted (and it has them), else null.</summary>
    static IAMVideoProcAmp? Bind(IMoniker moniker, string wanted)
    {
        if (DevicePath(moniker) is not { } path || !String.Equals(DeviceKey(path), wanted, StringComparison.OrdinalIgnoreCase))
            return null;

        var filterId = BaseFilterId;
        if (moniker.BindToObject(IntPtr.Zero, IntPtr.Zero, ref filterId, out var filter) != 0)
            return null;
        // Kept for as long as the app runs: the filter is the camera's handle here.
        return ComInterop.Take<IAMVideoProcAmp>(filter);
    }

    static string? DevicePath(IMoniker moniker)
    {
        var bagId = PropertyBagId;
        if (moniker.BindToStorage(IntPtr.Zero, IntPtr.Zero, ref bagId, out var pointer) != 0)
            return null;
        var bag = ComInterop.Take<IPropertyBag>(pointer);
        if (bag == null)
            return null;
        try
        {
            var value = new ComInterop.Variant();
            if (bag.Read("DevicePath", ref value, IntPtr.Zero) != 0)
                return null;
            try
            {
                return value.Value as string;
            }
            finally
            {
                ComInterop.VariantClear(ref value);
            }
        }
        finally
        {
            ComInterop.Release(bag);
        }
    }

    /// <summary>
    /// "\\?\USB#VID_046D&amp;PID_0825&amp;MI_00#7&amp;2a1f3b0&amp;0&amp;0000#{interface class}\GLOBAL" without its
    /// interface class: what the camera view's id and DirectShow's path have in common.
    /// </summary>
    static string DeviceKey(string path)
    {
        var end = path.LastIndexOf("#{", StringComparison.Ordinal);
        return end > 0 ? path[..end] : path;
    }

    [GeneratedComInterface]
    [Guid("29840822-5B84-11D0-BD3B-00A0C911CE86")]
    internal partial interface ICreateDevEnum
    {
        [PreserveSig]
        int CreateClassEnumerator(ref Guid deviceClass, [MarshalUsing(typeof(UniqueComInterfaceMarshaller<IEnumMoniker>))] out IEnumMoniker? enumerator, int flags);
    }

    /// <summary>IEnumMoniker, one moniker at a time: <see cref="Next"/> hands back a pointer this side owns.</summary>
    [GeneratedComInterface]
    [Guid("00000102-0000-0000-C000-000000000046")]
    internal partial interface IEnumMoniker
    {
        [PreserveSig]
        int Next(uint count, out IntPtr moniker, IntPtr fetched);

        [PreserveSig]
        int Skip(uint count);

        [PreserveSig]
        int Reset();

        [PreserveSig]
        int Clone(out IntPtr enumerator);
    }

    /// <summary>
    /// IMoniker in its vtable order (IPersist's and IPersistStream's methods first, left as bare slots), as far as
    /// binding goes: the rest of its methods are never called, so aren't declared.
    /// </summary>
    [GeneratedComInterface]
    [Guid("0000000f-0000-0000-C000-000000000046")]
    internal partial interface IMoniker
    {
        [PreserveSig]
        int GetClassID(out Guid classId);

        [PreserveSig]
        int IsDirty();

        [PreserveSig]
        int Load(IntPtr stream);

        [PreserveSig]
        int Save(IntPtr stream, int clearDirty);

        [PreserveSig]
        int GetSizeMax(out long size);

        [PreserveSig]
        int BindToObject(IntPtr bindContext, IntPtr toLeft, ref Guid resultId, out IntPtr result);

        [PreserveSig]
        int BindToStorage(IntPtr bindContext, IntPtr toLeft, ref Guid resultId, out IntPtr result);
    }

    [GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16)]
    [Guid("55272A00-42CB-11CE-8135-00AA004BB851")]
    internal partial interface IPropertyBag
    {
        [PreserveSig]
        int Read(string name, ref ComInterop.Variant value, IntPtr errorLog);

        [PreserveSig]
        int Write(string name, ref ComInterop.Variant value);
    }

    [GeneratedComInterface]
    [Guid("C6E13360-30AC-11d0-A18C-00A0C9118956")]
    internal partial interface IAMVideoProcAmp
    {
        [PreserveSig]
        int GetRange(int property, out int minimum, out int maximum, out int step, out int standard, out int capsFlags);

        [PreserveSig]
        int Set(int property, int value, int flags);

        [PreserveSig]
        int Get(int property, out int value, out int flags);
    }
}
