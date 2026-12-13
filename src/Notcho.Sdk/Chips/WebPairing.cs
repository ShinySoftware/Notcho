using System.Diagnostics.CodeAnalysis;
using Microsoft.Extensions.DependencyInjection;

namespace Notcho.Chips;

/// <summary>A phone (or any browser) paired with this computer, for the features' phone pages.</summary>
public sealed record WebPhone(string Id, string Name, DateTimeOffset PairedAt, DateTimeOffset LastSeen);

/// <summary>
/// Something a paired phone needs to be allowed before a feature's phone page works for it: Mouse and keyboard, Drawing on
/// the screen. Given phone by phone in Settings ▸ Paired Devices. A chip registers one with <c>chip.WebGrant&lt;T&gt;()</c>, and its
/// page's module names it (<c>IDeckPageModule.Grant</c>), so the server refuses a phone without it before the module ever
/// hears of it. A page any paired phone may use needs none.
/// </summary>
public interface IWebGrant
{
    /// <summary>Stored with each phone's grants: lower case, unique, never renamed.</summary>
    string Id { get; }

    /// <summary>What Settings ▸ Paired Devices calls it, in Notcho's language.</summary>
    string Name { get; }

    /// <summary>What allowing it lets a phone do, for its row.</summary>
    string Description { get; }

    /// <summary>An SF Symbol for its row (with a Segoe glyph in the Windows head's SymbolGlyphs).</summary>
    string Symbol { get; }

    /// <summary>
    /// Whether a phone has it until it's turned off for that phone: true for what only shows (drawing on the screen), false
    /// for what takes over the computer (its mouse and keyboard).
    /// </summary>
    bool AllowedAtFirst { get; }

    /// <summary>Whether this computer can do it at all; one it can't isn't listed.</summary>
    bool IsAvailable => true;
}

/// <summary>
/// Pairing phones with this computer, for every feature's phone page: the code and QR code a phone pairs with, asking
/// before one pairs, the phones paired and what each is allowed (<see cref="IWebGrant"/>), and removing them. One for the
/// whole app, behind Settings ▸ Paired Devices; a feature asks it rather than pairing phones of its own. The phone pages are served
/// by the Deck's server, so pairing needs it on (<see cref="IsOn"/>).
/// </summary>
/// <remarks>Its members may be read on any thread; <see cref="Changed"/> is raised on the main thread.</remarks>
public interface IWebPairing
{
    /// <summary>Whether phones can be paired now: the server they pair with is on.</summary>
    bool IsOn { get; }

    /// <summary>Turns the server on, so a phone can pair.</summary>
    Task TurnOnAsync();

    /// <summary>The code a phone types to pair, while <see cref="IsOn"/>; a new one comes after each pairing and every few minutes.</summary>
    string? Code { get; }

    /// <summary>When <see cref="Code"/> is replaced.</summary>
    DateTimeOffset CodeExpiresAt { get; }

    /// <summary>A new code now; the old one stops working.</summary>
    void NewCode();

    /// <summary>What the QR code holds: the address with the code, so scanning it pairs straight away.</summary>
    string? PairingUrl { get; }

    /// <summary>Each new phone waits for an Allow / Deny in the notch, as well as giving the right code.</summary>
    bool AskFirst { get; set; }

    /// <summary>The phone waiting for Allow / Deny, when <see cref="AskFirst"/> is on.</summary>
    string? Pending { get; }

    /// <summary>Answers <see cref="Pending"/>.</summary>
    void Approve(bool allow);

    /// <summary>The paired phones.</summary>
    IReadOnlyList<WebPhone> Phones { get; }

    /// <summary>Whether a phone is connected now.</summary>
    bool IsConnected(string phoneId);

    /// <summary>Every grant the running chips registered that this computer can give, in the order they came.</summary>
    IReadOnlyList<IWebGrant> Grants { get; }

    /// <summary>Whether a phone has a grant: as it was set for that phone, else as the grant starts.</summary>
    bool IsAllowed(string phoneId, string grantId);

    /// <summary>Gives a phone a grant, or takes it away. Its pages hear at once.</summary>
    void Allow(string phoneId, string grantId, bool allow);

    /// <summary>Removes a phone: it has to pair again, and everything it was given goes with it.</summary>
    void Remove(string phoneId);

    void RemoveAll();

    /// <summary>Anything above changed. On the main thread.</summary>
    event EventHandler? Changed;
}

public static class WebPairingExtensions
{
    /// <summary>
    /// Something a paired phone must be allowed for this chip's phone page (see <see cref="IWebGrant"/>), listed for each phone
    /// in Settings ▸ Paired Devices.
    /// </summary>
    public static ChipBuilder WebGrant<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] T>(this ChipBuilder chip) where T : class, IWebGrant
    {
        chip.Services.AddSingleton<IWebGrant, T>();
        return chip;
    }
}
