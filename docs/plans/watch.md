# Plan: Notcho on the watch

A presenter's remote on the wrist: discreet taps (or the crown) to move the slides, the slide and the time at a glance,
and a tap on the wrist when time's nearly up or a slide has run long, which nobody else in the room notices. One watch
app for both Wear OS and watchOS, written in C# with Shiny.Orbit. The computer's side is small; the work is the watch
app.

Out of scope for now: drawing or the laser from the watch, the keys grid, the teleprompter's script, notes on the
watch beyond a line or two, Tizen and Garmin.

## What we know today

- **The Deck's server** (`src/Notcho.Deck.Server`) already serves paired devices over the local network:
  - `POST /api/pair` with the six-digit code returns a device token (`DeckRoutes.Pair`, `PairRequest`/`PairResponse`).
    A watch pairs like any phone and shows in Settings ▸ Paired Devices.
  - The Deck page's keys module (`keys`, `IKeysHub.Press`) presses a key by its id. A key id names a key on this
    person's deck, not an action, so it suits a phone showing that deck, not a watch that wants "next slide" whatever
    the deck holds.
  - `GET /api/events` is the stream the phone app's shell listens to (server-sent events): the pages shown, a phone removed.
  - The token travels in a header, never in a URL.
  - HTTPS is optional, with the computer's own certificate (`DeckUseHttps`); plain HTTP otherwise.
- **The presenter** (`PresenterModule`, module id `presenter`, `PresenterWire.cs`) drives Notcho's own slide show:
  slide x of y, start, end, black and white screen, the talk and this-slide timers (`SlideMs`), and which screens.
  It's a hub on the phone pages' socket, which a watch may not be able to hold open (below).
- **Per-device permissions** are `IWebGrant`s (`chip.WebGrant<T>()`, a page module's `Grant`). The server turns away
  a device without the grant (`DeckSockets.DeniedCode`, `DeckHubs.Denied`). A watch gets one of its own.
- **Finding the computer:** each Notcho's deck is announced over mDNS as `_notchodeck._tcp` while Remote is on
  (`DeckNeighbours`).
- **Polls and the audience view** have deck actions already (`presentation.pollnext`, `presentation.pollresults`,
  `presentation.invite`, `presentation.audience`), and the audience room counts questions.
- **Shiny.Orbit** (`~/Desktop/dev/shinyorg/orbit`, 1.0.0-beta.1 on NuGet) builds watchOS and Wear OS apps from one C#
  project: an Elm-style program (`WatchProgram<TModel, TMsg>`: `Init`, `Update`, `View`) whose view tree is drawn by
  SwiftUI on watchOS (the C# compiled with NativeAOT) and by Jetpack Compose on Wear OS (.NET for Android). It has what
  this needs: buttons, the Digital Crown and the rotating bezel (`DigitalCrownRotation`), haptics (`WatchCmd.Haptic`),
  timer subscriptions (`Sub`), saved preferences, HTTP that works on a real watch (`WatchHttp.CreateClient()`,
  `URLSession` on watchOS, where raw sockets are restricted), complications and Smart Stack widgets on watchOS and
  tiles on Wear OS (`OrbitWidget`), and phone ⇄ watch messages (`Shiny.Orbit.Companion`) if a companion phone app is
  ever needed. Its caveats, which are this plan's too:
  - watchOS 27 and later only (NativeAOT can't target `arm64_32`, and watchOS 27 runs only on arm64 watches).
  - watchOS through NativeAOT with restamped iOS objects isn't a toolchain Apple or Microsoft supports. Orbit's
    archive passes its import audit, but App Store acceptance is unproven until a TestFlight upload.
  - Nothing has run on a real watch yet, only the simulator and the Wear OS emulator.
  - On watchOS `OperatingSystem` says iOS (`WatchDevice.Current.Platform` is right), and globalization is invariant.

## What the watch does

- **Controls:** next and back by tap, the Digital Crown or the rotating bezel. A long press for black screen. Start and
  end the show.
- **At a glance:** slide 12 of 30, the talk's time (counting up, or down to a length set for the talk), and this
  slide's time.
- **Haptics:** a nudge at checkpoints, such as 5 minutes left, 1 minute left, time's up, or over this slide's budget. A
  different pattern for each, so it can be told apart without looking.
- **Audience extras:** next poll, show results, and a count of new questions.
- **Works with the screen off:** checkpoints keep firing with the wrist down (watchOS: an extended runtime session;
  Wear OS: an ongoing activity). To confirm on each.

## The Mac side

The parts every watch app needs, in Notcho itself (one chip's worth, in the Presentation chip, beside `PresenterModule`):

1. **A watch permission:** `IWebGrant` id `watch` ("Presenter remote: move the slides and see the time"), not on to
   start with, given per device in Settings ▸ Paired Devices. A paired watch is a device like any other.
2. **A small presenter API over plain HTTP**, so a watch never needs the phone pages' socket:
   - `GET /api/p/watch/state` returns the show in one small JSON object: running or not, slide, count, black or white,
     talk milliseconds, this slide's milliseconds, the talk's length and this slide's budget if set, new questions, and
     whether a saved poll is next. It's cheap enough to ask every second or two.
   - `GET /api/p/watch/state?after=<revision>` is a long poll: it answers when something changes or after 25 seconds,
     whichever comes first. A watch that can hold a request open gets changes at once without a socket.
   - `POST /api/p/watch/command` takes `{ "do": "next" | "previous" | "start" | "end" | "black" | "white" |
     "pollnext" | "pollresults" }` and returns the new state. Commands go to the presenter directly (as the phone's
     Slides page does), not through deck keys.
   - Behind the device token and the `watch` grant, like every module.
3. **Checkpoints decided on the computer:** the talk's length and the slide budget live in Notcho (set on the
   Presentation tab, and from the phone's Slides page), and the state says which checkpoint has just been reached. So a
   watch, the phone and the presenter window all agree, and the watch only buzzes when told. Kept in the Presentation
   chip's settings and synced like its other settings.
4. **Tests** for the state's shape, the long poll's timing and revision, and command handling, as the Deck's other
   modules have.

Every head gets this, since it's the Deck server's and Notcho's slide show runs on macOS, Windows and Linux.

## The watch app (Shiny.Orbit)

One project, `src/Watch/Notcho.Watch/`, on `Shiny.Orbit.Sdk`, with two heads: `net11.0` (watchOS, NativeAOT, SwiftUI)
and `net11.0-android` (Wear OS). Not in `Notcho.slnx`, as it needs Xcode and the Android SDK; built and released by a
job of its own.

- **The program:** `NotchoWatch : WatchProgram<Model, Msg>`.
  - The model: the computer it's paired with, the last state, and the pairing step it's on.
  - Navigation is model state (Orbit's `Navigation(pages, ...)`): pairing, the show, the audience extras.
  - `Update` is plain C#, so the rules (what a checkpoint buzzes, what the crown does at the first or last slide) are
    tested with Orbit's `ProgramTester`, without a watch.
- **The wire is shared:** the state and command records live in a `WatchWire.cs` in `Notcho.Deck.Contracts` with
  their source-generated JSON context, and the watch project compiles that one file in (as Share's viewer compiles
  `ShareContracts.cs`), so it never takes in the contracts' hub packages. Notcho's server and the watch can't drift.
- **Talking to the computer:** `WatchHttp.CreateClient()` for the state's long poll and the commands, run as `Cmd`s;
  a `Sub` keeps the poll going while the show page is up and stops it when it isn't, or with the show over. The token
  goes in a header.
- **Controls:** next and back by tap and by the crown or bezel (`DigitalCrownRotation` with a step a slide, the
  model's slide number its value); a long press for black screen; start and end.
- **Haptics:** `WatchCmd.Haptic` with a different `HapticType` per checkpoint, from `Update` when the state says one
  was reached.
- **On the watch face:** a complication on watchOS and a tile on Wear OS (`OrbitWidget`, written with
  `WidgetData.Set`): the slide and the talk's time, so a glance needs no app open.
- **Pairing:**
  1. The computers found on the network (`_notchodeck._tcp`), or the address typed.
  2. The six-digit code on a number pad.
  3. The token kept on the watch.
- **Network, per platform:**
  - Wear OS: cleartext HTTP to local addresses needs a network security config; Orbit's Wear defaults are where it
    goes.
  - watchOS: the local network permission (`NSLocalNetworkUsageDescription`) and App Transport Security for local
    HTTP (`NSAllowsLocalNetworking`), in the watch head's Info.plist.
  - HTTPS with the computer's own certificate needs it pinned at pairing on both: trust on first use, compared with
    the fingerprint Settings shows.
  - To confirm on real watches: whether a watch on Wi-Fi keeps Wi-Fi up during a talk, and whether a request from a
    watch whose traffic goes through its phone (Bluetooth) reaches a local address at all.
- **Distribution:** watchOS through the App Store or TestFlight (`OrbitWatchArchive` makes the signed watch-only IPA),
  under an Apple developer account; Wear OS through Google Play, or a signed APK sideloaded to start.

### What Orbit needs first

Shiny.Orbit doesn't have these yet; they're added to it (and its tests and samples), not worked round in Notcho:

- **Buzzing with the wrist down:** a watchOS extended runtime session and a Wear OS ongoing activity, so checkpoints
  keep firing through a talk with the screen off. Which watchOS session kind fits a talk is to be found out.
- **Certificate pinning in `WatchHttp`:** a way to trust one certificate by its fingerprint (the `URLSession`
  delegate's server trust on watchOS, the handler's validation callback on Wear OS).
- **Finding services on the network:** `_notchodeck._tcp` through NSD on Wear OS and Bonjour on watchOS (watchOS
  allows it only in some cases: to find out), or the address typed when it can't.
- **Keeping a secret:** the device token in the Keychain on watchOS and encrypted on Wear OS, rather than in plain
  preferences.

## If a standalone watch can't reach the computer: a companion phone app

If watches whose traffic goes through their phone can't reach a local address, a phone app holds the connection
instead and relays to the watch with `Shiny.Orbit.Companion` (WatchConnectivity on Apple, the Data Layer on Android):
messages carry commands, the shared context carries the latest state. Orbit's MAUI integration embeds the same watch
project in the phone app (`<WatchApp Include=... />`, `UseWatchCompanion()`), so the watch app doesn't change. But it's
a native phone app Notcho doesn't have today (its phone side is a web app), so only if step 3 below says so. The same
companion could later carry Live Activities or notifications (see `notifications-and-live-activities.md`).

## Order

1. **The computer's side:** the `watch` grant, `WatchWire.cs`, `/api/p/watch/state` with the long poll,
   `/api/p/watch/command`, and the talk length and slide budget with checkpoints, with tests. Try it with `curl`.
2. **Orbit's additions** above, each with its tests and a sample in Orbit.
3. **The watch app on the simulator and the emulator:** pairing, next and back, the slide and timers, and haptic
   checkpoints, with `ProgramTester` tests; then polls, black screen and the question count, and the complication and
   tile.
4. **Real watches:** an Apple Watch on watchOS 27 and a Wear OS watch, on Wi-Fi and through their phones, over HTTP
   and HTTPS, buzzing with the wrist down; and a TestFlight upload, which is Orbit's own unproven step. If a watch can't
   reach the computer through its phone, the companion app above.
5. **The guide** gets a watch page (website/docs), the README a section, and Settings ▸ Paired Devices shows watches
   with a watch icon.

## Open questions

- **Talk length:** where it's set when no deck is open, for a talk given with someone else's slides on their computer.
  It could be a talk timer on its own (the Timer chip's) that the watch also follows.
- **Several watches:** should two watches be able to drive one show (two speakers)? The server allows it; the UI may
  want to say who pressed.
- **Third-party apps:** a watch driving Keynote or PowerPoint, through the existing slide keys (keystrokes), rather
  than Notcho's own show. Likely yes, with only next and back and no slide count.
- **Battery:** how often the watch asks for state when the long poll can't be held (every 2 seconds is the guess),
  and whether to stop when the show isn't running.
