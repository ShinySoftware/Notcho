using Tmds.DBus.Protocol;

namespace Notcho.Linux;

/// <summary>
/// The little D-Bus plumbing the head needs. Tmds.DBus.Protocol is codegen-free, so calls are written and
/// read by hand.
/// </summary>
static class DBus
{
    /// <summary>
    /// Writes a call's arguments. By reference because MessageWriter is a struct that keeps its own place: written to
    /// through a copy (an Action taking one), the message goes out malformed, and the bus answers by disconnecting the app.
    /// </summary>
    public delegate void BodyWriter(ref MessageWriter writer);

    const string Properties = "org.freedesktop.DBus.Properties";

    public static MessageBuffer Call(DBusConnection connection, string destination, string path, string @interface, string member, string? signature = null, BodyWriter? write = null)
    {
        // Disposed to hand its pooled buffer back; the message made from it has its own.
        var writer = connection.GetMessageWriter();
        try
        {
            writer.WriteMethodCallHeader(destination: destination, path: path, @interface: @interface, member: member, signature: signature);
            write?.Invoke(ref writer);
            return writer.CreateMessage();
        }
        finally
        {
            writer.Dispose();
        }
    }

    /// <summary>Every property of an interface, with variants unwrapped.</summary>
    public static Task<Dictionary<string, VariantValue>> GetAll(DBusConnection connection, string destination, string path, string @interface)
        => connection.CallMethodAsync(
            Call(connection, destination, path, Properties, "GetAll", "s", (ref w) => w.WriteString(@interface)),
            static (Message reply, object? _) => reply.GetBodyReader().ReadDictionaryOfStringToVariantValue()
        );

    public static Task<VariantValue> Get(DBusConnection connection, string destination, string path, string @interface, string property)
        => connection.CallMethodAsync(
            Call(connection, destination, path, Properties, "Get", "ss", (ref w) =>
            {
                w.WriteString(@interface);
                w.WriteString(property);
            }),
            static (Message reply, object? _) => reply.GetBodyReader().ReadVariantValue()
        );

    public static Task Set(DBusConnection connection, string destination, string path, string @interface, string property, BodyWriter writeVariant)
        => connection.CallMethodAsync(Call(connection, destination, path, Properties, "Set", "ssv", (ref w) =>
        {
            w.WriteString(@interface);
            w.WriteString(property);
            writeVariant(ref w);
        }));

    /// <summary>A variant's value, looking through any variant wrapped around it.</summary>
    public static VariantValue Unwrap(this VariantValue value)
        => value.Type == VariantValueType.Variant ? value.GetVariantValue().Unwrap() : value;
}
