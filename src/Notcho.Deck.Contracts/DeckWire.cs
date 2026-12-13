using System.Text.Json.Serialization;

namespace Notcho.Deck;

// What goes between Notcho and the phone. The phone draws what it's sent: every face comes already
// resolved (see KeyFaces.Resolve), so the two can't disagree on how a key looks.

/// <summary>The whole deck as the phone draws it.</summary>
/// <param name="Revision">Changes whenever the layout does.</param>
public sealed record DeckView(int Columns, int Rows, int DialCount, string RootId, IReadOnlyList<FolderView> Folders, string ComputerName, long Revision);

public sealed record FolderView(string Id, string Name, string? ParentId, IReadOnlyList<KeyView?> Keys, IReadOnlyList<DialView?> Dials);

public enum KeyKind
{
    Action,
    Folder,
    Back
}

/// <summary>A key, with every face it can show.</summary>
/// <param name="Active">Null for a stateless action, which is never Active.</param>
/// <param name="ActivePressed">The Pressed face when pressed while Active.</param>
/// <param name="Enabled">False while it can't run (a script key with scripts off, an action this computer lacks).</param>
/// <param name="LabelOverride">A live label over whichever face shows (a timer's time left).</param>
/// <param name="Value">A live value drawn large in place of the icon (a temperature, a city's time); null for the icon.</param>
public sealed record KeyView(
    string Id,
    KeyKind Kind,
    string? FolderId,
    ResolvedFace Inactive,
    ResolvedFace? Active,
    ResolvedFace Pressed,
    ResolvedFace? ActivePressed,
    bool IsActive,
    bool Enabled,
    bool Confirm,
    string? LabelOverride,
    string Name,
    string? Value = null);

/// <summary>A dial, with its faces and its value.</summary>
/// <param name="Value">Null when it can't be read (nothing playing): the slider disables.</param>
/// <param name="Display">The value as text ("62%", "1:24 / 3:40").</param>
public sealed record DialView(
    string Id,
    ResolvedFace Inactive,
    ResolvedFace? Active,
    ResolvedFace Pressed,
    ResolvedFace? ActivePressed,
    bool IsActive,
    bool Enabled,
    bool HasPress,
    double Minimum,
    double Maximum,
    double Step,
    double? Value,
    string Display,
    string TrackColor,
    string Name);

/// <summary>A key or dial changed state (event <see cref="DeckEvents.State"/>).</summary>
/// <param name="Value">The key's live value, drawn large in place of its icon (see <see cref="KeyView.Value"/>).</param>
public sealed record StateEvent(string Id, bool IsActive, bool Enabled, string? LabelOverride, string? Value = null);

/// <summary>A dial's value or range changed (event <see cref="DeckEvents.Dial"/>).</summary>
/// <param name="Source">The device that turned it, so that device can ignore its own echo; null when it changed on the computer.</param>
public sealed record DialEvent(string Id, double Minimum, double Maximum, double? Value, string Display, bool Enabled, string? Source);

/// <summary>
/// Another Notcho on the network with its Deck on, read from <see cref="DeckRoutes.Computers"/>: the phone
/// lists them so one tap moves it to that computer's deck, where it pairs once like any phone.
/// </summary>
/// <param name="Name">What the computer calls itself.</param>
/// <param name="Url">Its deck's address, ending in a slash.</param>
public sealed record DeckComputer(string Name, string Url);

/// <summary>How Notchos find each other's decks on the network, by mDNS.</summary>
public static class DeckDiscovery
{
    /// <summary>The DNS-SD service type each Notcho's deck is advertised as while Remote is on.</summary>
    public const string ServiceType = "_notchodeck._tcp";

    /// <summary>The TXT key saying whether the deck is served over HTTPS ("1") or plain HTTP ("0").</summary>
    public const string HttpsKey = "https";

    /// <summary>The TXT key with the computer's name as its deck shows it.</summary>
    public const string NameKey = "name";
}

public sealed record PairRequest(string Code, string DeviceName);

/// <param name="Token">Sent as "Authorization: Bearer …" from now on.</param>
public sealed record PairResponse(string Token, string DeviceId, string ComputerName);

public sealed record DialRequest(double Value);

public sealed record ErrorResponse(string Error);

/// <summary>A key image, base64, for the phone to show as a data URL.</summary>
public sealed record ImageResponse(string ContentType, string Data);

/// <summary>
/// One of the computer's page modules and whether phones see its page (<see cref="DeckRoutes.Pages"/> and event
/// <see cref="DeckEvents.Pages"/>). A computer from before modules has no such route: the phone counts every page as shown.
/// </summary>
public sealed record PageState(string Id, bool Shown);

/// <summary>
/// The first frame on every module's socket, phone to computer: a browser can't put the token in a WebSocket's headers.
/// A module's own frames can carry these two fields too (they all start with "t"), so one parse reads either.
/// </summary>
public sealed record SocketAuth(string T, string? Token = null);

/// <summary>What every module's socket shares.</summary>
public static class DeckSockets
{
    /// <summary><see cref="SocketAuth.T"/> of the token frame.</summary>
    public const string Auth = "auth";

    /// <summary>
    /// The close code for a module that's gone (hidden from phones, or its chip turned off): trying again won't help, so
    /// the phone's socket doesn't. In the private range (4000-4999).
    /// </summary>
    public const int GoneCode = 4404;

    /// <summary>
    /// The close code for a phone that isn't allowed this page (its grant, in Settings ▸ Paired Devices on the computer): it's tried
    /// again later, as it may be allowed meanwhile.
    /// </summary>
    public const int DeniedCode = 4403;
}

/// <summary>
/// What every hub module shares (a module whose phone side is a Shiny.UniversalHubs hub rather than a socket of its own):
/// the hub is named by the module id, at the module's route, and the phone's token travels in the hub handshake's
/// properties, since a browser can't put it in a WebSocket's headers. The Deck server checks it before the hub hears of
/// the phone, and refuses (or later disconnects) with one of the reasons here, so the phone knows whether to try again.
/// </summary>
public static class DeckHubs
{
    /// <summary>Where the hubs are: <c>{BasePath}/{module id}</c>, the modules' own routes.</summary>
    public const string BasePath = "/api/p";

    /// <summary>The handshake property with the device token.</summary>
    public const string Token = "token";

    /// <summary>Refused or disconnected: the token isn't (or is no longer) a paired phone's. Pairing again is the way back.</summary>
    public const string Unpaired = "deck:unpaired";

    /// <summary>Refused or disconnected: the module is hidden from phones, or its chip went. Trying again won't help.</summary>
    public const string Gone = "deck:gone";

    /// <summary>Refused or disconnected: this phone isn't allowed the page. It may be allowed later.</summary>
    public const string Denied = "deck:denied";

    /// <summary>The hubs' records, registered with Shiny's serializer (once), on the computer and the phone alike.</summary>
    public static void RegisterContracts()
    {
        if (Interlocked.Exchange(ref registered, 1) == 1)
            return;
        Shiny.Json.AddContext(DeckHubJson.Default);
        Shiny.Json.AddContext(TeleprompterJson.Default);
        Shiny.Json.AddContext(PresenterJson.Default);
        Shiny.Json.AddContext(MusicJson.Default);
        Shiny.Json.AddContext(SoundJson.Default);
        Shiny.Json.AddContext(LightsJson.Default);
    }

    static int registered;
}

/// <summary>The plain values the hubs' calls carry, for Shiny's serializer.</summary>
[JsonSerializable(typeof(string))]
[JsonSerializable(typeof(bool))]
[JsonSerializable(typeof(int))]
[JsonSerializable(typeof(double))]
public sealed partial class DeckHubJson : JsonSerializerContext;

/// <summary>The server-sent event names.</summary>
public static class DeckEvents
{
    public const string State = "state";
    public const string Dial = "dial";
    public const string Layout = "layout";
    public const string Revoked = "revoked";
    public const string Hello = "hello";
    public const string Pages = "pages";
}

/// <summary>The routes, so the server and the phone share them.</summary>
public static class DeckRoutes
{
    public const string Pair = "/api/pair";
    public const string Deck = "/api/deck";
    public const string Events = "/api/events";
    public const string PressPrefix = "/api/press/";
    public const string DialPrefix = "/api/dial/";
    public const string ImagePrefix = "/api/images/";
    public const string Pages = "/api/pages";

    /// <summary>The other Notchos on the network with their Deck on (<see cref="DeckComputer"/>).</summary>
    public const string Computers = "/api/computers";

    /// <summary>
    /// Where a module lives: <c>/api/p/{id}</c> is its socket, <c>/api/p/{id}/f/{name}</c> its files, and
    /// <c>/api/p/{id}/u</c> its tus (resumable) uploads.
    /// </summary>
    public const string ModulePrefix = "/api/p/";

    /// <summary>The part of a module's route after its id for a file.</summary>
    public const string FileSegment = "/f/";

    /// <summary>The part of a module's route after its id for its uploads: the tus endpoint, and each upload under it.</summary>
    public const string UploadSegment = "/u";

    public static string Module(string moduleId) => ModulePrefix + moduleId;

    public static string File(string moduleId, string name) => ModulePrefix + moduleId + FileSegment + Uri.EscapeDataString(name);

    public static string Uploads(string moduleId) => ModulePrefix + moduleId + UploadSegment;

    public static string Press(string keyId) => PressPrefix + Uri.EscapeDataString(keyId);

    public static string Dial(string dialId) => DialPrefix + Uri.EscapeDataString(dialId);

    public static string Image(string imageId) => ImagePrefix + Uri.EscapeDataString(imageId);
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, UseStringEnumConverter = true, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(DeckView))]
[JsonSerializable(typeof(StateEvent))]
[JsonSerializable(typeof(DialEvent))]
[JsonSerializable(typeof(PairRequest))]
[JsonSerializable(typeof(PairResponse))]
[JsonSerializable(typeof(DialRequest))]
[JsonSerializable(typeof(ErrorResponse))]
[JsonSerializable(typeof(ImageResponse))]
[JsonSerializable(typeof(DeckLayout))]
[JsonSerializable(typeof(PageState[]))]
[JsonSerializable(typeof(DeckComputer[]))]
[JsonSerializable(typeof(SocketAuth))]
public sealed partial class DeckJson : JsonSerializerContext;
