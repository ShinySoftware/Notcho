# Plan: Deck roadmap

The order for [Deck pages](deck-pages.md), the teleprompter on the phone, and [Presenter notes](presenter-notes.md).
Sizes: S is a day or two, M about a week, L more. Each step is shippable on its own; the decisions marked "Recommended
(confirm)" in the two plans are assumed.

## The teleprompter draft

What's in the working tree now: keep the scroll-progress change in the Prompter chip (`ScriptHeight`, `Measured`, the
reset on script, font size or width) and `TeleprompterWire.cs` without its own auth (`Auth`, `Token`,
`TeleprompterRoutes`). Don't merge `IDeckTeleprompter`, `DeckServer.Teleprompter.cs`, `DeckServerOptions.Teleprompter`
or the `DeckServer.cs` edits: step 5 rewrites them as `TeleprompterModule`, keeping the two-slot outbox and the 66 ms
coalescing.

## Steps

| # | Step | Ships | Depends on | Size | Verified by |
|---|---|---|---|---|---|
| 1 | File the UniversalHubs issue | The issue below, in the UniversalHubs repo | Nothing | S | The issue is open; its answer decides step 10's shape |
| 2 | Presenter spike (presenter-notes phase 0) | Nothing to users: a scratch MAUI app, the go/no-go result, the app size, which `SlideView` members are public, the Shiny Controls issues filed | Nothing; runs beside steps 3 to 5 | M | The user's ten decks and the hard set compared with PowerPoint on macOS and Windows against the bar; size measured on a release build per head |
| 3 | Deck pages phase 0: phone SDK, three pages moved | The phone app as before, now built from `Notcho.Deck.Web.Sdk` and three page libraries; `?page=` deep links | Nothing | M | Registry tests (order, `?page=`, saved id incl. old enum names); existing Deck tests unchanged; published app by hand on an iPhone (Safari) and an Android phone: pair, keys, Remote, Gamepad, reload keeps the page |
| 4 | Deck pages phase 1: server modules | `/api/p/{id}`, auth in one place, `IDeckFiles`, `/api/pages`, `InputModule` and `GamepadModule`, Settings ▸ Deck ▸ Phone pages | 3 | L | Fake-module tests (token, Origin, frame limit, revoke, stop, hidden 4404, files auth); Input and Gamepad tests moved to in-memory peers plus one real-server path each; by hand: hide a page from Settings and watch it leave the phone, revoke a phone mid-gamepad |
| 5 | Prompter page, Script mode (deck-pages phase 2) | The teleprompter on the phone: `TeleprompterModule` in the Prompter chip, `Notcho.Deck.Pages.Prompter`, the tab's QR to `?page=prompter` | 4; the draft as above | M | Module tests on an in-memory peer: state on connect and change, commands mapped, seek clamped, position coalesced to one per 66 ms with `FakeTimeProvider`, a slow peer skips to now; by hand: notch and phone scroll together at different sizes, play/speed/seek from the phone, voice-follow highlight |
| 6 | The show on macOS (presenter-notes phase 1) | Built: open a .pptx or .ppsx (drop on the notch, **Open deck…**, five recent) with Notcho's own checks first (macros, ZIP bombs, damage); the deck card; Shiny's public `SlideShowController` drawn by `SlideShowPainter` in an `SKCanvasView` in Notcho's own windows (`SlideView.StartPresenting()` isn't used: on the AppKit head it's a sheet with no keys); a borderless audience window over the menu bar on the chosen display, the presenter window on the other; one display full screen with **Present in a window** beside it; every key Notcho's; slide keys driving the show with the keystroke fallback; the presentation mode setting (off); Carlito bundled for Calibri | 2 (architecture go; fidelity waits on Shiny Controls, appendix in the plan) | L | `SlideShowSession`, deck check, recent-deck, key, placement, thumbnail and slide key tests (done); by hand: one and two displays, unplug mid-show, a clicker, a call shared in window mode, Keynote in front still gets B |
| 7 | Prompter page, Slides mode (presenter-notes phase 2, deck-pages phase 3) | Built: `PresenterModule` (id `presenter`) in the Presentation chip over `PresenterShowService` (through the `IDeckPresenter` seam), pushing `show`/`idle`, `recents` and `screen` as three latest-value slots per phone (a frame the phone already has isn't sent again), commands handed to the main thread and checked against the computer (go to clamped and only in a show, close refused in a show, recent decks and displays only if listed); thumbnails through `IDeckFiles` (`{deck}-{slide}-{width}.webp`, widths snapped to 160/240/480, from the open deck's `SlideThumbnails`); **Notes on paired phones** (on, never restored from a backup) also hiding the pictures; Slides mode in `Notcho.Deck.Pages.Prompter` (`SlidesMode`, `PresenterLink` holding the socket while the page shows, `ModeChooser`): slide x of y, timer run on the phone, clock, previous/current/next, next title, notes at Script mode's text size, Back/Next/Black/White/End (End asks), the slide strip and go to, timer pause/reset; the mode switch shows with both modules, and the page turns to Slides when a show starts and back when it ends unless Slides was picked during it | 5, 6 | M | `PresenterModuleTests` (state on connect, show/idle, notes off, every command, clamping, close in a show, unknown recent/display, pictures and widths, uploads' news to the right phone, leaving), `SlidesModeTests` (mode switching, the line's state), wire tests (done); by hand on both phones: the page flips to Slides when a show starts and back when it ends, notes off hides notes and pictures, Back/Next/Black/End, the strip |
| 8 | Load and screen from the phone (presenter-notes phase 2b, deck-pages phase 3.3) | Built: `IDeckUploads` in `Notcho.Deck.Modules` and a tus endpoint per module at `/api/p/{id}/u` in the Deck server (`DeckServer.Uploads.cs`, Shiny.Net.HttpServer.Tus): the token checked on every request, each upload owned by its device (another phone's answers 404), the module's limit from `Upload-Length` and while streaming, partials in `{module folder}/.partial` expiring an hour after their last byte, a revoked phone's deleted, a finished one moved into the module's folder under a GUID (the phone's extension kept only when plain); `deck-upload.js` (create, 4 MB `PATCH`es, `HEAD` to resume after a wake) and `deck-files.js` in the SDK; the presenter module takes uploads only with **Decks from paired phones** on (off, 250 MB, never restored from a backup) into `<app data>/Notcho/Presenter/Uploads`, then Notcho's checks and the card (`OpenFromPhoneAsync`; refused files deleted; the notch opens to the card; never started); phone decks deleted when they leave the recents, when uploads are turned off, with **Delete phone decks**, and strays at start; the Decks sheet (recents with first-slide pictures and counts, upload with progress, Close deck); **Full screen** (a setting now, the card's switch replacing "Present in a window") and **Display** from the phone, moving a running show, live both ways | 7 | M | Server tests (`ModuleUploadTests`: token on every request, over the limit, more than declared, module off, another phone's upload, resume, a name made here, expiry with `FakeTimeProvider`, revoke, hidden); end to end through the real server and service (`PresenterServerTests`: pictures behind the token and private, uploads off by default, an upload opening its card without starting, .pptm/.ppsm/not-a-deck, `vbaProject.bin` in a .pptx, truncated: refused and deleted; phone decks leaving the recents, uploads off, Forget, strays, recent pictures and counts, full screen and display in the phone's state) (done); by hand on an iPhone and an Android phone: open a recent deck, upload 200 MB and lock the phone halfway (resumes), uploads switch off refuses, toggle full screen and move display mid-show with the computer and phone agreeing |
| 9 | The show on Windows (presenter-notes phase 3) | Built, not yet run on Windows: `WindowsShowWindows`, the same show and shared windows; the audience window moved onto the chosen monitor with WinUI's full-screen presenter and kept topmost (capturable, for calls), framed windows for **Present in a window**; display names and built-in from the display configuration; every key through a UI-thread keyboard hook; a power request keeps the display on; the Open deck dialog filtered to .pptx and .ppsx; no Carlito (Windows has Calibri) | 6 | M | The step 6 manual checks on Windows with two monitors, and step 8's phone checks against it |
| 10 | Hubs (deck-pages phase 4) | Built: `IDeckHubModule` (with `DeckHub.For<THub>()`) beside `IDeckSocketModule`; `teleprompter` (`ITeleprompterHub`) and `presenter` (`IPresenterHub`) on Shiny.UniversalHubs, HTTP only: the hubs mounted on the Deck's own server (`ExternalServer`, `HttpHostTransport.AcceptAsync` after the server's Origin check), the token from the hub handshake checked by the server in `ValidateClient` and the device made the connection's user, revoke and hidden closing connections with `Disconnect(predicate)` (`deck:unpaired`, `deck:gone`), stop stopping the hub host; the contracts and their generated proxies in Contracts; on the phone `DeckHubLink<T>` (token in the handshake, resume, retry, wake) and the generated clients in Script and Slides modes, the prompter socket JS gone; Remote and Gamepad stay sockets; thumbnails and uploads stay HTTP; local builds swap in a `shinyorg/hubs` checkout (`UseLocalShinyHubs`) | 5 (and 7 for `presenter`); a UniversalHubs release with the change (built against the local checkout; **a Notcho release needs the release after 3.1.0 published**) | M | `DeckHubModuleTests` (a fake hub module: token refused before the hub, Origin, the device as the user, hidden, a module that can't show, revoke closing only that phone, stop); `TeleprompterHubTests` and the presenter's hub tests through the real server; the step 5 and 7 module tests on in-memory readers, unchanged in behaviour (done); the trimmed phone app in headless Edge against the real server: state, place, a command, Slides, hidden, revoked (done); by hand: iPhone Safari reconnects after sleep |
| 11 | Later | Shiny Controls' show surface and in-place clips when 3.2 is out; **Follow the slide notes** on the notch; a virtual display as the show's target; Keys as a module; Remote and Gamepad on hubs | As each says | S to M each | Per feature |

Steps 1 and 2 start now, in parallel. Step 10 is built against the library's local checkout; it ships once that release is out.
Each user-facing step (3 as a no-op, 5 to 9) gets its README and website entries when it ships.

## Appendix: UniversalHubs issue

Title: **HTTP transport: mount hubs on an app's own HttpServer, and a browser-safe client**

> **Context.** An app already runs its own Shiny.Net.HttpServer: it builds the server itself, falls back to another
> port when its usual one is taken, rebuilds it when TLS is turned on or off, and listens on two endpoints at once
> (HTTP and HTTPS). It authenticates its own clients (a device token) and checks the Origin on every WebSocket
> upgrade. It wants to serve hubs at paths of its choosing on that server (`/api/p/{id}`, one hub per path), behind
> its own checks. The clients are a Blazor WebAssembly app served from the same server.
>
> **Today (3.1.0).** `HttpHostTransport.Accept(HttpContext)` is internal, and the HTTP transport only uses an
> `HttpServer` registered in DI, which it routes itself. So the app can't keep its own server and also host hubs.
>
> **Asks, server side.**
>
> 1. A public way to hand an accepted request to a hub, e.g.
>    `Task AcceptAsync(HttpContext context, string hubName, IReadOnlyDictionary<string, string>? properties, CancellationToken ct)`,
>    so the app routes the upgrade itself after its own checks. The transport doesn't create, register or route an
>    `HttpServer` in this mode, and doesn't publish over mDNS. It must work when the app's server is torn down and
>    rebuilt, and when it listens on more than one endpoint. (An alternative that also works: attach to an
>    app-supplied `HttpServer` instance at a given path prefix, re-attachable after a rebuild. The public accept is
>    preferred.)
> 2. The `properties` the app passes appear in `connection.Properties` before `ValidateClient` runs, so the hub knows
>    which device it is without trusting the client.
> 3. A documented way to close every connection carrying a given property (a device revoked), and to stop one hub
>    while others run (already `StopHub`?).
>
> **Asks, client side (the browser).**
>
> 4. Does `HttpClientTransport` run in Blazor WebAssembly (`browser-wasm`)? It uses `ClientWebSocket`, which works
>    there, but it references mDNS discovery, Shiny.Core and System.Reactive, none tested in the browser, and they add
>    to a trimmed download.
> 5. If not, a client path that takes an explicit URI and has no discovery dependency (a split package, or discovery
>    made optional), trim-safe and tested in browser-wasm.
> 6. Auth from a browser: `ClientWebSocket` in a browser can't set request headers, and cookies aren't wanted. Please
>    support credentials in the handshake's properties (or the first frame), not in headers, and document which.
>
> **Done when** a sample Blazor WebAssembly app connects to a hub mounted by `AcceptAsync` on an app-built
> `HttpServer`, the app rejects an unknown token before the hub runs, and revoking closes that client.
