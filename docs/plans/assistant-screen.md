# Plan: what's left of the Assistant's screen

The Assistant's **Screen** is built: it looks at the screen, points and marks, and with Allow changes on it acts in
apps through their controls (`screen_act`, `screen_open`), on macOS (Accessibility), Windows (UI Automation) and Linux
(AT-SPI), with the countdown before what matters, Esc twice, the `assistant.stop` key, the pause when the person uses
the computer, dry run, a checker, the colour and the apps kept from it. AGENTS.md's **Assistant** section says how it
works and the rules that keep it so; this is only what isn't done.

**The mouse and keyboard are out, for good.** The Screen never moves the pointer, posts a click or presses a key:
every step is a control's own accessibility action. An app whose controls can't be used that way (a game, a canvas, a
remote desktop) is one the Assistant can guide through, but not act in. Computer-use models (which work by clicking
at places) and Linux's libei are out with them.

## Left to do

- **Instant phrases.** "Scroll down", "open Safari", "go back" done without asking a model: matched in the person's
  language against the look's controls and the launcher, shown on the pill as any step is, and through the same gate.
- **Planning from the first pause in speech.** With the Assistant's voice, start the look and the model's turn at the
  first pause, so the steps are ready as the person finishes; a change of course said meanwhile replaces the batch.
- **Realtime services** (OpenAI Realtime, Gemini Live), once Microsoft.Extensions.AI's realtime client is settled: the
  same tools, gate and highlight over a spoken session.
- **An MCP server**, so coding agents can use the same look and the same steps: off until turned on, through the same
  gate and highlight, and never for an app the person keeps from the Assistant.
- **A stream rather than stills.** Each look is a still; a feed of only the frames that changed (`FrameDiff`) would
  let the highlight follow a window that moves and the checker see the result sooner.
- **Hidden apps left out of the picture on Linux under X11**, where the windows' places are known.
- **Tried by hand on a Mac.** Acting on a Mac has been built and tested, and the same steps tried in the Windows and
  Linux VMs (the calculator's buttons pressed, a field typed into, through UI Automation and AT-SPI), but never against
  real apps on a Mac, which acts on the person's own screen.

## Open questions

- How far UI Automation and AT-SPI reach into Electron and other web-view apps, now that there's no fallback.
- Which services are fast and careful enough to be the suggested ones for acting; a bench (`assistant-screen-act`
  timings over real batches) decides, not the docs.
