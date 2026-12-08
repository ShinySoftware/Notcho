using System.Text;

namespace Notcho.AirPlay;

/// <summary>
/// A request on the control channel. It's shaped like HTTP but isn't quite: RTSP verbs (SETUP, RECORD,
/// GET_PARAMETER...) on "RTSP/1.0", binary plist bodies, and a CSeq every reply has to echo.
/// </summary>
public sealed class RtspRequest
{
    public required string Method { get; init; }
    public required string Uri { get; init; }
    public required string Protocol { get; init; }
    public required IReadOnlyDictionary<string, string> Headers { get; init; }
    public byte[] Body { get; init; } = [];

    public string? Header(string name) => this.Headers.TryGetValue(name, out var value) ? value : null;

    /// <summary>The body as a binary plist, or null when it isn't one.</summary>
    public Dictionary<string, object>? Plist()
        => BinaryPlist.IsBinaryPlist(this.Body) ? BinaryPlist.Read(this.Body) as Dictionary<string, object> : null;

    public override string ToString() => $"{this.Method} {this.Uri} ({this.Body.Length} bytes)";

    /// <summary>The most a body may be: the biggest a device sends is artwork, well under this.</summary>
    public const int MaxBody = 16 * 1024 * 1024;

    /// <summary>
    /// The next request on the stream; null when the other end closed it. Bodies over <paramref name="maxBody"/>
    /// are refused: a device that hasn't set up a session yet only sends small handshakes, so it's held to far less.
    /// </summary>
    public static async Task<RtspRequest?> ReadAsync(Stream stream, CancellationToken ct, int maxBody = MaxBody)
    {
        var head = await ReadHeadAsync(stream, ct);
        if (head == null)
            return null;

        var lines = head.Split("\r\n");
        var start = lines[0].Split(' ', 3);
        if (start.Length != 3)
            throw new InvalidDataException($"Not a request line: {lines[0]}");

        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in lines.Skip(1).Where(l => l.Contains(':')))
        {
            var colon = line.IndexOf(':');
            headers[line[..colon].Trim()] = line[(colon + 1)..].Trim();
        }

        var body = Array.Empty<byte>();
        if (headers.TryGetValue("Content-Length", out var lengthText) && int.TryParse(lengthText, out var length) && length > 0)
        {
            if (length > maxBody)
                throw new InvalidDataException($"A {length} byte body is too big.");
            body = await ReadBodyAsync(stream, length, ct);
        }

        return new RtspRequest { Method = start[0], Uri = start[1], Protocol = start[2], Headers = headers, Body = body };
    }

    /// <summary>
    /// A body of the length claimed, its buffer grown as the bytes come in: a claimed length alone (16 MB, then
    /// nothing) doesn't get that much memory set aside.
    /// </summary>
    static async Task<byte[]> ReadBodyAsync(Stream stream, int length, CancellationToken ct)
    {
        const int First = 64 * 1024;
        var body = new byte[Math.Min(length, First)];
        var filled = 0;
        while (filled < length)
        {
            if (filled == body.Length)
                Array.Resize(ref body, (int)Math.Min(length, body.Length * 2L));
            var read = await stream.ReadAsync(body.AsMemory(filled), ct);
            if (read == 0)
                throw new EndOfStreamException("The connection closed in the middle of a body.");
            filled += read;
        }
        return body;
    }

    /// <summary>Everything up to the blank line, a byte at a time so nothing of the body is read past.</summary>
    static async Task<string?> ReadHeadAsync(Stream stream, CancellationToken ct)
    {
        var bytes = new List<byte>(512);
        var one = new byte[1];
        while (true)
        {
            var read = await stream.ReadAsync(one, ct);
            if (read == 0)
                return bytes.Count == 0 ? null : throw new EndOfStreamException("The connection closed in the middle of a request.");

            bytes.Add(one[0]);
            if (bytes.Count > 16 * 1024)
                throw new InvalidDataException("A request's headers are too long.");

            var n = bytes.Count;
            if (n >= 4 && bytes[n - 4] == '\r' && bytes[n - 3] == '\n' && bytes[n - 2] == '\r' && bytes[n - 1] == '\n')
                return Encoding.ASCII.GetString(bytes.ToArray(), 0, n - 4);
        }
    }
}

/// <summary>A reply on the control channel.</summary>
public sealed class RtspResponse
{
    public int Status { get; init; } = 200;
    public string Reason { get; init; } = "OK";
    public Dictionary<string, string> Headers { get; } = new(StringComparer.OrdinalIgnoreCase);
    public byte[] Body { get; init; } = [];

    public static RtspResponse Ok() => new();

    public static RtspResponse Error(int status, string reason) => new() { Status = status, Reason = reason };

    public static RtspResponse Data(byte[] body, string contentType = "application/octet-stream")
    {
        var response = new RtspResponse { Body = body };
        response.Headers["Content-Type"] = contentType;
        return response;
    }

    public static RtspResponse Plist(Dictionary<string, object> plist) => Data(BinaryPlist.Write(plist), "application/x-apple-binary-plist");

    public byte[] Serialize(RtspRequest request)
    {
        var text = new StringBuilder();
        text.Append($"{request.Protocol} {this.Status} {this.Reason}\r\n");
        if (request.Header("CSeq") is { } cseq)
            text.Append($"CSeq: {cseq}\r\n");
        text.Append($"Server: AirTunes/{AirPlayRecords.SourceVersion}\r\n");
        foreach (var (key, value) in this.Headers)
            text.Append($"{key}: {value}\r\n");
        text.Append($"Content-Length: {this.Body.Length}\r\n\r\n");

        var head = Encoding.ASCII.GetBytes(text.ToString());
        var all = new byte[head.Length + this.Body.Length];
        head.CopyTo(all, 0);
        this.Body.CopyTo(all, head.Length);
        return all;
    }
}
