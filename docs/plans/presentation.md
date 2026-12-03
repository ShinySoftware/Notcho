# Plan: Presentation

Getting a computer ready to present, and driving the talk from a phone. Built into the Deck rather than a tab
of its own: the switches are Deck actions, a ready-made **Presentation** folder holds them, and the phone app
the Deck already serves gains a **Remote** page with a touchpad, a keyboard and slide buttons.

This plan covers:

1. **Presentation mode.** Hide the desktop icons, hide the Dock (taskbar, panel), keep the screen on - one
   switch, or each on its own, always put back the way they were.
2. **Slide keys.** Next, Back, Black, End and Start as keys, sending the keystrokes PowerPoint, Keynote, Google
   Slides and PDF viewers all share, plus a key that presses any combination.
3. **Mouse and keyboard from a paired phone.** A touchpad and keyboard on the phone moving the computer's own
   pointer and typing into whatever has focus.
4. **The phone app and Settings.**

Out of scope: reading the slides back (current slide, notes, thumbnails through PowerPoint's and Keynote's
AppleScript), Do Not Disturb (no public API; a Shortcut key covers it), mouse and keyboard on Linux, reaching
the computer from outside the local network.

## What we know today

- **DeviceCloud has the touch side, not the OS side.** Its Remote tab (`plans/remote-input.md`) turns a phone
  into a touchpad and keyboard for a ShinyOS page in a browser - DOM events, deliberately no OS input. Its
  operating-system remote (`plans/remote-desktop.md`) is not started, but it names the way: CoreGraphics events
  posted to the HID tap, behind the Accessibility grant. What carries over is the gesture rules
  (`TouchpadGestures`: tap, two-finger tap, tap-and-drag, hold-to-drag, two-finger scroll, the acceleration
  curve), "text, not keystrokes" (`TextDiff`), the message shapes, releasing what's held when a socket drops,
  and the Origin check on the upgrade.
- **The Deck already has the hard parts.** `Notcho.Deck.Server` serves the phone app, pairs phones with a
  six-digit code, keeps SHA-256s of device tokens in the secure store, and lists and revokes devices in
  Settings. Shiny.Net.HttpServer 3.2 has WebSockets (`IsWebSocketRequest`, `AcceptWebSocketAsync`).
- **The Deck's rule is the thing to protect.** `remote-deck.md`: "the phone sends a key id, never an action or a
  command." Slide keys keep that rule - what they send is defined on the computer. A touchpad and keyboard
  break it outright: a phone that can type can do anything the person at the computer can. So mouse and
  keyboard are a separate grant, not a side effect of pairing.
- **macOS isn't sandboxed**, which is what lets Notcho post events and change Finder's and the Dock's settings
  at all. Posting events needs the **Accessibility** grant; the grant is tied to the code signature, so every
  ad-hoc dev build loses it.
- **Microsoft.macOS binds what's needed**: `CGEvent` mouse, scroll and keyboard constructors, `SetUnicodeString`,
  `MouseEventClickState`, `CGEvent.Post(…, CGEventTapLocation.HID)`. `AXIsProcessTrustedWithOptions` and the
  display list are P/Invoked.

## Decisions

| Decision | Choice | Why |
|---|---|---|
| Where it lives | Deck actions, a Presentation folder, and a Remote page in the Deck's phone app. No new tab | One server, one pairing, one phone app; the user asked to piggyback on the Deck. |
| Desktop icons | The system's own setting: Finder's `CreateDesktop` (then Finder relaunches), Explorer's Hide icons (toggled on the desktop's own window, no restart), GNOME's desktop-icons extension or XFCE's icon style | Works on all three heads; the user preferred the real setting over a cover window. |
| Dock | `com.apple.dock autohide` (then the Dock relaunches), the taskbar's auto-hide (`SHAppBarMessage`), Ubuntu Dock / Dash to Dock, XFCE's panel | No Automation prompt on macOS; each is the setting a user would flip by hand. |
| Putting things back | Only what Notcho changed, and only to what it was. What's still changed is written down, so a quit or crash is put right the next time Notcho starts; a normal quit puts it right on the way out | A presenter's Mac must never be left with no icons or no Dock. |
| Keep awake | Presentation mode starts Keep Awake with the screen on, if it wasn't already on, and stops only a session it started | Doesn't take over a session the user started. |
| Slide keys | Keystrokes to the front app: → next, ← back, B black, Esc end; Start is ⌘⇧↩ on a Mac (PowerPoint), F5 elsewhere, editable on the key | Every presentation app shares these; Start is the one that differs, so it's a setting. |
| Any shortcut | "Press keys" action with a combination typed as text ("Cmd+Shift+4") | Comes for free with the key table; keystroke keys were out of scope only for want of the grant. |
| Mouse and keyboard on the wire | A WebSocket at `/api/input`, JSON text frames; the token is the first frame | A browser can't put a header on a WebSocket; a token in the URL ends up in logs. |
| Who may drive | A global switch on the computer (off by default, never restored from a backup) **and** a per-phone permission (off for every phone until turned on) **and** the OS grant | Pairing alone gets you keys. Typing needs all three. |
| While it's denied | The socket stays open and says why; it goes live the moment the switch is turned on | No polling, no reloading on the phone. |
| Seeing it | The notch's Deck tab shows which phone is driving, with Stop (which turns the switch off) | Whoever sits at the computer can see it's being driven and end it. |
| Releases | Buttons held when a socket closes, however it closes, are let go | A stuck mouse button makes the computer unusable for the person at it. |
| Origin | The upgrade is refused unless `Origin` names the host it was sent to | A browser sends no CORS on an upgrade; another page in the phone's browser must not be able to open it. |
| Touch handling on the phone | A plain script (`remote.js`) owns the socket and every pointer event; Blazor only draws the page and hears the status | DeviceCloud's rule: a move through Blazor interop is an allocation and a render-loop hop per frame. |
| Keys on the wire | DOM `KeyboardEvent.code` names from a fixed table; each head maps them to its own codes | Layout-independent and validated; the table is one place, tested. |
| Text | Diffed from a hidden input and sent as text plus Backspaces | Autocorrect, swipe typing and IMEs replace text; key events break on all three. |
| Linux mouse and keyboard | Not offered yet (needs the RemoteDesktop portal) | The rest of Presentation works there. |

## Presentation mode

`PresentationService` (Core) owns it, over `IPresentationDesktop` (one per head):

```
IPresentationDesktop { CanHideIcons, CanHideDock, DockName, IconsHidden, DockHidden, SetIconsHidden(bool), SetDockHidden(bool) }
```

- **Mode on**: for each piece Settings includes (all three by default), if it isn't already the way a
  presentation wants it, change it and note that Notcho did. **Mode off**: undo what's noted, nothing else.
- **Each piece on its own**: Hide desktop icons and Hide the Dock are keys too. Hiding notes it; showing clears
  the note.
- **Notes are settings** (`PresentRestoreIcons`, `PresentRestoreDock`), left out of backups. Notcho starting
  with a note still there undoes it. A normal quit undoes them on the way out (`ProcessExit`).
- State is read from the system when asked and cached for a few seconds: the Deck reads key states every
  second while it's shown.

## Slide keys and Press keys

Actions in a **Presentation** group: Presentation mode, Hide desktop icons, Hide the Dock, Next slide, Previous
slide, Black screen, End the show, Start the show, and Press keys (in the **Run** group). The slide keys are
presets of Press keys with a `keys` parameter, so any of them can be changed. All need the Accessibility grant
on macOS; pressing one without it asks for it and says where to allow it.

New decks get a Presentation folder in the root's free slot. Existing decks get it from Settings ▸ Deck ▸
"Add the Presentation folder" (only while there's a free slot and no folder by that name).

## Mouse and keyboard

### The socket

`/api/input`, behind the same token as `/api`, on the Deck's port.

| direction | `t` | fields |
|---|---|---|
| phone → computer | `auth` | `token` - first frame, within 10 s, or the socket closes |
| computer → phone | `ready` | `os` (`mac`, `windows`, `linux`), so the keyboard strip says ⌘ or Ctrl |
| computer → phone | `denied` | `why`: `off`, `notAllowed`, `needsPermission`, `unsupported`, and a sentence to show |
| phone → computer | `move` | `dx`, `dy` - already accelerated, coalesced to one per frame |
| phone → computer | `btn` | `b` (0 left, 1 right), `down` |
| phone → computer | `wheel` | `dx`, `dy` - page pixels, positive is down / right |
| phone → computer | `key` | `code`, `mods` (`shift`, `ctrl`, `alt`, `meta`) - a press, down and up |
| phone → computer | `text` | `s` - committed text, up to 256 characters |

Not compressed (frames are tens of bytes), pinged every 15 s, 16 KB at most a frame. Moves and wheels are
clamped; unknown key codes and frames are ignored.

### On the computer

`IDeckInput` (in the server, so it's tested without MAUI) says whether a device may drive now and applies what
it sends; `DeckInput` (Core) implements it over `IRemoteInput` (one per head):

```
IRemoteInput { IsAvailable, IsTrusted, RequestTrust(), Move(dx, dy), Button(which, down, clicks), Wheel(dx, dy), Key(code, mods), Text(s) }
```

- **macOS**: `CGEvent`s posted to the HID tap. Moves are relative to where the pointer is, kept on a display,
  and become drags while the left button is down. Double-clicks carry the click count (`ClickCounter`: the same
  button again within half a second, without the pointer having moved off). Text goes through
  `SetUnicodeString` 20 UTF-16 units at a time, so it types whatever the keyboard layout. Accessibility through
  `AXIsProcessTrustedWithOptions`, with System Settings opened at Privacy ▸ Accessibility.
- **Windows**: `SendInput`: relative moves, `WHEEL`/`HWHEEL` in 120ths, virtual keys, `KEYEVENTF_UNICODE` for
  text. No grant; input can't reach an elevated window (UIPI), which is Windows' rule.
- **Linux**: not available yet.

`InputLatch` (server) remembers which buttons each socket holds and lets them go when it closes.

## The phone app

The deck screen gets two pages, **Deck** and **Remote**, switched in the bar. Remote:

- **Status** - Connected, or why not (with what to do on the computer).
- **The touchpad** - the rest of the screen above the buttons. One finger moves; tap clicks; two-finger tap
  right-clicks; two fingers scroll; tap then drag, or touch and hold, drags.
- **Slide buttons** - Back, Next (large), Black, Start, End.
- **Keyboard** - a button that raises the phone's keyboard, with a strip of what phones lack: Esc, Tab, the
  arrows, Enter, Backspace and sticky ⌘/Ctrl, ⌥/Alt, ⇧, Ctrl/Win.

## Settings

Settings ▸ Deck gains:

- **Presentation mode** - what it includes: hide desktop icons, hide the Dock, keep the screen on.
- **Mouse and keyboard** - the switch, the Accessibility status with Allow, and a footer saying what it means.
- **Paired phones** - a Mouse and keyboard chip per phone.
- **Add the Presentation folder**, while it can be added.

The Keep Awake tab gets a Presentation mode chip.

## Tests

Pure pieces in `Notcho.Deck.Tests`: key combinations parsed, the key table complete for macOS and Windows,
`InputLatch` releasing, `ClickCounter`, the Origin check, and the socket end to end against a real server on
loopback: refused without an Origin or with another one, closed without auth, denied with each reason, going
live when access changes, frames reaching `IDeckInput`, held buttons released on close, revoked phones closed.

## To check by hand

- The Accessibility prompt and pointer, clicks, drag, scroll and typing into TextEdit on a signed build.
- Finder relaunching with icons hidden and shown again; the Dock auto-hiding and back; both put back after a
  quit, and after a kill followed by a fresh launch.
- PowerPoint and Keynote: Start, Next, Back, Black, End from a phone and from the notch.
- Windows: icons, taskbar and input on Windows 11.
