namespace Notcho.Services;

/// <summary>
/// The Assistant's secrets, one per service set up: its API key, or for GitHub Copilot the GitHub token its sign-in got.
/// Synced to paired computers with Settings sync, as the person chose, so each of them can use the services.
/// </summary>
public static class AssistantSecrets
{
    extension(Secrets secrets)
    {
        /// <summary>The service's key or token; null for none.</summary>
        public string? AssistantKey(string providerId) => secrets.Get(AssistantKeyName(providerId));

        public void SetAssistantKey(string providerId, string? key) => secrets.Set(AssistantKeyName(providerId), key);
    }

    public static string AssistantKeyName(string providerId) => $"AssistantKey|{providerId}";
}
