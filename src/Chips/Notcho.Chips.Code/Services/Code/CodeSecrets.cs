namespace Notcho.Services;

/// <summary>The Code chip's tokens, one per server, on the secure store under the names they always had.</summary>
public static class CodeSecrets
{
    extension(Secrets secrets)
    {
        /// <summary>The access token for a code provider's server (see <see cref="CodeAccount.Host"/>); null for none.</summary>
        public string? CodeToken(CodeProvider provider, string host) => secrets.Get(CodeTokenKey(provider, host));

        public void SetCodeToken(CodeProvider provider, string host, string? token) => secrets.Set(CodeTokenKey(provider, host), token);
    }

    public static string CodeTokenKey(CodeProvider provider, string host) => $"CodeToken|{provider}|{host.ToLowerInvariant()}";
}
