using System.ClientModel;
using System.ClientModel.Primitives;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.Extensions.AI;
using Notcho.Platform;
using OpenAI;

namespace Notcho.Services;

/// <summary>
/// Makes the chat client for a service set up in Settings ▸ Assistant, and lists the models it offers: Notcho's own
/// client for Claude (<see cref="ClaudeChatClient"/>: Anthropic's SDK can't run under NativeAOT), OpenAI's for
/// everything else (OpenAI, Azure, and every service that speaks its chat completions at an address of its own:
/// Copilot, Grok, Muse, Gemini, Mistral, OpenRouter and the local servers), and the computer's own model where the head
/// has one (<see cref="OnDeviceChatClient"/>). All as Microsoft.Extensions.AI's <see cref="IChatClient"/>.
/// </summary>
[Singleton]
public sealed class AiClients(Secrets secrets, CopilotSignIn copilot, IEnumerable<IOnDeviceModel> onDevice, Notcho.Services.AiClientsLocalized l)
{
    /// <summary>The head's on-device model; null on a head without one (Windows, Linux).</summary>
    readonly IOnDeviceModel? model = onDevice.FirstOrDefault();

    /// <summary>A reply's longest: Claude's API needs one, and a long answer shouldn't be cut off.</summary>
    const int MaxOutputTokens = 16_000;

    /// <summary>Why the service can't be used yet (no key, no address, no model); null when it can.</summary>
    public string? Problem(AiProvider provider)
    {
        var info = AiProviderInfo.For(provider.Kind);
        if (provider.Kind == AiProviderKind.OnDevice)
            return OnDeviceRules.Problem(this.model?.State) is { } state ? this.Why(state) : null;
        if (provider.Kind == AiProviderKind.GitHubCopilot && !copilot.IsSignedIn(provider.Id))
            return l.SignInFirst;
        if (info.NeedsKey && String.IsNullOrWhiteSpace(secrets.AssistantKey(provider.Id)))
            return l.KeyNeeded;
        if (info.EndpointEditable && !Uri.TryCreate(provider.EffectiveEndpoint, UriKind.Absolute, out _))
            return l.AddressNeeded;
        if (String.IsNullOrWhiteSpace(provider.Model))
            return l.ModelNeeded;
        return null;
    }

    public async Task<IChatClient> CreateAsync(AiProvider provider, CancellationToken ct = default)
    {
        if (this.Problem(provider) is { } problem)
            throw new InvalidOperationException(problem);
        var model = provider.Model.Trim();
        if (provider.Kind == AiProviderKind.OnDevice)
            return new OnDeviceChatClient(this.model!, model, this.Describe);
        if (provider.Kind == AiProviderKind.Anthropic)
            return new ClaudeChatClient(secrets.AssistantKey(provider.Id)!, model, MaxOutputTokens);
        var openAi = await this.OpenAiAsync(provider, ct).ConfigureAwait(false);
        return openAi.GetChatClient(model).AsIChatClient();
    }

    /// <summary>
    /// The models the service offers, sorted; asking for them is also how Settings checks a key works. Settings passes
    /// <paramref name="key"/> while one is typed and not saved yet, so it can be checked before it's kept.
    /// </summary>
    public async Task<IReadOnlyList<string>> ModelsAsync(AiProvider provider, string? key = null, CancellationToken ct = default)
    {
        var info = AiProviderInfo.For(provider.Kind);
        if (provider.Kind == AiProviderKind.OnDevice)
            return [info.DefaultModel];
        if (provider.Kind == AiProviderKind.GitHubCopilot && !copilot.IsSignedIn(provider.Id))
            throw new InvalidOperationException(l.SignInFirst);
        key = String.IsNullOrWhiteSpace(key) ? secrets.AssistantKey(provider.Id) : key.Trim();
        if (info.NeedsKey && String.IsNullOrWhiteSpace(key))
            throw new InvalidOperationException(l.KeyNeeded);

        IEnumerable<string> ids = provider.Kind switch
        {
            AiProviderKind.Anthropic => await new ClaudeChatClient(key!).ListModelsAsync(ct).ConfigureAwait(false),
            AiProviderKind.GitHubCopilot => await this.CopilotModelsAsync(provider, ct).ConfigureAwait(false),
            _ => (await (await this.OpenAiAsync(provider, ct, key).ConfigureAwait(false)).GetOpenAIModelClient().GetModelsAsync(ct).ConfigureAwait(false)).Value.Select(m => m.Id)
        };
        return ids.Where(id => !String.IsNullOrWhiteSpace(id)).Distinct().Order(StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>Whether Settings ▸ Assistant offers a kind to add: every kind, but the on-device model only where it's here.</summary>
    public bool Offers(AiProviderInfo info) => info.Kind != AiProviderKind.OnDevice || OnDeviceRules.Offers(this.model?.State);

    /// <summary>
    /// The tokens the service's model takes, for the session's compaction: the on-device model's own count where it gives
    /// one (it's larger on later systems), else what Notcho knows of the kind.
    /// </summary>
    public int? ContextWindow(AiProvider provider)
        => provider.Kind == AiProviderKind.OnDevice && this.model?.ContextSize is > 0 and var size
            ? size
            : AiProviderInfo.For(provider.Kind).ContextWindow;

    /// <summary>A line under the service in Settings saying what it is, for a kind that needs one; null for the rest.</summary>
    public string? About(AiProvider provider) => provider.Kind == AiProviderKind.OnDevice ? l.OnDeviceAbout : null;

    /// <summary>Why the on-device model can't answer, for the person.</summary>
    string Why(OnDeviceModelState state) => state switch
    {
        OnDeviceModelState.NotEligible => l.OnDeviceNotEligible,
        OnDeviceModelState.IntelligenceOff => l.OnDeviceIntelligenceOff,
        OnDeviceModelState.NotReady => l.OnDeviceNotReady,
        _ => l.OnDeviceUnsupported
    };

    /// <summary>What went wrong with an answer from the on-device model, for the person.</summary>
    string Describe(OnDeviceModelError error) => error switch
    {
        OnDeviceModelError.ContextExceeded => l.OnDeviceTooLong,
        OnDeviceModelError.AssetsUnavailable => l.OnDeviceNotReady,
        OnDeviceModelError.Guardrail => l.OnDeviceGuardrail,
        OnDeviceModelError.UnsupportedLanguage => l.OnDeviceLanguage,
        OnDeviceModelError.RateLimited => l.OnDeviceRateLimited,
        OnDeviceModelError.Busy => l.OnDeviceBusy,
        OnDeviceModelError.Refusal => l.OnDeviceRefusal,
        OnDeviceModelError.Unavailable when OnDeviceRules.Problem(this.model?.State) is { } state => this.Why(state),
        _ => l.OnDeviceFailed
    };

    /// <summary>Copilot's models: its own list, with the headers its API wants and the short-lived Copilot token.</summary>
    async Task<IEnumerable<string>> CopilotModelsAsync(AiProvider provider, CancellationToken ct)
    {
        var token = await copilot.CopilotTokenAsync(provider.Id, ct).ConfigureAwait(false);
        using var http = new HttpClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, provider.EffectiveEndpoint!.TrimEnd('/') + "/models");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        foreach (var (name, value) in CopilotHeaders.All)
            request.Headers.TryAddWithoutValidation(name, value);
        using var response = await http.SendAsync(request, ct).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
        return json.RootElement.GetProperty("data").EnumerateArray()
            .Select(m => m.TryGetProperty("id", out var id) ? id.GetString() ?? "" : "")
            .ToList();
    }

    /// <summary>OpenAI's client, at the service's address with its key (Copilot: its token and headers; a keyless local server: any key).</summary>
    async Task<OpenAIClient> OpenAiAsync(AiProvider provider, CancellationToken ct, string? typedKey = null)
    {
        var options = new OpenAIClientOptions();
        string key;
        switch (provider.Kind)
        {
            case AiProviderKind.GitHubCopilot:
                key = await copilot.CopilotTokenAsync(provider.Id, ct).ConfigureAwait(false);
                options.AddPolicy(new CopilotHeaders(), PipelinePosition.PerCall);
                break;
            default:
                // OpenAI's client won't go without a key; a local server ignores it.
                key = (typedKey ?? secrets.AssistantKey(provider.Id)) is { Length: > 0 } given ? given : "none";
                break;
        }
        if (provider.EffectiveEndpoint is { } endpoint)
            options.Endpoint = provider.Kind == AiProviderKind.AzureOpenAi ? AzureV1(endpoint) : new Uri(endpoint);
        return new OpenAIClient(new ApiKeyCredential(key), options);
    }

    /// <summary>Azure OpenAI's v1 API, which speaks OpenAI's, under the resource's address; the model is the deployment's name.</summary>
    public static Uri AzureV1(string endpoint)
    {
        var uri = endpoint.Trim().TrimEnd('/');
        if (!uri.EndsWith("/openai/v1", StringComparison.OrdinalIgnoreCase))
            uri += "/openai/v1";
        return new Uri(uri + "/");
    }

    /// <summary>The headers Copilot's API asks of an editor, on every request.</summary>
    sealed class CopilotHeaders : PipelinePolicy
    {
        public static readonly (string Name, string Value)[] All =
        [
            ("Editor-Version", "vscode/1.96.2"),
            ("Editor-Plugin-Version", "copilot-chat/0.26.7"),
            ("Copilot-Integration-Id", "vscode-chat"),
            ("Openai-Intent", "conversation-panel")
        ];

        public override void Process(PipelineMessage message, IReadOnlyList<PipelinePolicy> pipeline, int currentIndex)
        {
            Add(message);
            ProcessNext(message, pipeline, currentIndex);
        }

        public override ValueTask ProcessAsync(PipelineMessage message, IReadOnlyList<PipelinePolicy> pipeline, int currentIndex)
        {
            Add(message);
            return ProcessNextAsync(message, pipeline, currentIndex);
        }

        static void Add(PipelineMessage message)
        {
            foreach (var (name, value) in All)
                message.Request.Headers.Set(name, value);
        }
    }
}
