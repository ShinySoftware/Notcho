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

Drive and Claude's computer actions are built (AGENTS.md's **Assistant** section, the Screen bullet): the mouse and
keyboard through `ScreenDrive`, the gate for places and keys, the password rule, the pause on the person's own hands,
dry run, and the `computer_toolset_20260801` toolset as `screen_computer`. What's left is Live.

| It needs | Already there |
|---|---|
| Speech while it's being said | The shared listening's partials (`SpeechHeard`), the Assistant's voice |
| A look, the gate, the pill, Stop | `IScreenFeed`, `ScreenRisk`, `ScreenTask`, `IAgentHighlight`, `ScreenDrive` |

## Live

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

- **Live's feed on Linux**: Gap under X11 (XShm), Reason under Wayland for leaving apps out, as the still is now.

## Names to claim

Search `src/` before each: setting `AssistantScreenEarlyPause`; `Usage` `assistant.screen.instant`.

## Phases

3. **Live.** `FrameDiff` and the feed, frames with tool results, planning from the first pause, changes of course,
   interrupting.
4. **Instant phrases.**
5. **Realtime services**, and an MCP server so coding agents get the same eyes and hands (off until turned on, through
   the same gate and highlight, never for a hidden app).
6. **Linux under X11**, once its highlight is built.

## Decided

- The pointer goes back where the person left it after a `screen_act` batch (unless it ended on a hover), and stays
  where Claude's computer actions put it, as those models keep track of the pointer between actions.
- Drive doesn't ask per app: the switch is per computer, the hidden apps keep an app from it, and the gate waits on
  what's risky wherever it is.
- The glide is `ScreenDrive.GlideMoves` (6 moves over about 150 ms), 2 where motion is reduced.
- Claude's zoom and its mouse down and up are off: zoom answers a picture the look doesn't keep, and a button left down
  between replies is what `HeldInput` is there to prevent. A drag is `left_click_drag`.
- Pruning older screenshots (`NewestScreenOnly`) changes earlier turns, which preserved thinking on the newest Claude
  models checks; watch for dropped thinking blocks on long screen turns.
