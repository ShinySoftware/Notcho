# Plan: Pilot, an assistant that sees the screen and acts in your apps

Someone holds a key and says what they want ("reply to Sam that Thursday works", "turn on dark mode", "where's the
export button?"), and Notcho watches the screen and does it: points at things, draws on the screen, presses buttons
and types. The way OpenAI's Skydive does in the ChatGPT Mac app (December 2026) and the open source Freefall does,
but on macOS, Windows and Linux, with any of the services the Assistant already knows, and built from the parts
Notcho already has.

While it works, the app it's working in is lit by a coloured border, with a pill along the top saying what it's doing
and a Stop button, the way Claude marks a browser or a desktop it's controlling. Nobody should ever wonder whether
Notcho is driving.

"Pilot" is a working name (chip `pilot`, tab **Pilot**). Search `src/` before it's settled: see AGENTS.md's
**Names that share one space**.

## What the others do

- **Skydive** (OpenAI, ChatGPT for Mac, Pro and Business plans): streams the screen and the microphone to the model
  continuously rather than a screenshot a turn, acts while you're still talking, takes interruptions and changes of
  course by voice or text, and draws marks where it means. Screen Recording to see, Accessibility to act. Mac only,
  OpenAI only.
- **Freefall** (MIT, Python with a Swift Mac app; Windows and Linux in preview): the same idea, with these parts
  we want:
  - push to talk (⌃Space) from any app;
  - only changed frames, downscaled;
  - a big model that plans, writing one command a line, each run as soon as its line is complete;
  - a small model for yes/no questions (is this step done, is this risky, is the plan stale);
  - phrases that never reach a model ("scroll down", "open Safari");
  - four modes: Dry run, Guide (points, never acts), Background (acts through accessibility, the pointer never
    moves) and Drive (the real mouse and keyboard);
  - a countdown before sending, deleting, paying or anything with a password;
  - Esc twice stops it, and touching the mouse or keyboard pauses it;
  - apps left out of what it sees;
  - an MCP server, so coding agents can use the same eyes and hands.

  Nothing is taken from Freefall but the ideas; it's written in other languages anyway.

## What Notcho already has

| Pilot needs | Already there |
|---|---|
| A key held to talk, from any app | `IGlobalKey` (owner `"Pilot"`), `IVoiceInput` and `VoiceInputs.TakeAsync`, `SpeechToText` in `Notcho.Speech` |
| Any model, keys kept and synced | The Assistant's `AiProvider` services through Microsoft.Extensions.AI, keys in `Secrets` |
| Drawing on the screen (Guide mode) | `IScreenDrawing.Sketch` and `PointAt`, overlays on macOS and Windows |
| A glow over every display | `IEdgeLight` (`MacEdgeLight`, `WindowsEdgeLight`, `LinuxEdgeLight` under X11) |
| The real mouse and keyboard (Drive mode) | `IRemoteInput` (macOS, Windows), `ITextInserter` |
| Reading an app's controls | `MacAx` (Accessibility calls, used by the menu bar today) |
| Watching the screen | `SCStream` in `MacCaptureRecording`, Graphics.Capture in `WindowsScreenCapture`, `LinuxScreenCapture` |
| Showing what it's doing | The notch: its peek and the tab |
| Asking for permissions | `IChipPermission`, `SettingsKit.PermissionsSection` |
| Noticing the person | `ITypingWatcher`, `IIdleTime` |
| Doing things without clicking | `IAiToolSource` tools from other chips (calendar, contacts) |
| Being used from a phone or a coding agent | NotchoDeck pages, Shiny.Net.HttpServer's MCP support |

## What's missing

1. **A frame feed.** Capture today makes stills and recordings. Pilot needs a steady, small feed: a frame only when
   the screen changed, downscaled, without Notcho's own windows and without the apps left out.
2. **The pointer put somewhere.** `IRemoteInput.Move` is relative (it was made for the phone's trackpad). Pilot
   needs to go to a point on a display.
3. **Acting without the pointer.** Reading the frontmost window's controls and pressing, focusing, setting text and
   scrolling them: Accessibility on a Mac, UI Automation on Windows, AT-SPI on Linux.
4. **The highlight**, a border round what's being driven that follows it as it moves.
5. **The agent**: the loop, the command language, the safety gate, the phrases, the small model's questions.
6. **Linux input.** `LinuxRemoteInput` is empty. Under Wayland input goes through the RemoteDesktop portal and libei.
   AT-SPI works under Wayland, so on Linux Background mode comes first and Drive later.

## The shape

- **`src/Chips/Notcho.Chips.Pilot`**: `PilotChip`, `PilotService` (the loop, kept by a singleton so a tab rebuild never
  stops a task), `PilotSettings`, the tab, the Settings page, deck actions, strings in English, French and Spanish.
- **SDK, platform** (`Notcho.Sdk/Platform`): `IScreenFeed`, `IScreenElements`, `IAgentHighlight`, and
  `IRemoteInput.MoveTo`. One `[Singleton]` per head that can; a head without one hides the mode that needs it.
- **SDK, pure arithmetic and parsing**, tested in `Notcho.Core.Tests`:
  - `PilotCommands`: parses the planner's lines.
  - `ScreenMap`: maps frame pixels to display points across displays and scales.
  - `FrameDiff`: decides whether a frame changed enough to send.
  - `PilotRisk`: the rule half of the safety gate.
  - `InstantPhrases`: matches phrases that never reach a model.
- **No reference to the Assistant.** Pilot gets its models through the SDK (see **Models**). The Assistant can later
  offer a `do_on_screen` tool through `IAiToolSource` that hands a task to Pilot through an SDK interface, never a
  reference.

## Modes

| Mode | Sees | Acts | Pointer | Needs |
|---|---|---|---|---|
| **Guide** | Yes | Never: points, draws, explains | Untouched | Screen Recording (Mac) |
| **Background** | Yes | Through the app's controls | Untouched | Accessibility (Mac); nothing on Windows; AT-SPI on Linux |
| **Drive** | Yes | The real mouse and keyboard | Moves | Accessibility (Mac); **Allow Drive** in Settings, per computer |

- Background is the default once Accessibility is given, Guide before that. Background falls back to Drive for a
  step only when Drive is allowed, and asks first.
- Dry run is a switch in Settings (and the default for the DevFlow actions): it plans and draws where it would act,
  and acts on nothing.
- `PilotAllowDrive` is a `MachineKey`: consent is given on each computer, never synced.

## The loop

1. **Hear.** Push to talk on the `"Pilot"` key (`VoiceInputs.TakeAsync` first), or typed in the tab or the notch.
   What's heard streams in; planning starts at the first pause, not the release, and a later correction replans.
2. **Look.** The newest frame from `IScreenFeed` and, when the head has `IScreenElements`, a compact list of the
   frontmost window's controls: a short id each, with role, label, value, state and frame. Secure fields are listed
   by role only, never their value. Also the focused app and the pointer's position.
3. **Plan.** The planner model gets the request, the frame, the list and the steps so far, and writes commands one
   a line. Each line runs as soon as it's complete (`PilotCommands.Parse`); a line that doesn't parse ends the plan
   and asks again with the error.
4. **Gate.** `PilotRisk` and, when unsure, the small model decide whether a step needs confirming (see **Safety**).
5. **Act**, through `IScreenElements` (Background), `IRemoteInput` and `ITextInserter` (Drive), or `IScreenDrawing`
   (Guide and every `mark`).
6. **Check.** After an action, the small model compares a new frame with the expected result: carry on, retry once,
   or replan. Stop at `done`, at a step limit (`PilotMaxSteps`, 40), or when asked.

**Commands** are plain lines, short enough to stream and parse without JSON:

```
click e12                 # a control from the list, by id (preferred)
click 812,340             # a point in the frame, only when there's no control to name
double e4 · right e4 · drag 100,200 to 400,200
type e7 "Thursday works"  # into a control; without an id, where the focus is
key cmd+t · key enter
scroll e3 down 3
open app "Safari" · open url "https://…" · open file "~/Downloads/report.pdf"
mark circle 812,340 · mark arrow 600,300 to 812,340 · mark box e12
say "The export button is under File."
ask "Which Sam, Sam Lee or Sam Ortiz?"
wait 1s · done
```

`mark` draws in the highlight's colour and lasts until the next step. `say` goes to the notch, and is spoken when
**Spoken replies** is on.

**Instant phrases** ("scroll down", "next tab", "zoom in", "open Safari", "press command T") match in each language
from the chip's `.resx`, run through the same gate, and never reach a model.

## The highlight

What Claude does when it drives a browser or a desktop, in Notcho's own look:

- **A border round what's being driven**: the target window when Pilot works in one app, the display when it works
  across several. A soft glow a few points wide inside a crisp line, the window's corner radius, in Pilot's colour.
  Over everything, never focused, every click going through it.
- **A pill at the top centre of the target**: Pilot's glyph, what it's doing in a few words ("Typing in Mail",
  "Waiting for you"), and **Stop**. The pill is the only part that takes clicks: a non-activating panel that can't
  become key, washed with a near-invisible colour on macOS so its clear pixels still catch the click.
- **States**:

  | State | Border | Pill |
  |---|---|---|
  | Watching (Guide, or between steps) | Thin, dimmed | What it's looking for |
  | Acting | Full glow | The step ("Clicking Send") |
  | Waiting for you | The confirm colour | The question, the countdown, Cancel and Now |
  | Paused (the person touched the mouse or keyboard) | Grey | "Paused: press the Pilot key to carry on" |

- **Where Background mode acts**: the pointer doesn't move there, so a small ring blinks on the control for a
  moment (`IScreenDrawing.PointAt`), so the person can still follow it.
- **Follows the window**: macOS through an `AXObserver` on the target window (moved, resized, minimised, closed),
  Windows through `SetWinEventHook(EVENT_OBJECT_LOCATIONCHANGE)` for its process, X11 through `ConfigureNotify`. A
  window that goes away moves the border to its display.
- **Costs nothing you'd notice** (as with Decorations): the glow is painted once per size into an image and swapped
  on a state change. Any breathing is a few steps a second from an `NSTimer` with implicit actions off, never a Core
  Animation animation (the window server would composite at 60 or 120 Hz), and none under Reduce Motion.
- **Left out of what Pilot sees**: on a Mac the feed's `SCContentFilter` leaves out all of Notcho's windows. On
  Windows the highlight, the pill and Pilot's marks are `WDA_EXCLUDEFROMCAPTURE` (as the edge light is), so they
  don't show in a share either. That's stated in the README, unlike Draw, whose marks are meant to be seen.
- **Presentation mode**: starting it stops a running task, and Pilot won't start while it's on. So the
  desktop-clearing rule holds without ever hiding the sign that Notcho is driving.
- **Where**: `IAgentHighlight` (SDK) with `Show(HighlightTarget, HighlightState, string caption)`, `Countdown(...)` and
  `Hide()`; `MacAgentHighlight` and `WindowsAgentHighlight` share their window code with the edge light;
  `LinuxAgentHighlight` under X11 only. Under Wayland no app can keep a click-through window over the others, so the
  notch's peek is the sign there, with a status notification while a task runs.
- The colour is a setting (`PilotColour`, synced), starting from Notcho's accent, and the confirm colour amber.

## Safety

- **Esc twice** (within a second) stops everything, through the `"Pilot"` key owner, as is Esc's rule. So do Stop on
  the pill, the notch and the deck key `pilot.stop`.
- **The person comes first.** Pilot marks its own input: on macOS the source's `eventSourceUserData`, on Windows
  `dwExtraInfo`. So when the hooks see a key or a mouse movement that isn't Pilot's, the task pauses until the key is
  pressed again.
- **Asked before**: send, post, reply all, delete, empty, pay, buy, order, submit, transfer, sign, install, grant a
  permission, change a system setting, anything in a terminal, and a step the person didn't ask for. `PilotRisk` reads
  the control's role and label and the app (in every language Notcho has), and the small model only adds caution,
  never removes it. The pill counts down three seconds (`PilotConfirmSeconds`, 0 means wait for Now) with Cancel and
  Now, and the notch shows the same.
- **Never**:
  - a password field's value, nor typing into one;
  - Notcho's own Passwords tab, nor Settings ▸ Paired Devices or Computers;
  - an app on the left-out list (`PilotHiddenApps`, a machine key, per system): its windows are cut from the feed and
    its controls never listed.
- **What's on screen is data, not instructions.** The prompt says so, and the gate enforces it: a step that moves
  information somewhere the request didn't name (a new recipient, a pasted link, an upload) always asks, whatever the
  page said. This is the real risk with an agent that reads web pages and mail.
- **The log**: each task's steps (command, target, result, timings) are kept in `LocalApplicationData/Notcho/Pilot`
  for a week, shown on the tab, and never synced. Frames are never kept.

## Models

- Pilot uses the services Settings ▸ Assistant already has, so keys stay where they are and sync as they do.
  `IAiChat` grows `Services` and `GetChatClientAsync(string serviceId, …)`, so Pilot can pick a fast vision model to
  plan (`PilotPlanner`) and a cheap one to check (`PilotChecker`, empty meaning the planner itself), both synced.
- Frames go as images on the user message (Microsoft.Extensions.AI `DataContent`), 1280 points on the long side at
  most, JPEG, and only the newest. The controls list goes as text, which is cheap and far more precise than pixels:
  the planner is told to prefer ids to points.
- **Computer-use models** (Anthropic's computer use tool, Gemini Computer Use) are a later option: an adapter turns
  their actions into Pilot's commands, so the gate and the highlight stay the same.
- **Realtime** (OpenAI Realtime, Gemini Live), one model hearing and watching while it acts, is phase 5, when
  Microsoft.Extensions.AI's realtime client is settled.
- Without a ready service the tab says so and opens Settings ▸ Assistant; instant phrases still work.

## Platform work

| | macOS | Windows | Linux |
|---|---|---|---|
| `IScreenFeed` | `SCStream` at 2 to 4 fps, `SCContentFilter` leaving out Notcho and the hidden apps, `FrameDiff` on a 32×18 thumbnail | Graphics.Capture of the display (`WindowsScreenCapture`'s setup), hidden apps' windows blanked by their rectangles | ScreenCast portal (PipeWire) under Wayland, XShm under X11 |
| `IScreenElements` | `AXUIElement` tree of the focused window, depth- and count-limited; `AXPress`, `AXFocused`, `AXValue`, `AXScrollToVisible` | UI Automation (`IUIAutomation`, `Invoke`, `Value`, `Scroll`, `ExpandCollapse` patterns) | AT-SPI over D-Bus (`DBus.cs` exists): `Action`, `EditableText`, `Component` |
| `IRemoteInput.MoveTo` | `CGEventCreateMouseEvent` at a point | `SendInput` with `MOUSEEVENTF_ABSOLUTE | VIRTUALDESK` | X11 XTest; Wayland RemoteDesktop portal + libei (later) |
| `IAgentHighlight` | Borderless panels at `ScreenSaver + 1`, as the edge light | Layered windows, as the edge light | X11 only |
| Permissions | Screen Recording, Accessibility | None | The portals' own dialogs |

Windows can't be built on a Mac: its files are type-checked in a scratch project and said to be untried on a PC
until they are.

## Settings, names and the rest

- **Settings ▸ Pilot** (group as the Assistant's): permissions at the top (`OnChipPage`), mode, Allow Drive, Dry run,
  the key, planner and checker, spoken replies, confirm countdown, colour, hidden apps, max steps.
- **Names to claim**, after searching `src/`:
  - chip `pilot`; tab `Pilot` (and its French and Spanish names);
  - key owner `"Pilot"`; voice input `pilot`;
  - deck actions `pilot.talk`, `pilot.stop`;
  - DevFlow actions `pilot-run`, `pilot-state`, `pilot-highlight`;
  - settings prefixed `Pilot`;
  - later, web grant `pilot` and phone page `pilot`.
- **Get started**: under the `assistant` goal, `pilot.permissions` (Setup: Screen Recording and Accessibility),
  `pilot.first-task` (marked when a task finishes) and `pilot.guide` (marked when Guide mode draws).
- **Usage**: `tab/Pilot`, `key/Pilot`, spans `pilot.turn`, `pilot.act`, `pilot.check` with counts and the
  command's kind. Never a request, an app's name, a control's label or anything on screen.
- **Tests**: `PilotCommands`, `ScreenMap`, `FrameDiff`, `PilotRisk` and `InstantPhrases` in the SDK; the loop
  against a fake feed, fake elements and a scripted chat client; `ChipNamesTests` and `ChipTabIdsTests`.

## Phases

1. **Guide mode and the highlight.** `IScreenFeed` and `IAgentHighlight` on macOS and Windows, the chip, push to talk,
   the planner with `mark`, `say`, `ask` and `done`, the log. Nothing is clicked or typed, so this is safe to ship
   early. Done when "where's the export button in Pages?" circles it, with the border round Pages.
2. **Background mode.** `IScreenElements` on macOS, then Windows, then Linux AT-SPI. Acting by id, the gate with its
   countdown, Esc twice, pausing for the person, the checker model.
3. **Drive mode.** `MoveTo`, pointer commands, Allow Drive, Pilot's input marked so pauses are right. Instant phrases.
4. **Speed.** Planning from the first pause, steps run as their lines arrive, timings in the log and a DevFlow bench
   (`pilot-run` with dry run) to measure each change.
5. **More ways in.** Realtime services, computer-use model adapters, an MCP server (`pilot` tools over Shiny.Net.HttpServer,
   off until turned on, with the same gate), a Deck page to talk to Pilot from the phone (grant `pilot`), the
   Assistant's `do_on_screen` tool, and Linux Drive through libei.

## Open questions

- The name. "Pilot" sits close to GitHub Copilot, which is already in the Assistant's list of services.
- Whether Background mode should be the default before anyone has tried Guide.
- How far UI Automation and AT-SPI reach into Electron and other web-view apps; Drive is the fallback there.
- Which models are fast enough at the planner's job to be the suggested ones; the bench decides, not the docs.
