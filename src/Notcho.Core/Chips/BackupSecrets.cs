using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace Notcho.Chips;

/// <summary>
/// A backup's secrets, sealed with a password: a key drawn from it with PBKDF2 (SHA-256, 600,000 rounds, a random salt),
/// and the tokens as JSON encrypted with AES-256-GCM, whose tag also tells a wrong password from a right one and catches
/// any change to what was sealed. Without the password the file says only how many bytes it holds.
/// </summary>
public static class BackupSecrets
{
    public const string Kdf = "PBKDF2-SHA256";
    public const string Cipher = "AES-256-GCM";
    public const int Iterations = 600_000;
    const int SaltBytes = 16;
    const int NonceBytes = 12;
    const int TagBytes = 16;
    const int KeyBytes = 32;
    /// <summary>Bound to what's sealed, so a sealed block can't be passed off as anything else.</summary>
    static readonly byte[] Context = "Notcho backup secrets 1"u8.ToArray();

    /// <summary>The secrets, sealed with <paramref name="password"/>.</summary>
    public static JsonObject Seal(IReadOnlyDictionary<string, string> secrets, string password)
    {
        var values = new JsonObject();
        foreach (var (name, value) in secrets.OrderBy(s => s.Key, StringComparer.Ordinal))
            values[name] = value;
        var plain = Encoding.UTF8.GetBytes(values.ToJsonString());
        var salt = RandomNumberGenerator.GetBytes(SaltBytes);
        var nonce = RandomNumberGenerator.GetBytes(NonceBytes);
        var sealedBytes = new byte[plain.Length + TagBytes];
        var key = Key(password, salt, Iterations);
        try
        {
            using var aes = new AesGcm(key, TagBytes);
            aes.Encrypt(nonce, plain, sealedBytes.AsSpan(0, plain.Length), sealedBytes.AsSpan(plain.Length), Context);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
            CryptographicOperations.ZeroMemory(plain);
        }
        return new JsonObject
        {
            ["kdf"] = Kdf,
            ["iterations"] = Iterations,
            ["salt"] = Convert.ToBase64String(salt),
            ["cipher"] = Cipher,
            ["nonce"] = Convert.ToBase64String(nonce),
            ["data"] = Convert.ToBase64String(sealedBytes)
        };
    }

    /// <summary>The secrets <see cref="Seal"/> sealed, opened with <paramref name="password"/>.</summary>
    /// <exception cref="CryptographicException">The password is wrong, or what was sealed has been changed.</exception>
    /// <exception cref="FormatException">It isn't a sealed block this version reads.</exception>
    public static IReadOnlyDictionary<string, string> Open(JsonObject block, string password)
    {
        if (Text(block["kdf"]) != Kdf || Text(block["cipher"]) != Cipher
            || block["iterations"] is not JsonValue rounds || !rounds.TryGetValue<int>(out var iterations) || iterations < 100_000 || iterations > 10_000_000)
            throw new FormatException("unknown encryption");

        byte[] salt, nonce, sealedBytes;
        try
        {
            salt = Convert.FromBase64String(Text(block["salt"]) ?? "");
            nonce = Convert.FromBase64String(Text(block["nonce"]) ?? "");
            sealedBytes = Convert.FromBase64String(Text(block["data"]) ?? "");
        }
        catch (FormatException ex)
        {
            throw new FormatException("damaged encryption", ex);
        }
        if (salt.Length != SaltBytes || nonce.Length != NonceBytes || sealedBytes.Length < TagBytes)
            throw new FormatException("damaged encryption");

        var plain = new byte[sealedBytes.Length - TagBytes];
        var key = Key(password, salt, iterations);
        try
        {
            using var aes = new AesGcm(key, TagBytes);
            aes.Decrypt(nonce, sealedBytes.AsSpan(0, plain.Length), sealedBytes.AsSpan(plain.Length), plain, Context);
            var values = JsonNode.Parse(plain) as JsonObject ?? throw new FormatException("damaged encryption");
            return values
                .Where(v => Text(v.Value) is { Length: > 0 })
                .ToDictionary(v => v.Key, v => Text(v.Value)!);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
            CryptographicOperations.ZeroMemory(plain);
        }
    }

    static byte[] Key(string password, byte[] salt, int iterations)
        => Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(password), salt, iterations, HashAlgorithmName.SHA256, KeyBytes);

    static string? Text(JsonNode? node) => node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;
}
