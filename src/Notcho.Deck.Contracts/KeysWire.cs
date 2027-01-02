using System.Text.Json.Serialization;
using Shiny.UniversalHubs;

namespace Notcho.Deck;

// The keys module's hub: the phone app's Deck page, the deck's keys and dials as the notch has them. The phone joins and is
// given the whole deck; from then it hears the deck again when its layout changes, and a key's or a dial's state as it
// changes. What a press did comes back as a value (KeyOutcome), so the phone says it in its own language; only what a key
// itself said went wrong (a script's error) comes as words, in the computer's.

/// <summary>
/// The deck's keys and dials as a phone presses and turns them, at <c>/api/p/keys</c> (<see cref="KeysRoutes.Module"/>).
/// A phone can only press keys and turn dials that are on the deck, by id: what a key does, and everything it runs with,
/// comes from the deck, and the one value a phone sends is a dial's, which the computer holds to the dial's range. A key's
/// picture is one of the module's files (<c>/api/p/keys/f/{imageId}</c>), as a picture can be bigger than a hub message.
/// </summary>
[UniversalHubContract]
public interface IKeysHub
{
    /// <summary>Start hearing the deck: the whole of it now, and its changes from then on. Joining again starts over.</summary>
    Task<DeckView> Join();

    /// <summary>Presses a key, or a dial (which runs its press action), by its id.</summary>
    Task<KeyAnswer> Press(string id);

    /// <summary>
    /// A held key (<see cref="KeyView.Held"/>) went down: the phone's <paramref name="press"/>-th press of it, counted up
    /// from 1 by the page. Sent again every <see cref="KeysRoutes.HeldEvery"/> while it's held, so the computer knows it's
    /// still down: one it stops hearing of for two seconds (the line gone, the page hidden) is called off, as the KVM lets go
    /// of keys. Sent without waiting for an answer; the press's number keeps a down and its up together whatever order
    /// they arrive in (an up arriving first is a tap, and its down is then passed over).
    /// </summary>
    void KeyDown(string id, int press);

    /// <summary>A held key was let go: what its press came to, once the hold is over.</summary>
    Task<KeyAnswer> KeyUp(string id, int press);

    /// <summary>Turns an absolute dial to a value; a burst of them is set as the newest once the one being set is done.</summary>
    Task<KeyAnswer> SetDial(string id, double value);

    /// <summary>Turns a relative dial (an endless wheel) by some notches, positive clockwise; a fast spin adds up into a few turns.</summary>
    Task<KeyAnswer> TurnDial(string id, int notches);

    /// <summary>The deck's layout changed: all of it again. Only the newest matters.</summary>
    [HubDelivery(HubDelivery.Latest)]
    event Action<DeckView> Layout;

    /// <summary>A key's or a dial's state changed, by its id: only each one's newest matters.</summary>
    [HubDelivery(HubDelivery.Latest, Key = 0)]
    event Action<string, StateEvent> State;

    /// <summary>A dial's value, range or text changed, by its id: only each one's newest matters.</summary>
    [HubDelivery(HubDelivery.Latest, Key = 0)]
    event Action<string, DialEvent> Dial;
}

/// <summary>Where the keys module lives.</summary>
public static class KeysRoutes
{
    /// <summary>The keys module's id (the Deck chip's), and its hub's name. Never renamed.</summary>
    public const string Module = "keys";

    /// <summary>How often a phone says a held key is still down (<see cref="IKeysHub.KeyDown"/>).</summary>
    public static readonly TimeSpan HeldEvery = TimeSpan.FromMilliseconds(500);
}

/// <summary>What a press or a turn came to. Numbered as sent: never renumbered.</summary>
public enum KeyOutcome
{
    Ok = 0,
    /// <summary>No key or dial on the deck has that id (the deck changed under the phone).</summary>
    NotFound = 1,
    /// <summary>It can't run now: turned off, scripts off, or an action this computer lacks.</summary>
    Disabled = 2,
    /// <summary>It ran and went wrong.</summary>
    Failed = 3
}

/// <summary>What a press or a turn came to.</summary>
/// <param name="Message">What the key itself said, in the computer's language, when it said something; the phone says the rest.</param>
public sealed record KeyAnswer(KeyOutcome Outcome, string? Message = null)
{
    public static readonly KeyAnswer Ok = new(KeyOutcome.Ok);
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, UseStringEnumConverter = true, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(DeckView))]
[JsonSerializable(typeof(StateEvent))]
[JsonSerializable(typeof(DialEvent))]
[JsonSerializable(typeof(KeyAnswer))]
public sealed partial class KeysJson : JsonSerializerContext;
