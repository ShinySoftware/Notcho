# Plan: the Assistant's Screen, what's left

The Assistant's **Screen** looks, points, marks and acts through controls, drives the mouse and keyboard where the
person allows it (Drive), keeps up with the screen and with the person talking (Live), does short requests at once
(instant phrases) and serves coding agents on the same computer over MCP. Everything that's built is in AGENTS.md's
**Assistant** section; this is what isn't yet, and what was decided on the way.

## What's already there

Drive, Claude's computer actions, Live (the feed, planning from the first pause, changes of course), instant phrases
and the MCP server for coding agents are built (AGENTS.md's **Assistant** section, the Screen bullet). What's left is
realtime services, and Drive on Linux under X11.

## Realtime services

Not built, on purpose for now. Microsoft.Extensions.AI 11.1.0 does have a realtime client (`IRealtimeClient`,
`IRealtimeClientSession`, OpenAI's `OpenAIRealtimeClient`), but:

- it's experimental (`MEAI001`), with only OpenAI's behind it, so its shape may still change under Notcho;
- a realtime session is a conversation of its own, outside Shiny.AiConversation's: nothing of it would be stored,
  searched, compacted or counted in the month's use, and Ask first (an AG-UI activity in the run the AgentView draws)
  has no run to post into;
- its replies are audio, and the heads speak through `ITextToSpeechService`, which takes text: a player for the
  service's PCM would be needed on every head, with the barge-in the voice library already does for text.

Once the client is out of preview and the voice library takes one (a `VoiceConversation` over a realtime session,
keeping the session's messages as it does a turn's), the Screen needs nothing new: the same tools, gate and highlight,
with `ScreenLive`'s frames sent as the session's input when the screen changes.

## Drive on Linux under X11

The highlight is built for X11 (`LinuxAgentHighlight`). Drive also needs the person's own hands told from what Notcho
posts (`IInputCapture.WatchOwnInput`): under X11 that's XInput2's raw events, whose `sourceid` says XTEST for what
`X11Input` posts, in an X11 `IInputCapture` (the KVM's Gap too), and `IScreenElements.CanTellFocus` from AT-SPI's
focused object. Both are one piece of work with the KVM's.

## Where each head goes without

- **Live's feed on Linux**: as the still is: the portal's screenshot can't leave Notcho's windows or the hidden apps
  out (Gap on X11, Reason under Wayland), and the highlight shows in it on X11.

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
- Live's frames go only with Claude's computer actions, where a step has no look of its own to answer with: a
  `screen_act` batch already ends with a look, and other services take no picture in a tool's result.
- The feed runs only while a turn works on the screen, never in the background, and looks every half second (at most
  2 a second); the model isn't sent a frame the thumbnail says is the same.
- Planning from the first pause is the Assistant's voice only, and the phrase is ended by the adapter: the voice
  library has no hook for it. What's said after goes to the batch, which stops before its first step that does more
  than move, so nothing is pressed or typed while the person's still talking.
- Typing in the conversation while it acts isn't a change of course: the AgentView sends a new message only once the
  run has ended, and Stop, Esc twice and push to talk already stop it.
- Instant phrases are typed messages only: the voice library hands every phrase to the model, and its empty final is
  read as nothing said. Their replies are the run's own and never stored, so a conversation reads as the model left it.
- The MCP server is on loopback only, on port 47960, with a token of this computer's (a `LocalSecret`), and refuses any
  request with an `Origin`; it gives the tools as the Assistant is given them, never Claude's computer actions (that
  toolset is declared only by Notcho's Claude client).
