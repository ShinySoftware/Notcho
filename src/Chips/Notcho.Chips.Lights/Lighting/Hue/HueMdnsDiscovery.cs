using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;

namespace Notcho.Lighting.Hue;

/// <summary>
/// Finds bridges on the local network the way the Hue app does: one mDNS question
/// for <c>_hue._tcp.local</c>, answered by every bridge that hears it. Unlike Philips'
/// discovery service it has no rate limit and needs no internet.
/// </summary>
/// <remarks>
/// The question goes from an ordinary port, so bridges answer straight back to it
/// (RFC 6762 §6.7) and nothing has to join the multicast group. iOS needs the
/// multicast networking entitlement for this; without it the send fails and callers
/// fall back to the discovery service.
/// </remarks>
internal static class HueMdnsDiscovery
{
    const string ServiceName = "_hue._tcp.local";
    static readonly IPEndPoint MdnsGroup = new(IPAddress.Parse("224.0.0.251"), 5353);

    public static async Task<IReadOnlyList<string>> FindAsync(TimeSpan listenFor, CancellationToken ct)
    {
        using var socket = new UdpClient(AddressFamily.InterNetwork);
        socket.Client.Bind(new IPEndPoint(IPAddress.Any, 0));
        socket.MulticastLoopback = false;

        var query = BuildQuery();
        await socket.SendAsync(query, MdnsGroup, ct).ConfigureAwait(false);

        var found = new List<string>();
        using var listen = CancellationTokenSource.CreateLinkedTokenSource(ct);
        listen.CancelAfter(listenFor);
        var resent = false;
        while (true)
        {
            UdpReceiveResult reply;
            try
            {
                reply = await socket.ReceiveAsync(listen.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                break; // done listening
            }

            if (AnswersHue(reply.Buffer, out var addresses))
            {
                // A bridge lists its address alongside the answer; the sender is the bridge otherwise.
                if (addresses.Count == 0)
                    addresses.Add(reply.RemoteEndPoint.Address.ToString());
                foreach (var ip in addresses.Where(ip => !found.Contains(ip)))
                    found.Add(ip);

                if (!resent)
                {
                    // One more ask picks up a bridge whose first answer was lost; mDNS is best effort.
                    resent = true;
                    await socket.SendAsync(query, MdnsGroup, ct).ConfigureAwait(false);
                }
            }
        }
        return found;
    }

    /// <summary>A standard query, one question: PTR <c>_hue._tcp.local</c>.</summary>
    internal static byte[] BuildQuery()
    {
        var packet = new List<byte>
        {
            0, 0,       // id: 0 for mDNS
            0, 0,       // flags: standard query
            0, 1,       // one question
            0, 0, 0, 0, 0, 0
        };
        foreach (var label in ServiceName.Split('.'))
        {
            packet.Add((byte)label.Length);
            packet.AddRange(label.Select(c => (byte)c));
        }
        packet.AddRange(new byte[] { 0, 0, 12, 0, 1 }); // end of name, type PTR, class IN
        return packet.ToArray();
    }

    /// <summary>
    /// True when <paramref name="packet"/> is a response with a record for the Hue
    /// service; <paramref name="addresses"/> gets the IPv4 addresses it carries.
    /// </summary>
    internal static bool AnswersHue(byte[] packet, out List<string> addresses)
    {
        addresses = [];
        try
        {
            if (packet.Length < 12 || (packet[2] & 0x80) == 0)
                return false; // not a response

            var questions = BinaryPrimitives.ReadUInt16BigEndian(packet.AsSpan(4));
            var records = BinaryPrimitives.ReadUInt16BigEndian(packet.AsSpan(6))
                + BinaryPrimitives.ReadUInt16BigEndian(packet.AsSpan(8))
                + BinaryPrimitives.ReadUInt16BigEndian(packet.AsSpan(10));

            var offset = 12;
            for (var i = 0; i < questions; i++)
            {
                ReadName(packet, ref offset);
                offset += 4; // type, class
            }

            var isHue = false;
            for (var i = 0; i < records; i++)
            {
                var name = ReadName(packet, ref offset);
                var type = BinaryPrimitives.ReadUInt16BigEndian(packet.AsSpan(offset));
                var length = BinaryPrimitives.ReadUInt16BigEndian(packet.AsSpan(offset + 8));
                offset += 10;

                if (name.EndsWith(ServiceName, StringComparison.OrdinalIgnoreCase))
                    isHue = true;
                if (type == 1 && length == 4)
                    addresses.Add(new IPAddress(packet.AsSpan(offset, 4)).ToString());
                offset += length;
            }
            return isHue;
        }
        catch (ArgumentOutOfRangeException)
        {
            return false; // truncated or malformed
        }
        catch (IndexOutOfRangeException)
        {
            return false;
        }
    }

    /// <summary>Reads a possibly compressed DNS name and moves past it.</summary>
    static string ReadName(byte[] packet, ref int offset)
    {
        var labels = new List<string>();
        var position = offset;
        var jumped = false;
        for (var hops = 0; hops < 32; hops++)
        {
            var length = packet[position];
            if (length == 0)
            {
                if (!jumped)
                    offset = position + 1;
                return string.Join('.', labels);
            }
            if ((length & 0xC0) == 0xC0)
            {
                var pointer = ((length & 0x3F) << 8) | packet[position + 1];
                if (!jumped)
                    offset = position + 2;
                jumped = true;
                position = pointer;
            }
            else
            {
                labels.Add(System.Text.Encoding.UTF8.GetString(packet, position + 1, length));
                position += 1 + length;
            }
        }
        throw new IndexOutOfRangeException("DNS name loops");
    }
}
