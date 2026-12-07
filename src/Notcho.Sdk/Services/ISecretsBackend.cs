namespace Notcho.Services;

/// <summary>
/// Where <see cref="Secrets"/> keeps its tokens: a table in Notcho's own database, beside the chips' settings, so they
/// go wherever Notcho's data goes and a backup can carry them (encrypted with a password of your choosing).
/// </summary>
public interface ISecretsBackend
{
    /// <summary>Every name kept, by name, an empty value for one known to have none. Read once, as Notcho starts.</summary>
    IReadOnlyDictionary<string, string> LoadSecrets();

    /// <summary>Keeps <paramref name="value"/> as <paramref name="key"/> (empty for none). Written in the background, in order.</summary>
    void SaveSecret(string key, string value);
}
