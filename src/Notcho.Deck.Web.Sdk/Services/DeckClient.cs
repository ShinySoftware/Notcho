using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using Microsoft.AspNetCore.Components.WebAssembly.Http;
using Microsoft.JSInterop;

namespace Notcho.Deck.Web.Services;

/// <summary>The device token was refused: this phone isn't paired (any more).</summary>
public sealed class NotPairedException() : Exception("This device isn't paired.");

/// <summary>
/// Talks to Notcho over plain HTTP: pairing, who the computer is, which pages it shows, the other computers, a module's
/// files, and the stream the shell follows. What a page does is on its module's hub.
/// </summary>
public sealed class DeckClient(HttpClient http, IJSRuntime js, DeckClientLocalized l)
{
    const string TokenKey = "notcho.deck.token";
    const string DeviceKey = "notcho.deck.device";

    readonly Dictionary<string, string> files = new();

    public string? Token { get; private set; }

    public string? DeviceId { get; private set; }

    public bool IsPaired => this.Token != null;

    public async Task LoadAsync()
    {
        this.Token = await js.InvokeAsync<string?>("notchoDeck.getItem", TokenKey);
        this.DeviceId = await js.InvokeAsync<string?>("notchoDeck.getItem", DeviceKey);
    }

    public async Task ForgetAsync()
    {
        this.Token = null;
        this.DeviceId = null;
        this.files.Clear();
        await js.InvokeVoidAsync("notchoDeck.setItem", TokenKey, null);
        await js.InvokeVoidAsync("notchoDeck.setItem", DeviceKey, null);
    }

    /// <returns>Null when paired; otherwise why not, to show.</returns>
    public async Task<string?> PairAsync(string code, string deviceName)
    {
        try
        {
            using var response = await http.PostAsJsonAsync(DeckRoutes.Pair, new PairRequest(code, deviceName), DeckJson.Default.PairRequest);
            if (!response.IsSuccessStatusCode)
                return await this.ErrorAsync(response);

            var paired = await response.Content.ReadFromJsonAsync(DeckJson.Default.PairResponse);
            if (paired == null)
                return l.Unexpected;
            this.Token = paired.Token;
            this.DeviceId = paired.DeviceId;
            await js.InvokeVoidAsync("notchoDeck.setItem", TokenKey, paired.Token);
            await js.InvokeVoidAsync("notchoDeck.setItem", DeviceKey, paired.DeviceId);
            return null;
        }
        catch (HttpRequestException)
        {
            return l.CantReachPairing;
        }
    }

    /// <summary>
    /// Whether this phone's pairing still holds: false only when Notcho turns its token away (the phone was removed).
    /// A computer that can't be reached right now counts as still paired, since nothing says otherwise.
    /// </summary>
    public async Task<bool> IsStillPairedAsync()
    {
        if (!this.IsPaired)
            return false;
        try
        {
            using var request = this.Request(HttpMethod.Get, DeckRoutes.Hello);
            using var response = await http.SendAsync(request);
            return response.StatusCode != HttpStatusCode.Unauthorized;
        }
        catch (HttpRequestException)
        {
            return true;
        }
    }

    /// <summary>Who the computer is. Throws <see cref="NotPairedException"/> when it turns this phone's token away.</summary>
    public async Task<DeckHello> GetHelloAsync(CancellationToken cancellationToken = default)
    {
        using var request = this.Request(HttpMethod.Get, DeckRoutes.Hello);
        using var response = await http.SendAsync(request, cancellationToken);
        await ThrowIfUnauthorized(response);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync(DeckJson.Default.DeckHello, cancellationToken) ?? throw new InvalidOperationException("No answer.");
    }

    /// <summary>
    /// The modules whose pages the computer shows; null when it doesn't say. A computer without <c>/api/pages</c> (404)
    /// shows every page, and so does an answer that can't be read: hiding a page by mistake would lose it.
    /// </summary>
    public async Task<IReadOnlyCollection<string>?> GetShownModulesAsync(CancellationToken cancellationToken = default)
    {
        using var request = this.Request(HttpMethod.Get, DeckRoutes.Pages);
        using var response = await http.SendAsync(request, cancellationToken);
        if (!response.IsSuccessStatusCode)
            return null;
        try
        {
            var pages = await response.Content.ReadFromJsonAsync(DeckJson.Default.PageStateArray, cancellationToken);
            return pages == null ? null : Shown(pages);
        }
        catch (System.Text.Json.JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// The other Notchos on the network with their Deck on, to move to; none when the computer doesn't say (one from before
    /// it could), when it can't be reached, or when it keeps to itself.
    /// </summary>
    public async Task<IReadOnlyList<DeckComputer>> GetComputersAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            using var request = this.Request(HttpMethod.Get, DeckRoutes.Computers);
            using var response = await http.SendAsync(request, cancellationToken);
            if (!response.IsSuccessStatusCode)
                return [];
            return await response.Content.ReadFromJsonAsync(DeckJson.Default.DeckComputerArray, cancellationToken) ?? [];
        }
        catch (Exception ex) when (ex is HttpRequestException or System.Text.Json.JsonException)
        {
            return [];
        }
    }

    public static IReadOnlyCollection<string> Shown(IEnumerable<PageState> pages)
        => pages.Where(p => p.Shown).Select(p => p.Id).ToHashSet(StringComparer.Ordinal);

    /// <summary>
    /// One of a module's files (<c>/api/p/{module}/f/{name}</c>) as a data URL, fetched once: it needs the token, which an
    /// img tag can't send. Null when there's no such file, or the computer can't be reached.
    /// </summary>
    public async Task<string?> FileUrlAsync(string moduleId, string name)
    {
        var key = moduleId + "/" + name;
        if (this.files.TryGetValue(key, out var cached))
            return cached;
        try
        {
            using var request = this.Request(HttpMethod.Get, DeckRoutes.File(moduleId, name));
            using var response = await http.SendAsync(request);
            if (!response.IsSuccessStatusCode)
                return null;
            var type = response.Content.Headers.ContentType?.MediaType ?? "application/octet-stream";
            var bytes = await response.Content.ReadAsByteArrayAsync();
            var url = $"data:{type};base64,{Convert.ToBase64String(bytes)}";
            this.files[key] = url;
            return url;
        }
        catch (HttpRequestException)
        {
            return null;
        }
    }

    /// <summary>
    /// Reads the stream of changes until it ends or is cancelled, handing each event over. Throws
    /// <see cref="NotPairedException"/> when the token is refused.
    /// </summary>
    public async Task ListenAsync(Func<string, string, Task> onEvent, CancellationToken cancellationToken)
    {
        using var request = this.Request(HttpMethod.Get, DeckRoutes.Events);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));
        request.SetBrowserResponseStreamingEnabled(true);
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        await ThrowIfUnauthorized(response);
        response.EnsureSuccessStatusCode();

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var reader = new StreamReader(stream, Encoding.UTF8);
        var name = "message";
        var data = new StringBuilder();
        while (!cancellationToken.IsCancellationRequested)
        {
            var line = await reader.ReadLineAsync(cancellationToken);
            if (line == null)
                return;

            if (line.Length == 0)
            {
                if (data.Length > 0)
                    await onEvent(name, data.ToString());
                name = "message";
                data.Clear();
            }
            else if (line.StartsWith("event:", StringComparison.Ordinal))
            {
                name = line[6..].Trim();
            }
            else if (line.StartsWith("data:", StringComparison.Ordinal))
            {
                if (data.Length > 0)
                    data.Append('\n');
                data.Append(line[5..].TrimStart());
            }
        }
    }

    HttpRequestMessage Request(HttpMethod method, string path)
    {
        var request = new HttpRequestMessage(method, path);
        if (this.Token != null)
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", this.Token);
        return request;
    }

    static async Task ThrowIfUnauthorized(HttpResponseMessage response)
    {
        if (response.StatusCode == HttpStatusCode.Unauthorized)
            throw new NotPairedException();
        await Task.CompletedTask;
    }

    async Task<string> ErrorAsync(HttpResponseMessage response)
    {
        try
        {
            var error = await response.Content.ReadFromJsonAsync(DeckJson.Default.ErrorResponse);
            return error?.Error ?? l.NotchoSaidFormat((int)response.StatusCode);
        }
        catch
        {
            return l.NotchoSaidFormat((int)response.StatusCode);
        }
    }
}
