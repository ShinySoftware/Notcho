using Shiny;
using Notcho.Chips;

namespace Notcho.Services.Deck;

/// <summary>
/// Pairing phones for every feature's phone page (<see cref="IWebPairing"/>), over the Deck's server, which serves the pages:
/// its code, its paired phones (kept where the Deck always kept them, so phones paired before carry on) and what each is
/// allowed (<see cref="PhoneGrants"/>). Settings ▸ Paired Devices and the Deck tab's pairing card both draw from it.
/// </summary>
[Singleton]
public sealed class WebPairingService : IWebPairing
{
    readonly DeckRemote remote;
    readonly DeckSettings settings;
    readonly PhoneGrants grants;

    public WebPairingService(DeckRemote remote, DeckSettings settings, PhoneGrants grants)
    {
        this.remote = remote;
        this.settings = settings;
        this.grants = grants;
        // DeckRemote raises on the main thread, the grants' change included.
        remote.Changed += (_, _) => this.Changed?.Invoke(this, EventArgs.Empty);
        settings.Changed += (_, key) =>
        {
            if (key == nameof(DeckSettings.DeckAskBeforePairing))
                this.Changed?.Invoke(this, EventArgs.Empty);
        };
    }

    public bool IsOn => this.remote.IsOn;

    public Task TurnOnAsync() => this.remote.TurnOnAsync();

    public string? Code => this.remote.PairingCode;

    public DateTimeOffset CodeExpiresAt => this.remote.PairingExpiresAt;

    public void NewCode() => this.remote.NewCode();

    public string? PairingUrl => this.remote.PairingUrl;

    public bool AskFirst
    {
        get => this.settings.DeckAskBeforePairing;
        set => this.settings.DeckAskBeforePairing = value;
    }

    public string? Pending => this.remote.PendingPairing;

    public void Approve(bool allow) => this.remote.Approve(allow);

    public IReadOnlyList<WebPhone> Phones => [.. this.remote.Devices.Select(d => new WebPhone(d.Id, d.Name, d.PairedAt, d.LastSeen))];

    public bool IsConnected(string phoneId) => this.remote.ConnectedDeviceIds.Contains(phoneId);

    public IReadOnlyList<IWebGrant> Grants => this.grants.Grants;

    public bool IsAllowed(string phoneId, string grantId) => this.grants.IsAllowed(phoneId, grantId);

    public void Allow(string phoneId, string grantId, bool allow) => this.grants.Allow(phoneId, grantId, allow);

    public void Remove(string phoneId) => this.remote.Revoke(phoneId);

    public void RemoveAll() => this.remote.RevokeAll();

    public event EventHandler? Changed;
}
