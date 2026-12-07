namespace Notcho.Services.Deck;

/// <summary>The deck's secrets, in <see cref="Secrets"/> under the names they always had.</summary>
public static class DeckSecrets
{
    /// <summary>The paired phones' token hashes: this computer's alone, never backed up (see <see cref="LocalSecret"/>).</summary>
    public const string TokenHashesKey = "DeckTokenHashes";

    extension(Secrets secrets)
    {
        /// <summary>This computer's certificate for Remote and Share, private key included (base64 PKCS#12).</summary>
        public string? DeckCertificate
        {
            get => secrets.Get("DeckCertificate");
            set => secrets.Set("DeckCertificate", value);
        }

        /// <summary>The paired phones' token hashes, by device id, as JSON.</summary>
        public string? DeckTokenHashes
        {
            get => secrets.Get(TokenHashesKey);
            set => secrets.Set(TokenHashesKey, value);
        }
    }
}
