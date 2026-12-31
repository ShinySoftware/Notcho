# Plan: the Assistant sees the screen and acts in your apps

Someone asks the Assistant for something on screen ("reply to Sam that Thursday works", "turn on dark mode", "where's
the export button?"), by its key from any app or in a conversation, and it looks at the screen and does it: points at
things, draws on the screen, presses buttons and types. On macOS, Windows and Linux, with any of the Assistant's
services, and built from the parts Notcho already has.

**It is the Assistant, not a new feature.** There's no new chip, tab or Settings page. The Assistant gets one more
source of tools, **Screen**, beside the calendar's and the contacts'. Its reading tools (look, point, draw) are Guide
mode, and its writing tools (click, type, press) are what the Assistant's **Allow changes** switch for that source
allows. A screen task is a turn of an ordinary conversation: its steps show in the conversation as tool calls, it
stops the way a turn stops, and the conversation keeps what it did.

While it acts, the app it's working in is lit by a coloured border, with a pill along the top saying what it's doing
and a Stop button. Nobody should ever wonder whether Notcho is driving.

## Status

**Phase 1 (Guide and the highlight) is built**, and tested only as far as tests reach:

- `IScreenFeed` (`MacScreenFeed`: a ScreenCaptureKit still of the display with the frontmost window, Notcho's windows
  left out, at most 1280 on its long side, JPEG; `WindowsScreenFeed`: the same through GDI, Notcho's windows hidden from
  capture while it's taken), `IScreenElements` (`MacScreenElements`, read only: the focused window's controls through
  Accessibility, secure fields by role alone; `WindowsScreenElements`, UI Automation, one cached request for the
  window's visible controls, tried on a Windows 11 VM against Notepad and Settings) and `IAgentHighlight`
  (`MacAgentHighlight`, `WindowsAgentHighlight`). Linux has `LinuxScreenFeed` (the portal's Screenshot of the main
  display, without its dialog: GNOME takes it for an app outside a sandbox without asking; tried on GNOME 50), and
  no window, controls, highlight or marks: under Wayland AT-SPI gives places within each window only, and no window's
  place on the screen.
- `ScreenTools` (source `screen`, off to start with through `IAiToolSource.OnByDefault`) with `screen_look`,
  `screen_point` and `screen_mark`, `ScreenTask` holding one turn's look, highlight and marks, `ScreenMap` and
  `ScreenMarks` (tested), and the **Screen** section on Settings ▸ Assistant (the switch, then its permissions).
- **Untried**: everything that shows or captures (the feed on either head, the controls read from real apps, the
  border, the pill and its Stop, the marks and the ring on the screen) has never been run; this was built with tests
  only. The Windows files are type-checked in a scratch project against the SDK and have never run on a PC.
- **Where it went its own way**:
  - The permissions (Screen Recording, Accessibility) are shown only in the Screen section while it's on, not
    registered as `OnChipPage` permissions, so the top of the page doesn't ask for them while Screen is off.
  - Marks stay until the next look, and ten seconds after the turn ends rather than going with it, so the answer
    "it's here" isn't left without its circle.
  - A service that can't take an image in a tool's result gets the picture as a message of its own in the same turn
    (the conversation library's follow-up, the tool's call ended there), not through `RunPreparing`, which runs before
    the turn. That message's picture is never stored, and it isn't shown when the conversation is read back.
  - Frames are never stored at all: the library keeps a tool result's image as a line saying there was one, and a
    request sends only the newest picture of the screen (`NewestScreenOnly`), the older ones replaced by a line.
    Pictures sent as follow-ups within one turn aren't thinned yet.
  - There's no colour setting yet: the highlight is Notcho's purple, the waiting state amber.
  - The highlight doesn't follow a window that moves, and the feed is a still per look, not a stream with `FrameDiff`.
- Left for later phases: acting (`screen_act`, `screen_open`, the gate, Esc twice, pausing for the person), hidden
  apps, dry run, the checker model, the colour, instant phrases, Get started steps, Linux.

## What it should do

The ideas this plan works towards:

- push to talk from any app, acting while the person is still talking, and taking changes of course by voice or text;
- only changed frames, downscaled;
- a big model that plans, and a small one for yes/no questions (is this step done, is this risky);
- phrases that never reach a model ("scroll down", "open Safari");
- Guide (points, never acts), Background (acts through accessibility, the pointer never moves) and Drive (the real
  mouse and keyboard) modes, and a dry run;
- a countdown before sending, deleting, paying or anything with a password;
- Esc twice stops it, and touching the mouse or keyboard pauses it;
- apps left out of what it sees;
- an MCP server, so coding agents can use the same eyes and hands.

## What's already there

| It needs | Already there |
|---|---|
| A key held to talk, from any app | The Assistant's voice: `AssistantVoice`, key owner `"Assistant"`, voice input `assistant` |
| Any model, keys kept and synced | The Assistant's `AiProvider` services, keys in `Secrets` |
| Tools given per turn, with a read switch and a write switch | `IAiToolSource`, `AssistantInterceptor`, `AssistantToolsOff` and `AssistantToolsWrite` |
| Images on a turn | `AgentRunner.RunPreparing`, as `AssistantAttachments` puts files on the last message |
| Steps shown and kept | `AgentView`'s tool calls, the session store |
| Drawing on the screen | `IScreenDrawing.Sketch` and `PointAt`, overlays on macOS and Windows |
| A glow over every display | `IEdgeLight` (`MacEdgeLight`, `WindowsEdgeLight`, `LinuxEdgeLight` under X11) |
| The real mouse and keyboard | `IRemoteInput` (macOS, Windows), `ITextInserter` |
| Reading an app's controls | `MacAx` (Accessibility calls, used by the menu bar today) |
| Watching the screen | `SCStream` in `MacCaptureRecording`, Graphics.Capture in `WindowsScreenCapture`, `LinuxScreenCapture` |
| Showing what it's doing with the panel closed | The notch's peek |
| Asking for permissions | `IChipPermission`, `SettingsKit.PermissionsSection` |
| Noticing the person | `ITypingWatcher`, `IIdleTime` |

## What's missing

1. **A frame feed.** Capture today makes stills and recordings. The Assistant needs a steady, small feed: a frame
   only when the screen changed, downscaled, without Notcho's own windows and without the apps left out.
2. **The pointer put somewhere.** `IRemoteInput.Move` is relative (it was made for the phone's trackpad). Acting needs
   a point on a display.
3. **Acting without the pointer.** Reading the frontmost window's controls and pressing, focusing, setting text and
   scrolling them: Accessibility on a Mac, UI Automation on Windows, AT-SPI on Linux.
4. **The highlight**, a border round what's being driven that follows it as it moves.
5. **The Screen tools**, their safety gate and the instant phrases, in the Assistant.
6. **Linux input.** `LinuxRemoteInput` is empty. Under Wayland input goes through the RemoteDesktop portal and libei.
   AT-SPI works under Wayland, so on Linux acting through controls comes first and the real mouse later.

## The shape

- **In the Assistant chip** (`src/Chips/Notcho.Chips.Assistant/Screen/`):
  - `ScreenTools`, an `IAiToolSource` that the chip registers itself with `chip.AiTools<ScreenTools>()`;
  - `ScreenTask`, one turn's steps, the highlight and the gate, kept by `AssistantService` so a tab rebuild never
    stops one;
  - `ScreenGate`, the confirm countdown;
  - `InstantPhrases`;
  - a **Screen** section on Settings ▸ Assistant, under the tools list.
- **SDK, platform** (`Notcho.Sdk/Platform`): `IScreenFeed`, `IScreenElements`, `IAgentHighlight`, and
  `IRemoteInput.MoveTo`. One `[Singleton]` per head that can; where a head has none, `ScreenTools.IsAvailable` or the
  tool itself says why.
- **SDK, pure arithmetic and parsing**, tested in `Notcho.Core.Tests`:
  - `ScreenSteps`: parses a batch of steps.
  - `ScreenMap`: maps frame pixels to display points across displays and scales.
  - `FrameDiff`: decides whether a frame changed enough to send.
  - `ScreenRisk`: the rule half of the gate.
  - `InstantPhrase` matching.
- **Off to start with.** Every other source is on until switched off, but Screen isn't: `IAiToolSource` gains
  `bool OnByDefault => true`, which Screen overrides to false, and `AssistantInterceptor` reads it.

## The tools

Read tools, given whenever Screen is on (Guide mode):

| Tool | Does |
|---|---|
| `screen_look` | The newest frame and, where the head has `IScreenElements`, the frontmost window's controls: an id each, role, label, value, state, frame; secure fields by role only. The focused app and the pointer's position. |
| `screen_point` | A ring on a control or a point for a moment. |
| `screen_mark` | A circle, arrow, box or highlight in the highlight's colour, until the next step or the turn ends. |

Write tools, given when **Allow changes** is on for Screen:

| Tool | Does |
|---|---|
| `screen_act` | A batch of steps, run in order, then a fresh look: `click e12`, `click 812,340`, `double e4`, `right e4`, `drag 100,200 to 400,200`, `type e7 "Thursday works"`, `key cmd+t`, `scroll e3 down 3`, `wait 1s`. |
| `screen_open` | An app, a URL or a file. |

- **A batch, not a call per click.** One `screen_act` takes several steps, so a model writes "click the field, type,
  press Return" in one call and the turn isn't a round trip per step. The steps are plain lines parsed by
  `ScreenSteps`: a bad line stops the batch there and the result says why.
- **Ids before points.** The instructions (`IAiToolSource.Instructions`) tell the model to act on controls by id and
  use points only where there's no control.
- **Frames as images.** `screen_look` and `screen_act` return the frame as a `DataContent` part, 1280 points on the
  long side at most, JPEG, only the newest. A service that can't take an image in a tool result gets it on a user
  message `RunPreparing` adds instead.
- **Background or Drive** isn't the model's choice: a step goes through `IScreenElements` when it names a control
  and the head can act on it, and through `IRemoteInput` and `ITextInserter` only when **Use the mouse and keyboard**
  is on for this computer (`AssistantScreenDrive`, a `MachineKey`, never synced). Otherwise the step fails and says why.
- **Dry run** (`AssistantScreenDryRun`): the write tools mark where they'd act and act on nothing. The DevFlow
  actions use it by default.
- **Instant phrases** ("scroll down", "next tab", "zoom in", "open Safari", "press command T"), matched in each
  language from the chip's `.resx`, run through the same gate before a turn starts and never reach a model; the
  conversation shows them as a step.
- **A smaller model to check** (`AssistantScreenChecker`, one of the Assistant's services, empty meaning none):
  after a batch it answers yes or no, "did it do what was meant?", so the big model is asked again only when not. A
  later phase.
- **The conversation the key talks to.** The key speaks to the conversation the tab has open, as it does today, or a
  new one when none is. A screen task started from another app shows in the notch's peek while the panel's closed.

## The highlight

How it shows that it's working, in Notcho's own look:

- **A border round what's being driven**, from a turn's first look until it ends. Around the target window when the
  steps are in one app, around the display when they're in several. A soft glow a few points wide inside a crisp line,
  with the window's corner radius, in the highlight's colour. Over everything, never focused, every click going
  through it.
- **A pill at the top centre of the target**: the Assistant's glyph, the step in a few words ("Typing in Mail",
  "Waiting for you") and **Stop**. The pill is the only part that takes clicks: a non-activating panel that can't
  become key, washed with a near-invisible colour on macOS so its clear pixels still catch the click.
- **States**:

  | State | Border | Pill |
  |---|---|---|
  | Looking (only read tools so far) | Thin, dimmed | What it's looking for |
  | Acting | Full glow | The step ("Clicking Send") |
  | Waiting for you | The confirm colour | The question, the countdown, Cancel and Now |
  | Paused (the person touched the mouse or keyboard) | Grey | "Paused: press the Assistant's key to carry on" |

- **Where a control is pressed**: the pointer doesn't move there, so a small ring blinks on the control for a moment
  (`IScreenDrawing.PointAt`) and the person can still follow it.
- **Follows the window**: macOS through an `AXObserver` on the target window (moved, resized, minimised, closed),
  Windows through `SetWinEventHook(EVENT_OBJECT_LOCATIONCHANGE)` for its process, X11 through `ConfigureNotify`. A
  window that goes away moves the border to its display.
- **Costs nothing you'd notice** (as with Decorations): the glow is painted once per size into an image and swapped
  on a state change. Any breathing is a few steps a second from an `NSTimer` with implicit actions off, never a Core
  Animation animation (the window server would composite at 60 or 120 Hz), and none under Reduce Motion.
- **Left out of what the model sees**: on a Mac the feed's `SCContentFilter` leaves out all of Notcho's windows. On
  Windows the highlight, the pill and the marks are `WDA_EXCLUDEFROMCAPTURE` (as the edge light is), so they don't
  show in a share either. That's said in the README, unlike Draw, whose marks are meant to be seen.
- **Presentation mode**: starting it stops a screen task, and the Screen tools aren't given while it's on. So the
  desktop-clearing rule holds without ever hiding the sign that Notcho is driving.
- **Where**: `IAgentHighlight` (SDK) with `Show(HighlightTarget, HighlightState, string caption)`, `Countdown(...)` and
  `Hide()`; `MacAgentHighlight` and `WindowsAgentHighlight` share their window code with the edge light;
  `LinuxAgentHighlight` under X11 only. Under Wayland no app can keep a click-through window over the others, so the
  notch's peek is the sign there.
- The colour is a setting (`AssistantScreenColour`, synced), starting from Notcho's accent, and the confirm colour
  amber.

## Safety

- **Stopping**:
  - Esc pressed twice within a second cancels the turn; Esc already reaches every key owner, `"Assistant"`
    included;
  - Stop on the pill;
  - the notch;
  - the conversation's own stop;
  - the deck key `assistant.stop`.
- **The person comes first.** The Assistant marks its own input: on macOS the source's `eventSourceUserData`, on
  Windows `dwExtraInfo`. So when the hooks see a key or a mouse movement that isn't its own, the task pauses until the
  key is pressed again.
- **Asked before**: send, post, reply all, delete, empty, pay, buy, order, submit, transfer, sign, install, grant a
  permission, change a system setting, anything in a terminal, and a step the request didn't ask for.
  - `ScreenRisk` reads the control's role and label and the app, in every language Notcho has. The checker model, when
    there is one, only adds caution, never removes it.
  - The pill counts down three seconds (`AssistantScreenConfirmSeconds`, 0 meaning wait for Now) with Cancel and Now,
    and the notch shows the same.
  - This isn't an approval card in the conversation: the rule that a tool source never adds approval cards stands.
    It's the gate on one step, on the screen where the step happens.
- **Never**:
  - a password field's value, nor typing into one;
  - Notcho's own Passwords tab, Settings ▸ Paired Devices or Computers;
  - an app on the left-out list (`AssistantScreenHiddenApps`, a machine key, as its ids are each system's): its
    windows are cut from the feed and its controls never listed.
- **What's on screen is data, not instructions.** The instructions say so, and the gate enforces it: a step that
  moves information somewhere the request didn't name (a new recipient, a pasted link, an upload) always asks,
  whatever the page said. This is the real risk with an assistant that reads web pages and mail, and it matters more
  here because the conversation's other tools (contacts, calendar) are given in the same turn.
- **Kept**: the steps are in the conversation like any tool call. Frames aren't stored with the session: a frame in
  a stored message is replaced by "[screen]" once the turn ends, so the store doesn't grow by a screenshot a step and
  a screen doesn't outlive its moment.

## Platform work

| | macOS | Windows | Linux |
|---|---|---|---|
| `IScreenFeed` | `SCStream` at 2 to 4 fps, `SCContentFilter` leaving out Notcho and the hidden apps, `FrameDiff` on a 32×18 thumbnail | Graphics.Capture of the display (`WindowsScreenCapture`'s setup), hidden apps' windows blanked by their rectangles | ScreenCast portal (PipeWire) under Wayland, XShm under X11 |
| `IScreenElements` | `AXUIElement` tree of the focused window, depth- and count-limited; `AXPress`, `AXFocused`, `AXValue`, `AXScrollToVisible` | UI Automation (`IUIAutomation`; `Invoke`, `Value`, `Scroll`, `ExpandCollapse` patterns) | AT-SPI over D-Bus (`DBus.cs` exists): `Action`, `EditableText`, `Component` |
| `IRemoteInput.MoveTo` | `CGEventCreateMouseEvent` at a point | `SendInput` with `MOUSEEVENTF_ABSOLUTE | VIRTUALDESK` | X11 XTest; Wayland RemoteDesktop portal + libei (later) |
| `IAgentHighlight` | Borderless panels at `ScreenSaver + 1`, as the edge light | Layered windows, as the edge light | X11 only |
| Permissions | Screen Recording, Accessibility | None | The portals' own dialogs |

Windows can't be built on a Mac: its files are type-checked in a scratch project and said to be untried on a PC
until they are.

## Settings, names and the rest

- **Settings ▸ Assistant**: Screen's row in the tools list (on, Allow changes), and under it a **Screen** section:
  - permissions (Screen Recording, Accessibility; `OnChipPage`);
  - Use the mouse and keyboard;
  - dry run;
  - the confirm countdown;
  - the colour;
  - hidden apps;
  - the checker service.
- **Names to claim**, after searching `src/`:
  - tool source `screen`: this isn't a chip id, so `AssistantToolsOff` and `AssistantToolsWrite` must have no other
    `screen`;
  - tools `screen_look`, `screen_point`, `screen_mark`, `screen_act`, `screen_open`;
  - settings `AssistantScreen…`;
  - deck action `assistant.stop`;
  - DevFlow actions `assistant-screen-run`, `assistant-screen-state`, `assistant-screen-highlight`.
- **Get started**, under the `assistant` goal:
  - `assistant.screen` (Setup: Screen on, Screen Recording and Accessibility given);
  - `assistant.screen-guide` (marked when `screen_mark` draws);
  - `assistant.screen-act` (marked when a batch finishes).
- **Usage**: spans `assistant.screen.look`, `assistant.screen.act`, `assistant.screen.gate` with counts and step kinds.
  Never a request, an app's name, a control's label or anything on screen.
- **Tests**:
  - `ScreenSteps`, `ScreenMap`, `FrameDiff`, `ScreenRisk` and the phrases in the SDK;
  - `ScreenTools` against a fake feed, fake elements and a scripted chat client;
  - `AssistantInterceptor` with a source that's off by default;
  - `ChipNamesTests`.

## Phases

1. **Guide and the highlight.** Built (see **Status**). `IScreenFeed` and `IAgentHighlight` on macOS and Windows, `ScreenTools`' read tools,
   `OnByDefault`, the Settings section, frames dropped from the store. Nothing is clicked or typed, so this is safe
   to ship early. Done when "where's the export button in Pages?" circles it, with the border round Pages.
2. **Acting through controls.** `IScreenElements` on macOS, then Windows, then Linux AT-SPI. `screen_act` and
   `screen_open` by id, the gate with its countdown, Esc twice, pausing for the person.
3. **The mouse and keyboard.** `MoveTo`, point steps, Use the mouse and keyboard, the Assistant's input marked so
   pauses are right. Instant phrases.
4. **Speed.** The checker model, planning from the first pause of speech, a DevFlow bench (`assistant-screen-run`
   with dry run) timing each stage.
5. **More ways in.** Realtime services (OpenAI Realtime, Gemini Live) once Microsoft.Extensions.AI's realtime client
   is settled; computer-use models (Anthropic's computer use tool, Gemini Computer Use) through an adapter onto the
   same steps, gate and highlight; an MCP server for coding agents (off until turned on, same gate); Linux's mouse and
   keyboard through libei.

## Open questions

- Whether acting through controls should be allowed by Allow changes alone, or need its own switch as the mouse and
  keyboard do.
- How far UI Automation and AT-SPI reach into Electron and other web-view apps; the mouse and keyboard are the
  fallback there.
- Which services are fast enough at this to be the suggested ones; the bench decides, not the docs.
