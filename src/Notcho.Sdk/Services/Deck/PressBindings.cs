using System.Text.Json;
using System.Text.Json.Serialization;
using Notcho.Deck;
using Notcho.Platform;

namespace Notcho.Services.Deck;

/// <summary>
/// The kinds of trigger a binding has, stored by these names in its <c>trigger</c>: never renamed. A key held on its own
/// (<see cref="KeyBinding"/>), a shortcut (<see cref="KeyShortcuts"/>), a quick button on the bar or the notch, a trackpad's
/// edge or corner, a Magic Mouse's.
/// </summary>
public static class PressTriggers
{
    public const string Key = "key";
    public const string Shortcut = "shortcut";
    public const string ButtonBar = "button-bar";
    public const string ButtonNotch = "button-notch";
    public const string Edge = "edge";
    public const string Corner = "corner";
    public const string MouseEdge = "mouse-edge";
    public const string MouseCorner = "mouse-corner";

    /// <summary>A key held on its own, or a shortcut: watched through <see cref="IGlobalKey"/>.</summary>
    public static bool IsKey(string trigger) => trigger is Key or Shortcut;

    /// <summary>A quick button, on the bar under every tab or the closed notch.</summary>
    public static bool IsButton(string trigger) => trigger is ButtonBar or ButtonNotch;

    /// <summary>A quick button's place, the same word as its trigger's end: <c>bar</c> or <c>notch</c>.</summary>
    public static string PlaceOf(string trigger) => trigger == ButtonNotch ? "notch" : "bar";

    /// <summary>A trackpad's or a Magic Mouse's edge or corner.</summary>
    public static bool IsGesture(string trigger) => trigger is Edge or Corner or MouseEdge or MouseCorner;

    /// <summary>The kind of trigger a key's name makes: a shortcut when it has ⌃, ⌥ or ⌘ with a key, else a key held on its own.</summary>
    public static string KindOf(string keyName) => KeyShortcuts.Parse(keyName) != null ? Shortcut : Key;
}

/// <summary>
/// One way to press an action: a trigger (<see cref="Trigger"/>, one of <see cref="PressTriggers"/>, and its
/// <see cref="Place"/>: the key's name, "Control+Option+Left", "bar", "left", "top-right") and the action with its
/// parameters, as a Deck key has them. Kept in <c>AppSettings.Bindings</c>, this computer's alone.
/// </summary>
/// <param name="Id">Stored, never changing (<c>b-&lt;n&gt;</c>): a key's <see cref="IGlobalKey"/> owner is made from it.</param>
/// <param name="On">Off keeps it, unwatched, as a Draw tool that's off keeps its key.</param>
public sealed record PressBinding(string Id, string Trigger, string Place, string ActionId, IReadOnlyDictionary<string, string> Parameters, bool On = true)
{
    /// <summary>Every binding's <see cref="IGlobalKey"/> owner starts so: <c>Press.b-3</c>. Its presses are counted as the action's.</summary>
    public const string OwnerPrefix = "Press.";

    /// <summary>A binding's owner with <see cref="IGlobalKey"/>.</summary>
    public static string OwnerOf(string id) => OwnerPrefix + id;

    /// <summary>The key a Deck key would be for the same action and parameters: what the action is run and asked with.</summary>
    public DeckKey Key => new() { Id = this.Id, ActionId = this.ActionId, Parameters = this.Parameters };

    public bool IsKey => PressTriggers.IsKey(this.Trigger);

    /// <summary>A parameter, or null when it isn't given.</summary>
    public string? Parameter(string name) => this.Parameters.TryGetValue(name, out var value) && !String.IsNullOrWhiteSpace(value) ? value : null;

    /// <summary>It presses <paramref name="actionId"/>, and, where a parameter is named, with that value.</summary>
    public bool Presses(string actionId, string? parameter = null, string? value = null)
        => this.ActionId == actionId && (parameter == null || String.Equals(this.Parameter(parameter), value, StringComparison.Ordinal));

    /// <summary>A key's or a shortcut's name as it's shown: "Right ⌥", "⌃ ⌥ ←"; the place itself for any other trigger.</summary>
    public string Label(bool mac) => Labels.Of(this.Trigger, this.Place, mac);

    /// <summary>As stored: one line of JSON.</summary>
    public string Format() => JsonSerializer.Serialize(this, PressBindingJson.Default.PressBinding);

    /// <summary>A stored line, or null when it can't be read (it's left out rather than breaking the rest).</summary>
    public static PressBinding? Parse(string line)
    {
        try
        {
            var binding = JsonSerializer.Deserialize(line, PressBindingJson.Default.PressBinding);
            return binding is { Id.Length: > 0, Trigger.Length: > 0, ActionId.Length: > 0 } ? binding with { Parameters = binding.Parameters ?? new Dictionary<string, string>() } : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>The names keys are shown with.</summary>
    public static class Labels
    {
        public static string Of(string trigger, string place, bool mac) => trigger switch
        {
            PressTriggers.Key => KeyBinding.Find(place)?.DisplayName(mac) ?? place,
            PressTriggers.Shortcut => KeyShortcuts.Parse(place) is { } shortcut ? KeyShortcuts.Label(shortcut, mac) : place,
            _ => place
        };
    }
}

/// <summary>A binding as a chip's migration hands it over: everything but the id, which the store gives it.</summary>
public sealed record MovedBinding(string Trigger, string Place, string ActionId, IReadOnlyDictionary<string, string>? Parameters = null, bool On = true)
{
    /// <summary>A key or a shortcut, its kind read from its name.</summary>
    public static MovedBinding ForKey(string keyName, string actionId, IReadOnlyDictionary<string, string>? parameters = null, bool on = true)
        => new(PressTriggers.KindOf(keyName), keyName, actionId, parameters, on);

    /// <summary>
    /// A quick button (<see cref="PressTriggers.ButtonBar"/> or <see cref="PressTriggers.ButtonNotch"/>): its place is where
    /// it shows (<c>bar</c>, <c>notch</c>), and its order the store's.
    /// </summary>
    public static MovedBinding ForButton(string trigger, string actionId, IReadOnlyDictionary<string, string>? parameters = null)
        => new(trigger, PressTriggers.PlaceOf(trigger), actionId, parameters);
}

/// <summary>What the head's keys are, for a migration: the key names it offers (the default first) and whether it takes shortcuts.</summary>
public sealed record PressKeysHere(IReadOnlyList<string> Keys, bool Shortcuts);

/// <summary>
/// A chip's part of carrying people's keys over (<c>PressesMigration</c>, once): it reads each of its own key settings by
/// name and hands back the bindings they become, leaving the settings as they were: some sync, and one emptied here would
/// reach another computer before that one had carried its own keys over (an older Notcho there still reads them). Nothing
/// reads them again once they're moved. A key at its default when it was watched by default becomes a binding too, so nothing a
/// person had stops working. Registered by the chip alone (<c>chip.PressMigration&lt;T&gt;()</c>).
/// </summary>
public interface IPressMigration
{
    /// <summary>The chip's id, for the order after <see cref="Order"/>.</summary>
    string ChipId { get; }

    /// <summary>A key two would now share is kept by the first, by this and then the chip's id: lower goes first.</summary>
    int Order => 100;

    /// <summary>Every setting it moves, by name, as the tests pin them.</summary>
    IReadOnlyList<string> Settings { get; }

    IEnumerable<MovedBinding> Move(PressKeysHere here);

    /// <summary>
    /// A quick tool's button carried over (the ids once in <c>QuickToolsBar</c> and <c>QuickToolsNotch</c>), for a tool
    /// whose id isn't its action's (a Draw tool's <c>draw.&lt;tool&gt;</c>, now <c>draw.tool</c> with the tool). Null leaves
    /// it to the next, and at last to the action of the same id.
    /// </summary>
    MovedBinding? Button(string toolId, string trigger) => null;
}

/// <summary>
/// Every way to press an action that isn't a Deck key, and the keys among them watched (Core's <c>Presses</c>). A chip's
/// Settings page shows its own actions' bindings through it (<see cref="Chips.KeysRow"/>) and never keeps a key of its
/// own; a feature that has to catch its keys itself (the KVM, while it drives another computer) reads them from here.
/// </summary>
public interface IPressBindings
{
    IReadOnlyList<PressBinding> All { get; }

    /// <summary>A binding was added, removed or changed. On the main thread.</summary>
    event EventHandler? Changed;

    /// <summary>Adds one, with an id no other has; a key another binding has is refused (null).</summary>
    PressBinding? Add(MovedBinding binding);

    void Remove(string id);

    void Update(string id, Func<PressBinding, PressBinding> change);

    /// <summary>The head can watch keys in other apps.</summary>
    bool HasKeys { get; }

    /// <summary>The head can watch shortcuts as well as keys held on their own.</summary>
    bool HasShortcuts { get; }

    /// <summary>The key names the head offers, the default first.</summary>
    IReadOnlyList<string> KeysHere { get; }

    /// <summary>The system lets Notcho see keys in other apps (Accessibility on a Mac).</summary>
    bool IsTrusted { get; }

    void RequestTrust();

    /// <summary>Watches again as the bindings say, once Accessibility may have been allowed.</summary>
    void Follow();

    /// <summary>A key binding is watched now (on, its action pressable, and allowed).</summary>
    bool IsWatching(string id);

    /// <summary>
    /// The keys and shortcuts a new binding can't have, written the one way: every other binding's (on or off, so turning
    /// one back on never finds its key gone) and any another feature watches itself.
    /// </summary>
    IReadOnlySet<string> TakenKeys(string? except = null);

    /// <summary>What the desktop bound for a binding where it binds keys itself (Linux under Wayland); null elsewhere.</summary>
    string? DesktopTrigger(string id) => null;

    /// <summary>The desktop binds keys itself (Linux under Wayland): a key picked is only asked for.</summary>
    bool DesktopBindsKeys => false;
}

/// <summary>The bindings' JSON, source-generated so NativeAOT can read and write it.</summary>
[JsonSourceGenerationOptions(DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(PressBinding))]
sealed partial class PressBindingJson : JsonSerializerContext;

/// <summary>Finding a binding's key in a list of them.</summary>
public static class PressBindingLists
{
    /// <summary>The key bindings that press <paramref name="actionId"/> (with that parameter, where one's named), in order.</summary>
    public static IReadOnlyList<PressBinding> KeysFor(this IPressBindings bindings, string actionId, string? parameter = null, string? value = null)
        => bindings.All.Where(b => b.IsKey && b.Presses(actionId, parameter, value)).ToList();

    /// <summary>The first key that presses it and is on, as it's shown; null for none.</summary>
    public static string? FirstKeyLabel(this IPressBindings bindings, string actionId, bool mac, string? parameter = null, string? value = null)
        => bindings.KeysFor(actionId, parameter, value).FirstOrDefault(b => b.On)?.Label(mac);

    /// <summary>The way a key is compared: a shortcut written the one way, a key by its name.</summary>
    public static string Normal(string place) => KeyShortcuts.Normalise(place) ?? place;
}
