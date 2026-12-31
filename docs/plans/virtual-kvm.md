# Plan: Virtual KVM (one keyboard and mouse for every computer)

The person's paired computers sit beside each other like displays. Push the pointer off the edge of this computer's
screen and it carries on onto the computer next to it: the mouse, the trackpad and the keyboard now drive that one,
until the pointer comes back over the edge (or a key brings it home). Between any two Notchos: Mac to PC, PC to
Linux, Mac to Mac.

This plan covers:

1. **What's already there** and what each piece gives.
2. **The gaps**: a streaming link, capturing input here, injecting it there, where the edges are.
3. **The protocol** between the computer with the hands on it and the one being driven.
4. **Safety**: never a stuck key, never a trapped mouse.
5. **Settings, the notch, keys and Get started.**
6. **Phases.**

Out of scope for the first version: screens (it's a KVM without the V: each computer has its own monitors; seeing a
computer that has none is AirPlay's or a virtual display's job), anything off the local network, gestures (swiping
between Spaces, pinching), and the login window or lock screen of the computer being driven (see **Limits**).

## Words

- **Home**: the computer whose keyboard and mouse are being used.
- **Guest**: the computer being driven from it. Any paired computer can be either; whichever one the hands are on is
  home for as long as they are.
- **Crossing**: the pointer leaving home's screen onto a guest's, or coming back.

## What we have today

| Piece | Where | What it gives |
|---|---|---|
| Notcho pairing | `INotchoPairing`, `src/Notcho.Link`, `src/Libraries/Notcho.Computers` | Paired computers with pinned certificates both ways, mDNS discovery, a switch per feature per computer, `SendAsync` to a channel. Who's who is solved. |
| Injecting input | `IRemoteInput` (`MacRemoteInput`, `WindowsRemoteInput`) | Pointer moves, left and right buttons with click counts, pixel scrolling, keys with modifiers, text. Used by the phone's touchpad (`DeckInput`). Accessibility on a Mac. |
| Swallowing input | `IInputBlocker` (`MacInputBlocker`: a HID-level tap for every event; `WindowsInputBlocker`: low-level keyboard and mouse hooks) | The shape of capturing: a tap on its own thread, a hard limit kept off the main thread so input always comes back, every key still reported. |
| Watching keys | `IGlobalKey` (owners, shortcuts, `WatchAll`) | A key to jump home, to switch computer, to lock the pointer where it is. |
| Physical keys across systems | `InputKey`, `InputKeys` (`Notcho.Deck.Contracts/InputWire.cs`) | DOM `KeyboardEvent.code` (a key's place, not its letter) to the Mac's `kVK_*` and Windows' `VK_*`. The wire's key code is already chosen. |
| Displays' frames | `SnapDisplay` (`Id`, `Frame`, `Usable`, `Scale`) from `IWindowSnapper` | Every display's frame in global points, so the edges of the screen can be worked out. |
| The clipboard | `ClipShareService` on the `clipboard` feature | Copy on one, paste on the other already works when the Clipboard switch is on for the pair. |
| Files | Notcho Drop (`drop` feature, trusted computers accept without asking) | Later: drag a file over the edge and it's sent. |
| Linux input | `LinuxTextInserter` (XTest on X11, the RemoteDesktop portal under Wayland) | The ways in exist; `LinuxRemoteInput` is still a stub that says no. |
| WebSockets | Shiny.Net.HttpServer (`DeckServer.Hubs.cs` uses them) | The server side of a stream on Link's own server. |

## The gaps

### 1. A stream on the link

Link's messages are one HTTPS POST each, awaited (`LinkServer`'s `/link/v1/c/<channel>`, one pooled `HttpClient` per
peer). That's right for the clipboard, too slow and too unordered for a pointer moving 120 times a second: every move
would wait on the last, and a lost or slow reply holds up the next.

Link gets streams, alongside channels, so the KVM never opens a socket of its own:

```
INotchoStream { Id, FeatureId, AcceptAsync(NotchoComputer from, INotchoPipe pipe, CancellationToken) }
INotchoPairing.OpenStreamAsync(computerId, streamId) -> INotchoPipe?   // null: offline, feature off at either end, an older Notcho
INotchoPipe { SendAsync(ReadOnlyMemory<byte>), IAsyncEnumerable<ReadOnlyMemory<byte>> Received, Closed event, DisposeAsync }
```

- On the wire: a WebSocket at `/link/v1/s/<id>` on Link's server, the same mutual TLS (the client shows its certificate,
  the server's is pinned to its fingerprint), the same feature check at both ends as a channel. Binary frames,
  `NoDelay` on the socket.
- Registered with `chip.NotchoStream<T>()`, named by the same rules as a channel (lower case, never renamed); the table
  in AGENTS.md gains a row.
- Closed when either end removes the other, turns the feature off, or Link stops.

### 2. Capturing input at home: `IInputCapture` (SDK, a head each)

While the pointer is on a guest, home must take every key, click, scroll and move before any app sees it, and hand on
the raw movement even though home's own pointer goes nowhere.

```
IInputCapture
  bool IsTrusted; void RequestTrust();
  bool Start(TimeSpan limit)                 // swallow everything, from now; false when it can't (nothing left swallowed)
  void Stop()                                // safe to call when not started
  event InputCaptured(CapturedInput)         // on the capture's own thread: Move(dx, dy), Button(which, down), Wheel(dx, dy, precise), Key(code, down)
  event Ended                                // its limit passed, or the system took the tap or hook away
  IObservable/event PointerAt(Point)         // while not capturing: where the pointer is, for the edges (see 3)
```

- **macOS**: `MacInputBlocker`'s tap (HID level, every event, its own thread and run loop) is the starting point,
  reporting rather than only swallowing. While capturing, `CGAssociateMouseAndMouseCursorPosition(false)` and a hidden
  cursor, so the deltas keep coming however far the mouse goes. Accessibility (as the blocker), and Input Monitoring if
  the system asks for it for a tap that reads keys.
- **Windows**: `WindowsInputBlocker`'s low-level hooks swallow; the movement comes from Raw Input (`WM_INPUT`, a
  message-only window on the hooks' thread), as low-level mouse hook positions stop at the screen's edge. The cursor
  is parked in the middle of the primary display and hidden while capturing.
- **Linux**: X11 through `XGrabPointer`/`XGrabKeyboard` and XInput2 raw motion. Wayland through the
  InputCapture portal where the desktop has it (GNOME 45 and later): its barriers are the edges, and it hands the
  events over an EI socket (libei). None elsewhere, said in Settings and the README.
- Shares the tap or hook with `IGlobalKey` and `IInputBlocker` where it can, as `WatchAll` does with `IGlobalKey`'s,
  rather than adding a third. That refactor is worth doing on its own first (see Phase 1).

Keys go by DOM code (`InputKey.Code`) from the system's own code (the reverse of `InputKeys`), so a key's place travels,
not its letter: the guest's keyboard layout decides what it types, as with a real KVM.

### 3. Where the edges are: `KvmLayout` (SDK, plain arithmetic, tested)

- Home's displays are `SnapDisplay` frames. Each guest says its own displays' frames when it's entered (and when they
  change), so home never has to ask a computer it isn't driving.
- The person places each guest against an edge of home's screen: **left, right, above or below**, and where along it
  (an offset). Kept per computer in the chip's `MachineKeys` (it fits this computer's displays, so it's backed up, not
  synced). The other computer's settings say the mirror of it on their own, from the message that places it (see
  **The protocol**), so placing once works both ways.
- Only edges with no display of home's beyond them count (the outside of the union of frames), and a corner (a few
  points from the end of an edge) doesn't cross, so reaching for a menu bar or a hot corner never jumps.
- Crossing needs a push: the pointer held at the edge for a moment, or a second push, as a setting (`KvmCrossWhen`:
  straight away / a short push / a double push), so a window dragged to the edge doesn't fly off by mistake.
- `KvmLayout.Cross(from, point, edge) -> (guestId, entry point in the guest's frames)` and `Back(...)` are pure and
  get the tests (corners, offsets, displays of different heights, a guest with a display above another).

While nothing's captured, home only needs to know when the pointer reaches an outer edge: a listen-only tap for moves on
a Mac (`MacGlobalKey` deliberately never asks for them, so not there), the low-level mouse hook on Windows, XInput2 on
X11, the InputCapture portal's barriers on Wayland. Only while at least one guest is placed and online.

### 4. Injecting it there: `IRemoteInput`, grown

The guest uses the same `IRemoteInput` the phone's touchpad does, with what a full keyboard and mouse need. Default
interface members, so nothing changes for the phone:

- `MoveTo(x, y)`: an absolute place in global points. The guest keeps its own pointer from home's deltas, clamped to its
  displays, and sets it absolutely, so its own pointer acceleration isn't added on top of home's (Windows:
  `MOUSEEVENTF_ABSOLUTE | MOUSEEVENTF_VIRTUALDESK`; a Mac: the event's location).
- `KeyDown(code)` and `KeyUp(code)` separately, so a held Shift, a held arrow (the guest's own repeat) and games work.
  `InputKeys` gains a Linux (evdev) code per key, and the keys it lacks (numpad, media, the right-hand modifiers, ISO
  and JIS keys).
- Buttons 0 to 4 (left, right, middle, back, forward), down and up, with the click count kept by the guest
  (`ClickCounter` already exists in `DeckInput`).
- `Wheel(dx, dy, precise)`: a trackpad's pixels or a wheel's lines.
- `ReleaseAll()`: every key and button the guest pressed, let go. The heart of **Safety**.
- `LinuxRemoteInput` made real on what `LinuxTextInserter` already has: XTest on X11, the RemoteDesktop portal's
  `NotifyPointerMotionAbsolute`, `NotifyPointerButton`, `NotifyPointerAxis` and `NotifyKeyboardKeycode` under Wayland
  (asked once, with a restore token).

## The protocol

Feature `kvm` (switch per computer, off at first: it changes what the other computer does), one stream `kvm`, and one
channel `kvm` for what isn't time-critical.

Channel messages (JSON, source-generated context):

| Message | From | What |
|---|---|---|
| `Place(edge, offset)` | either | "You're on my right at this offset": the other stores the mirror. |
| `Displays([frame, scale]…)` | guest | Its displays, when asked and when they change. |
| `Wake` | home | Before the first crossing: wake the guest's displays (the `IKeepAwake` assertion, a nudge of the pointer). |

Stream frames (binary, one byte of kind then fixed fields, little endian):

| Frame | From | Fields |
|---|---|---|
| `Enter` | home | entry point, the modifiers held now (so a Shift held across the edge stays held), home's clipboard change count |
| `Move` | home | dx, dy (points; coalesced: at most one frame every 4 ms, deltas summed) |
| `Button` | home | which, down |
| `Wheel` | home | dx, dy, precise |
| `Key` | home | DOM code (an index into `InputKeys`), down |
| `Leave` | guest | the edge it left by, the place along it: home decides where the pointer goes next (home again, or another guest beyond) |
| `Ping` / `Pong` | both | every 250 ms while entered; also measures the round trip for Settings |
| `Release` | home | let go of everything (home's capture stopped, a hotkey took it home) |

- **The guest decides leaving**, because only it knows its own displays as they are now; home decides where the
  pointer goes after, because only it knows the arrangement. A chain (A beside B beside C) works without B knowing C.
- **One home at a time per guest**: a guest being driven turns away a second `Enter` until the first leaves, so two
  people at two keyboards don't fight; the second sees "Driven from <name>" in their notch.
- **Its own hands win**: a guest that sees its own mouse move or key pressed (its local input, told from injected
  events by the event's source: the HID tap's source state on a Mac, `LLMHF_INJECTED` on Windows) sends `Leave` with
  "taken back", and home takes its pointer home.

## Safety

The one thing a KVM must never do is leave a computer with a key held down or a pointer that won't come back.

- **At home**, the capture keeps its own hard limit on its own thread, as the blocker does, refreshed by every `Pong`:
  if the guest stops answering for a second, or the stream closes, capture stops, home's pointer comes back where it
  left, and nothing more is sent. The main thread hanging can't trap the person either.
- **On the guest**, a watchdog lets go of everything (`ReleaseAll`) after a second without a frame while entered, on
  `Leave`, on `Release`, when the stream closes and when Notcho quits.
- **A way home that always works**: a key (an `IGlobalKey` owner, `"Kvm.Home"`, default a shortcut such as
  ⌃⌥⌘H / Ctrl+Alt+Win+H) is checked inside the capture's tap itself, before anything is sent, so it works whatever the
  guest is doing. Also `"Kvm.Next"` (the next guest in order) and `"Kvm.Lock"` (keep the pointer on this computer).
- **Modifiers on crossing**: `Enter` carries what's held; home's own modifiers are released locally the moment
  capture starts (so home doesn't think ⌘ is still down when the pointer comes back), and the guest's on `Leave`.
- **Secure input**: a Mac with Secure Event Input on (a password field in front) can't be read by a tap: home won't
  cross while it's on, and says why in the notch.

## Keys that mean different things

- **⌘ and Ctrl**: between a Mac and a PC, the person's thumb expects ⌘C to copy on Windows. A per-computer setting,
  **Swap ⌘ and Ctrl** (on by default between a Mac and a PC or Linux box, off between two of a kind), done at home
  before the frame goes, so the guest stays simple. ⌥ goes to Alt, Win/Super to ⌘ when swapped.
- Keys only one system has (Fn, the Mac's media row, Windows' context-menu key) are dropped where the guest has no
  equivalent rather than guessed.

## Settings, the notch and keys

- **Chip** `kvm` (`src/Chips/Notcho.Chips.Kvm`), with `chip.Requires(ComputersLibrary.ChipId)`, `NotchoFeature`,
  `NotchoStream`, `NotchoChannel`, `Settings<KvmSettings>`, `SettingsPage<KvmPage>`, `DeckActions`, `GuideStep`s and
  the permission (`IChipPermission`, Accessibility / Input Monitoring) shown on its own page (`OnChipPage`).
- **Settings ▸ Keyboard and Mouse** (group: the one Computers is in): the arrangement as a picture (home's displays in
  the middle, each guest a tile dragged onto an edge with `PanGestureRecognizer`, as Remote Deck reorders keys; arrow
  buttons as well, since dragging isn't everyone's), crossing (`KvmCrossWhen`), Swap ⌘ and Ctrl per computer, the
  three keys, and each guest's round trip. Its own switch per computer is still the one in Settings ▸ Computers; the
  page links there and says when a placed computer has it off.
- **The notch**: on home, a peek while the pointer's away ("On <guest>", with its OS's symbol); on the guest, a peek
  while driven ("From <home>"), so nobody wonders why their mouse moved. Presentation mode on the guest leaves the
  peek out.
- **Deck keys**: `kvm.home`, `kvm.next`, `kvm.lock`.
- **Get started**: steps under **basics** (or a new `GuideGoals` goal, see Decisions): pair a second computer (the
  Computers step), turn the KVM on for it, place it, allow Accessibility on both; marked when the first crossing
  happens (`GuideMarks.Mark("kvm.cross")`).
- **Usage**: `Usage.Action("kvm.cross")`, `Usage.Time("kvm.session")` tagged with the two OSes and how it ended
  (back over the edge, the key, taken back, lost), never a computer's name.
- **Clipboard**: nothing new; the page says when the Clipboard switch is off for a placed computer and offers to turn
  it on, since copy here, paste there is half the point.

## Limits (said in the README)

- The guest's lock screen, login window, UAC's secure desktop and Windows apps running as administrator can't be driven
  by an app running as the person (the same as the phone's touchpad today). Admin windows would need Notcho's helper
  to run with `uiAccess`, which isn't planned.
- Linux under Wayland only where the desktop has the InputCapture portal (home) and RemoteDesktop portal (guest).
- Gestures don't travel; a trackpad's scroll does.

## Decisions (made)

1. **Name**: Keyboard and Mouse. Chip, feature, stream and channel `kvm`; Settings page `Kvm`; no tab.
2. **Arrangement**: a dragged picture, with the side also a choice per computer in the list under it.
3. **Swap ⌘ and Ctrl**: on by default between a Mac and anything else, off between two of a kind; a switch per computer.
4. **Get started**: a new `computers` goal in `GuideGoals`.
5. **Linux**: later. Mac first: a Mac drives; a Mac or a Windows PC can be driven. Windows' capture after (now built).

## As built (differences from the plan above)

- The tap or hook is not yet shared with `IGlobalKey` and `IInputBlocker`: `MacInputCapture` has its own taps (an active
  HID tap only while capturing, a listen-only session tap for the watches). Sharing them is still worth doing.
- `ReleaseAll` isn't on `IRemoteInput`: the guest (`KvmGuest`) keeps track of what it pressed and lets go of it itself,
  the same on every system, and tested. Key down and up are one `Press(key, down)`.
- The guest leaves only by the edge that faces home; chains (A beside B beside C) wait for a later version.
- Enter doesn't carry the modifiers held: instead a key or modifier let go of while captured goes through at home as
  well as on, so nothing stays held at home.
- No spike: the stream went in tested on loopback instead.
- Windows drives too (`WindowsInputCapture`): the hooks swallow and Raw Input gives the moves, as planned, but the pointer
  is held by putting it back on a timer and on each move rather than parked in the middle, and hidden under a near-clear
  window with no cursor of its own; never `ClipCursor`, which would outlast a stuck thread. Edges are watched with Raw
  Input beside `GetCursorPos` (the low-level hook's positions stop at the edge). Type-checked on a Mac, untried on a PC.
- A button held as the pointer crosses goes through at home on its way up and isn't sent (`CapturedButtons`).
- The clipboard goes with the pointer rather than being only the Clipboard switch's: a `clip` message on the `kvm`
  channel as the pointer crosses (home's) and as it leaves (the guest's), only when the other computer doesn't have it
  yet (`KvmClipboard`), text and pictures, never to a computer whose Clipboard switch already shares every copy. A
  switch in Settings ▸ Keyboard and Mouse, on to start with.
- Files dragged over the edge (from Phase 7) are in: a Mac reads a drag's files off the drag pasteboard as the pointer
  crosses with the button held (`IFileDrag`, `MacFileDrag`), calls the drag off with Escape, says so with a `Files` stream
  frame, and sends them through Notcho Drop (`IComputerFiles`, the tray chip's), into the other computer's tray, which
  pops open. Windows has no `IFileDrag` yet: another app's OLE drag can't be read without being a drop target under the
  pointer, which a capture parks.

- Linux (Wayland) drives through the InputCapture portal, which can't see the pointer anywhere but at a barrier and
  can't start a capture by itself: the feature tells the head where computers are beyond the edges
  (`IInputCapture.WatchEdges`, from `KvmLayout.Barriers`), the desktop stops the pointer there, and a push held at the
  barrier is weighed as a push is elsewhere. Next from home doesn't start a crossing there (`StartsOnlyAtEdges`), and the
  person's own input on a driven Linux computer isn't seen. The desktop asks in its own dialog each time watching starts
  (InputCapture keeps no token); driving it asks once (RemoteDesktop's restore token), from Settings ▸ Keyboard and Mouse.

## Phases

0. **Spike** (a DevFlow action, `kvm-spike`): a Mac capturing with the tap and cursor dissociated, sending moves to a
   second Mac over a raw WebSocket on Link's server. Measure the round trip and how it feels; confirm the tap's
   permissions on a signed build (`/Applications/Notcho.app`, so they stick).
1. **Link streams**: `INotchoStream`, `OpenStreamAsync`, the route, the feature checks, tests in the Link tests beside
   channels'. One tap or hook per head shared by `IGlobalKey`, `IInputBlocker` and (soon) `IInputCapture`.
2. **The guest**: `IRemoteInput` grown (absolute moves, key down and up, five buttons, precise scrolling,
   `ReleaseAll`), the watchdog, `InputKeys` with Linux codes and the missing keys. DevFlow actions to drive it from a
   test.
3. **Home on a Mac**: `IInputCapture` for macOS, the edge watch, `KvmLayout` (tested), the protocol, the safety rules,
   Mac to Mac end to end.
4. **Windows** (built): capture (hooks and Raw Input) and the edge watch; Mac to PC and PC to Mac; Swap ⌘ and Ctrl.
   Type-checked on the Mac, untried until a PC runs it.
5. **The person's side**: the chip, Settings page and arrangement, peeks, keys, Deck keys, Get started, strings in
   English, French and Spanish, the README's How it works.
6. **Linux** (built, but for capture on X11): `LinuxRemoteInput` (guest) on XTest and the RemoteDesktop portal, and
   capture through the InputCapture portal and libei under Wayland, tried in a GNOME 50 session with DevFlow's
   `kvm-input` and `kvm-capture` (not yet between two computers). Capture on X11 is still to do.
7. **Later**: dragging files over the edge through Notcho Drop (built from a Mac; a PC's drags still to come); the screen saver and lock following across (lock one,
   lock all); a guest without a monitor shown in a window (a virtual display there and AirPlay or a stream here: the V).
