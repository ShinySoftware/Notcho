# Plan: the Assistant drives the mouse and keyboard, and works while you talk

The Assistant's **Screen** is built and works through controls only: it looks, points and marks, and with Allow changes
on it presses, types into, picks, scrolls and opens through each control's own accessibility action (AGENTS.md's
**Assistant** section). That leaves out every app whose controls can't be reached that way (a canvas, a game, a remote
desktop, much of Electron and the web) and everything done with a shortcut. It also waits for the person to finish,
then takes one still per look.

This plan adds the two things that make it feel like someone sitting beside you:

1. **Drive**: the real mouse and keyboard, when the person turns it on for this computer. The pointer moves where you
   can see it, clicks, drags, scrolls at a place, presses shortcuts and types through the keyboard.
2. **Live**: the Assistant sees the screen as it changes and starts on a request while it's still being said. A change
   of course, spoken or typed, replaces what it was about to do.

Everything already there stays as it is: Screen is still off until switched on, controls stay first, the gate, the
highlight, Esc twice, the pause and the hidden apps all apply, and a picture of the screen is still never stored.

## What's already there

| It needs | Already there |
|---|---|
| The pointer put at a place, clicks, drags, wheel, keys held and typed | `IRemoteInput` (`MoveTo`, `Button`, `Press`, `Key`, `Text`, `Scroll`) on macOS, Windows and Linux (XTest, the RemoteDesktop portal), built for Keyboard and Mouse |
| Telling Notcho's own input from the person's | `MacRemoteInput.PostedMark`, `WindowsRemoteInput.PostedMark`, and `IInputCapture.WatchOwnInput`, which passes over them |
| Letting go of whatever's held | `KvmGuest`'s tracking of keys and buttons, to lift into a shared helper |
| Keys by name on every system | `InputKeys` (DOM codes, each system's code) |
| Picture pixels to desktop points | `ScreenMap` |
| What a control at a place is | `IScreenElements` (the latest look's controls and their frames) |
| The gate, the pill's countdown, Stop, Esc twice, pausing | `ScreenRisk`, `ScreenGate`, `ScreenTask`, `IAgentHighlight` |
| Speech while it's being said | The shared listening's partials (`SpeechHeard`), the Assistant's voice |

## 1. Drive

### The switch

- **Use the mouse and keyboard** (`AssistantScreenDrive`, a `MachineKey`, off to start with) in Settings ▸ Assistant ▸
  Screen, under Allow changes. Only counts while Screen is on and Allow changes is on for it. On a Mac it needs
  Accessibility (`IRemoteInput.IsTrusted`, asked for from the row, as Keyboard and Mouse asks); the Screen section's
  permissions gain it.
- Drive off, the tools are what they are today and the new steps are refused by name, saying where to turn it on
  (`IAiToolSource.WhenOff`'s kind of hint, through `AssistantInterceptor.Hints`).
- **Never without the highlight.** Drive is offered only where the head has an `IAgentHighlight` and can tell the
  person's own input from Notcho's (`IInputCapture.WatchOwnInput`). Nobody should ever see their pointer move without
  the border and the pill saying why.

### The steps

`ScreenSteps` gains these, each one line as the others are. A place is the latest look's picture pixels, turned into
the desktop by `ScreenMap`, as `screen_point` does.

```
click e12                       (the control's centre, when its own action won't do or isn't there)
click 812,340 "Send"            (a place; the quoted words say what's there, for the gate and the pill)
double 812,340 "photo.jpg"      right e4        middle 400,300 "tab"
drag 100,200 to 400,200 "slider"
hover e9                        (the pointer moved there, nothing pressed: menus and tips that open on hover)
scroll 600,400 down 3           (the wheel where the pointer is put)
key cmd+t                       (a shortcut: modifiers and one key, by InputKeys' names; cmd is Ctrl on Windows and Linux)
key return     key esc     key tab 3
write "Thursday works"          (typed through the keyboard into whatever has focus)
hold shift     let go shift     (for clicks with a modifier; let go at the batch's end whatever happens)
```

- **Controls first, still.** The instructions say so, and `ScreenSteps` holds to it: `press e12` is still the control's
  own action; `click e12` is for a control whose action does nothing or isn't offered. A place is for where there's no
  control.
- **A place says what's there.** Every step at a place carries the words for what it's clicking (`"Send"`), which go
  through `ScreenRisk` as a control's label does and onto the pill. A place step without them is refused. Where the
  look has a control at that place, its own role and label are used as well, and whichever is riskier counts.
- **Keys have a risk of their own**: `ScreenRisk` gains shortcuts that send, delete, quit, close without saving, or
  empty (`cmd+return`, `cmd+delete`, `cmd+q`, `cmd+w`, `ctrl+alt+delete` and the rest), Return in a window whose
  controls include a recipient's field or a send button, and any key at all in a terminal or the system's settings.
- **The pointer is seen.** It glides there in a few steps (about 150 ms, fewer under Reduce Motion), and the ring
  (`IScreenDrawing.PointAt`) blinks where it clicks. At the end of the batch it goes back where the person left it,
  unless the last step was a hover.
- **Everything held is let go** at the batch's end, on Stop, on Esc twice, on a pause and on any failure: a helper
  lifted out of `KvmGuest` (`HeldInput`, in the SDK, tested) that both use.
- **`screen_act` answers with a fresh look** as it does now; a batch that moved the pointer says where it left it.

### Safety, on top of what's there

- **Password fields.** A `key` or `write` step asks the focused control first, just before it runs: a secure field
  (`AXSecureTextField`, UI Automation's `IsPassword`, AT-SPI's password text role), or a Mac with secure input on
  (`IsSecureEventInputEnabled`), refuses it. Nothing typed ever reaches one.
- **Hidden apps and Notcho's own windows.** A click or key is refused when the window under the place, or the app in
  front, is one kept from the Assistant, or Notcho itself (its Passwords tab, Paired Devices, Computers).
- **The person's own hands.** While it drives, `ScreenTask` pauses on `IInputCapture.WatchOwnInput` rather than
  `IIdleTime`, which Notcho's own clicks would reset. The Esc watch (`IGlobalKey.WatchAll`) passes over Notcho's own
  keys by the same mark, so a posted `key esc` never stops it and the person's Esc always does. Both heads' key taps
  gain that: the Mac's reads the event's source user data, Windows' the hook's `dwExtraInfo`.
- **Presentation mode** starting stops it, as now; Drive isn't given while it's on.
- **Dry run** shows each click, drag and key on the screen (the ring, a drawn arrow for a drag, the keys as Draw's Show
  keys draws them) and posts nothing.

### Computer-use models

Models trained to work from screenshots and places (Claude's computer use tool first) are the ones that act well where
there are no controls. With Drive on:

- `ClaudeChatClient` gains the computer use tool (as AGENTS.md says a Claude feature goes there, with a canned-HTTP test
  in `ClaudeChatClientTests`), with the display size of the look's picture.
- An adapter, `ComputerUseSteps`, turns each of its actions (screenshot, mouse move, clicks, drag, type, key, scroll,
  wait) into the same `ScreenStep`s, so the gate, the highlight, the pause, the password rule and dry run apply
  unchanged. A screenshot action is a `screen_look`.
- Other services keep `screen_act`. Which one is suggested for Screen is decided by the bench (below), not the docs.

## 2. Live

- **A look that keeps up.** While a screen turn runs, `IScreenFeed` gains a feed alongside the still: frames only when
  the screen changed (`FrameDiff`, in the SDK, tested: a 32×18 thumbnail compared to the last one sent), at most 2 a
  second, the same size, filter and hidden apps as a look. The newest goes with each tool result, so the model sees
  what its step did without asking. `NewestScreenOnly` still sends one picture at a time.
- **Planning from the first pause.** With the Assistant's voice, the turn starts at the first pause in speech (the
  listening's partial going still for `AssistantScreenEarlyPause`, 600 ms to start with) with a look taken then. Words
  that come after it are handed to the running turn as a follow-up; a change of course ("no, the other one", "stop")
  cancels the batch not yet run and the model plans again with everything said. Nothing it would do is run before the
  person stops talking, except what only moves (focus, scroll, show, hover, wait).
- **Instant phrases.** "Scroll down", "go back", "next tab", "zoom in", "open Safari", "press command T": matched in the
  person's language (`InstantPhrases`, the chip's `.resx`, tested in all three) against the look's controls and the
  launcher, run through the same gate, shown on the pill and in the conversation as a step, never sent to a model. The
  ones that need keys only with Drive on.
- **Interrupting.** Typing in the conversation, or the Assistant's key pressed while it acts, is a change of course
  too: the batch stops after the step running, and what was said joins the turn.
- **Realtime services** (OpenAI Realtime, Gemini Live) once Microsoft.Extensions.AI's realtime client is settled: the
  same tools, gate and highlight over a spoken session, the feed's frames sent as they come.

## Where each head goes without

To go in AGENTS.md's **Where a head goes without** as each is built:

- **Drive on Linux under Wayland**: Reason. Wayland shows no app the person's own input (`WatchOwnInput`), so a pause
  can't be told from Notcho's own moves, and no app can keep the highlight over the others. Controls stay.
- **Drive on Linux under X11**: Gap, until the Assistant's highlight is there (it's already a Gap). XTest does the rest.
- **Live's feed on Linux**: Gap under X11 (XShm), Reason under Wayland for leaving apps out, as the still is now.

## Names to claim

Search `src/` before each:

- setting `AssistantScreenDrive` (`MachineKey`), `AssistantScreenEarlyPause`;
- `Usage`: `assistant.screen.act` gains `drive` and the new step kinds (counts and kinds only, never a place, a label or
  a key's text); `assistant.screen.instant`;
- DevFlow `assistant-screen-drive` (dry run by default: a batch of clicks and keys against a window of Notcho's own);
- Get started step `assistant.screen-drive` (Setup: Drive on, Accessibility given), new in the release that brings it.

## Phases

1. **Drive through keys and places.** `HeldInput` lifted out of the KVM, the new steps in `ScreenSteps`, `ScreenRisk`
   for places and keys, the password check, the pointer's glide and return, the pause on `WatchOwnInput`, Esc passing
   over Notcho's own keys, the switch and its permission, dry run, on a Mac and Windows. Done when "make the second
   column bold" works in a spreadsheet through a click and `key cmd+b`, with the border up and Esc twice stopping it.
2. **Computer use.** The Claude tool in `ClaudeChatClient` and `ComputerUseSteps`, with a bench (DevFlow, dry run)
   timing batches on each service.
3. **Live.** `FrameDiff` and the feed, frames with tool results, planning from the first pause, changes of course,
   interrupting.
4. **Instant phrases.**
5. **Realtime services**, and an MCP server so coding agents get the same eyes and hands (off until turned on, through
   the same gate and highlight, never for a hidden app).
6. **Linux under X11**, once its highlight is built.

## Open questions

- Whether the pointer should go back where the person left it after every batch, or stay where it acted: back is kinder
  while the person watches, staying is clearer when they're away. Try both.
- Whether Drive should ask the first time in each app ("Let the Assistant use the mouse in Figma?"), kept per app as a
  `MachineKey`.
- How fast the glide can be and still be followed.
