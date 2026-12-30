# Plan: Notcho on the watch

A presenter's remote on the wrist: discreet taps (or the crown) to move the slides, the slide and the time at a glance,
and a tap on the wrist when time's nearly up or a slide has run long, which nobody else in the room notices. Wear OS
first, then watchOS. The Mac (and Windows) side is small; the work is the two watch apps.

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
- **Shiny.Wearables** (`shiny:shiny-wearables`) links a native phone app to its watch app: WatchConnectivity on iOS,
  the Data Layer on Wear OS, including a .NET Wear OS app. Notcho's phone side is a web app with no native iOS or
  Android app, so it helps only if we build a companion phone app (step 4), or for a .NET Wear OS app.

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

Windows gets this for free, since it's the server's. Linux has no slide show.

## Wear OS app (first)

- **Why first:** a standalone Wear OS app on Wi-Fi can reach the computer over HTTP, with no phone app in between. It's
  the shortest path to something on a wrist, and it proves the API.
- **Stack:** Kotlin with Compose for Wear OS, for the native look (curved text, rotary input, haptics). The API is a few
  small JSON objects, so sharing C# contracts isn't worth a .NET Android app. If we'd rather stay in .NET, .NET for
  Android runs on Wear OS, at the cost of Compose's watch components.
- **Pairing:**
  1. List the Notchos found over NSD (`_notchodeck._tcp`), or type the address.
  2. Enter the six-digit code on a number pad.
  3. Keep the token in encrypted preferences.
- **Network:**
  - Cleartext HTTP to local addresses needs a network security config.
  - HTTPS with the computer's own certificate needs it pinned at pairing: trust on first use, comparing with the
    fingerprint Settings shows.
  - To confirm: whether a watch on Wi-Fi keeps Wi-Fi up during a talk, or drops to Bluetooth through the phone, which
    can't reach a local address.
- **Haptics:** `Vibrator` with predefined effects, a distinct pattern per checkpoint.
- **Where it lives:** `src/Watch/wearos/`, a Gradle project, not in `Notcho.slnx`.
- **Distribution:** Google Play, or a signed APK sideloaded for a start.

## watchOS app (second)

- **Stack:** SwiftUI, standalone (no iPhone app needed to install it, watchOS 9+).
- **Network: the part to prove first, on real hardware.**
  - `URLSession` requests work. Low-level networking and WebSockets are limited to certain kinds of app on the watch,
    which is why the API above is plain HTTP with a long poll.
  - To confirm: a request to a local address from a watch whose traffic goes through its iPhone (rather than its own
    Wi-Fi) may not reach the Mac.
  - The local network permission (`NSLocalNetworkUsageDescription`) and App Transport Security for plain HTTP to local
    addresses (`NSAllowsLocalNetworking`) are needed.
  - HTTPS needs the certificate pinned, as on Wear OS.
- **Pairing:** finding the computer by Bonjour from the watch is limited, so the address may need typing once, or
  coming from a companion phone app. Then the code, as on Wear OS.
- **Haptics:** `WKInterfaceDevice.play(_:)` (notification, directionUp, retry, and so on). Firing with the wrist down
  needs an extended runtime session; which kind applies to a talk is to be confirmed.
- **Controls:** the Digital Crown with `digitalCrownRotation` for next and back, with a detent per slide.
- **Where it lives:** `src/Watch/watchos/`, an Xcode project, not in `Notcho.slnx`.
- **Distribution:** the App Store or TestFlight, under an Apple developer account (Notcho's Mac app is notarized
  outside the store, but a watch app can only be installed through the store).

## If standalone watchOS isn't reliable: a companion phone app

The fallback is an iPhone app that holds the connection to the computer and relays to the watch over
WatchConnectivity, using Shiny.Wearables:
- **Messages** carry commands.
- **The context** carries the latest state.

That's a native iOS app Notcho doesn't have today (its phone side is a web app), so it's only worth it if step 3 shows
the watch can't reach the computer on its own. The same companion could later carry Live Activities or notifications
(see `notifications-and-live-activities.md`).

## Order

1. **Mac side:** the `watch` grant, `/api/p/watch/state` with the long poll, `/api/p/watch/command`, and the talk length
   and slide budget with checkpoints, with tests. Try it with `curl`.
2. **Wear OS app:** pairing, next and back, slide and timers, and haptic checkpoints. Then polls, black screen and the
   question count.
3. **A watchOS spike** on a real watch before building the app: can a standalone app reach a Mac on the local network,
   on Wi-Fi and through the iPhone, over HTTP and HTTPS, and can it buzz with the wrist down?
4. **watchOS app,** standalone if the spike says so, otherwise with the companion iPhone app over Shiny.Wearables.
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
