# Plan: AirPlay and Google Cast receiving, like Reflector 4

Phones, tablets and computers mirror their screen to Notcho: over AirPlay from an iPhone, iPad or Mac, and over Google Cast from Chrome or Android. Each device gets a window of its own on the desktop, the same as in AirSquirrels' Reflector 4. The features asked for:

1. **Recording**: record a device's screen, with its sound, to a movie.
2. **Screenshot**: one click saves the device's screen at its own full resolution.
3. **Keep on top**: the device window can float over every other window.
4. **Resolution**: choose the window's size, and the resolution the device sends at.

`MirrorTab` is already taken by the camera mirror, so this plan calls the new tab **Receiver**. (Renamed AirPlay since.)

## Status (December 2026)

Phases 0 to 5 are built for the Mac: advertising, pairing, FairPlay through the separate `notcho-fairplay` helper
(Decision 1, option a: `src/Notcho.FairPlay`), the session and stream keys, the mirror stream decoded by VideoToolbox
(H.264 and H.265), sound (AAC-ELD, AAC, Apple Lossless), the device window (keep on top, sizes, rotation),
screenshots, recording in Original and Canvas modes, several devices at once, the connection code (PIN pairing,
SRP-6a as iOS asks for it, with Digest authentication for older senders; paired devices are remembered), sound
alone through ANNOUNCE (Notcho picked as a speaker), the AirPlay tab, the peek badge, Deck keys and Settings >
AirPlay. Settings changes re-advertise without dropping devices, and a mirroring device that stops posting
`/feedback` for 30 seconds is hung up on, so a reconnecting device replaces its old window.
`tests/Notcho.AirPlay.Tests` plays a device's side of the whole protocol (`FakeSender`) against the real receiver
and helper, and can stream H.264 and AAC-ELD into a running Notcho (`StreamsToARunningNotcho`).

A real iPhone (iOS 27.2.1) has mirrored to it without the code. Still to do: trying the connection code and
speaker mode with real devices (both are tested only against the test sender, and RFC 5054's vectors), FairPlay
v2 (selector 2, which needs OpenSSL or a CommonCrypto port), the Release build's signing of the helper with the
Developer ID, the licence review of Decision 1, Phase 6 (Windows and Linux) and Phase 7 (Google Cast).

## What can be built

| | AirPlay | Google Cast |
|---|---|---|
| Protocol | Reverse-engineered, well documented (UxPlay, RPiPlay, shairplay) | Open. Openscreen (BSD) has a working standalone receiver |
| Discovery | mDNS `_airplay._tcp` + `_raop._tcp` | mDNS `_googlecast._tcp` |
| Video | H.264, or H.265 up to 4K. AES-CTR encrypted | VP8 / H.264 / AV1 over RTP, AES-128-CTR. We can ask for H.264 in the ANSWER |
| Audio | AAC-ELD or ALAC over RTP | Opus / AAC over RTP |
| What blocks it | **FairPlay**: the only working implementation (playfair) is GPL, and its legal status is "unclear" in RPiPlay's own words | **Device authentication**: Chrome and Android only stream to a receiver holding a device certificate issued by Google |

AirPlay can be built and shipped, as long as Decision 1 below is settled. Google Cast can't be shipped as things stand (Decision 2). So: AirPlay end to end first, with the window, decoder, recording and screenshot kept separate from the protocol so Cast can plug into the same parts later.

## Decisions to make

### 1. How FairPlay ships

`fp-setup` unwraps the stream key, and playfair is the only code that does it. Porting playfair into Notcho would make Notcho a GPL derivative, which clashes with its MIT licence.

- **(a) Recommended:** a tiny separate helper executable (`notcho-fairplay`) built from playfair, shipped inside the app bundle with its source published. Notcho talks to it over stdin/stdout, a few hundred bytes per connection. Separate programs bundled together don't usually inherit each other's licence, but this needs a lawyer's look before release.
- **(b)** Run UxPlay as the whole receiver. It brings GStreamer with it and takes away our control of decoding, recording and the window. Not recommended.
- **(c)** A clean-room rewrite. Not realistic: the lookup tables *are* the algorithm.

Separately from the licence: all of AirPlay receiving is reverse-engineered, not licensed from Apple. Reflector and AirServer have shipped this way commercially for years, but it is a risk being chosen.

### 2. What to do about Google Cast

- **Defer (recommended)** until there's a Google Cast partner agreement that comes with device certificates.
- **Developer mode:** Openscreen with a generated certificate (`cast_receiver -g`). It only works with Chrome started from the command line with `--cast-developer-certificate-path=<absolute path>`, and Chrome shows a warning bar. Useful for testing, not for users.
- **Replay signatures like Shanocast:** advised against. Shanocast uses signatures taken from AirReceiver, and it only works because Chrome has `enforce_nonce_checking` turned off, which Google can switch on at any time. It's borrowed credentials, legally doubtful, and could break overnight.

## Where it goes in the code

| Piece | Where | What it does |
|---|---|---|
| Protocol core | new `src/Notcho.AirPlay` (net11.0, no platform code) | Discovery records, the RTSP-style control channel, binary plist, pairing crypto, stream de-framing and decryption. Hands out encoded H.264/H.265 frames and audio packets |
| FairPlay helper | new `src/Notcho.FairPlay` (separate executable) | See Decision 1. Signed and notarized with the app, in `Contents/MacOS` |
| Platform contracts | `src/Notcho.Core/Platform/IAirPlayDisplay.cs` | Device window, decoder, recorder. Same pattern as `IScreenCapture`: a head without one has no AirPlay tab |
| Mac head | `src/Notcho/AirPlay/` | VideoToolbox decode, one NSWindow per device, AVAssetWriter recording |
| Service | `src/Notcho.Core/Services/AirPlayService.cs` | Starts and stops advertising, tracks connected devices, raises events for the tab and peek |
| UI | `src/Notcho.Core/Views/AirPlayTab.cs`, peek | The tab lists connected devices with Record / Screenshot / On top / Size / Disconnect. The notch peek shows "iPhone · recording 0:42" |
| Settings | `src/Notcho.Core/SettingsPage.AirPlay.cs` | Receiver name, connection code, advertised resolution, recording mode and canvas |
| Deck | `src/Notcho.Core/Services/Deck` | New keys: Screenshot device, Record device, Toggle on top |
| Tests | `tests/Notcho.AirPlay.Tests` | bplist round-trips, pairing test vectors, replaying captured packets |

Discovery is published with Shiny.Net.Discovery (mDNS publishing on macOS, Windows and Linux). The receiver itself is a plain TCP/UDP listener: the control channel looks like HTTP but isn't quite (RTSP verbs, binary plist bodies), so it doesn't go through Shiny.Net.HttpServer.

## AirPlay pipeline

1. **Advertise** `_airplay._tcp` and `_raop._tcp`, with TXT records for the feature bits, `deviceid`, `pk` (Ed25519 public key) and `model`. Use ports other than 7000 and 5000: macOS's own AirPlay Receiver (Control Center) already holds them. The iPhone lists both receivers, which is fine.
2. **`GET /info`** returns a plist that includes `displays` (width, height, refresh rate, max fps). **This is what sets the resolution the device sends at:** the sender encodes at what we advertise. 4K means also advertising H.265, which VideoToolbox decodes in hardware on Apple silicon.
3. **Pairing:** pair-setup and pair-verify use Ed25519, X25519 and AES. .NET's BCL has no Ed25519 or X25519, so this needs NSec or BouncyCastle (pick one in Phase 1). The optional connection code adds SRP-6a.
4. **FairPlay `fp-setup`:** handed to the helper (Decision 1). The result, together with the ECDH shared secret, gives the stream's AES key (SHA-512 derivation).
5. **SETUP / RECORD** (binary plist bodies) open:
   - the mirroring data port: TCP, 128-byte headers, AES-CTR encrypted NAL units, plus codec packets carrying SPS/PPS
   - audio: RTP over UDP, AAC-ELD or ALAC, AES-CBC
   - a timing (NTP) port, for A/V sync
   - SET_PARAMETER for volume
6. **Decode** with `VTDecompressionSession` into a `CVPixelBuffer`, shown on an IOSurface-backed layer. We decode ourselves rather than use `AVSampleBufferDisplayLayer`, because keeping the last frame is what makes screenshots trivial.
7. **Play audio:** decode AAC-ELD with AudioToolbox, play it through AVAudioEngine, timed against the NTP clock.

Apple's video DRM (Netflix and the like in the TV app) can't be decrypted by any third-party receiver. Those apps show a black screen, and the tab should say so rather than look broken.

## The device window

- **One NSWindow per device, outside the notch.** Its aspect ratio is locked with `ContentAspectRatio`, and it resizes itself when the device rotates (a new SPS arrives with new dimensions).
- **Keep on top:** `NSWindowLevel.Floating`. That's below the notch's `Status` level (`MacPlatformShell.cs:71`), so the notch still draws over it. Options: show on all Spaces (`CanJoinAllSpaces`), and stay visible over full-screen apps (`FullScreenAuxiliary`).
- **Size:** 50% / 100% / actual pixels / fit to screen, plus free resizing within the aspect ratio. Remembered per device name.
- **Advertised resolution:** Match device / 720p / 1080p / 4K (H.265). Changing it takes effect on the next connection, and the tab says so.
- Reflector tells its users to turn off always-on-top before sharing the window in Zoom, Teams or Meet. ScreenCaptureKit picks windows by window rather than by level, so we shouldn't have that problem. Check it in Phase 3.

## Recording and screenshot

- **Screenshot:** the last `CVPixelBuffer` saved as a PNG at the **device's full resolution**, not the window's size. It goes through the existing `CaptureFiles` naming and folder, then to the tray and clipboard, like the Capture tab.
- **Recording** has two modes:
  - **Original:** passthrough. The H.264 is written straight into a `.mov` with AVAssetWriter (`outputSettings: nil`, with a format hint from `CMVideoFormatDescriptionCreateFromH264ParameterSets`). Full quality and almost no CPU. The catch is rotation: one track can't change size, so on rotation the recording starts a new file.
  - **Canvas:** re-encoded with `VTCompressionSession` onto a fixed size you choose, letterboxed in a background colour you choose, so rotation just works. This is what Reflector's "recording background colour" is for.
  - Audio is decoded from AAC-ELD and written as AAC-LC. Most of the AVAssetWriter setup in `src/Notcho/Capture/MacCaptureRecording.cs` carries over.

## Phases

| # | Milestone | Done when |
|---|---|---|
| 0 | Spike: advertise + `/info` | "Notcho" appears in the iPhone's Screen Mirroring list |
| 1 | Pairing, FairPlay helper, decrypt, decode, window | The iPhone's screen shows live on the Mac |
| 2 | Audio + A/V sync | Sound is in sync, and the volume follows the phone |
| 3 | Window: on top, sizes, advertised resolution, rotation | All the window controls above work |
| 4 | Screenshot + recording (both modes) | Files land in the Capture folder and the tray |
| 5 | Several devices at once, connection code, peek, Deck keys, Settings page | Feature complete on the Mac |
| 6 | Windows and Linux heads | Builds and runs (see below) |
| 7 | Google Cast | Depends on Decision 2 |

Phase 0 takes a day or two and shows quickly whether the discovery records and ports are right. Phase 1 holds most of the risk.

### Phase 0 checks

1. Turn the Mac's own AirPlay Receiver on and off, and confirm Notcho's entry shows either way, on its own ports.
2. Confirm which feature bits and `/info` fields the current iOS needs before it offers Screen Mirroring (compare with what UxPlay advertises).
3. Confirm the Local Network prompt appears once and the Deck and Share servers aren't affected.

### Phase 6 notes

- **Windows:** Media Foundation for H.264/H.265 decode. `AppWindow`'s `OverlappedPresenter.IsAlwaysOnTop` for keep on top.
- **Linux:** GStreamer (VA-API where there is one) for decode. **Wayland has no always-on-top API**, so Linux only gets it on X11, and the switch is hidden on Wayland.

## Sources

- [Shanocast write-up](https://xakcop.com/post/shanocast) and [repo](https://github.com/coder0107git/shanocast)
- [Openscreen: using the standalone sender and receiver](https://chromium.googlesource.com/openscreen/+/HEAD/cast/docs/USING.md)
- [Chromium: `--cast-developer-certificate-path`](https://chromium.googlesource.com/chromium/src/+/6fd3dd505e019cc2c789aa050431f1b0970cf2ac)
- [Cast Streaming session protocol](https://chromium.googlesource.com/openscreen/+/HEAD/cast/protocol/streaming_session_protocol.md)
- [UxPlay README](https://github.com/FDH2/UxPlay/blob/master/README.md)
- [RPiPlay (playfair licence note)](https://github.com/FD-/RPiPlay)
- [Reflector device-control features](https://www.airsquirrels.com/reflector/features/device-control), [recording](https://airsquirrels.com/reflector/features/recording), [Mac release notes](https://www.airsquirrels.com/reflector/release-notes/mac)
