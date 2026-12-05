namespace Notcho.Services;

/// <summary>Notcho Drop's identity, on the secure store under the name it always had.</summary>
public static class DropSecrets
{
    extension(Secrets secrets)
    {
        /// <summary>This install's Notcho Drop identity (see Notcho.Drop.DropIdentity), private key included: never backed up.</summary>
        public string? DropIdentity
        {
            get => secrets.Get("DropIdentity");
            set => secrets.Set("DropIdentity", value);
        }
    }
}
