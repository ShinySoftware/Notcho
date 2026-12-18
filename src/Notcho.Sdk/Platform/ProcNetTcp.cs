using System.Globalization;
using System.Net;

namespace Notcho.Platform;

/// <summary>A listening socket as <c>/proc/net/tcp</c> or <c>tcp6</c> has it: its address, port, owner and inode.</summary>
/// <param name="Inode">The socket's inode, which a process's <c>/proc/[pid]/fd</c> links name as <c>socket:[inode]</c>.</param>
public sealed record ProcNetTcpListener(IPAddress Address, int Port, int Uid, long Inode);

/// <summary>
/// Reading Linux's <c>/proc/net/tcp</c> and <c>/proc/net/tcp6</c> into the sockets in the listening state. Plain text in,
/// sockets out, so the Linux head's <see cref="IListeningPorts"/> can be tested anywhere.
/// </summary>
public static class ProcNetTcp
{
    /// <summary>The kernel's TCP_LISTEN, as the <c>st</c> column writes it.</summary>
    const string ListenState = "0A";

    /// <summary>
    /// The listening sockets in a <c>/proc/net/tcp</c> or <c>tcp6</c> listing, in its order. The heading line, sockets in
    /// any other state and lines that don't read are left out.
    /// </summary>
    public static IReadOnlyList<ProcNetTcpListener> Parse(string listing)
        => listing.Split('\n')
            .Select(line => line.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            .Where(fields => fields.Length >= 10 && fields[3] == ListenState)
            .Select(Read)
            .OfType<ProcNetTcpListener>()
            .ToList();

    /// <summary>
    /// One line's fields: <c>sl local_address rem_address st tx:rx tr:when retrnsmt uid timeout inode</c>. Null when the
    /// address, uid or inode doesn't read.
    /// </summary>
    static ProcNetTcpListener? Read(string[] fields)
    {
        var local = fields[1].Split(':');
        if (local.Length != 2 ||
            Address(local[0]) is not { } address ||
            !Int32.TryParse(local[1], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var port) ||
            !Int32.TryParse(fields[7], NumberStyles.Integer, CultureInfo.InvariantCulture, out var uid) ||
            !Int64.TryParse(fields[9], NumberStyles.Integer, CultureInfo.InvariantCulture, out var inode))
            return null;
        return new ProcNetTcpListener(address, port, uid, inode);
    }

    /// <summary>
    /// The kernel writes an address as its 32-bit words in hex, each word in the machine's own byte order (little-endian on
    /// every machine Notcho runs on): <c>0100007F</c> is 127.0.0.1, and an IPv6 address is four such words.
    /// </summary>
    public static IPAddress? Address(string hex)
    {
        if (hex.Length is not (8 or 32))
            return null;
        var bytes = new byte[hex.Length / 2];
        for (var word = 0; word < hex.Length / 8; word++)
        {
            if (!UInt32.TryParse(hex.AsSpan(word * 8, 8), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var value))
                return null;
            bytes[word * 4] = (byte)value;
            bytes[word * 4 + 1] = (byte)(value >> 8);
            bytes[word * 4 + 2] = (byte)(value >> 16);
            bytes[word * 4 + 3] = (byte)(value >> 24);
        }
        return new IPAddress(bytes);
    }

    /// <summary>
    /// The inode a <c>/proc/[pid]/fd</c> link points to when it's a socket (<c>socket:[123456]</c>), or null when it's
    /// anything else.
    /// </summary>
    public static long? SocketInode(string? linkTarget)
        => linkTarget is { } target &&
           target.StartsWith("socket:[", StringComparison.Ordinal) &&
           target.EndsWith(']') &&
           Int64.TryParse(target.AsSpan(8, target.Length - 9), NumberStyles.Integer, CultureInfo.InvariantCulture, out var inode)
            ? inode
            : null;

    /// <summary>The real user id on the <c>Uid:</c> line of a <c>/proc/[pid]/status</c>, or null when there's none.</summary>
    public static int? Uid(string status)
        => status.Split('\n')
            .Where(line => line.StartsWith("Uid:", StringComparison.Ordinal))
            .Select(line => line[4..].Split((char[])['\t', ' '], StringSplitOptions.RemoveEmptyEntries))
            .Where(fields => fields.Length > 0)
            .Select(fields => Int32.TryParse(fields[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var uid) ? uid : (int?)null)
            .FirstOrDefault();
}
