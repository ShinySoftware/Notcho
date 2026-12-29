using System.Buffers.Binary;
using System.Text;
using System.Text.Json.Serialization;
using Notcho.Platform;

namespace Notcho.Services;

/// <summary>
/// The kinds of frame on the Keyboard and Mouse stream: the first byte of each. On the wire between computers, so an
/// older Notcho has to know them: never renumbered, a new kind only added.
/// </summary>
public enum KvmFrameKind : byte
{
    /// <summary>Home to guest: the pointer came over the edge at this place (the guest's units), by this edge of the guest's.</summary>
    Enter = 1,
    /// <summary>Home to guest: the mouse moved this far, in points.</summary>
    Move = 2,
    /// <summary>Home to guest: a button down or up.</summary>
    Button = 3,
    /// <summary>Home to guest: a scroll, by pixels or a wheel's notches.</summary>
    Wheel = 4,
    /// <summary>Home to guest: a key down (again, repeating) or up, by its DOM code.</summary>
    Key = 5,
    /// <summary>Guest to home: the pointer went out by this edge at this place along it, or the guest's own hands took it back.</summary>
    Leave = 6,
    /// <summary>Home to guest, four times a second while entered: still here.</summary>
    Ping = 7,
    /// <summary>Guest to home: the answer to a ping, with its number.</summary>
    Pong = 8,
    /// <summary>Home to guest: let go of everything held, the pointer isn't coming back for now.</summary>
    Release = 9,
    /// <summary>Guest to home: driven from another computer now, so this one's turned away.</summary>
    Busy = 10,
    /// <summary>
    /// Home to guest, after Enter: files were being dragged as the pointer crossed, this many, and they're on their way
    /// through Notcho Drop. The drag's button was held at home before the crossing, so nothing's pressed for it here.
    /// </summary>
    Files = 11
}

/// <summary>Why the pointer left a guest.</summary>
public enum KvmLeaving : byte
{
    /// <summary>Over the edge that faces home.</summary>
    Edge = 0,
    /// <summary>The guest's own keyboard or mouse was used.</summary>
    TakenBack = 1
}

/// <summary>One frame on the stream, read. Which fields mean anything depends on <see cref="Kind"/>.</summary>
public readonly record struct KvmFrame(
    KvmFrameKind Kind,
    double X = 0,
    double Y = 0,
    int Number = 0,
    bool Down = false,
    bool Lines = false,
    string? Code = null,
    KvmEdge Edge = KvmEdge.Left,
    KvmLeaving Leaving = KvmLeaving.Edge)
{
    public static KvmFrame Enter(Point at, KvmEdge edge) => new(KvmFrameKind.Enter, at.X, at.Y, Edge: edge);
    public static KvmFrame Move(double dx, double dy) => new(KvmFrameKind.Move, dx, dy);
    public static KvmFrame Button(int which, bool down) => new(KvmFrameKind.Button, Number: which, Down: down);
    public static KvmFrame Wheel(double dx, double dy, bool lines) => new(KvmFrameKind.Wheel, dx, dy, Lines: lines);
    public static KvmFrame Key(string code, bool down) => new(KvmFrameKind.Key, Code: code, Down: down);
    public static KvmFrame Leave(KvmEdge edge, double along, KvmLeaving why) => new(KvmFrameKind.Leave, along, Edge: edge, Leaving: why);
    public static KvmFrame Ping(int number) => new(KvmFrameKind.Ping, Number: number);
    public static KvmFrame Pong(int number) => new(KvmFrameKind.Pong, Number: number);
    public static readonly KvmFrame Release = new(KvmFrameKind.Release);
    public static readonly KvmFrame Busy = new(KvmFrameKind.Busy);
    public static KvmFrame Files(int count) => new(KvmFrameKind.Files, Number: count);
}

/// <summary>
/// The stream's frames as bytes: the kind, then its fields, little endian, numbers as 32-bit floats. A frame of a kind
/// this Notcho doesn't know, or too short for its kind, reads as nothing and is passed over, so a newer Notcho can add
/// kinds and fields (at the end) without breaking an older one.
/// </summary>
public static class KvmWire
{
    /// <summary>The longest key code carried: the DOM codes are all far shorter.</summary>
    const int MaxCode = 32;

    /// <summary>
    /// A frame as bytes. Enter: x, y, edge (10). Move: dx, dy (9). Button: which, down (3). Wheel: dx, dy, lines (10).
    /// Key: down, the code's length, the code (3 and up). Leave: edge, along, why (7). Ping, Pong and Files: the number (5).
    /// </summary>
    public static byte[] Write(KvmFrame frame)
    {
        var code = Encoding.ASCII.GetBytes(frame.Code ?? "");
        var bytes = new byte[frame.Kind switch
        {
            KvmFrameKind.Enter or KvmFrameKind.Wheel => 10,
            KvmFrameKind.Move => 9,
            KvmFrameKind.Button => 3,
            KvmFrameKind.Key => 3 + Math.Min(code.Length, MaxCode),
            KvmFrameKind.Leave => 7,
            KvmFrameKind.Ping or KvmFrameKind.Pong or KvmFrameKind.Files => 5,
            _ => 1
        }];
        var span = bytes.AsSpan();
        span[0] = (byte)frame.Kind;
        switch (frame.Kind)
        {
            case KvmFrameKind.Enter:
            case KvmFrameKind.Move:
            case KvmFrameKind.Wheel:
                BinaryPrimitives.WriteSingleLittleEndian(span[1..], (float)frame.X);
                BinaryPrimitives.WriteSingleLittleEndian(span[5..], (float)frame.Y);
                if (frame.Kind != KvmFrameKind.Move)
                    span[9] = frame.Kind == KvmFrameKind.Enter ? (byte)frame.Edge : Flag(frame.Lines);
                break;
            case KvmFrameKind.Button:
                span[1] = (byte)frame.Number;
                span[2] = Flag(frame.Down);
                break;
            case KvmFrameKind.Key:
                span[1] = Flag(frame.Down);
                span[2] = (byte)(bytes.Length - 3);
                code.AsSpan(0, bytes.Length - 3).CopyTo(span[3..]);
                break;
            case KvmFrameKind.Leave:
                span[1] = (byte)frame.Edge;
                BinaryPrimitives.WriteSingleLittleEndian(span[2..], (float)frame.X);
                span[6] = (byte)frame.Leaving;
                break;
            case KvmFrameKind.Ping:
            case KvmFrameKind.Pong:
            case KvmFrameKind.Files:
                BinaryPrimitives.WriteInt32LittleEndian(span[1..], frame.Number);
                break;
        }
        return bytes;
    }

    /// <summary>A frame read, or null for one that can't be.</summary>
    public static KvmFrame? Read(ReadOnlySpan<byte> bytes)
    {
        if (bytes.IsEmpty)
            return null;
        var kind = (KvmFrameKind)bytes[0];
        return kind switch
        {
            KvmFrameKind.Enter when bytes.Length >= 10 && Enum.IsDefined((KvmEdge)bytes[9])
                => KvmFrame.Enter(new Point(Single(bytes, 1), Single(bytes, 5)), (KvmEdge)bytes[9]),
            KvmFrameKind.Move when bytes.Length >= 9 => KvmFrame.Move(Single(bytes, 1), Single(bytes, 5)),
            KvmFrameKind.Button when bytes.Length >= 3 => KvmFrame.Button(bytes[1], bytes[2] != 0),
            KvmFrameKind.Wheel when bytes.Length >= 10 => KvmFrame.Wheel(Single(bytes, 1), Single(bytes, 5), bytes[9] != 0),
            KvmFrameKind.Key when bytes.Length >= 3 && bytes.Length >= 3 + bytes[2]
                => KvmFrame.Key(Encoding.ASCII.GetString(bytes.Slice(3, bytes[2])), bytes[1] != 0),
            KvmFrameKind.Leave when bytes.Length >= 7 && Enum.IsDefined((KvmEdge)bytes[1])
                => KvmFrame.Leave((KvmEdge)bytes[1], Single(bytes, 2), bytes[6] == 1 ? KvmLeaving.TakenBack : KvmLeaving.Edge),
            KvmFrameKind.Ping when bytes.Length >= 5 => KvmFrame.Ping(BinaryPrimitives.ReadInt32LittleEndian(bytes[1..])),
            KvmFrameKind.Pong when bytes.Length >= 5 => KvmFrame.Pong(BinaryPrimitives.ReadInt32LittleEndian(bytes[1..])),
            KvmFrameKind.Files when bytes.Length >= 5 => KvmFrame.Files(BinaryPrimitives.ReadInt32LittleEndian(bytes[1..])),
            KvmFrameKind.Release => KvmFrame.Release,
            KvmFrameKind.Busy => KvmFrame.Busy,
            _ => null
        };
    }

    static byte Flag(bool on) => on ? (byte)1 : (byte)0;

    static double Single(ReadOnlySpan<byte> bytes, int at) => BinaryPrimitives.ReadSingleLittleEndian(bytes[at..]);
}

/// <summary>A display's frame on the channel, in its computer's own units.</summary>
public sealed record KvmRect(double X, double Y, double Width, double Height)
{
    public Rect ToRect() => new(this.X, this.Y, this.Width, this.Height);

    public static KvmRect From(Rect r) => new(r.X, r.Y, r.Width, r.Height);
}

/// <summary>
/// A message on the Keyboard and Mouse channel, for what isn't time-critical: a computer saying where its displays are
/// (asked, or as they change), and placing the other beside it. JSON, the kind first.
/// </summary>
/// <param name="T">One of <see cref="KvmMessages"/>.</param>
/// <param name="Os">The sender's system: <c>macos</c>, <c>windows</c> or <c>linux</c>, for the ⌘ and Ctrl switch's default.</param>
/// <param name="Clip">For <see cref="KvmMessages.Clip"/>: one of <see cref="KvmClipKinds"/>.</param>
/// <param name="Data">For <see cref="KvmMessages.Clip"/>: the text in UTF-8, or the picture as PNG (base64 in the JSON).</param>
/// <remarks>
/// A field added later goes at the end with a default, so an older Notcho reads a newer message (System.Text.Json passes
/// over what it doesn't know); a kind it doesn't know is answered with nothing.
/// </remarks>
public sealed record KvmMessage(
    string T,
    IReadOnlyList<KvmRect>? Displays = null,
    double UnitsPerPoint = 1,
    string? Os = null,
    KvmEdge Edge = KvmEdge.Left,
    double Offset = 0,
    string? Clip = null,
    byte[]? Data = null);

public static class KvmMessages
{
    /// <summary>"Where are your displays?": answered with <see cref="Screens"/>.</summary>
    public const string Ask = "ask";

    /// <summary>The sender's displays, as asked or as they changed.</summary>
    public const string Screens = "screens";

    /// <summary>
    /// "You're on my <see cref="KvmMessage.Edge"/> at <see cref="KvmMessage.Offset"/>": the receiver keeps the mirror of
    /// it, so placing once works both ways.
    /// </summary>
    public const string Place = "place";

    /// <summary>"I've taken you away": the receiver forgets where the sender was too.</summary>
    public const string Unplace = "unplace";

    /// <summary>
    /// The sender's clipboard, as the pointer crosses onto the receiver (from home) or leaves it (from the guest): put on
    /// the receiver's clipboard. Answered with an empty <see cref="Clip"/> once it's there; an older Notcho answers nothing,
    /// so the sender knows to try again next time.
    /// </summary>
    public const string Clip = "clip";
}

/// <summary>What a <see cref="KvmMessages.Clip"/> carries. On the wire: never renamed.</summary>
public static class KvmClipKinds
{
    public const string Text = "text";
    public const string Png = "png";
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, UseStringEnumConverter = true)]
[JsonSerializable(typeof(KvmMessage))]
sealed partial class KvmJson : JsonSerializerContext;
