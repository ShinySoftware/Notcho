namespace Notcho.Services;

/// <summary>A kind of AI service the Assistant talks to. Stored by name with each provider: never renamed.</summary>
public enum AiProviderKind
{
    OpenAi,
    Anthropic,
    AzureOpenAi,
    GitHubCopilot,
    Grok,
    Muse,
    Gemini,
    Mistral,
    OpenRouter,
    Ollama,
    LmStudio,
    /// <summary>Any other service that speaks OpenAI's chat completions, at an address given.</summary>
    Custom,
    /// <summary>
    /// The language model that comes with the system and runs on this computer (<see cref="Notcho.Platform.IOnDeviceModel"/>):
    /// on a Mac, macOS 26's with Apple Intelligence. No key, no address, no model to pick.
    /// </summary>
    OnDevice
}

/// <summary>
/// One AI service set up in Settings ▸ Assistant: which kind, the model, and the address where the kind takes one. Its
/// key (or its Copilot sign-in) is a secret of its own, under its <see cref="Id"/> (see <see cref="AssistantSecrets"/>).
/// </summary>
/// <param name="Id">Made when it's added and never changed: the default provider and its secret are kept by it.</param>
/// <param name="Name">What the person called it; the kind's name until they do.</param>
public sealed record AiProvider(string Id, AiProviderKind Kind, string Model, string? Endpoint, string Name)
{
    /// <summary>As it's stored: the parts joined with '|', the name last, so a '|' in the name is kept.</summary>
    public string Format() => String.Join('|', this.Id, this.Kind, this.Model, this.Endpoint ?? "", this.Name);

    /// <summary>A stored provider; null for a line that isn't one (or of a kind this version doesn't know).</summary>
    public static AiProvider? Parse(string line)
    {
        var parts = line.Split('|', 5);
        if (parts.Length < 5 || parts[0].Length == 0 || !Enum.TryParse<AiProviderKind>(parts[1], out var kind))
            return null;
        return new AiProvider(parts[0], kind, parts[2], parts[3].Length > 0 ? parts[3] : null, parts[4]);
    }

    /// <summary>The address its requests go to: the one given where the kind takes one, else the kind's own.</summary>
    public string? EffectiveEndpoint => AiProviderInfo.For(this.Kind).EndpointEditable && !String.IsNullOrWhiteSpace(this.Endpoint)
        ? this.Endpoint.Trim()
        : AiProviderInfo.For(this.Kind).Endpoint;
}

/// <summary>What Notcho knows about each kind of service: its name, address, a model to start with, and what it needs.</summary>
/// <param name="Name">The service's own name (a brand, not translated); null for one named in Notcho's language.</param>
/// <param name="Endpoint">Its OpenAI-compatible address; null for OpenAI's own client's default, and for Claude's (Notcho's client, at api.anthropic.com).</param>
/// <param name="EndpointEditable">The person gives the address (Azure's resource, a local server's port, a custom service).</param>
/// <param name="NeedsKey">An API key is required; the local servers and custom services may do without.</param>
/// <param name="TakesKey">An API key can be given at all (Copilot signs in instead).</param>
/// <param name="KeysUrl">Where the person gets a key.</param>
/// <param name="ContextWindow">Tokens the model can take, for the conversation's "getting long" warning; null when it varies too much to say.</param>
/// <param name="TakesTools">The chips' tools are given to it; the on-device model answers from text alone (see <see cref="OnDeviceChatClient"/>).</param>
public sealed record AiProviderInfo(
    AiProviderKind Kind,
    string? Name,
    string? Endpoint,
    bool EndpointEditable,
    bool NeedsKey,
    bool TakesKey,
    string DefaultModel,
    string? KeysUrl,
    int? ContextWindow,
    bool TakesTools = true)
{
    public static readonly IReadOnlyList<AiProviderInfo> All =
    [
        new(AiProviderKind.OpenAi, "OpenAI", null, false, true, true, "gpt-5", "https://platform.openai.com/api-keys", 128_000),
        new(AiProviderKind.Anthropic, "Anthropic Claude", null, false, true, true, "claude-opus-5-5", "https://console.anthropic.com/settings/keys", 1_000_000),
        new(AiProviderKind.GitHubCopilot, "GitHub Copilot", "https://api.githubcopilot.com", false, false, false, "gpt-4.1", null, 64_000),
        new(AiProviderKind.Grok, "xAI Grok", "https://api.x.ai/v1", false, true, true, "grok-4", "https://console.x.ai", 256_000),
        new(AiProviderKind.Muse, "Meta Muse", "https://api.meta.ai/v1", false, true, true, "muse-spark-1.3", "https://dev.meta.ai", null),
        new(AiProviderKind.Gemini, "Google Gemini", "https://generativelanguage.googleapis.com/v1beta/openai/", false, true, true, "gemini-2.5-flash", "https://aistudio.google.com/apikey", 1_000_000),
        new(AiProviderKind.Mistral, "Mistral", "https://api.mistral.ai/v1", false, true, true, "mistral-large-latest", "https://console.mistral.ai/api-keys", 128_000),
        new(AiProviderKind.OpenRouter, "OpenRouter", "https://openrouter.ai/api/v1", false, true, true, "openrouter/auto", "https://openrouter.ai/keys", null),
        new(AiProviderKind.AzureOpenAi, "Azure OpenAI", null, true, true, true, "gpt-5", null, 128_000),
        new(AiProviderKind.Ollama, "Ollama", "http://localhost:11434/v1", true, false, true, "llama3.2", null, null),
        new(AiProviderKind.LmStudio, "LM Studio", "http://localhost:1234/v1", true, false, true, "", null, null),
        // The system's model, whose context is 4,096 tokens on macOS 26 (more on later systems, which the model says:
        // AiClients.ContextWindow asks it). Its one model is the system's own.
        new(AiProviderKind.OnDevice, "Apple Intelligence", null, false, false, false, OnDeviceModelId, null, 4_096, TakesTools: false),
        new(AiProviderKind.Custom, null, null, true, false, true, "", null, null)
    ];

    /// <summary>The on-device service's one model: the system's own, so there's nothing to pick.</summary>
    public const string OnDeviceModelId = "system";

    public static AiProviderInfo For(AiProviderKind kind) => All.First(i => i.Kind == kind);
}
