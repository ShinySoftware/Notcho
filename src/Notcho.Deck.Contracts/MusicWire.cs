using System.Text.Json.Serialization;
using Shiny.UniversalHubs;

namespace Notcho.Deck;

// The music module's hub: the phone app's Music page showing what the computer is playing, and driving it (play/pause,
// previous, next, seek). The position travels as seconds at the moment it was read; the phone carries it forward while
// it plays, as the notch does, so nothing is pushed as it ticks along.

/// <summary>
/// What's playing as a phone sees and drives it, at <c>/api/p/music</c> (<see cref="MusicRoutes.Module"/>). The phone joins
/// once connected; from then it hears <see cref="Changed"/> with everything: on joining, on a new track, play state or
/// artwork, and when the position jumps (a seek, from the phone or the computer).
/// </summary>
[UniversalHubContract]
public interface IMusicHub
{
    /// <summary>Start hearing the player: what's playing comes at once, as <see cref="Changed"/>.</summary>
    Task Join();

    /// <summary>A command from the phone; one that doesn't check out (<see cref="MusicCommand.Checked"/>) is ignored.</summary>
    Task Do(MusicCommand command);

    /// <summary>Everything a phone shows. Only the newest matters: one still waiting for a slow phone is replaced by the next.</summary>
    [HubDelivery(HubDelivery.Latest)]
    event Action<MusicView> Changed;
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault)]
[JsonSerializable(typeof(MusicView))]
[JsonSerializable(typeof(MusicCommand))]
public sealed partial class MusicJson : JsonSerializerContext;

/// <summary>Where the music module lives.</summary>
public static class MusicRoutes
{
    /// <summary>The music module's id (the Media chip's), and its hub's name.</summary>
    public const string Module = "music";
}

/// <summary>The commands, as the computer runs them.</summary>
public enum MusicAction
{
    PlayPause,
    Next,
    Previous,
    /// <summary>To <see cref="MusicCommand.Seconds"/> into the track.</summary>
    Seek
}

/// <summary>One command from a phone.</summary>
/// <param name="Seconds">Where to go, for <see cref="MusicAction.Seek"/>.</param>
public readonly record struct MusicCommand(MusicAction Action, double Seconds = 0)
{
    /// <summary>
    /// The command as the computer runs it: a seek kept to 0 and, when the length is known, the track's length; null for
    /// an action it doesn't know, or a seek to nowhere. What comes off the wire is whatever the phone sent.
    /// </summary>
    /// <param name="duration">The track's length in seconds, or 0 when it's unknown (a stream).</param>
    public MusicCommand? Checked(double duration)
    {
        if (!Enum.IsDefined(this.Action))
            return null;
        if (this.Action != MusicAction.Seek)
            return new MusicCommand(this.Action);
        if (!Double.IsFinite(this.Seconds))
            return null;
        var seconds = Math.Max(0, this.Seconds);
        return new MusicCommand(this.Action, duration > 0 ? Math.Min(seconds, duration) : seconds);
    }
}

/// <summary>What's playing, as a phone sees it.</summary>
/// <param name="HasTrack">Something is playing or paused; everything else is empty without it.</param>
/// <param name="Player">The app playing it ("Music", "Spotify").</param>
/// <param name="Position">Seconds in when this was sent; the phone carries it forward while <paramref name="IsPlaying"/>.</param>
/// <param name="Duration">Seconds, or 0 when unknown (a stream).</param>
/// <param name="Artwork">
/// The artwork's file name among the module's files (<c>GET /api/p/music/f/{name}</c>), new for each picture; null when
/// there's none.
/// </param>
public sealed record MusicView(
    bool HasTrack,
    string Player,
    string Title,
    string Artist,
    string Album,
    double Position,
    double Duration,
    bool IsPlaying,
    string? Artwork)
{
    /// <summary>Nothing playing.</summary>
    public static readonly MusicView Nothing = new(false, "", "", "", "", 0, 0, false, null);
}
