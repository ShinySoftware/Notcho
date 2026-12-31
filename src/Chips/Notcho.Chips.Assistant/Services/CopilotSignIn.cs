using Microsoft.Extensions.Logging;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;

namespace Notcho.Services;

/// <summary>Where a GitHub Copilot sign-in stands, for Settings ▸ Assistant.</summary>
/// <param name="Code">The code to type on GitHub's page while it's waited for.</param>
/// <param name="Url">GitHub's page for the code.</param>
/// <param name="Error">Why the last sign-in didn't finish (it timed out, it was refused, the network failed).</param>
public sealed record CopilotSignInState(string? Code, string? Url, string? Error)
{
    public bool Waiting => this.Code != null;
}

/// <summary>
/// Signing in to GitHub Copilot with GitHub's device code, and the short-lived Copilot token each request needs, as
/// Shiny.AiConversation's Copilot provider does it, but with the GitHub token kept in Notcho's secrets (so it syncs) and
/// the code shown in Settings rather than an alert. The code is copied to the clipboard and GitHub's page opened; the
/// sign-in is finished once it's typed there.
/// </summary>
[Singleton]
public sealed class CopilotSignIn(Secrets secrets, IDispatcher dispatcher, IClipboard clipboard, ILauncher launcher, Notcho.Services.CopilotSignInLocalized l, ILogger<CopilotSignIn> logger)
{
    // GitHub's own client id for Copilot's editors, as Shiny.AiConversation.Maui.GithubCopilot uses: Copilot's token
    // endpoint takes a token from no other app.
    const string ClientId = "Iv1.b507a08c87ecfe98";
    const string DeviceCodeUrl = "https://github.com/login/device/code";
    const string AccessTokenUrl = "https://github.com/login/oauth/access_token";
    const string CopilotTokenUrl = "https://api.github.com/copilot_internal/v2/token";

    static readonly HttpClient Http = new()
    {
        DefaultRequestHeaders =
        {
            { "Accept", "application/json" },
            { "User-Agent", "GitHubCopilotChat/0.26.7" }
        }
    };

    readonly Dictionary<string, CopilotSignInState> states = [];
    readonly Dictionary<string, (string GitHub, string Token, DateTimeOffset Expires)> tokens = [];
    readonly Dictionary<string, CancellationTokenSource> running = [];
    readonly Lock gate = new();

    /// <summary>A sign-in started, showed its code, finished or failed. The argument is the provider's id.</summary>
    public event EventHandler<string>? Changed;

    public CopilotSignInState State(string providerId)
    {
        lock (this.gate)
            return this.states.GetValueOrDefault(providerId) ?? new CopilotSignInState(null, null, null);
    }

    public bool IsSignedIn(string providerId) => !String.IsNullOrEmpty(secrets.AssistantKey(providerId));

    /// <summary>Starts signing in: the code is shown, copied and GitHub's page opened, then GitHub is asked until it's typed.</summary>
    public void Start(string providerId)
    {
        var cts = new CancellationTokenSource();
        lock (this.gate)
        {
            if (this.running.Remove(providerId, out var old))
                old.Cancel();
            this.running[providerId] = cts;
        }
        _ = this.RunAsync(providerId, cts);
    }

    public void Cancel(string providerId)
    {
        lock (this.gate)
        {
            if (this.running.Remove(providerId, out var cts))
                cts.Cancel();
            this.states.Remove(providerId);
        }
        this.Changed?.Invoke(this, providerId);
    }

    public void SignOut(string providerId)
    {
        this.Cancel(providerId);
        lock (this.gate)
            this.tokens.Remove(providerId);
        secrets.SetAssistantKey(providerId, null);
        this.Changed?.Invoke(this, providerId);
    }

    /// <summary>The Copilot token for requests, fetched again a minute before it runs out.</summary>
    /// <exception cref="InvalidOperationException">Not signed in, or GitHub no longer takes the sign-in.</exception>
    public async Task<string> CopilotTokenAsync(string providerId, CancellationToken ct)
    {
        var github = secrets.AssistantKey(providerId);
        if (String.IsNullOrEmpty(github))
            throw new InvalidOperationException(l.NotSignedIn);
        lock (this.gate)
        {
            if (this.tokens.TryGetValue(providerId, out var cached) && cached.GitHub == github && DateTimeOffset.UtcNow.AddMinutes(1) < cached.Expires)
                return cached.Token;
        }

        using var request = new HttpRequestMessage(HttpMethod.Get, CopilotTokenUrl);
        request.Headers.Authorization = new AuthenticationHeaderValue("token", github);
        using var response = await Http.SendAsync(request, ct).ConfigureAwait(false);
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            throw new InvalidOperationException(l.NotTaken);
        response.EnsureSuccessStatusCode();
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
        var token = json.RootElement.GetProperty("token").GetString() ?? "";
        var expires = DateTimeOffset.FromUnixTimeSeconds(json.RootElement.GetProperty("expires_at").GetInt64());
        lock (this.gate)
            this.tokens[providerId] = (github, token, expires);
        return token;
    }

    async Task RunAsync(string providerId, CancellationTokenSource cts)
    {
        try
        {
            using var codeResponse = await Http.PostAsync(DeviceCodeUrl, new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["client_id"] = ClientId,
                ["scope"] = "read:user"
            }), cts.Token).ConfigureAwait(false);
            codeResponse.EnsureSuccessStatusCode();
            using var code = JsonDocument.Parse(await codeResponse.Content.ReadAsStringAsync(cts.Token).ConfigureAwait(false));
            var deviceCode = code.RootElement.GetProperty("device_code").GetString()!;
            var userCode = code.RootElement.GetProperty("user_code").GetString()!;
            var url = code.RootElement.GetProperty("verification_uri").GetString()!;
            var interval = TimeSpan.FromSeconds(Math.Max(5, code.RootElement.GetProperty("interval").GetInt32()));
            cts.CancelAfter(TimeSpan.FromSeconds(code.RootElement.GetProperty("expires_in").GetInt32()));

            this.Set(providerId, new CopilotSignInState(userCode, url, null));
            await dispatcher.DispatchAsync(async () =>
            {
                await clipboard.SetTextAsync(userCode);
                await launcher.OpenAsync(new Uri(url));
            }).ConfigureAwait(false);

            var token = await this.PollAsync(deviceCode, interval, cts.Token).ConfigureAwait(false);
            secrets.SetAssistantKey(providerId, token);
            this.Finish(providerId, cts, null);
        }
        catch (OperationCanceledException)
        {
            // Cancelled here (nothing to say), or the code ran out before it was typed.
            if (this.IsCurrent(providerId, cts))
                this.Finish(providerId, cts, l.Expired);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "GitHub Copilot sign-in failed");
            this.Finish(providerId, cts, ex.Message);
        }
    }

    /// <summary>Asks GitHub for the token at the pace it asked for, until the code is typed (or runs out).</summary>
    async Task<string> PollAsync(string deviceCode, TimeSpan interval, CancellationToken ct)
    {
        string? token = null;
        while (token == null)
        {
            await Task.Delay(interval, ct).ConfigureAwait(false);
            token = await this.AskOnceAsync(deviceCode, ct).ConfigureAwait(false);
        }
        return token;
    }

    async Task<string?> AskOnceAsync(string deviceCode, CancellationToken ct)
    {
        var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["client_id"] = ClientId,
            ["device_code"] = deviceCode,
            ["grant_type"] = "urn:ietf:params:oauth:grant-type:device_code"
        });
        try
        {
            using var response = await Http.PostAsync(AccessTokenUrl, form, ct).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
            if (json.RootElement.TryGetProperty("error", out var error) && error.GetString() is "access_denied" or "expired_token")
                throw new InvalidOperationException(error.GetString() == "access_denied" ? l.Refused : l.Expired);
            return json.RootElement.TryGetProperty("access_token", out var token) && token.GetString() is { Length: > 0 } value ? value : null;
        }
        catch (HttpRequestException)
        {
            // A network blip: asked again next time round, until the code runs out.
            return null;
        }
    }

    bool IsCurrent(string providerId, CancellationTokenSource cts)
    {
        lock (this.gate)
            return this.running.GetValueOrDefault(providerId) == cts;
    }

    void Set(string providerId, CopilotSignInState state)
    {
        lock (this.gate)
            this.states[providerId] = state;
        this.Changed?.Invoke(this, providerId);
    }

    void Finish(string providerId, CancellationTokenSource cts, string? error)
    {
        lock (this.gate)
        {
            if (this.running.GetValueOrDefault(providerId) != cts)
                return;
            this.running.Remove(providerId);
            if (error == null)
                this.states.Remove(providerId);
            else
                this.states[providerId] = new CopilotSignInState(null, null, error);
        }
        this.Changed?.Invoke(this, providerId);
    }
}
