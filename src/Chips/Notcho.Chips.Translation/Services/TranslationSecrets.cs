namespace Notcho.Services;

/// <summary>The Translation chip's DeepL key, on the secure store under the name it always had.</summary>
public static class TranslationSecrets
{
    /// <summary>The key's name, which <see cref="Secrets.Changed"/> passes when it's saved or removed.</summary>
    public const string DeepLKey = nameof(DeepLKey);

    extension(Secrets secrets)
    {
        /// <summary>A DeepL API key: DeepL translates when there is one, else the computer's own translator.</summary>
        public string? DeepLKey
        {
            get => secrets.Get(TranslationSecrets.DeepLKey);
            set => secrets.Set(TranslationSecrets.DeepLKey, value);
        }
    }
}
