# Plan: Phone Gamepad

A paired phone as a game controller: the Deck's phone app gains a **Gamepad** page with Shiny's on-screen controller
(`Shiny.Blazor.Controls.Gamepad`), and the computer turns it into a controller every game sees, player 1 to 4, with the
games' rumble coming back to the phone.

Out of scope: motion controls, a phone's physical controller passed through, layouts edited on the phone, more than
four players, reaching the computer from outside the local network.

## What we know today

- **DeviceCloud's remote gamepad runs the other way.** There the phone's native app is the controller and a browser tab
  is the receiver: a shim adds a fake pad to `navigator.getGamepads()` for in-browser emulators. Nothing reaches the
  operating system, so there's no OS layer to borrow. What carries over is the shape: one WebSocket, JSON frames with
  `t` first, the whole state every time it changes (never single presses), rumble as `strong`/`weak` from 0 to 1, a few
  seconds' safety stop on the phone's motor, and the Origin check on the upgrade.
- **The Deck already has the hard parts**: pairing, device tokens, HTTPS, and the input socket's pattern (token as the
  first frame, refusals that keep the socket open, letting go of everything however it closes).
- **`GamepadView`** (Shiny.Blazor.Controls.Gamepad 3.1.1) reports `OnButtonChanged` and `OnAxisChanged` with the whole
  `GamepadState` each time; its sticks are up positive. It vibrates on a press where the browser can (Android).
- **Each system makes a controller differently.**
  - **Windows**: ViGEmBus, through `Nefarius.ViGEm.Client`, plugs in an Xbox 360 controller that XInput, DirectInput and
    Steam all see. Its `FeedbackReceived` carries the game's motors. The driver is installed separately, and it's x64
    and x86 only.
  - **Linux**: uinput can make a device that says it's an Xbox 360 controller (Microsoft's ids, xpad's buttons, axes and
    hat), and its force feedback upload, erase and play events carry the rumble. `/dev/uinput` needs a udev rule (Steam
    installs one).
  - **macOS**: an app can't make one. A virtual HID device needs an entitlement Apple grants case by case, and
    GameController can't be fed from outside. So on a Mac the controller presses keys.

## Decisions

| Decision | Choice | Why |
|---|---|---|
| Where it lives | A Gamepad page in the Deck's phone app, `/api/gamepad` on the Deck's server, `DeckGamepads` in the Deck chip | One server, one pairing, one phone app, as Presentation's Remote page did. |
| Who may play | Paired, and the switch in Settings ▸ Deck ▸ Game controllers (off by default, never restored from a backup) | A controller can only press its own buttons, or a Mac's mapped keys, so no per-phone grant like mouse and keyboard's. |
| Players | Up to four, each the lowest free number; a fifth phone is told so and let in when one leaves | What an Xbox has; the notch's Settings shows who's which. |
| Wire | JSON text frames: `auth`, then `pad {b, a}` phone to computer; `ready {player, rumble, kind}`, `denied {why, message}` and `rumble {strong, weak}` back | `b` is the W3C standard gamepad's button bits, `a` the sticks (down positive) and triggers, every value clamped by `GamepadState.From`. |
| Rate | Buttons sent at once, stick and trigger movement once an animation frame (`gamepad.js`) | A tap shorter than a frame is never lost; a stick doesn't flood the socket. |
| Letting go | However a socket ends (dropped, refused, revoked, the switch off), its controller is unplugged with everything let go; the page releases everything when it's hidden | A stuck button ruins a game for everyone on the couch. |
| Windows | Xbox 360 controller on ViGEmBus; "Get ViGEmBus" and "Check again" in Settings until it's there; ARM says there's no driver | The one virtual controller every game recognises. |
| Linux | uinput Xbox 360 controller with force feedback; Settings shows the udev rule when it can't be opened; 64-bit only | Structs are laid out as a 64-bit kernel has them. |
| macOS | Key presses from a map per player, editable in Settings (`a=X, b=Z, start=Enter`), RetroArch's defaults for player 1 and the other side of the keyboard for player 2; the left stick and triggers count past halfway; needs Accessibility | The best a Mac allows; most emulators take keys. |
| Rumble on the phone | `navigator.vibrate` with a duty cycle for the strength, heavy motor weighted over light, three seconds at most | Android only: iOS Safari has no vibration from a page. |
| Screen | A screen wake lock while the page is shown | A controller that sleeps mid-level is no controller. |
