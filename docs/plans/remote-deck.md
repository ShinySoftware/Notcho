# Plan: Remote Deck

A Stream Deck-style grid of keys, in the notch and on a phone. The notch gets a Deck tab: a grid of square keys, each with an icon and a label, that run something when pressed. The same deck can be served to a phone (or any device with a browser) on the local network: the phone pairs once with a code shown on the notch, then shows the same grid and presses the same keys remotely.

A key runs a Notcho action (play/pause, volume, keep awake, start a timer), opens an app or URL, runs a script or Shortcut, or opens a folder of more keys.

The remote side is switched on and off from the notch. When it's off, nothing is listening, and the deck still works on the notch.

This plan covers:

1. **The deck.** The key grid model, the look, and how the notch and the phone draw the same thing.
2. **What a key can do.** The catalogue of actions, and how the user decides which ones the deck gets.
3. **The server.** Shiny.Net.HttpServer inside Notcho, started and stopped from the notch.
4. **Pairing and security.** The connect code, device tokens, and why a phone can only press keys, never send commands.
5. **The phone app.** Blazor WebAssembly with Shiny Blazor Controls, served by Notcho.
6. **The notch and Settings.** The Deck tab, the peek indicator, the deck editor.

Out of scope: reaching the deck from outside the local network (tunnels, relays), keystroke keys (Accessibility permission), native phone apps, physical Stream Deck hardware, sharing one deck across several computers.

## What we know today

- **Three heads, one Core.** `Notcho.Core` is plain `net11.0`; macOS (AppKit), Windows and Linux (GTK4) heads supply `Platform/` implementations. The deck, the server and the action catalogue live in Core. Only launching apps and running scripts needs a per-head piece.
- **The actions mostly exist already.** `INowPlayingService` (PlayPause/Next/Previous/Seek), `SystemControlsService` (SetVolume, ToggleMute, SetBrightness), `KeepAwakeService` (Toggle, Start, Add, Stop), `CountdownService` (Start, Add, TogglePause, Cancel), `TeleprompterService` (Toggle, Restart, Nudge, ChangeSpeed, ToggleListening), `VoiceNotesService` (ToggleRecordingAsync), `ClipboardService` (Pick). Most raise change events, so key state (playing/paused, muted, awake, time left) can update live on both the notch and the phone.
- **Shiny.Net.HttpServer fits.** No ASP.NET Core, AOT/trim-clean, `AddShinyHttpServer(..., autoStart: false)` with `StartAsync`/`StopAsync` for a toggle, `StateTransitioned` for "why did it stop", SSE, `UseBlazorWebAssembly` over a `ZipFileSource` (with precompressed `.br`/`.gz`), host filtering, rate limiting, mDNS advertising. It targets `net10.0`, so it loads on our `net11.0` Core.
- **Shiny Controls ship on both hosts.** Notcho already uses `Shiny.Maui.Controls`; `Shiny.Blazor.Controls` mirrors it. Motion Icons (111 animated icons, `MotionIconView` on MAUI, `<MotionIcon>` on Blazor, from the same artwork) give the notch and the phone the same key icons, animating on press. Barcodes (`QRCodeView`) draw the pairing QR on the notch.
- **macOS isn't sandboxed.** `Entitlements.plist` has no `app-sandbox` key, so no `network.server` entitlement is needed. With the macOS firewall on, the first listen raises the "accept incoming connections?" prompt; Windows Defender Firewall raises its own on first bind; Linux usually has nothing open by default (ufw may block). Phase 0 checks each.
- **Secrets already have a home.** `Services/Secrets.cs` keeps tokens in the secure store (Keychain / DPAPI) and out of settings backups. Device tokens go there.
- **Tabs are a closed enum** (`NotchTab` in `Views/PanelView.cs`); adding `Deck` follows the existing pattern (enum value, `NotchTabInfo.All` entry, `NotchController` switch cases, a `DeckTab` view).
- **Platform drag and drop is unreliable on our heads.** Shiny's notes say `DropGestureRecognizer` is unimplemented on AppKit and GTK4, and Shiny's own Kanban drags on `PanGestureRecognizer` for that reason. Reordering keys does the same; assigning an action to a key stays click-based.

## Decisions

| Decision | Choice | Why |
|---|---|---|
| Look | A Stream Deck-style key grid on both the notch and the phone, from one shared style spec | The user asked for it; one spec keeps the two from drifting. |
| Grid | Preset sizes: 3×2, 5×3 (default), 8×4; folders for more keys | Matches how a key deck is used: a fixed grid, depth through folders rather than scrolling. |
| Icons | Motion Icons names as the key icon id, plus per-key images (an app's icon) | Same artwork on MAUI and Blazor, and it animates on press. SF Symbols don't exist in a browser. |
| Key states | Three faces per key (Inactive, Active, Pressed), each with icon, icon colour, background colour; unset fields fall back | Full control for those who want it, sensible looks for those who don't. |
| Reordering | Drag keys with `PanGestureRecognizer` in edit mode (Settings and the notch), plus keyboard/click moves | Works on AppKit and GTK4, where platform drag and drop doesn't. |
| Dials | 0-4 dial tiles under the keys, per folder; a Shiny `Slider` plus swipe and scroll; press runs a second action | Covers the knob-and-strip decks; a slider is the honest equivalent of a knob on a touch screen. |
| Dial values from the phone | Allowed, but only into built-in dial actions, clamped to the action's range | The one place a phone sends a value; kept away from anything user-defined. |
| Server | Shiny.Net.HttpServer, `AddShinyHttpServer(autoStart: false)` | Runs inside the MAUI app on all three heads; the toggle maps directly onto `StartAsync`/`StopAsync`. |
| Phone app | Blazor WebAssembly + `Shiny.Blazor.Controls`, published, zipped and embedded in Core | The user asked for it; C# end to end, and the contracts are shared with the server instead of written twice. |
| Shared contracts | A `Notcho.Deck.Contracts` library (DTOs, `JsonSerializerContext`, key style constants) referenced by Core and the web app | One source for the wire format and the look. |
| Reach | LAN only: bind `IPAddress.Any`, `UseHostFiltering()` with `*.local` allowed | Keeps the attack surface to the local network. No tunnel package referenced at all. |
| Port | Fixed default (e.g. 47800) stored in settings; falls back to `Port = 0` if taken | A fixed port keeps a phone's bookmark / home-screen icon working across restarts. |
| Transport | `POST /api/press/{keyId}` for presses, SSE `/api/events` for state | Simple to test; SSE reconnects cleanly after a phone sleeps. Switchboard has no browser client; raw WebSockets add nothing here. |
| What the phone sends | A key id, never an action or a command | The computer is the only place an action is defined. A paired phone can press the keys the user built and nothing else. |
| Pairing | 6-digit code + QR on the notch, exchanged once for a device token | Pair once, remember the device, revoke from Settings. |
| Token storage | SHA-256 of each token in `Secrets`; device list (name, paired, last seen) in `AppSettings` | Tokens stay out of backups; the list is what Settings shows. |
| Scripts | Off by default behind a global switch; each script key can require a confirm tap | The most powerful action gets the most friction. |

## The deck

### Model

```
DeckLayout { GridSize, DialCount, Root: DeckFolder }  // DialCount: 0, 2, 3 or 4
DeckFolder { Id, Name, Keys: DeckKey?[], Dials: DeckDial?[] }   // one slot per position; null = empty
DeckDial   { Id, ActionId, Label, Parameters, Step, PressActionId?,
             Inactive: KeyFace, Active: KeyFace?, Pressed: KeyFace?, TrackColor? }
DeckKey    { Id, ActionId, Label, Parameters, Confirm,
             Inactive: KeyFace, Active: KeyFace?, Pressed: KeyFace? }
KeyFace    { Icon?, Image?, IconColor?, BackgroundColor?, Label? }   // null fields fall back (below)
```

- A **folder** key (`ActionId = "deck.folder"`) opens its own `DeckFolder`. Inside a folder, the top-left slot is always Back. Folders nest.
- Colours are stored as `#RRGGBB` strings, so the same value works in MAUI (`Color.FromArgb`) and CSS.
- The layout is stored as JSON in `AppSettings` and is included in backup/restore.

### Key states

Every key has three faces. Each face sets its own icon, icon colour, background colour and (optionally) label.

| State | When it shows | If the user doesn't set it |
|---|---|---|
| **Inactive** | The resting look. For actions with an on/off state, while it's off (paused, unmuted, keep awake off). | Required: the action's default icon, white icon, the near-black key face. |
| **Active** | While the action's state is on: playing, muted, keep awake on, a timer running, recording, a script still running. Stateless actions (Open URL, Next) never show it. | The Inactive face with the action's "on" icon where it has one (crossed speaker, lit cup) and the icon colour as an accent tint. |
| **Pressed** | While the key is held down, on the notch or the phone, and until the press finishes (a script's run). | The current face (Inactive or Active) with the background lightened ~15%. |

- Faces resolve field by field: a Pressed face that only sets a background keeps the current icon and icon colour. One rule, `KeyFace.Resolve(key, state, actionState)` in Contracts, used by both renderers so the notch and phone can't disagree.
- Live state comes from the action (`IDeckAction.State`), so a key pressed on the phone turns Active on the notch too, and the other way round. The timer's label override (time left) applies on top of whichever face shows.

### Dials

A row of dials under the keys, like the newer decks with knobs and a touch strip. Each dial controls a value (volume, brightness, a track's position) and can also be pressed.

- **Count:** 0 (default), 2, 3 or 4 per deck, set with the grid size. Each folder has its own dials, so a "Music" folder can turn its dials into seek and volume while the root's control brightness.
- **Tile:** a wide tile per dial, same key styling: icon and label on the left, the value on the right ("62%", "1:24 / 3:40", "25 min"), and a Shiny `Slider` across the bottom filled to the current value in the dial's track colour.
- **Turning:**
  - drag the slider, or swipe left/right anywhere on the tile (the touch-strip gesture), for absolute moves;
  - on the notch, the scroll wheel / trackpad scroll over a dial steps it by `Step`;
  - on the phone, a slower fine-adjust while dragging with a second finger held is left for later.
- **Pressing** the tile (a tap that isn't a drag) runs the dial's press action: mute for volume, play/pause for seek, start/pause for the timer. Shows the Pressed face, like a key.
- **States:** dials use the same three faces as keys, so volume can show Active (a crossed speaker, red track) while muted.
- **Live value:** the value follows the computer. Changing the volume with the keyboard moves the volume dial on the notch and every phone.

Dial actions are a separate interface, because they carry a value:

```csharp
public interface IDeckDialAction
{
    string Id { get; }                       // "dial.volume", "dial.seek"
    string Name { get; }
    string DefaultIcon { get; }
    double Minimum { get; }                  // may depend on state: seek's maximum is the track length
    double Maximum { get; }
    double DefaultStep { get; }
    double? Value { get; }                   // null when unknown (no output volume, nothing playing): the slider disables
    string Format(double value);             // "62%", "1:24 / 3:40"
    Task SetAsync(double value, CancellationToken ct);
    string? DefaultPressActionId { get; }    // "sound.mute", "media.playpause"
    event EventHandler? Changed;             // value, range or availability changed
}
```

| Dial | Range | Press (default) |
|---|---|---|
| Volume | 0-100% | mute toggle |
| Brightness | 0-100% | none |
| Track position | 0 to the track's length | play/pause |
| Timer length | 1-120 min | start / pause |
| Keep awake for | 15 min-8 h, then "until stopped" | toggle |
| Teleprompter speed | the prompter's speed range | play/pause |
| Teleprompter text size | the prompter's font range | none |
| Camera brightness | the camera's own range (`ICameraControls`, where available) | reset to default |

Only built-in dial actions exist: no script or URL dials, since those would need the phone to send a value into something user-defined.

### The look

One spec, in `Notcho.Deck.Contracts/DeckStyle.cs` (sizes, radii, colours, font sizes as constants), drawn twice: MAUI views on the notch, Razor + CSS on the phone.

- The grid sits on a black bezel with even gaps; keys are **square**, rounded (about 14% of the key size), near-black faces with a subtle top highlight and inner shadow so they read as physical keys.
- **Icon** centered, about 55% of the key; **label** below in small white text, two lines at most, cut off with an ellipsis. Keys with no label centre the icon.
- **Colours** come from the face showing: the icon is drawn in the face's icon colour, the key in its background colour (the highlight and inner shadow sit on top, so any colour still reads as a key). Images (app icons) fill the face behind the label and ignore the icon colour.
- **Press:** the Pressed face shows and the key scales to ~94% while held, the motion icon plays its press animation, then a brief result flash: a check, or a red edge with a shake on failure. The phone adds `navigator.vibrate`.
- **State changes** (Inactive ↔ Active) cross-fade over ~150ms so a key pressed remotely visibly flips on the notch.
- **Disabled** keys (script keys while scripts are off, an action the platform lacks) are dimmed with a small lock badge.
- **Empty** slots draw as a flat, darker key.

### Where it's drawn

| Surface | Renders with | Notes |
|---|---|---|
| Notch Deck tab | `DeckGridView` (MAUI, Core): a `Grid` of `DeckKeyView`s using `MotionIconView` | Presses run locally, same code path as a remote press. Has an edit mode for reordering. |
| Settings ▸ Deck editor | The same `DeckGridView`, in edit mode | Drag to reorder; click a key to select it and edit its faces below. |
| Phone | `DeckGrid.razor` / `DeckKey.razor` using `<MotionIcon>` | Fills the screen, sized to whichever side is shorter. |

On the notch the 5×3 grid fits the open panel at roughly 72pt keys (5 × 72 + 4 × 10 = 400 wide). 8×4 shrinks the keys to fit. Dials add a row of about 72pt under the keys; if the panel can't grow that much, the notch puts the dials in a column beside the grid instead (the panel is wider than the grid). Phase 0 confirms which.

## What a key can do

### The catalogue

An action is a definition in code; a key is the user's placement of one action, with its parameters, on the deck.

```csharp
public interface IDeckAction
{
    string Id { get; }                    // "media.playpause", "awake.toggle", "launch.url"
    string Name { get; }
    string DefaultIcon { get; }           // a Motion Icons name
    DeckParameter[] Parameters { get; }   // e.g. timer minutes, volume step, URL, script path
    bool IsAvailable { get; }             // false where the platform lacks it (brightness on most external displays)
    Task RunAsync(DeckKey key, CancellationToken ct);
    DeckKeyState? State(DeckKey key);     // live state: on/off, label override; null for stateless
    event EventHandler? StateChanged;
}
```

Built-in actions (one small class each, in `Services/Deck/Actions/`, wrapping the existing services):

| Group | Actions |
|---|---|
| Media | play/pause, next, previous (state: playing, track title) |
| Sound & display | volume up/down (step), mute toggle (state), brightness up/down |
| Keep awake | toggle (state), start for N minutes |
| Timer | start N minutes, add N minutes, pause/resume, cancel (state: time left) |
| Teleprompter | play/pause, restart, faster/slower, listen toggle |
| Voice notes | record toggle (state) |
| Deck | folder, back |
| Notch | open a tab on the notch |

User-defined actions:

| Action | Parameters | macOS | Windows | Linux |
|---|---|---|---|---|
| Open URL | URL (http/https/mailto and app schemes) | `open` | `ShellExecute` | `xdg-open` |
| Launch app / open file | path picked with `IFileDialogs`; the app's icon becomes the key image | `open -a` / `open` | `ShellExecute` | `xdg-open` / `.desktop` exec |
| Run Shortcut | Shortcut name | `shortcuts run <name>` | n/a | n/a |
| Run script | script file path, optional fixed arguments, timeout | `/bin/zsh <file>` | `powershell -File` | `/bin/sh <file>` |

These go through a new platform interface, `IDeckLauncher` (`OpenUrl`, `Launch(path)`, `IconFor(path)`, `RunShortcutAsync`, `RunScriptAsync(path, args, timeout)`), one per head. Processes are started with argument lists, never a composed shell string. Script output and exit code go to the app log; a non-zero exit shows as a failed press.

### Multi actions

A **Multi action** key runs several actions, one after another, like the hardware deck's multi action: open a website, then start a timer, then mute. Each step is any key action with its own settings, and an optional pause after it (up to a minute).

- Stored on the key as `Steps` (`DeckStep { ActionId, Parameters, DelayMs }`).
- Before anything runs, every step is checked; a step that can't run (scripts off, not on this computer) stops the whole key with the step's number, so nothing is left half done.
- The key shows Active while its steps run. It's disabled when any step is.
- Edited in Settings ▸ Deck: add a step (the action picker), set its settings and pause, move it up or down, remove it.

### What "allowed" means

The deck layout is the allow list. Nothing reaches the phone, and nothing can be run, unless the user put it on the deck.

- `POST /api/press/{keyId}` looks the key up in the current layout. Unknown id → 404. The request body is ignored: parameters come from the layout only.
- `POST /api/dial/{dialId}` is the only route that takes a value from the phone. The dial must be in the layout, the value must be a finite number, and it's clamped to the dial action's range before `SetAsync`.
- **Run scripts and Shortcuts** is a global switch in Settings ▸ Deck, off by default. While off, script keys show disabled on the notch and phone, and presses are refused.
- **Confirm** on a key asks "Run *Deploy*?" before running, on the notch and on the phone. Default on for scripts.
- Script paths survive backup/restore, but scripts stay disabled until switched back on, so a restored backup doesn't arm scripts on a new machine.

## The server

- Registered in Core with `AddShinyHttpServer(..., autoStart: false)`; `Address = IPAddress.Any`, port from settings.
- Middleware order: `UseHostFiltering`, `UseRateLimiter`, `UseSecurityHeaders` (self-only CSP; Blazor WASM needs `wasm-unsafe-eval`, checked in Phase 0), token check for `/api`, `UseBlazorWebAssembly`, routes.
- The web app is served from an embedded zip: `UseBlazorWebAssembly(new ZipFileSource(typeof(DeckService).Assembly, "Notcho.Deck.zip") { PrecompressedEncodings = ["br", "gzip"] })`.
- `DeckServer` subscribes to `StateTransitioned` and reports start failures (port taken and fallback failed, bind refused, listener faulted) to `DeckService`, which shows them on the Deck tab.

Endpoints (tier 3 `[Route]` classes, JSON through the shared `DeckJson` context):

| Route | Auth | Does |
|---|---|---|
| `POST /api/pair` | code | `{ code, deviceName }` → `{ token }` |
| `GET /api/deck` | token | the layout as the phone draws it: grid size, folders, keys (label, icon, image URL, colour, confirm, enabled) and current state |
| `GET /api/images/{keyId}` | token | a key's image (app icon), PNG, cached by ETag |
| `POST /api/press/{keyId}` | token | runs the key, or a dial's press action; 204, 404 unknown, 409 disabled, 500 with a short message on failure |
| `POST /api/dial/{dialId}` | token | `{ value }`: sets a dial, clamped to its range; 204, 404 unknown, 409 unavailable |
| `GET /api/events` | token | SSE: `state` (one key's or dial's face changed), `dial` (a dial's value or range changed), `layout` (the deck was edited: refetch), `revoked` |

Dial traffic: the phone sends at most ~20 values a second while dragging, and always the final value on release. The server coalesces (last value wins per dial) so a burst becomes a few `SetAsync` calls. `dial` events carry the device that caused them, so the phone ignores its own echoes while the finger is still down and the slider doesn't jitter.

## Pairing and security

### Turning on and pairing

1. The user turns **Remote** on from the Deck tab. The server starts and a pairing card shows the address, a QR code and a 6-digit code.
2. The QR encodes `http://<lan-ip>:<port>/#pair=<code>`, so scanning pairs straight away. Typing the address and then the code works too.
3. The app posts `{ code, deviceName }` to `POST /api/pair`. A correct code returns a random 256-bit token; the app keeps it in `localStorage` and sends it as `Authorization: Bearer` from then on.
4. The notch shows "iPhone paired" and the device appears in Settings ▸ Deck ▸ Devices.

Code rules: new code each time Remote turns on, rotates every 5 minutes and after each successful pairing, single use. `/api/pair` is rate limited per IP (5 a minute); 10 wrong codes in a row invalidates the code until a new one is shown. An option, **Ask before pairing**, makes the notch show Allow / Deny for each new device instead of trusting the code alone.

### Requests

- Everything under `/api` except `/api/pair` requires a known token: a small middleware hashes the bearer token and looks it up (constant-time compare), sets the device on the context and updates last-seen.
- The web app's files are public (they hold no data; the layout comes from `/api/deck` behind the token).
- Revoking a device removes its hash and closes its SSE stream; its next request gets 401 and the app returns to the pairing screen.

### Accepted risks (v1)

- **Plain HTTP on the LAN.** Someone on the same network who can sniff traffic could copy a token. What they get is the ability to press the keys the user defined, which is why scripts are off by default and the phone can't send parameters. Self-signed TLS is a possible follow-up, but every phone would need to trust the certificate by hand, which defeats the point of a quick pair.
- **Untrusted networks.** Settings ▸ Deck gets a **Turn Remote off after** option (15 min / 1 h / never idle), and Remote never turns itself on at launch unless **Start Remote with Notcho** is set.

## The phone app

### Projects

```
src/Notcho.Deck.Contracts/   net11.0 library: DTOs, DeckJson (JsonSerializerContext), DeckStyle constants
src/Notcho.Deck.Web/         Microsoft.NET.Sdk.BlazorWebAssembly, net11.0: the phone app
src/Notcho.Core/             references Contracts; embeds the published web app as Notcho.Deck.zip
```

- `Notcho.Deck.Web` references `Shiny.Blazor.Controls` and `Notcho.Deck.Contracts`. `InvariantGlobalization`, trimming on, no WASM AOT and no native relinking, so publishing needs no `wasm-tools` workload on the Linux and Windows release builds (Phase 0 confirms).
- A target in `Notcho.Core.csproj` publishes the web project and zips its `wwwroot` (with the `.br`/`.gz` sidecars) into `obj/`, then embeds it as `Notcho.Deck.zip`. It runs only when the web project's inputs changed, so Core builds stay fast.
- Package versions go in `Directory.Packages.props` like the rest.

### Screens

| Screen | Built from |
|---|---|
| Boot | Shiny `SplashScreen` (dark, Notcho icon) while the WASM runtime loads; dismissed once `/api/deck` answers |
| Pair | `SecurityPin` (6 digits, numeric); pre-filled and submitted from `#pair=` when the QR was scanned; errors through `IToastService` |
| Deck | `DeckGrid.razor`: the key grid over the black bezel, `<MotionIcon Trigger="Manual">` played on press; folder navigation with the Back key; `DeckDial.razor` tiles under it, each with a Shiny Blazor `Slider` and swipe-to-turn |
| Confirm | `IDialogService.Confirm("Run Deploy?")` for keys marked Confirm |
| Status | a `Pill` in a thin top bar: connected / reconnecting / Remote is off; presses are disabled while not connected |

- Dark only (`shiny-theme-dark` on `<html>`): the deck is black keys on black, like the notch.
- Fills the screen in portrait and landscape; keys sized from the shorter side so a 5×3 deck uses the width in landscape and stays square in portrait.
- `manifest.webmanifest` + icons so it can be added to the home screen and opens full screen without browser chrome.

### Staying in sync

- `DeckClient` (C#) wraps `HttpClient`: `GetDeckAsync`, `PressAsync`, and an SSE reader over `HttpClient` with browser response streaming enabled, parsing `text/event-stream` lines into `DeckJson` types.
- On drop it reconnects with backoff; when the page becomes visible again (phone woke) it reconnects at once and refetches `/api/deck`.
- A `state` event updates one key or dial face in place; a `dial` event moves a dial's slider unless this phone is dragging it; a `layout` event refetches the deck and keeps the current folder if it still exists; `revoked` clears the token and shows Pair.

## The notch and Settings

### Deck tab

`NotchTab.Deck`, symbol `square.grid.3x3.fill`.

- **The deck grid fills the tab.** Keys work right there: the deck is useful on the notch alone, with Remote off.
- **A slim bar above the grid:** the current folder's name (with Back when inside one) on the left; on the right a **Remote** switch, and while Remote is on, a phone glyph with the number of connected devices.
- **Pairing card:** tapping the phone glyph (or turning Remote on with no devices paired) slides a card over the grid with the `QRCodeView`, address and pairing code with its countdown. Start errors show in the same card.
- `DeckService` (Core, singleton) owns the state: layout, current folder per surface, key states, `IsRemoteOn`, `Address`, `PairingCode`, `ConnectedDevices`, a `Changed` event; `TurnRemoteOnAsync`/`TurnRemoteOffAsync` wrap the server; `PressAsync(keyId, source)` is the one path for notch and remote presses.

### Peek

While Remote is on, a small antenna glyph in the wings, filled when a device is connected, so the deck is never listening without the user being able to see it.

### Settings ▸ Deck

A new `SettingsCategory.Deck`, laid out like a key deck's own setup app:

- **Deck:** grid size and dial count pickers, then the `DeckGridView` (with its dial row) in edit mode. Selecting a folder key offers **Open folder** to edit inside it. Shrinking the grid with keys in the removed slots asks first and moves them into empty slots, or a new folder when there's no room.
- **Selected key:** click a key to select it; below the grid:
  - action picker (the catalogue, grouped as above), label, parameters, Confirm, Clear;
  - a **face switcher**, `ButtonGroup` with Inactive / Active / Pressed (Active hidden for stateless actions). The grid previews the selected key in that face while it's chosen;
  - for the chosen face: **Icon** (a searchable grid of Motion Icons, with each one playing its animation on hover, plus "Choose image…" through `IFileDialogs`), **Icon colour** and **Background colour** (a row of preset swatches plus a custom colour picker), each with **Reset** back to the fallback;
  - **Copy face to other states** for setting all three at once.
- **Selected dial:** the same face switcher and face editor, plus the dial action picker, step size, track colour, and the press action (the dial's default, any built-in key action, or none).

### Reordering

- **In Settings:** drag a key onto another slot. The dragged key lifts (scaled up, shadowed) and follows the pointer; the slot under it highlights. Drop on an empty slot to move, on a key to swap, on a folder key (held ~0.6s) to move it into that folder, on the Back key (held) to move it up a level.
- **On the notch:** an **Edit** button in the Deck tab's bar (or a long-press on any key) puts the grid in edit mode: keys wiggle slightly, presses don't run, and the same drag rules apply. **Done** leaves it. The notch stays open while editing.
- **Dials** reorder the same way within the dial row (move or swap). Keys and dials don't mix: a key can't be dropped on a dial slot.
- **Without dragging:** in Settings, arrow keys move the selected key, and Cut / Paste moves it to another slot or folder. This also covers anyone who finds dragging awkward.
- Drags use `PanGestureRecognizer` on each `DeckKeyView`, with hit-testing against the grid's slot rectangles; the layout is saved once on drop, and a `layout` event tells connected phones to refetch.
- **Devices:** name, paired on, last seen, Revoke. Revoke all.
- **Remote:** Start Remote with Notcho, Turn Remote off after, Ask before pairing, Run scripts and Shortcuts, Port.

## Phases

### Phase 0: checks

- Reference Shiny.Net.HttpServer (latest stable at the time) in Core; confirm it builds and serves on macOS, Windows and the GTK head.
- A minimal `Notcho.Deck.Web` published, zipped, embedded and served through `UseBlazorWebAssembly(ZipFileSource)`; loads on iOS Safari and Android Chrome. Check the zip size and first-load time over Wi-Fi, and the CSP the WASM runtime needs.
- The web publish works on the Linux and Windows release runners without extra workloads.
- First-bind firewall behaviour on each OS; what the user sees, and whether the pairing card needs to explain it.
- `PanGestureRecognizer` drag inside the notch window on macOS, Windows and GTK (the notch is a borderless always-on-top window, so pointer capture may behave differently from Settings).
- Which Shiny colour picker works on all three heads inside Settings.
- Shiny `Slider` inside the notch window on all three heads, and scroll-wheel events over a view (not provided by MAUI on every head; may need a per-head hook).
- Whether the open panel can take a dial row under a 5×3 grid, or dials go beside it.
- Motion Icons coverage for the built-in actions (play/pause, next, volume, mute, cup, timer, mic, folder, back); list gaps and decide fallbacks.
- Picking the LAN address to show and encode: first up, non-loopback, non-virtual IPv4 (skip utun/vEthernet/docker). Show a picker when there's more than one.
- The 8×4 grid's key size in the open panel.

### Phase 1: the deck on the notch

- Contracts project, `DeckStyle`, `DeckLayout` model with the three faces and `KeyFace.Resolve`, in settings with backup/restore.
- `DeckService`, built-in actions with live state, `DeckGridView` / `DeckKeyView` drawing Inactive / Active / Pressed, Deck tab with a default 5×3 deck (media, volume, mute, keep awake, timer), folders.
- Dials: `IDeckDialAction` with the built-in dials, `DeckDialView` (slider, swipe, scroll wheel, press), live values.
- Edit mode on the notch with drag to reorder keys and dials.

### Phase 2: remote

- Server registration, Remote switch, peek indicator, pairing (code, QR, tokens in `Secrets`, device list), token middleware, rate limiting.
- `Notcho.Deck.Web`: boot, pair, deck grid and dials, confirm, status, SSE sync; build target that embeds it.
- `/api/dial` with throttling, coalescing and echo suppression.

### Phase 3: the user's deck

- Settings ▸ Deck editor on `DeckGridView`: drag and keyboard reordering, moving into and out of folders, grid sizes.
- Face editor: icon picker, image picker, icon and background colour pickers per state, reset and copy to other states.
- `IDeckLauncher` on each head: Open URL, Launch app / file (with app icons), Shortcuts (macOS), scripts, with the global switch and confirm.
- Revoke, Ask before pairing, Turn Remote off after, Port.

### Phase 4: polish

- mDNS advertisement (`_notcho._tcp` and `_http._tcp`) so `http://<computer>.local:47800` works and the address survives DHCP changes.
- Home-screen manifest and icons.
- Long-press for a second action on a key; larger decks on tablets.

## Testing

- Endpoint tests with `TestHttpServer` (in-memory, no port): pairing success/failure/lockout/rotation, token required, unknown key 404, disabled script 409, revoked device 401 and SSE close.
- `KeyFace.Resolve` tests: every fallback path (unset Active, Pressed with only a background, stateless actions never Active, label override on top of a face).
- Reorder tests on the layout model: move, swap, into a folder, up a level, grid shrink relocation, dials kept separate from keys.
- Dial tests: clamping, non-finite values refused, coalescing a burst into the last value, a range that changes underneath (seek when the track changes), unavailable value disables the dial.
- `DeckService` tests: folder navigation, a press from the notch and from a device take the same path, state events reach both surfaces.
- Action tests against fakes of the existing platform interfaces (`INowPlayingService`, `IAudioControl`, `IKeepAwake`), using the app's `TimeProvider` for code rotation and auto-off.
- Contracts round-trip tests through `DeckJson` so the server and the web app can't disagree on the wire format.
- `IDeckLauncher` per head: argument passing (paths with spaces and quotes) and timeout kill, tested manually in Phase 3.
- Manual pass on an iPhone and an Android phone: pair by QR, sleep the phone and wake it (SSE reconnect), turn Remote off mid-session, compare the phone and notch grids side by side.

## Open questions

- Should the notch show a notice when a remote press runs ("Deploy ran from iPhone")? Useful for trust, noisy for media keys. Maybe per key.
- One layout for every device, or a separate deck per device? v1: one layout, shared with the notch.
- Should the phone follow the notch's current folder, or browse folders independently? v1: independently.
- Should a dial be able to cycle through several actions on press (the way some hardware decks stack actions on one knob)? v1: one value action and one press action per dial.
- Should the phone get an edit mode for reordering too? v1: no, editing stays on the computer, which keeps the phone's API to pressing keys.

## As built

Everything above is built, with these differences:

- **Projects:** `Notcho.Deck.Contracts` (model, face rule, layout editing, wire format, style), `Notcho.Deck.Server` (no MAUI: HTTP API, pairing, devices, events, and the embedded phone app, behind `IDeckHost`), `Notcho.Deck.Web` (Blazor WebAssembly), `tests/Notcho.Deck.Tests` (xUnit v3 on Microsoft.Testing.Platform, set in `global.json`).
- **Launcher:** one `DeckLauncher` in Core covers all three platforms (by `OperatingSystem`), rather than one per head. A head can still register its own `IDeckLauncher`.
- **File picking:** `IFileDialogs.PickAnyAsync` was added and implemented on each head (macOS offers apps as single items).
- **Pressed on the notch:** the AppKit head reports no press-down, so a key on the notch shows its Pressed face while it runs (at least 160 ms), not while held. The phone shows it while held.
- **Confirm on the notch:** no dialogs paint on AppKit, so the first tap arms the key ("Tap again") and a second tap within 3 seconds runs it. The phone asks with a dialog.
- **Colours:** preset swatches plus a #RRGGBB box, not Shiny's colour picker popup (popups don't paint on AppKit Settings).
- **Scroll wheel on dials:** not built; MAUI has no portable scroll-wheel event.
- **Not built yet:** mDNS advertisement, long-press for a second action.
- **Caching:** the phone app's files are served with `no-cache` and ETags. Their names don't change between versions, and with long caching an updated Notcho broke a phone that had loaded the old app.
- **Keychain:** paired devices are read from the secure store only when Remote needs them, never at launch. Debug builds are re-signed on every build, so macOS asks for Keychain access again after a rebuild once a phone has paired.
- **Web app size:** about 8.8 MB embedded (gzip copies kept, Brotli dropped: browsers only accept Brotli over HTTPS).
- **Debug-only DevFlow actions** in the macOS head (`open-notch-tab`, `fold-notch`, `deck-remote`, `deck-edit`), because automation can't hover the notch open.
- **Plain HTTP on phones:** browsers only give `crypto.subtle` to secure pages, and .NET's WebAssembly runtime won't start without it, though it only uses it to hash a cache key. `js/deck.js` supplies a SHA-256-only `crypto.subtle` when it's missing.
- **Optional HTTPS** (Settings ▸ Deck ▸ Use HTTPS, off by default):
  - The certificate is made once per computer by `DeckCertificate` and kept in the secure store.
  - It's built so a phone can trust it: RSA 2048, a CA, server-auth usage, at most 820 days. It names the computer, its Bonjour .local name (read from `scutil` on macOS, because macOS renames it, e.g. "Name-2") and its current addresses.
  - Phones download it from `/notcho-deck.cer`.
  - It's replaced automatically near expiry or when the computer is renamed, and by hand with Make a new certificate.
  - A new address for the computer isn't in the old certificate; the .local address keeps working.
