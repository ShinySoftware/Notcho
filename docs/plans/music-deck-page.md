# Plan: the Music page on the Deck (built)

The Deck's phone app gets a **Music** page: what the computer is playing, its artwork, a scrubber, and previous /
play-pause / next. It follows whatever `INowPlayingService` follows on each platform, so it works wherever the notch's
Now Playing tab does.

Up next and lyrics were looked at and dropped. Players don't share an up next list (Apple Music only approximately,
through AppleScript, and Spotify only through its Web API), and lyrics would have meant sending every song to a
third-party service (LRCLIB).

## How it's built

It follows [Deck pages](deck-pages.md) the way the Prompter page does.

- **Contract** (`src/Notcho.Deck.Contracts/MusicWire.cs`): `IMusicHub` (`Join`, `Do`, `Changed`), `MusicCommand`
  (`PlayPause`, `Next`, `Previous`, `Seek`) with `Checked(duration)` keeping a seek within the track, and `MusicView`.
  `MusicJson` is added to `DeckHubs.RegisterContracts`.
- **Server** (Media chip): `MusicModule` (id `music`) is an `IDeckHubModule` and an `IDeckFiles`, over the `IDeckMusic`
  seam that `DeckMusic` implements on `INowPlayingService`, handing commands to the main thread.
  - Each phone has one latest-value slot, so a slow phone skips to now.
  - The view goes out on joining and on `INowPlayingService.Changed`.
  - The position isn't streamed. The phone carries it forward while it plays. A seek isn't a `Changed` on any platform,
    so while a phone is joined the module checks every `CheckEvery` (1 s) and sends the view again when the position is
    more than `JumpSeconds` (1.5 s) from where the last view puts it by now, or when anything else differs.
  - The artwork is served at `/api/p/music/f/artwork-<hash>`. The name changes with the picture, so the phone fetches
    each picture once, and a stale name gets a 404. The content type comes from the bytes.
- **Phone** (`src/DeckPages/Notcho.Deck.Pages.Music`): `MusicPage` on `DeckHubLink<IMusicHub>`, order 15 (after Keys).
  `music.js` only fetches the artwork with the token, through the SDK's `DeckFiles`. Dragging the scrubber seeks when the
  finger lets go, and the page moves there at once rather than waiting for the round trip. Strings in en, fr and es.

## Tests

`MusicTests.cs` in `Notcho.Deck.Tests`: command checks, artwork names and content types, the module on an in-memory
listener (view on join and change, commands checked, no resend while the clock explains the position, resend on a
jump, artwork by name only, leaving), a hub round trip and the artwork's token check through the real Deck server, and
the page's registration.

## By hand

On a phone: play and pause from the notch and from the phone, skip both ways, scrub on the phone and on the notch and
watch the other follow, change songs and watch the artwork, with Apple Music and Spotify on a Mac, and on Windows and
Linux.
