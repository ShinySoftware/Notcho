namespace Notcho.Services;

/// <summary>The receiver's identity, on the secure store under the name it always had.</summary>
public static class AirPlaySecrets
{
    extension(Secrets secrets)
    {
        /// <summary>The receiver's pairing identity (its long-term key): devices that paired know it by this.</summary>
        public string? AirPlayIdentity
        {
            get => secrets.Get("AirPlayIdentity");
            set => secrets.Set("AirPlayIdentity", value);
        }
    }
}
