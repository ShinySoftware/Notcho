using System.Text.Json.Serialization;
using Shiny.UniversalHubs;

namespace Notcho.Deck;

// The scan module's hub: the phone app's Scan page, whose camera takes a picture of a page or a whiteboard and sends it to
// the computer, where it goes into the File Tray with the text read out of it, to a photo another feature asked for (the
// Assistant's), or to a feature that takes photos unasked. The picture goes as a file on the hub's own call (a HubFile,
// which carries on from where it was after a dropped link), with where it goes; what became of it comes back after.

/// <summary>
/// The Scan page's line to the computer, at <c>/api/p/scan</c> (<see cref="ScanRoutes.Module"/>). The phone joins once
/// connected; from then it hears <see cref="Changed"/> with what the computer offers (on joining, and whenever a photo is
/// asked for or the ask goes), and <see cref="Scanned"/> for each of its pictures as the computer takes it.
/// </summary>
[UniversalHubContract]
public interface IScanHub
{
    /// <summary>Start hearing the computer: what it offers now comes at once, as <see cref="Changed"/>.</summary>
    Task Join();

    /// <summary>
    /// A picture, and where it goes: <see cref="ScanRoutes.Tray"/>, <see cref="ScanRoutes.Asked"/> (the photo the
    /// computer is waiting for) or a place's id from the view; anything else means the tray. Done once every byte is in;
    /// what became of it comes after as <see cref="Scanned"/>, by <paramref name="id"/>. One bigger than the view's
    /// <see cref="ScanView.MaxUpload"/> is refused before any of it is sent, as is a name that isn't one
    /// (<see cref="ScanRoutes.BadId"/>).
    /// </summary>
    /// <param name="id">The phone's name for this picture, for its news: <see cref="ScanRoutes.MaxIdLength"/> letters, digits or dashes at most.</param>
    Task Send(HubFile picture, string id, string destination);

    /// <summary>The phone won't take the photo the computer asked for: the ask goes, everywhere.</summary>
    Task Decline();

    /// <summary>What the computer offers now. Only the newest matters: one still waiting for a slow phone is replaced by the next.</summary>
    [HubDelivery(HubDelivery.Latest)]
    event Action<ScanView> Changed;

    /// <summary>What became of one of this phone's pictures, by its upload's id.</summary>
    event Action<ScanNews> Scanned;
}

/// <summary>What the Scan page offers.</summary>
/// <param name="ReadsText">The computer reads the text in a picture going to the File Tray, and keeps it beside it.</param>
/// <param name="PhotoFor">Who's waiting for a photo (the Assistant), named in the computer's language; null when nobody is.</param>
/// <param name="Places">The features that take a picture unasked, ready now (the Assistant, once it's set up).</param>
/// <param name="MaxUpload">The largest picture taken, in bytes.</param>
public sealed record ScanView(bool ReadsText, string? PhotoFor, ScanPlace[] Places, long MaxUpload)
{
    public static readonly ScanView Empty = new(false, null, [], 0);
}

/// <summary>A feature a picture can be sent to.</summary>
/// <param name="Id">What <see cref="IScanHub.Send"/> names it by: lower case, never renamed (<c>assistant</c>).</param>
/// <param name="Name">Its name in the computer's language, for a place the phone has no words of its own for.</param>
public sealed record ScanPlace(string Id, string Name);

/// <summary>What became of a picture.</summary>
/// <param name="Id">The phone's name for the picture, as it sent it (<see cref="IScanHub.Send"/>).</param>
/// <param name="State">One of <see cref="ScanStates"/>.</param>
/// <param name="Place">Where it went: the place's id for <see cref="ScanStates.Sent"/>, who asked for <see cref="ScanStates.Delivered"/>.</param>
/// <param name="Text">For <see cref="ScanStates.Tray"/>: text was found in it, and is beside it in the tray.</param>
public sealed record ScanNews(string Id, string State, string? Place = null, bool Text = false);

/// <summary>What became of a picture, as <see cref="ScanNews.State"/> says it.</summary>
public static class ScanStates
{
    /// <summary>Every byte is in; the computer is keeping it (and reading it, for the tray).</summary>
    public const string Checking = "checking";
    /// <summary>In the File Tray.</summary>
    public const string Tray = "tray";
    /// <summary>Handed to the feature that asked for a photo.</summary>
    public const string Delivered = "delivered";
    /// <summary>Sent to a place, unasked.</summary>
    public const string Sent = "sent";
    /// <summary>Not a picture, or it couldn't be kept: deleted.</summary>
    public const string Refused = "refused";
}

/// <summary>Where the scan module lives, and the destinations a phone names.</summary>
public static class ScanRoutes
{
    /// <summary>The scan module's id (the Scan chip's), and its hub's name. Never renamed.</summary>
    public const string Module = "scan";

    /// <summary>Into the File Tray, with its text read.</summary>
    public const string Tray = "tray";

    /// <summary>To the photo the computer is waiting for; the tray when nobody is waiting any more.</summary>
    public const string Asked = "asked";

    /// <summary>The longest destination taken from a phone; a place's id is far shorter.</summary>
    public const int MaxDestinationLength = 64;

    /// <summary>The longest name a phone may give a picture (<see cref="IScanHub.Send"/>).</summary>
    public const int MaxIdLength = 64;

    /// <summary>Why a picture was turned away before it was sent: its name isn't one the computer takes.</summary>
    public const string BadId = "badId";
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault)]
[JsonSerializable(typeof(ScanView))]
[JsonSerializable(typeof(ScanNews))]
public sealed partial class ScanJson : JsonSerializerContext;
