namespace Notcho.Services;

/// <summary>The Social chip's token, on the secure store under the name it always had.</summary>
public static class SocialSecrets
{
    extension(Secrets secrets)
    {
        /// <summary>An X API bearer token. X has no free way to read posts, so without one there's no X.</summary>
        public string? XBearerToken
        {
            get => secrets.Get("XBearerToken");
            set => secrets.Set("XBearerToken", value);
        }
    }
}
