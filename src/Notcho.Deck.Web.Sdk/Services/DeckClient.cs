using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using Microsoft.AspNetCore.Components.WebAssembly.Http;
using Microsoft.JSInterop;

namespace Notcho.Deck.Web.Services;

/// <summary>The device token was refused: this phone isn't paired (any more).</summary>
public sealed class NotPairedException() : Exception("This device isn't paired.");

/// <summary>Talks to Notcho: pairing, the deck, presses, dials, images, and the stream of changes.</summary>
public sealed class DeckClient(HttpClient http, IJSRuntime js, DeckClientLocalized l)
{
    const string TokenKey = "notcho.deck.token";
    const string DeviceKey = "notcho.deck.device";

    readonly Dictionary<string, string> images = new();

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
        this.images.Clear();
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
            using var request = this.Request(HttpMethod.Get, DeckRoutes.Deck);
            using var response = await http.SendAsync(request);
            return response.StatusCode != HttpStatusCode.Unauthorized;
        }
        catch (HttpRequestException)
        {
            return true;
        }
    }

    public async Task<DeckView> GetDeckAsync(CancellationToken cancellationToken = default)
    {
        using var request = this.Request(HttpMethod.Get, DeckRoutes.Deck);
        using var response = await http.SendAsync(request, cancellationToken);
        await ThrowIfUnauthorized(response);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync(DeckJson.Default.DeckView, cancellationToken) ?? throw new InvalidOperationException("No deck.");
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

    /// <returns>Null when it ran; otherwise why not.</returns>
    public async Task<string?> PressAsync(string id)
    {
        try
        {
            using var request = this.Request(HttpMethod.Post, DeckRoutes.Press(id));
            using var response = await http.SendAsync(request);
            await ThrowIfUnauthorized(response);
            return response.IsSuccessStatusCode ? null : await this.ErrorAsync(response);
        }
        catch (HttpRequestException)
        {
            return l.CantReach;
        }
    }

    public async Task<string?> SetDialAsync(string id, double value)
    {
        try
        {
            using var request = this.Request(HttpMethod.Post, DeckRoutes.Dial(id));
            request.Content = JsonContent.Create(new DialRequest(value), DeckJson.Default.DialRequest);
            using var response = await http.SendAsync(request);
            await ThrowIfUnauthorized(response);
            return response.IsSuccessStatusCode ? null : await this.ErrorAsync(response);
        }
        catch (HttpRequestException)
        {
            return l.CantReach;
        }
    }

    /// <summary>
    /// Turns a relative dial (a jog wheel) by some notches, positive clockwise. A computer from before relative dials
    /// takes it as a value of 0, which only a dial it has can't be; it has none of these.
    /// </summary>
    /// <returns>Null when it turned; otherwise why not.</returns>
    public async Task<string?> TurnDialAsync(string id, int notches)
    {
        try
        {
            using var request = this.Request(HttpMethod.Post, DeckRoutes.Dial(id));
            request.Content = JsonContent.Create(new DialRequest(Turn: notches), DeckJson.Default.DialRequest);
            using var response = await http.SendAsync(request);
            await ThrowIfUnauthorized(response);
            return response.IsSuccessStatusCode ? null : await this.ErrorAsync(response);
        }
        catch (HttpRequestException)
        {
            return l.CantReach;
        }
    }

    /// <summary>A key image as a data URL, fetched once (images need the token, which an img tag can't send).</summary>
    public async Task<string?> ImageAsync(string imageId)
    {
        if (this.images.TryGetValue(imageId, out var cached))
            return cached;
        try
        {
            using var request = this.Request(HttpMethod.Get, DeckRoutes.Image(imageId));
            using var response = await http.SendAsync(request);
            if (!response.IsSuccessStatusCode)
                return null;
            var image = await response.Content.ReadFromJsonAsync(DeckJson.Default.ImageResponse);
            if (image == null)
                return null;
            var url = $"data:{image.ContentType};base64,{image.Data}";
            this.images[imageId] = url;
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
