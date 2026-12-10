using System.Security.Cryptography;
using Notcho.Deck;
using Notcho.Deck.Modules;
using Notcho.Platform;
using Shiny;

namespace Notcho.Services;

// The music module's seam: what's playing as a phone sees it, kept behind an interface so the module can be tested with
// a fake.

/// <summary>
/// The computer's side of the music hub: what a phone is told, and what it may ask. Commands come on the hub's threads;
/// the implementation hands them to the main thread.
/// </summary>
interface IDeckMusic
{
    /// <summary>The Music page's name, for Settings ▸ Deck ▸ Phone pages.</summary>
    string PageName { get; }

    /// <summary>What a phone shows, as it is now, the position read this moment. Read on any thread.</summary>
    MusicView Snapshot();

    /// <summary>The artwork <see cref="MusicView.Artwork"/> names, or null when that name isn't the current picture's.</summary>
    DeckFile? Artwork(string name);

    /// <summary>A phone's command, already checked (a seek kept within the track).</summary>
    void Do(MusicCommand command);

    /// <summary>The track, the play state or the artwork changed. Any thread.</summary>
    event EventHandler? Changed;
}

/// <summary>The platform's player, as the music module sees it.</summary>
public sealed class DeckMusic : IDeckMusic
{
    readonly INowPlayingService media;
    readonly IDispatcher dispatcher;
    readonly DeckMusicLocalized l;
    readonly Lock gate = new();
    /// <summary>The picture the name was made for, so it's hashed once per picture, not on every snapshot.</summary>
    byte[]? namedArtwork;
    string? artworkName;

    public DeckMusic(INowPlayingService media, IDispatcher dispatcher, DeckMusicLocalized l)
    {
        this.media = media;
        this.dispatcher = dispatcher;
        this.l = l;
        media.Changed += (_, _) => this.Changed?.Invoke(this, EventArgs.Empty);
    }

    public string PageName => this.l.PageName;

    public event EventHandler? Changed;

    public MusicView Snapshot()
    {
        if (this.media.Current is not { } now)
            return MusicView.Nothing;
        return new MusicView(true, now.Player, now.Title, now.Artist, now.Album, this.media.Position, now.Duration, now.IsPlaying, this.ArtworkName(this.media.Artwork));
    }

    public DeckFile? Artwork(string name)
    {
        var bytes = this.media.Artwork;
        if (bytes == null || this.ArtworkName(bytes) != name)
            return null;
        return new DeckFile(ContentType(bytes), bytes);
    }

    public void Do(MusicCommand command) => this.dispatcher.Dispatch(() => this.Run(command));

    void Run(MusicCommand command)
    {
        switch (command.Action)
        {
            case MusicAction.PlayPause:
                this.media.PlayPause();
                break;
            case MusicAction.Next:
                this.media.Next();
                break;
            case MusicAction.Previous:
                this.media.Previous();
                break;
            case MusicAction.Seek:
                this.media.Seek(command.Seconds);
                break;
        }
    }

    /// <summary>A name for this picture that changes with it, so the phone fetches each picture once.</summary>
    string? ArtworkName(byte[]? bytes)
    {
        if (bytes == null)
            return null;
        lock (this.gate)
        {
            if (!ReferenceEquals(bytes, this.namedArtwork))
            {
                this.namedArtwork = bytes;
                this.artworkName = Name(bytes);
            }
            return this.artworkName;
        }
    }

    internal static string Name(byte[] bytes) => "artwork-" + Convert.ToHexStringLower(SHA256.HashData(bytes).AsSpan(0, 8));

    /// <summary>The players hand over PNG or JPEG; the content type says which, from the bytes.</summary>
    internal static string ContentType(byte[] bytes)
    {
        if (bytes.Length > 4 && bytes[0] == 0x89 && bytes[1] == 'P' && bytes[2] == 'N' && bytes[3] == 'G')
            return "image/png";
        if (bytes.Length > 2 && bytes[0] == 0xFF && bytes[1] == 0xD8)
            return "image/jpeg";
        if (bytes.Length > 12 && bytes[0] == 'R' && bytes[1] == 'I' && bytes[2] == 'F' && bytes[3] == 'F' && bytes[8] == 'W' && bytes[9] == 'E' && bytes[10] == 'B' && bytes[11] == 'P')
            return "image/webp";
        if (bytes.Length > 3 && bytes[0] == 'G' && bytes[1] == 'I' && bytes[2] == 'F')
            return "image/gif";
        return "application/octet-stream";
    }
}
