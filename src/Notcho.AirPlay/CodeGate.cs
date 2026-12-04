using System.Security.Cryptography;
using System.Text;

namespace Notcho.AirPlay;

/// <summary>
/// The connection code: RFC 2617 Digest authentication, which is what a device does when the receiver advertises
/// <c>pw=true</c>. The password is a random 4-digit code shown on this computer, made when a device first asks
/// and kept until one gets it right (or after a few wrong tries, when it's replaced).
/// </summary>
public sealed class CodeGate
{
    const int MaxAttempts = 3;
    readonly Lock gate = new();
    string? code;
    string? nonce;
    int failures;

    /// <summary>A code to show, or null when there's nothing to show any more.</summary>
    public event EventHandler<string?>? Shown;

    /// <summary>
    /// Checks a request's <c>Authorization</c> header. Null when it passes; otherwise the 401 reply asking for the
    /// code (shown on screen at the same time).
    /// </summary>
    public RtspResponse? Check(RtspRequest request)
    {
        string? show = null;
        RtspResponse? refusal;
        lock (this.gate)
        {
            if (request.Header("Authorization") is { } authorization && this.code != null && this.nonce != null && Verify(request.Method, authorization, this.code, this.nonce))
            {
                this.code = null;
                this.nonce = null;
                this.failures = 0;
                refusal = null;
            }
            else
            {
                if (request.Header("Authorization") != null)
                    this.failures++;
                if (this.code == null || this.failures >= MaxAttempts)
                {
                    this.code = RandomNumberGenerator.GetInt32(0, 10000).ToString("D4");
                    this.failures = 0;
                }
                this.nonce = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
                show = this.code;
                refusal = RtspResponse.Error(401, "Unauthorized");
                refusal.Headers["WWW-Authenticate"] = $"Digest realm=\"raop\", nonce=\"{this.nonce}\"";
            }
        }
        this.Shown?.Invoke(this, show);
        return refusal;
    }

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
