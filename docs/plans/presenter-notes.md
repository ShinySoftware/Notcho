# Plan: Presenter Notes

Notcho presents a .pptx itself. Open a deck (drop it on the notch, or from the Presentation tab), and Notcho shows it
full screen on the projector through Shiny Controls' slide viewer, with a presenter window on the laptop: current,
previous and next slides, the notes, a timer and the controls. The Deck's phone app and its keys drive that show
directly (no keystrokes, no AppleScript, no COM, no permissions), and the phone gets the presenter's view: slide x of
y, the notes large and scrollable, the previous, current and next slides, and the timer, as the **Slides** mode of the
phone's **Prompter** page.

macOS first, then Windows. The order this lands in, with the Deck pages and the teleprompter, is in
[the Deck roadmap](deck-roadmap.md). Out of scope: Keynote files (.key: export to .pptx), Google Slides (download as
.pptx), editing a deck, Linux, recording or rehearsing timings, ink and the laser pointer, reading back a show running
in PowerPoint or Keynote (dropped; see Fallback).

## What we know today

- **Slide control is blind keystrokes.** `slides.next`, `.previous`, `.start`, `.black`, `.end` (`DeckCatalog.LaterActions`,
  around line 281) press →, ←, ⌘⇧↩ or F5, B, Esc in the front app through `IRemoteInput`, behind Accessibility on a
  Mac. Nothing knows which slide is showing.
- **Shiny.Maui.Controls.Office 3.1.3** (with `Shiny.Controls.Office.Shared` and `.Skia`, all 3.1.3; net11.0 plus
  net11.0-macos, -windows, -ios, -android, -maccatalyst) has a read-only `SlideView` for .pptx, drawn with SkiaSharp
  (needs `UseSkiaSharp()`):
  - `Next()` / `Previous()` step one animation click in a show, one slide otherwise. `StartPresenting()`,
    `StopPresenting()`, `TogglePresenting()`, `IsPresenting` (two-way), `PresentingChanged`, `ShowChanged` (slide,
    click or screen), `SlideChanged`, `ShowPresenterControls` (the fading control bar; off "for a second screen where
    nobody is meant to be driving it from the surface"), `KeepScreenOnWhilePresenting`, `PresenterView` (PowerPoint's
    Presenter View on one screen: slide, next slide, notes, clock, controls), `PlayMediaAsync` (an embedded clip handed to
    the platform's player via the launcher).
  - Presenting pushes `SlideShowPage`, a **modal page** in the SlideView's own window, carrying a second surface over
    the same deck; only the slide index comes back to the owner. `SlideView.Show` is that surface's
    `SlideShowController`; whether it's reachable from the owner is to be checked.
  - `SlideShowController` (Shared) is host-independent with a public constructor (`deck, startIndex, clock`):
    `SlideIndex`, `Current`, `Click`, `Order` (hidden slides left out), `Progress` ("3 of 12"), `NextSlideIndex`,
    `Elapsed` (less pauses), `Next(bool)`, `Previous()`, `GoTo(int, bool)`, `SetScreen(SlideShowScreen)` (black or white),
    `IsAtEnd`, `Changed`, `Ended`, timed advances, transitions, animations, links between slides (`SlideShowJumps`,
    `Follow`).
  - `Slide.Notes` (plain text or null), `Slide.Title`, `Slide.IsHidden`, `Slide.Transition`, `Slide.Animations`.
  - `SlideExporter.ToPng(deck, index, width, watermark)` and `ToPngs` (Skia) render slides to PNG.
  - `SlideDeck` reads the package and resolves shapes through layout and master; an unedited deck is never written.
- **Shiny.Blazor.Controls.Office 3.1.3** has `SlideEditorView` but no read-only `SlideView`; rendering on the phone
  would mean SkiaSharp for WebAssembly (megabytes) and the whole .pptx sent to the phone. So the phone gets pictures.
- **Notcho makes its own windows.** MAUI `Window`s opened with `Application.Current.OpenWindow` and shaped per head
  through a seam once the native window exists: `IPlateWindows` (level, display by id, frame, visibility),
  `IDesktopWidgetWindows`. On the AppKit head these are Notcho's own `NSWindow`s (the plate sets `Level` and
  `CollectionBehavior` and places itself on an `NSScreen` by `NSScreenNumber`); on Windows, `AppWindow` and its
  presenters. `IDisplayControls` lists monitors (`MonitorInfo.Id`, `IsBuiltIn`, `IsPrimary`).
- **Virtual displays** (`IVirtualDisplays`, macOS): a monitor that isn't there, with a live window of it to share in a
  call (`MacVirtualDisplayWindow`).
- **Drop targets**: a chip registers an `IFileDropTarget` (`Offers(paths)`, `Drop(paths, notch)`), as Converter and the
  tray do.
- **Presentation** is a chip with a tab, presentation steps (`IPresentationStep`), deck actions (`IDeckActionSource`)
  and `IPresentationMode` in the SDK; it doesn't reference the Deck chip, and the Deck chip doesn't reference it.
- **The phone's pages become pluggable** ([Deck pages](deck-pages.md)): a page is a Razor library, a chip contributes
  server modules with `chip.DeckPage<T>()`, and the server does auth, revoke and HTTPS for every module. The
  teleprompter is the first new page (the Prompter page's Script mode); this plan adds the Slides mode and the
  `presenter` module.
- **The transport** is a socket per module now, moving to Shiny.UniversalHubs once the library can mount on the Deck's
  own server (deck-pages, phase 4). Nothing here waits for it.
- Notcho doesn't use SkiaSharp views yet, and 5.2 was a release about slimming the app.

## Decisions

| Decision | Choice | Why |
|---|---|---|
| Whose show | Notcho's own, from the .pptx, through `SlideView` / `SlideShowController` | Driving and reading it is a method call: no permissions, no polling, the same on every head. |
| Which files | .pptx (and .ppsx if phase 0 reads it). Keynote and Google Slides users export to .pptx | The one format the renderer reads. |
| Where it lives | The Presentation chip: `PresenterShowService`, the windows, the tab's deck card, the drop target, and `PresenterModule` (the phone's `presenter` module). `ISlideShows` in `Notcho.Sdk` (like `IPresentationMode`) for the Deck chip's slide keys | Presentation is about presenting. The module sits with the show; the SDK seam keeps the Deck chip out. |
| Who owns the show | One `SlideShowController` per show, owned by `PresenterShowService`; every surface draws it, every input drives it | One truth for the projector, the presenter window, the phone and the keys. Animations and black screens stay in step everywhere. |
| How it's drawn | Preferred: a public show surface in Shiny Controls that draws a given `SlideShowController` in an ordinary view (a library change, below). Fallback: a `SlideView` in the audience window with `StartPresenting()` (its modal page fills that window), `ShowPresenterControls` off, driven through the owner | Notcho's windows are its own; a show surface it can place twice (projector and presenter window) is cleaner. Phase 0 decides. |
| Audience window | Full screen on the chosen display: a borderless window covering the display, above the menu bar and Dock (AppKit level and collection behaviour, as the plate does; `AppWindow` moved to the monitor's `DisplayArea` with the full-screen presenter on Windows). Not macOS's own full screen | No new Space, no animation, lands on the display asked for, and Notcho decides when it leaves. |
| Which display | Two or more: the external one gets the show, the built-in one the presenter window; picked in a menu on the tab and remembered by display id. One: **full screen by default**, with the control's `PresenterView` off and notes on the phone; **Present in a window** is a second button on the deck card; a toggle switches to `PresenterView` for rehearsing | Recommended (confirm): what PowerPoint does, and the room is the usual case; a call needs a deliberate choice of what to share anyway. |
| Presenter window | Notcho's own page on the other display: the current slide live (the same controller), the previous and next slides (rendered thumbnails), the next slide's title, the notes large and scrollable with A− / A+, slide x of y, elapsed timer with pause and reset, the clock, Back, Next, Black, White, End, and a slide strip to jump to. Keys: → ← Space Page Up/Down, B, W, a number and Return, Esc | PowerPoint's Presenter View, laid out for a laptop screen; keys a clicker sends work too. |
| Screen sharing in a call | "Present in a window": the show in an ordinary resizable window to share, and the presenter window beside it. Later, a Notcho virtual display as the show's target | A call shares a window or a screen; both routes keep the notes off the shared picture. |
| Opening a deck | Drop a .pptx on the notch (a **Present** drop target), **Open deck…** on the Presentation tab, or one of the five most recent (paths kept in settings; **Forget**). Opening loads and shows the deck's card (title, slide count, thumbnail, **Start**, **Present in a window**); starting is a separate press | Dropping a file shouldn't throw it on the projector by surprise. |
| Thumbnails | Rendered on the computer with `SlideExporter`, re-encoded to WebP at three widths (160, 240, 480), in memory per open deck, current, next and previous first, the rest in the background at low priority; dropped when the deck closes | The phone gets small pictures, never the deck. Skia is already in the process. |
| The phone | The **Prompter** page's **Slides** mode, beside Script (the teleprompter). It switches to Slides when a show starts and back to Script when it ends, unless the person picked a mode during the show; a segmented control at the top switches by hand, and shows only when both modules are shown | The user's answer: merge. Both are reading pages with big text, a wake lock and one text size. |
| How the page plugs in | Per [Deck pages](deck-pages.md): page `prompter` in `Notcho.Deck.Pages.Prompter`, with `Modules = ["teleprompter", "presenter"]`. The Prompter chip owns `teleprompter`, the Presentation chip owns `presenter` | Recommended (confirm): each module sits with its data, so neither chip references the other and nothing merges chips. |
| Wire to the phone | `/api/p/presenter`, a socket module now, a hub after deck-pages phase 4. `PresenterWire.cs` in Contracts with `PresenterJson`. Thumbnails through `IDeckFiles` | One auth path for every module; pictures on demand, never pushed. |
| Notes on phones | On by default for paired phones; a switch on the Presentation tab's settings (**Notes on paired phones**) turns it off (never restored from a backup). Thumbnails follow the same switch | The user's answer. Pairing already proves the phone is the presenter's; the channel is the Deck's, HTTPS when on, with the device token. |
| What's kept | Recent deck paths and the chosen display. Never notes, thumbnails or copies of the deck | Notes and slides are the user's content. |
| Deck keys | `slides.next`, `.previous`, `.black`, `.end` keep their ids. With Notcho's show running they drive it through `ISlideShows`; otherwise they press their keys as today. `slides.start` starts the open deck when one is open in Notcho, else presses its keys. `slides.next` shows "4 / 12" as its live label during a show. New: `slides.white`, `slides.goto` (a slide number parameter) | Saved layouts keep working, and so does presenting in PowerPoint or Keynote. |
| Presentation mode | A setting on the Presentation tab, **Start the slide show with presentation mode** (off by default), using the open or most recent deck; ending presentation mode ends the show | The user's answer. |
| Fallback | The keystroke slide keys stay as they are, B included when Keynote is in front | The user's answer. For people presenting in PowerPoint or Keynote themselves. |
| AppleScript and COM | Dropped, not planned | Keystrokes already drive those apps; reading them back costs Automation prompts, polling and two fragile dictionaries. |
| The notch's teleprompter during a show | Not in the first release. Later, an opt-in **Follow the slide notes** on the Prompter tab, through `ISlideShows` | Recommended (confirm): the presenter window and the phone already show the notes, and the notch's script is the user's own text. |

## The show on the computer

`PresenterShowService` (Presentation chip, main thread) holds the open `SlideDeck`, the `SlideShowController` while a
show runs, the timer state, and the thumbnail cache, and raises `Changed`. It implements `ISlideShows` in the SDK:

```
ISlideShows
{
    PresenterShow? Current { get; }              // null when no show runs
    OpenDeck? Open { get; }                      // title and count of the open deck, or null
    void Start(int? slide = null, bool windowed = false); void End();
    void Next(); void Previous(); void GoTo(int slide); void SetScreen(ShowScreen screen);
    void PauseTimer(bool paused); void ResetTimer();
    event EventHandler? Changed;                 // main thread
}

PresenterShow(string DeckId, string Title, int Slide, int Position, int Count, int Click, ShowScreen Screen,
              string? Notes, string? SlideTitle, int? Previous, int? Next, string? NextTitle,
              TimeSpan Elapsed, bool TimerPaused)
```

`DeckId` is a hash of the file's path and modified time, so a phone's thumbnails don't mix two decks. `Position` and
`Count` are the controller's `Progress` (hidden slides left out); `Slide` is the deck index. Thumbnails stay inside the
chip (`PresenterModule` asks the service), so `ISlideShows` carries no pictures.

Windows go through a head seam, `IShowWindows` in `Notcho.Sdk/Platform` (macOS and Windows; none on Linux, which hides
the feature): the displays (id, name, built-in, frame), `FullScreen(Window, displayId)`, `Windowed(Window)`,
`Configure(Window, ShowWindowRole)`, and a displays-changed event. A display unplugged mid-show moves the show to the
remaining one and closes the presenter window; plugging one in offers to move it back (a button on the tab).

The audience window takes no keyboard focus; the presenter window does, and the show is driven from it. Esc ends the
show and puts every window away. Keep Awake is held for the length of the show.

## What we ask of Shiny Controls

Filed against Shiny Controls (the same author) from phase 0. Recommended (confirm): ask for all four in the next
Shiny Controls minor (3.2), and **don't hold phase 1 for them**; each has a workaround:

- A public show surface (e.g. `SlideShowView`) that draws a given `SlideShowController` in place, with no modal page and
  no chrome. Workaround: `SlideView` presenting in the audience window, and a static render of the current slide in
  the presenter window, redrawn on each click.
- `SlideView.Show` (the running controller) public on the owner, if the workaround is used.
- Embedded audio and video played in the surface (Shiny's MediaElement) rather than handed to the launcher.
  Workaround: the presenter window says the slide has a clip and plays it with **Play clip**.
- Font fallback that matches PowerPoint's (Calibri, Aptos, Segoe on a Mac without Office) and use of embedded fonts.
  Workaround: the deck card warns which fonts are missing.

## Fidelity

Shiny's renderer isn't PowerPoint. The likely gaps: fonts that aren't installed, SmartArt, charts, equations, 3D
models, video and audio, complex animations and motion paths, transitions beyond the common ones, Morph, and zoom
slides. The tab warns before a show when a deck uses something the renderer is known to skip (where the model can
tell).

**The go/no-go bar for phase 0**, Recommended (confirm): render the user's ten most recent real decks plus a hard set
(SmartArt, charts, embedded and missing fonts, video, Morph, motion paths) on macOS and Windows, beside PowerPoint,
slide by slide and click by click. **Go** when, on the real decks, no text is missing or cut off, nothing overlaps
that doesn't in PowerPoint, images and shapes are in place, and animation order is right on every slide; gaps limited
to the hard set (charts, SmartArt, 3D, Morph, video) are acceptable when the tab can warn of them. **No-go** when any
real deck has a slide that can't be presented as is. Reason: a talk is judged on the user's own decks, and one broken
slide in front of a room costs more than the feature gives.

**App size**, Recommended (confirm): acceptable if the Office packages, SkiaSharp views, HarfBuzz and OpenXml add at
most 15 MB to each head's download, measured in phase 0; above that, revisit before phase 1. Reason: 5.2 slimmed the
app, and a feature most people never open shouldn't undo it.

## The phone

Slides mode of the Prompter page (`Notcho.Deck.Pages.Prompter`, own resx in en, es and fr next to Script mode's),
over the `presenter` module.

**`PresenterModule`** (Presentation chip, `chip.DeckPage<PresenterModule>()`, id `presenter`): shown when the head has
`IShowWindows`. Each peer gets the state on connecting and on every `Changed`:

- Computer to phone: `show {deck, title, slide, pos, count, click, screen, notes?, slideTitle, prev?, next?,
  nextTitle, elapsedMs, paused, notesOff}` while a show runs; `idle {canStart, deckTitle?}` otherwise. `notes` is left
  out when the switch is off (and `notesOff` set). The phone runs the timer from `elapsedMs` and `paused`, so nothing
  is sent every second.
- Phone to computer: `do {do, slide?}` with `next`, `previous`, `goto`, `black`, `white`, `normal`, `end`, `start`,
  `pause`, `resume`, `reset`. `goto` is clamped to the deck. Commands are handed to the main thread.
- Thumbnails: `IDeckFiles` names `{deck}-{slide}-{width}.webp`, the width snapped to 160, 240 or 480; a name for a
  deck that isn't open, or with the notes switch off, is a 404.

Slides mode:

- A top strip: the deck's title, **Slide 4 of 12** (tap: a number pad to go to a slide), the timer (tap: pause or
  reset), the clock.
- Previous, current and next slides as thumbnails across the top (the current one larger), the next slide's title
  under it.
- The notes, filling the page, at the shared text size, back to the top on each new slide. "No notes on this slide"
  when empty.
- Big **Back** and **Next** at the bottom, full width; **Black**, **White** and **End** (End asks first) smaller.
- A slide strip, opened from the counter, to jump to any slide (thumbnails fetched as it scrolls).
- States: no show (with **Start** when a deck is open on the computer), notes turned off on the computer.
- Thumbnails are cached on the phone by deck id, slide and width for the session, in memory only.

## Localization

New strings in en, es and fr through Shiny.Extensions.Localization.Generator: the Presentation tab's deck card and
settings, the presenter window, the drop target, the new keys in `DeckCatalog.resx`, and the phone's Slides mode.

## Tests

- **`PresenterShowService`** over a small test .pptx and a fake clock: start, next and previous through animation
  clicks, go to, hidden slides skipped, black and white, end at the last slide, timer pause and reset, `Changed` on each.
- **Thumbnails**: the cache renders the current, next and previous first, widths are snapped, a closed deck drops its
  pictures.
- **Slide keys**: with a show, `slides.next` calls `ISlideShows` and not `IRemoteInput`; without one, keystrokes as
  today; `slides.start` with and without an open deck; the live label.
- **Recent decks**: a missing file is dropped from the list with a message; five at most.
- **`PresenterModule`** against an in-memory peer: notes and thumbnails refused when the switch is off, go to clamped,
  `idle` and `show` on start and end; through the real server, a revoked phone is closed (deck-pages' fake-module
  tests cover the rest of auth).
- **By hand**: one display, two displays, a display unplugged mid-show, window mode shared in a call, a clicker, decks
  with video, the phone's mode switching as a show starts and ends on an iPhone and an Android phone.

## Docs

A **Present a deck** section in the README's Presentation part and the website's, with screenshots of the presenter
window and the phone's Slides mode; the release's entries in the README history and the website's releases, with the
"New! … in X.Y" sticker.

## Phases

0. **Spike**: the go/no-go bar above on macOS and Windows; SkiaSharp views on the AppKit head; the app size; full
   screen on a second display; which `SlideView` and controller members are public; Shiny Controls asks filed.
1. **The show on macOS**: open (tab, drop, recent), the audience window on the chosen display, the presenter window,
   one-display full screen and window mode, the presenter window's keys, Deck keys driving the show with the keystroke
   fallback, the presentation mode setting. Uses the workarounds for any library change not yet released.
2. **The phone**: `PresenterModule` and Slides mode. Needs deck-pages phases 0 to 2 (Script mode in place).
3. **Windows**: `IShowWindows` for Windows, the same show and windows.
4. **Later**: the module on a hub (with deck-pages phase 4), a virtual display as the show's target, a notch card with
   the slide and timer, **Follow the slide notes** on the notch, clips played in the surface.

## Risks

- Fidelity: a deck that looks wrong on the projector is worse than any missing feature. Phase 0 is go or no-go.
- App size: SkiaSharp views, HarfBuzz, OpenXml and the Office controls in a release that just slimmed down.
- SkiaSharp's MAUI views on the maui-labs AppKit head are untried in Notcho.
- The modal show page, if the library change doesn't land: one live surface only, and its own chrome to keep hidden.
- Very large decks (hundreds of MB of video): opening time and memory; clips read only when played.
- A clicker that sends keys Notcho's presenter window doesn't have focus for (the audience window was clicked).

## Decisions for the user

Each is built into the plan as written; confirm or change.

1. **Go/no-go bar**: the user's ten recent decks perfect on text, layout and animation order; gaps only in the hard
   set, with a warning. Recommended (confirm): a talk is judged on the user's own decks.
2. **Shiny Controls changes**: all four asked for in 3.2; phase 1 ships on workarounds. Recommended (confirm): the
   workarounds are good enough to present with, so nothing waits.
3. **App size**: up to 15 MB more per head. Recommended (confirm): keeps 5.2's slimming mostly intact.
4. **The notch's teleprompter during a show**: not at first; later an opt-in **Follow the slide notes**. Recommended
   (confirm): the notes are already on two screens.
5. **One display**: full screen by default, **Present in a window** beside it. Recommended (confirm): the room is the
   usual case.
6. **Who owns the Prompter page's modules**: Prompter chip `teleprompter`, Presentation chip `presenter`, one page
   library. Recommended (confirm): each module sits with its data.
