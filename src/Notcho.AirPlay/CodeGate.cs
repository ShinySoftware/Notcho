using System.Security.Cryptography;
using System.Text;

namespace Notcho.AirPlay;

/// <summary>
/// The connection code: a random 4 digits shown on this computer, made when a device first asks and kept until
/// a device gets it right, nobody has asked for <see cref="Lifetime"/>, or after a few wrong tries (when it's
/// replaced). It outlives the connection that asked: iOS hangs up after <c>/pair-pin-start</c>, asks the person
/// for the code, and connects again to prove it. Devices prove it with PIN pairing (see <see cref="PinPairing"/>),
/// or, older ones, with RFC 2617 Digest authentication (see <see cref="Check"/>).
/// </summary>
public sealed class CodeGate : IDisposable
{
    const int MaxAttempts = 3;
    /// <summary>Tries at the code allowed a minute, from every device together: a 4-digit code can't stand guessing.</summary>
    const int TriesPerMinute = 5;
    readonly Lock gate = new();
    readonly Queue<long> tries = new();
    readonly Timer expiry;
    string? code;
    int failures;

    public CodeGate() : this(TimeSpan.FromMinutes(2))
    {
    }

    internal CodeGate(TimeSpan lifetime)
    {
        this.Lifetime = lifetime;
        this.expiry = new Timer(_ => this.Reset());
    }

    /// <summary>How long the code stays up after the last time a device asked for it.</summary>
    public TimeSpan Lifetime { get; }

    /// <summary>A code to show, or null when there's nothing to show any more.</summary>
    public event EventHandler<string?>? Shown;

    /// <summary>The code a device is to prove it knows: made if there's none, and shown.</summary>
    public string Ask()
    {
        string shown;
        lock (this.gate)
        {
            this.code ??= NewCode();
            shown = this.code;
            this.expiry.Change(this.Lifetime, Timeout.InfiniteTimeSpan);
        }
        this.Shown?.Invoke(this, shown);
        return shown;
    }

    /// <summary>
    /// Whether a device may try the code now: a few tries a minute in all, so the 10,000 codes can't be run
    /// through. Counts the try when it's allowed.
    /// </summary>
    public bool MayTry()
    {
        var now = Environment.TickCount64;
        lock (this.gate)
        {
            while (this.tries.Count > 0 && now - this.tries.Peek() > 60_000)
                this.tries.Dequeue();
            if (this.tries.Count >= TriesPerMinute)
                return false;
            this.tries.Enqueue(now);
            return true;
        }
    }

    /// <summary>A device proved it knew the code: it's hidden and done with, and the next device gets a new one.</summary>
    public void Passed() => this.Reset();

    /// <summary>A device got it wrong: after a few wrong tries the code is replaced.</summary>
    public string Failed()
    {
        string shown;
        lock (this.gate)
        {
            this.failures++;
            if (this.code == null || this.failures >= MaxAttempts)
            {
                this.code = NewCode();
                this.failures = 0;
            }
            shown = this.code;
            this.expiry.Change(this.Lifetime, Timeout.InfiniteTimeSpan);
        }
        this.Shown?.Invoke(this, shown);
        return shown;
    }

    /// <summary>The code is put away: a device passed, nobody's asked for a while, or Settings turned it off.</summary>
    public void Reset()
    {
        bool hide;
        lock (this.gate)
        {
            hide = this.code != null;
            this.code = null;
            this.failures = 0;
            this.expiry.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        }
        if (hide)
            this.Shown?.Invoke(this, null);
    }

    /// <summary>
    /// Digest: checks a request's <c>Authorization</c> header against the challenge last sent this device
    /// (<paramref name="nonce"/>, its own, so two devices asking at once don't undo each other). Null when it
    /// passes; otherwise the 401 reply asking for the code, with a new challenge, and the code on screen.
    /// </summary>
    public RtspResponse? Check(RtspRequest request, ref string? nonce)
    {
        var authorization = request.Header("Authorization");
        string? current;
        lock (this.gate)
            current = this.code;

        // Too many tries lately: refused without looking, and not counted as wrong.
        var tried = authorization != null && current != null && nonce != null;
        var allowed = !tried || this.MayTry();
        if (tried && allowed && Verify(request.Method, authorization!, current!, nonce!))
        {
            nonce = null;
            this.Passed();
            return null;
        }

        if (tried && allowed)
            this.Failed();
        else
            this.Ask();
        nonce = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        var refusal = RtspResponse.Error(401, "Unauthorized");
        refusal.Headers["WWW-Authenticate"] = $"Digest realm=\"raop\", nonce=\"{nonce}\"";
        return refusal;
    }

    public void Dispose() => this.expiry.Dispose();

    static string NewCode() => RandomNumberGenerator.GetInt32(0, 10000).ToString("D4");

    /// <summary>MD5(MD5(user:realm:code):nonce:MD5(method:uri)), as the device worked it out.</summary>
    internal static bool Verify(string method, string authorization, string code, string nonce)
    {
        var fields = Parse(authorization);
        if (!fields.TryGetValue("nonce", out var sentNonce) || sentNonce != nonce
            || !fields.TryGetValue("username", out var user) || !fields.TryGetValue("realm", out var realm)
            || !fields.TryGetValue("uri", out var uri) || !fields.TryGetValue("response", out var response))
            return false;

        var ha1 = Md5($"{user}:{realm}:{code}");
        var ha2 = Md5($"{method}:{uri}");
        var expected = fields.TryGetValue("qop", out var qop) && fields.TryGetValue("nc", out var nc) && fields.TryGetValue("cnonce", out var cnonce)
            ? Md5($"{ha1}:{nonce}:{nc}:{cnonce}:{qop}:{ha2}")
            : Md5($"{ha1}:{nonce}:{ha2}");
        return string.Equals(expected, response, StringComparison.OrdinalIgnoreCase);
    }

    static string Md5(string text) => Convert.ToHexString(MD5.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();

    /// <summary>The name="value" (or name=value) pairs after "Digest ".</summary>
    static Dictionary<string, string> Parse(string header)
    {
        var fields = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var text = header.StartsWith("Digest ", StringComparison.OrdinalIgnoreCase) ? header[7..] : header;
        foreach (System.Text.RegularExpressions.Match match in System.Text.RegularExpressions.Regex.Matches(text, "(\\w+)=(?:\"([^\"]*)\"|([^,\\s]*))"))
            fields[match.Groups[1].Value] = match.Groups[2].Success ? match.Groups[2].Value : match.Groups[3].Value;
        return fields;
    }
}
