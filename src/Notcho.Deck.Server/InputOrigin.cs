namespace Notcho.Deck.Server;

/// <summary>
/// Whether a WebSocket upgrade came from a page this computer served, for every module's socket. A browser applies no
/// CORS to an upgrade, so without this any page open in the phone's browser could open the socket. A browser always
/// sends <c>Origin</c> on an upgrade and a page can't forge it, so a missing one is refused too.
/// </summary>
public static class InputOrigin
{
    public static bool IsSameOrigin(string? origin, string? host)
    {
        if (String.IsNullOrWhiteSpace(origin) || String.IsNullOrWhiteSpace(host))
            return false;
        if (!Uri.TryCreate(origin, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            return false;

        // Authority leaves out a scheme's default port, and so does a browser's Host header.
        return String.Equals(uri.Authority, host.Trim(), StringComparison.OrdinalIgnoreCase);
    }
}
