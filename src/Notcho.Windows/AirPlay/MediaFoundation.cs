using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace Notcho.Windows;

/// <summary>
/// The few Media Foundation interfaces a mirrored device's pictures need, source generated as the rest of the head's COM
/// is (<see cref="ComInterop"/>), so NativeAOT runs them. Each lists every method of its vtable in order; only those
/// called have their real parameters, the rest hold their slot.
/// </summary>
static partial class MediaFoundation
{
    public static readonly Guid VideoMajor = new("73646976-0000-0010-8000-00AA00389B71");
    public static readonly Guid H264 = new("34363248-0000-0010-8000-00AA00389B71");
    public static readonly Guid Hevc = new("43564548-0000-0010-8000-00AA00389B71");
    public static readonly Guid Nv12 = new("3231564E-0000-0010-8000-00AA00389B71");
    public static readonly Guid MajorTypeKey = new("48eba18e-f8c9-4687-bf11-0a74c9f96a8f");
    public static readonly Guid SubtypeKey = new("f7e34c9a-42e8-4714-b74b-cb29d72c35e5");
    public static readonly Guid FrameSizeKey = new("1652c33d-d6b2-4012-b834-72030849a37d");
    public static readonly Guid DefaultStrideKey = new("644b4e48-1e02-4516-b0eb-c01ca9d49ac6");
    public static readonly Guid LowLatencyKey = new("9c27891a-ed7a-40e1-88e8-b22727a024ee");
    static readonly Guid VideoDecoderCategory = new("d6c02d4b-6833-45b4-971a-05a4b04bab91");
    static readonly Guid TransformId = new("bf94c121-5b05-4e6f-8000-ba598961414d");

    public const int NeedMoreInput = unchecked((int)0xC00D6D72);
    public const int StreamChange = unchecked((int)0xC00D6D61);
    public const int NotAccepting = unchecked((int)0xC00D36B5);
    public const int NoMoreTypes = unchecked((int)0xC00D36B9);
    public const uint ProvidesSamples = 0x100;
    public const uint CanProvideSamples = 0x200;
    public const int MessageFlush = 0;
    public const int MessageBeginStreaming = 0x10000000;
    public const int MessageStartOfStream = 0x10000003;

    const uint Version = 0x00020070;
    const uint SyncMft = 0x1;
    const uint SortAndFilter = 0x40;

    static readonly Lazy<bool> Started = new(() =>
    {
        try
        {
            return MFStartup(Version, 0) >= 0;
        }
        catch (DllNotFoundException)
        {
            // Windows' N editions come without Media Foundation until the Media Feature Pack is added.
            return false;
        }
    });

    /// <summary>Media Foundation is here and started.</summary>
    public static bool IsAvailable => Started.Value;

    /// <summary>A decoder for this subtype is installed (HEVC only with the HEVC Video Extensions).</summary>
    public static bool HasDecoder(Guid subtype)
    {
        var decoder = Decoder(subtype);
        ComInterop.Release(decoder);
        return decoder != null;
    }

    /// <summary>The first synchronous software decoder for this subtype, made; null when there's none.</summary>
    public static unsafe IMFTransform? Decoder(Guid subtype)
    {
        if (!Started.Value)
            return null;
        var input = new TypeInfo { Major = VideoMajor, Sub = subtype };
        if (MFTEnumEx(VideoDecoderCategory, SyncMft | SortAndFilter, &input, null, out var activates, out var count) < 0 || activates == IntPtr.Zero)
            return null;
        IMFTransform? found = null;
        try
        {
            for (var i = 0; i < count; i++)
            {
                var activate = ComInterop.Take<IMFActivate>(Marshal.ReadIntPtr(activates, i * IntPtr.Size));
                if (activate == null)
                    break;
                if (found == null && activate.ActivateObject(in TransformId, out var transform) >= 0)
                    found = ComInterop.Take<IMFTransform>(transform);
                ComInterop.Release(activate);
            }
        }
        finally
        {
            Marshal.FreeCoTaskMem(activates);
        }
        return found;
    }

    public static IMFMediaType NewType()
    {
        Marshal.ThrowExceptionForHR(MFCreateMediaType(out var type));
        return ComInterop.Take<IMFMediaType>(type)!;
    }

    public static IMFSample NewSample()
    {
        Marshal.ThrowExceptionForHR(MFCreateSample(out var sample));
        return ComInterop.Take<IMFSample>(sample)!;
    }

    /// <summary>
    /// A sample and its own pointer, for <c>ProcessOutput</c>, which takes the pointer itself: the wrapper and the pointer
    /// each hold a reference, the pointer's let go of with <see cref="Marshal.Release"/>.
    /// </summary>
    public static (IMFSample Sample, IntPtr Pointer) NewSampleWithPointer()
    {
        Marshal.ThrowExceptionForHR(MFCreateSample(out var sample));
        Marshal.AddRef(sample);
        return (ComInterop.Take<IMFSample>(sample)!, sample);
    }

    public static IMFMediaBuffer NewBuffer(int length)
    {
        Marshal.ThrowExceptionForHR(MFCreateMemoryBuffer((uint)length, out var buffer));
        return ComInterop.Take<IMFMediaBuffer>(buffer)!;
    }

    /// <summary>Two 32-bit values in one UINT64 attribute, as frame sizes are kept (the high one first).</summary>
    public static (int High, int Low) Split(ulong value) => ((int)(value >> 32), (int)(value & 0xFFFFFFFF));

    [StructLayout(LayoutKind.Sequential)]
    struct TypeInfo
    {
        public Guid Major;
        public Guid Sub;
    }

    /// <summary>MFT_OUTPUT_DATA_BUFFER: the stream, the sample to fill, its status and any events.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct OutputBuffer
    {
        public uint StreamId;
        public IntPtr Sample;
        public uint Status;
        public IntPtr Events;
    }

    /// <summary>MFT_OUTPUT_STREAM_INFO.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct OutputStreamInfo
    {
        public uint Flags;
        public uint Size;
        public uint Alignment;
    }

    [LibraryImport("mfplat.dll")]
    private static partial int MFStartup(uint version, uint flags);

    /// <summary>The category is a GUID passed by value, as the header declares it, not a pointer to one.</summary>
    [LibraryImport("mfplat.dll")]
    private static unsafe partial int MFTEnumEx(Guid category, uint flags, TypeInfo* input, TypeInfo* output, out IntPtr activates, out int count);

    [LibraryImport("mfplat.dll")]
    private static partial int MFCreateMediaType(out IntPtr type);

    [LibraryImport("mfplat.dll")]
    private static partial int MFCreateSample(out IntPtr sample);

    [LibraryImport("mfplat.dll")]
    private static partial int MFCreateMemoryBuffer(uint length, out IntPtr buffer);
}

[GeneratedComInterface]
[Guid("2cd2d921-c447-44a7-a13c-4adabfc247e3")]
partial interface IMFAttributes
{
    [PreserveSig] int GetItem(IntPtr key, IntPtr value);
    [PreserveSig] int GetItemType(IntPtr key, IntPtr type);
    [PreserveSig] int CompareItem(IntPtr key, IntPtr value, IntPtr result);
    [PreserveSig] int Compare(IntPtr other, int type, IntPtr result);
    [PreserveSig] int GetUINT32(in Guid key, out uint value);
    [PreserveSig] int GetUINT64(in Guid key, out ulong value);
    [PreserveSig] int GetDouble(IntPtr key, IntPtr value);
    [PreserveSig] int GetGUID(in Guid key, out Guid value);
    [PreserveSig] int GetStringLength(IntPtr key, IntPtr length);
    [PreserveSig] int GetString(IntPtr key, IntPtr value, uint size, IntPtr length);
    [PreserveSig] int GetAllocatedString(IntPtr key, IntPtr value, IntPtr length);
    [PreserveSig] int GetBlobSize(IntPtr key, IntPtr size);
    [PreserveSig] int GetBlob(IntPtr key, IntPtr value, uint size, IntPtr length);
    [PreserveSig] int GetAllocatedBlob(IntPtr key, IntPtr value, IntPtr size);
    [PreserveSig] int GetUnknown(IntPtr key, IntPtr id, IntPtr value);
    [PreserveSig] int SetItem(IntPtr key, IntPtr value);
    [PreserveSig] int DeleteItem(IntPtr key);
    [PreserveSig] int DeleteAllItems();
    [PreserveSig] int SetUINT32(in Guid key, uint value);
    [PreserveSig] int SetUINT64(in Guid key, ulong value);
    [PreserveSig] int SetDouble(IntPtr key, double value);
    [PreserveSig] int SetGUID(in Guid key, in Guid value);
    [PreserveSig] int SetString(IntPtr key, IntPtr value);
    [PreserveSig] int SetBlob(IntPtr key, IntPtr value, uint size);
    [PreserveSig] int SetUnknown(IntPtr key, IntPtr value);
    [PreserveSig] int LockStore();
    [PreserveSig] int UnlockStore();
    [PreserveSig] int GetCount(IntPtr count);
    [PreserveSig] int GetItemByIndex(uint index, IntPtr key, IntPtr value);
    [PreserveSig] int CopyAllItems(IntPtr destination);
}

[GeneratedComInterface]
[Guid("44ae0fa8-ea31-4109-8d2e-4cae4997c555")]
partial interface IMFMediaType : IMFAttributes
{
    [PreserveSig] int GetMajorType(IntPtr major);
    [PreserveSig] int IsCompressedFormat(IntPtr compressed);
    [PreserveSig] int IsEqual(IntPtr other, IntPtr flags);
    [PreserveSig] int GetRepresentation(Guid representation, IntPtr result);
    [PreserveSig] int FreeRepresentation(Guid representation, IntPtr value);
}

[GeneratedComInterface]
[Guid("7FEE9E9A-4A89-47a6-899C-B6A53A70FB67")]
partial interface IMFActivate : IMFAttributes
{
    [PreserveSig] int ActivateObject(in Guid id, out IntPtr value);
    [PreserveSig] int ShutdownObject();
    [PreserveSig] int DetachObject();
}

[GeneratedComInterface]
[Guid("045FA593-8799-42b8-BC8D-8968C6453507")]
partial interface IMFMediaBuffer
{
    [PreserveSig] int Lock(out IntPtr data, out uint max, out uint current);
    [PreserveSig] int Unlock();
    [PreserveSig] int GetCurrentLength(out uint length);
    [PreserveSig] int SetCurrentLength(uint length);
    [PreserveSig] int GetMaxLength(out uint length);
}

[GeneratedComInterface]
[Guid("c40a00f2-b93a-4d80-ae8c-5a1c634f58e4")]
partial interface IMFSample : IMFAttributes
{
    [PreserveSig] int GetSampleFlags(IntPtr flags);
    [PreserveSig] int SetSampleFlags(uint flags);
    [PreserveSig] int GetSampleTime(IntPtr time);
    [PreserveSig] int SetSampleTime(long time);
    [PreserveSig] int GetSampleDuration(IntPtr duration);
    [PreserveSig] int SetSampleDuration(long duration);
    [PreserveSig] int GetBufferCount(IntPtr count);
    [PreserveSig] int GetBufferByIndex(uint index, IntPtr buffer);
    [PreserveSig] int ConvertToContiguousBuffer(out IntPtr buffer);
    [PreserveSig] int AddBuffer(IMFMediaBuffer buffer);
    [PreserveSig] int RemoveBufferByIndex(uint index);
    [PreserveSig] int RemoveAllBuffers();
    [PreserveSig] int GetTotalLength(IntPtr length);
    [PreserveSig] int CopyToBuffer(IntPtr buffer);
}

[GeneratedComInterface]
[Guid("bf94c121-5b05-4e6f-8000-ba598961414d")]
partial interface IMFTransform
{
    [PreserveSig] int GetStreamLimits(IntPtr inputMin, IntPtr inputMax, IntPtr outputMin, IntPtr outputMax);
    [PreserveSig] int GetStreamCount(IntPtr inputs, IntPtr outputs);
    [PreserveSig] int GetStreamIDs(uint inputSize, IntPtr inputs, uint outputSize, IntPtr outputs);
    [PreserveSig] int GetInputStreamInfo(uint stream, IntPtr info);
    [PreserveSig] int GetOutputStreamInfo(uint stream, out MediaFoundation.OutputStreamInfo info);
    [PreserveSig] int GetAttributes(out IntPtr attributes);
    [PreserveSig] int GetInputStreamAttributes(uint stream, IntPtr attributes);
    [PreserveSig] int GetOutputStreamAttributes(uint stream, IntPtr attributes);
    [PreserveSig] int DeleteInputStream(uint stream);
    [PreserveSig] int AddInputStreams(uint count, IntPtr ids);
    [PreserveSig] int GetInputAvailableType(uint stream, uint index, IntPtr type);
    [PreserveSig] int GetOutputAvailableType(uint stream, uint index, out IntPtr type);
    [PreserveSig] int SetInputType(uint stream, IMFMediaType? type, uint flags);
    [PreserveSig] int SetOutputType(uint stream, IMFMediaType? type, uint flags);
    [PreserveSig] int GetInputCurrentType(uint stream, IntPtr type);
    [PreserveSig] int GetOutputCurrentType(uint stream, out IntPtr type);
    [PreserveSig] int GetInputStatus(uint stream, IntPtr flags);
    [PreserveSig] int GetOutputStatus(IntPtr flags);
    [PreserveSig] int SetOutputBounds(long lower, long upper);
    [PreserveSig] int ProcessEvent(uint stream, IntPtr mediaEvent);
    [PreserveSig] int ProcessMessage(int message, nuint parameter);
    [PreserveSig] int ProcessInput(uint stream, IMFSample sample, uint flags);
    [PreserveSig] int ProcessOutput(uint flags, uint count, ref MediaFoundation.OutputBuffer buffers, out uint status);
}
