using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace Notcho.Windows;

/// <summary>
/// COM the way NativeAOT can run it: objects made with <c>CoCreateInstance</c> and wrapped by the source-generated
/// <see cref="StrategyBasedComWrappers"/>, never the runtime's built-in COM (<c>[ComImport]</c> classes, casts to
/// <c>[ComImport]</c> interfaces, <see cref="Marshal.ReleaseComObject"/>), which NativeAOT doesn't have: there, making
/// one throws. Interfaces are <c>[GeneratedComInterface]</c> and callbacks <c>[GeneratedComClass]</c>.
/// </summary>
static partial class ComInterop
{
    /// <summary>CLSCTX_ALL: in process, a handler or a local server, whichever the class registered.</summary>
    public const int ClsCtxAll = 23;

    static readonly StrategyBasedComWrappers Wrappers = new();

    /// <summary>
    /// Makes an instance of a COM class and asks it for <typeparamref name="T"/>, its interface id given by the caller.
    /// The wrapper is unique, so <see cref="Release"/> lets go of it at once.
    /// </summary>
    public static T Create<T>(Guid classId, Guid interfaceId) where T : class
    {
        Marshal.ThrowExceptionForHR(CoCreateInstance(in classId, IntPtr.Zero, ClsCtxAll, in interfaceId, out var pointer));
        return Take<T>(pointer) ?? throw new InvalidCastException($"The COM object {classId} isn't a {typeof(T).Name}.");
    }

    /// <summary>
    /// Wraps an interface pointer this side was given a reference to (an out pointer), and lets go of that reference: the
    /// wrapper holds its own. Null for a null pointer, or when the object doesn't have <typeparamref name="T"/>.
    /// </summary>
    public static T? Take<T>(IntPtr pointer) where T : class
    {
        if (pointer == IntPtr.Zero)
            return null;
        try
        {
            var wrapper = Wrappers.GetOrCreateObjectForComInstance(pointer, CreateObjectFlags.UniqueInstance);
            if (wrapper is T wanted)
                return wanted;
            Release(wrapper);
            return null;
        }
        finally
        {
            Marshal.Release(pointer);
        }
    }

    /// <summary>
    /// Lets go of a wrapper's references now rather than when it's collected. Only a unique wrapper (from
    /// <see cref="Create{T}"/>, <see cref="Take{T}"/> or a <see cref="UniqueComInterfaceMarshaller{T}"/> out
    /// parameter) is let go of; anything else is left to the collector.
    /// </summary>
    public static void Release(object? value)
    {
        if (value is ComObject com)
            com.FinalRelease();
    }

    /// <summary>Joins this thread to the multithreaded apartment, for a thread of Notcho's own that calls COM.</summary>
    public static void JoinMultithreadedApartment() => CoInitializeEx(IntPtr.Zero, 0);

    [LibraryImport("ole32.dll")]
    private static partial int CoCreateInstance(in Guid classId, IntPtr outer, int context, in Guid interfaceId, out IntPtr instance);

    [LibraryImport("ole32.dll")]
    private static partial int CoInitializeEx(IntPtr reserved, int flags);

    [LibraryImport("oleaut32.dll")]
    internal static partial int VariantClear(ref Variant value);

    const ushort VtI4 = 3;
    const ushort VtBstr = 8;
    const ushort VtBool = 11;
    const ushort VtUi1 = 17;
    const ushort VtUi4 = 19;

    /// <summary>
    /// A VARIANT as far as Notcho reads and writes one: its type, then (8 bytes in, on 64-bit) a string, a number or a
    /// pointer. 24 bytes, its size on 64-bit Windows; a held one is cleared with <see cref="VariantClear"/>.
    /// </summary>
    [StructLayout(LayoutKind.Explicit, Size = 24)]
    internal struct Variant
    {
        [FieldOffset(0)] public ushort Type;
        [FieldOffset(8)] public IntPtr Pointer;
        [FieldOffset(8)] public int Int32;
        [FieldOffset(8)] public byte Byte;
        [FieldOffset(8)] public short Bool;

        public static Variant FromInt32(int value) => new() { Type = VtI4, Int32 = value };

        public static Variant FromByte(byte value) => new() { Type = VtUi1, Byte = value };

        /// <summary>The value as .NET sees it: a string, a number or a bool, null for any other type.</summary>
        public readonly object? Value => this.Type switch
        {
            VtBstr => Marshal.PtrToStringBSTR(this.Pointer),
            VtI4 or VtUi4 => this.Int32,
            VtUi1 => this.Byte,
            VtBool => this.Bool != 0,
            _ => null
        };
    }
}
