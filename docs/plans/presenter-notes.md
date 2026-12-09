# Plan: Presenter Notes

Notcho presents a .pptx itself. Open a deck (drop it on the notch, or from the Presentation tab), and Notcho shows it
full screen on the projector through Shiny Controls' slide viewer, with a presenter window on the laptop: current,
previous and next slides, the notes, a timer and the controls. The Deck's phone app and its keys drive that show
directly (no keystrokes, no AppleScript, no COM, no permissions), and the phone gets the presenter's view: slide x of
y, the notes large and scrollable, the previous, current and next slides, and the timer, as the **Slides** mode of the
phone's **Prompter** page. From the same page the phone can load a deck onto the computer (one of its recent decks, or
a .pptx uploaded from the phone), pick the display, and switch the show between full screen and a window.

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
- **The transport** is a hub (Shiny.UniversalHubs over HTTP, mounted on the Deck's own server, deck-pages phase 4,
  done): `IPresenterHub`. It began as a socket per module.
- Notcho doesn't use SkiaSharp views yet, and 5.2 was a release about slimming the app.

## Decisions

| Decision | Choice | Why |
|---|---|---|
| Whose show | Notcho's own, from the .pptx, through `SlideView` / `SlideShowController` | Driving and reading it is a method call: no permissions, no polling, the same on every head. |
| Which files | .pptx (and .ppsx if phase 0 reads it). Keynote and Google Slides users export to .pptx | The one format the renderer reads. |
| Where it lives | The Presentation chip: `PresenterShowService`, the windows, the tab's deck card, the drop target, and `PresenterModule` (the phone's `presenter` module). `ISlideShows` in `Notcho.Sdk` (like `IPresentationMode`) for the Deck chip's slide keys | Presentation is about presenting. The module sits with the show; the SDK seam keeps the Deck chip out. |
| Who owns the show | One `SlideShowController` per show, owned by `PresenterShowService`; every surface draws it, every input drives it | One truth for the projector, the presenter window, the phone and the keys. Animations and black screens stay in step everywhere. |
| How it's drawn | Built (phase 0 decided): Shiny's public `SlideShowController`, drawn by its public `SlideShowPainter` in an `SKCanvasView` (`ShowSurface` in the chip), once in the audience window and once in the presenter window, over the same controller. `SlideView.StartPresenting()` isn't used | On the AppKit head `StartPresenting()` pushes a sheet on the owner window (it can't go on another display), `SlideView.Show` is internal so the owner can't drive it, and it has no keys. The public pieces need no library change. |
| Audience window | Full screen on the chosen display: a borderless window covering the display, above the menu bar and Dock (AppKit level and collection behaviour, as the plate does; `AppWindow` moved to the monitor's `DisplayArea` with the full-screen presenter on Windows). Not macOS's own full screen | No new Space, no animation, lands on the display asked for, and Notcho decides when it leaves. |
| Which display | Two or more: the external one gets the show, the built-in one the presenter window; picked in a menu on the tab and remembered by display id. One: **full screen by default**, with the control's `PresenterView` off and notes on the phone; built (step 8): a **Full screen** switch on the deck card (a setting, `SlideShowFullScreen`, shared with the phone) replaced the **Present in a window** button, and works during a show; a toggle switches to `PresenterView` for rehearsing (not yet) | Recommended (confirm): what PowerPoint does, and the room is the usual case; a call needs a deliberate choice of what to share anyway. |
| Presenter window | Notcho's own page on the other display: the current slide live (the same controller), the previous and next slides (rendered thumbnails), the next slide's title, the notes large and scrollable with A− / A+, slide x of y, elapsed timer with pause and reset, the clock, Back, Next, Black, White, End, and a slide strip to jump to. Keys: → ← Space Page Up/Down, B, W, a number and Return, Esc | PowerPoint's Presenter View, laid out for a laptop screen; keys a clicker sends work too. |
| Screen sharing in a call | "Present in a window": the show in an ordinary resizable window to share, and the presenter window beside it. Later, a Notcho virtual display as the show's target | A call shares a window or a screen; both routes keep the notes off the shared picture. |
| Opening a deck | Drop a .pptx on the notch (a **Present** drop target), **Open deck…** on the Presentation tab, or one of the five most recent (paths kept in settings; **Forget**). Opening loads and shows the deck's card (title, slide count, thumbnail, **Start**, **Present in a window**); starting is a separate press | Dropping a file shouldn't throw it on the projector by surprise. |
| Loading from the phone | Built (step 8): Slides mode's **Decks** sheet lists the computer's recent decks (title, slide count once read, first-slide thumbnail) and has **Upload from phone** (a file input, .pptx and .ppsx). Either one opens the deck on the computer exactly as **Open deck…** does: the deck card on the Presentation tab with its first slide rendered, and the notch opens to it (`PresentationNotch`). The phone shows the same card with **Start**. Nothing goes on the projector until Start. A deck from a phone is called **Deck from a phone** on the card and in the recents (its file is a GUID) | Keeps "opening isn't starting": the person with the phone is often setting up while the projector still shows something else. A deck the person meant to start is one more tap. |
| Full screen from the phone | A **Full screen** switch and a **Display** picker on the phone, live both ways. Before a show they set how Start presents; during one they move the audience window between full screen on the chosen display and **Present in a window**, and onto another display (the presenter window takes the other one, if there is one). Changed on the computer, the phone follows | The user's ask. The same two settings the deck card has, so there's one state, not a phone copy. |
| Uploads from phones | Built: a switch on the Presentation tab's settings (a **Paired phones** section), **Decks from paired phones**, off by default (never restored from a backup). With it off, the Decks sheet still opens recent decks, and **Upload** says where to turn it on. Max size 250 MB | Decided (8 Dec 2026): off, because it's the only phone feature that writes files and feeds an outside file to a parser; one switch on the computer is cheap. 250 MB fits decks with a few clips, for now. |
| Upload transport | tus (resumable) through the Deck server's upload route for modules (`IDeckUploads` in [Deck pages](deck-pages.md)), on Shiny.Net.HttpServer.Tus as Share uses it, with the device's Bearer token. A small tus client in the phone SDK | A phone that locks or drops Wi-Fi mid-upload resumes instead of starting 200 MB again. HTTP, not the socket or the hub, so big bodies never sit in frames. |
| Where uploads go | `<Notcho's app data>/Presenter/Uploads/`, a name the server picks (a GUID plus `.pptx`), never the phone's file name as a path. Partial uploads in `Uploads/.partial`, deleted after an hour unfinished. A finished upload is a recent deck marked **From phone**, and is deleted when it leaves the recent list (**Forget**, or pushed out of the five), when uploads are turned off, or on **Delete phone decks** | Uploads land nowhere else, and they're bounded: at most five decks of at most 250 MB. |
| What's checked before rendering | In order, on a background thread, before `SlideDeck` sees it: size under the limit (refused while streaming, by the tus `Upload-Length` and the bytes received); a ZIP; at most 10,000 entries and 2 GB uncompressed, with no entry compressed more than 100:1 (ZIP bombs); `[Content_Types].xml` has the presentation or slideshow main part, not the macro-enabled one; no `vbaProject.bin` or ActiveX parts. .pptm, .ppsm and .potm are refused by name and by content. Then `SlideDeck` opens it with a timeout; a deck that throws or times out is deleted and the phone told why | Nothing in a deck ever runs: the renderer has no macro engine, and refusing macro-enabled decks makes that visible. Embedded OLE objects are drawn from their preview image only; links to files and web pages aren't followed from the show. |
| Thumbnails | Rendered on the computer with `SlideExporter`, re-encoded to WebP at three widths (160, 240, 480), in memory per open deck, current, next and previous first, the rest in the background at low priority; dropped when the deck closes | The phone gets small pictures, never the deck. Skia is already in the process. |
| The phone | The **Prompter** page's **Slides** mode, beside Script (the teleprompter). It switches to Slides when a show starts and back to Script when it ends, unless the person picked a mode during the show; a segmented control at the top switches by hand, and shows only when both modules are shown | The user's answer: merge. Both are reading pages with big text, a wake lock and one text size. |
| How the page plugs in | Per [Deck pages](deck-pages.md): page `prompter` in `Notcho.Deck.Pages.Prompter`, with `Modules = ["teleprompter", "presenter"]`. The Prompter chip owns `teleprompter`, the Presentation chip owns `presenter` | Recommended (confirm): each module sits with its data, so neither chip references the other and nothing merges chips. |
| Wire to the phone | Built: `/api/p/presenter`, a hub since deck-pages phase 4 (`IPresenterHub` in `PresenterWire.cs`: `Join`, `Do(PresenterCommand)`, and the `StageChanged`, `RecentsChanged`, `ScreenChanged` and `UploadChanged` pushes, with `PresenterJson`). Thumbnails through `IDeckFiles` and uploads through `IDeckUploads`, plain HTTP | One auth path for every module; pictures on demand, never pushed. |
| Notes on phones | Built: on by default for paired phones; a switch on the Presentation tab's settings (**Notes on paired phones**) turns it off (never restored from a backup). Thumbnails follow the same switch | The user's answer. Pairing already proves the phone is the presenter's; the channel is the Deck's, HTTPS when on, with the device token. |
| What's kept | Recent deck paths, the chosen display, full screen or window, and uploaded decks while they're recent (above). Never notes, thumbnails or copies of decks the user opened from their own disk | Notes and slides are the user's content. |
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
    void Start(int? slide = null, bool? windowed = null); void End();   // null: the Full screen setting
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

Inside the chip, the service also has what the deck card and the phone share: `Recents`, `OpenAsync(path)` (the checks
in Decisions, then the card), `Close()`, `FullScreen` (on or off) and `Display` (an id), each raising `Changed`. The deck card's
switch and the phone's are the same property.

Windows go through a head seam, `IShowWindows` in `Notcho.Sdk/Platform` (macOS and Windows; none on Linux, which hides
the feature): the displays (id, name, built-in, frame), `FullScreen(Window, displayId)`, `Windowed(Window)`,
`Configure(Window, ShowWindowRole)`, and a displays-changed event. A display unplugged mid-show moves the show to the
remaining one and closes the presenter window; plugging one in offers to move it back (a button on the tab).

The audience window takes no keyboard focus; the presenter window does, and the show is driven from it. Esc ends the
show and puts every window away. Keep Awake is held for the length of the show.

## What we ask of Shiny Controls

Phase 0 changed the list: the show surface needs no library change (the public controller and painter are enough, and
that's what step 6 built), so the first two asks are struck. What's left is fidelity, ready to file as the issue in the
appendix: **two blockers** (placeholders positioned only on the master are dropped, and theme-styled shapes lose their
fill and outline) and smaller gaps (arrowheads, picture crop, overflowing text, Calibri italic). Recommended (confirm):
the blockers in the next Shiny Controls minor (3.2), before the show is announced; the rest when they come. Still asked:

- ~~A public show surface~~ and ~~`SlideView.Show` public~~: not needed (see How it's drawn).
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

**`PresenterModule`** (built: Presentation chip, `chip.DeckPage<PresenterModule>()`, id `presenter`, over the
`IDeckPresenter` seam that `DeckPresenter` implements on `PresenterShowService`): shown when the head has `IShowWindows`.
Each peer gets the state on connecting and on every change, as three latest-value slots (show or idle, recents, screen),
a frame the phone already has not being sent again:

- Computer to phone:
  - `show {show: {deck, title, slide, pos, count, total, click, screen, notes?, slideTitle, prev?, next?, nextTitle,
    order, elapsedMs, paused, atEnd}, notesOff}` while a show runs (`order` is the deck indexes the show plays, for the
    strip; `total` the deck's slides, for clamping a go to). `notes` is left out when the switch is off (and `notesOff` set). The phone
    runs the timer from `elapsedMs` and `paused`, so nothing is sent every second.
  - `idle {loaded?, notesOff, problem?}` otherwise; `loaded {deck, title, count, first, fromPhone, warnings[]}` is the
    open deck, if any; `problem` why the last open or start failed, as a code the phone words itself.
  - `recents {items: [{id, title, count, fromPhone, open}], uploads, maxUpload}`: on connecting and when the list
    changes. `id` is a hash of the path; the phone never sees paths. `count` is 0 until the deck's been read (open, or
    its picture asked for). `uploads` is the uploads switch.
  - `screen {fullScreen, display, displays: [{id, name, builtIn}]}`: on connecting, on a change from either side, and
    when displays come or go.
  - `upload {id, state, reason?}`: `checking`, `opened` or `refused` (too big, not a deck, macro-enabled, couldn't be
    read, uploads off), to the phone that sent it.
- Phone to computer: `do {do, slide?, recent?, on?, display?}` with `next`, `previous`, `goto`, `black`, `white`,
  `normal`, `start`, `end`, `pause`, `resume`, `reset`, `openRecent` (`recent`, refused if unknown), `close` (the open
  deck, refused during a show), `fullScreen` (`on`) and `display` (`display`, empty for automatic, refused if unknown).
  `goto` takes a deck index, clamped to the deck, and only during a show. Commands are handed to the main thread.
- Thumbnails: `IDeckFiles` names `{deck}-{slide}-{width}.webp` for the open deck and `recent-{id}-160.webp` for a
  recent deck's first slide (rendered on first ask, one at a time, cached for the session by path and modified time),
  the width snapped to 160, 240 or 480. Anything else, or the notes switch off, is a 404.
- Uploads: `IDeckUploads` with a 250 MB limit, refused at creation when the switch is off. When an upload completes,
  the module reports `checking`, runs the checks above in the background and opens the deck as `openRecent` would
  (`PresenterShowService.OpenFromPhoneAsync`; refused, the file is deleted), then reports `opened` or `refused`. The
  phone keeps news that beats the upload's last answer, so a quick refusal isn't lost.

Slides mode (built, `SlidesMode.razor` over `PresenterLink`, which the page holds while it shows):

- A top strip: the deck's title, **Slide 4 of 12** (tap: a number pad to go to a slide), the timer (tap: pause or
  reset), the clock.
- Previous, current and next slides as thumbnails across the top (the current one larger), the next slide's title
  under it.
- The notes, filling the page, at the shared text size, back to the top on each new slide. "No notes on this slide"
  when empty.
- Big **Back** and **Next** at the bottom, full width; **Black**, **White** and **End** (End asks first) smaller.
- A slide strip, opened from the counter, to jump to any slide (thumbnails fetched as it scrolls).
- States: no show (with **Start** when a deck is open on the computer), notes turned off on the computer.
- **Decks** (a sheet from the top strip, and the no-show state's main button): the recent decks with first-slide
  thumbnails, **Upload from phone** with a progress bar that survives the phone locking, and **Close deck**.
- **Screen** (in the same sheet, and in the top strip's menu during a show): **Full screen** on or off and the
  **Display** picker, showing the computer's state as it changes.
- Thumbnails are cached on the phone by deck id, slide and width for the session, in memory only (`deck-files.js`,
  object URLs, the oldest let go past 120).
- The screen is kept on (wake lock) while a show runs.

## Localization

New strings in en, es and fr through Shiny.Extensions.Localization.Generator: the Presentation tab's deck card and
settings (the uploads switch, **Delete phone decks**), the presenter window, the drop target, the new keys in
`DeckCatalog.resx`, and the phone's Slides mode with its Decks sheet and every upload refusal.

## Tests

- **`PresenterShowService`** over a small test .pptx and a fake clock: start, next and previous through animation
  clicks, go to, hidden slides skipped, black and white, end at the last slide, timer pause and reset, `Changed` on each.
- **Thumbnails**: the cache renders the current, next and previous first, widths are snapped, a closed deck drops its
  pictures.
- **Slide keys**: with a show, `slides.next` calls `ISlideShows` and not `IRemoteInput`; without one, keystrokes as
  today; `slides.start` with and without an open deck; the live label.
- **Recent decks**: a missing file is dropped from the list with a message; five at most.
- **`PresenterModule`** against an in-memory peer: notes and thumbnails refused when the switch is off, go to clamped,
  `idle` and `show` on start and end, `openRecent` with an unknown id refused, `close` refused during a show,
  `fullScreen` and `display` reflected in `screen` and an unknown display refused; through the real server, a revoked
  phone is closed (deck-pages' fake-module tests cover the rest of auth).
- **Deck checks** over fixture files: a .pptm (renamed .pptx too), a deck with `vbaProject.bin`, a ZIP bomb, too many
  entries, not a ZIP, a truncated file, a deck that makes `SlideDeck` throw: each refused, deleted, and nothing opened.
- **Uploads**: refused when the switch is off or over 250 MB; files land only in `Uploads/`; partials expire after an
  hour; a deck pushed out of the recents, or the switch turned off, deletes its file.
- **By hand**: one display, two displays, a display unplugged mid-show, window mode shared in a call, a clicker, decks
  with video, the phone's mode switching as a show starts and ends on an iPhone and an Android phone. From each phone:
  open a recent deck, upload a 200 MB deck over Wi-Fi and lock the phone halfway (it resumes), toggle full screen and
  change display during a show and see the computer and the phone agree, try a .pptm.

## Docs

A **Present a deck** section in the README's Presentation part and the website's, with screenshots of the presenter
window and the phone's Slides mode; the release's entries in the README history and the website's releases, with the
"New! … in X.Y" sticker.

## Phases

0. **Spike**: the go/no-go bar above on macOS and Windows; SkiaSharp views on the AppKit head; the app size; full
   screen on a second display; which `SlideView` and controller members are public; Shiny Controls asks filed.
1. **The show on macOS** (built, step 6 of the roadmap): open (tab, drop, recent) with the checks above done by Notcho
   (the renderer opens a .pptm without complaint); the deck card with the first slide, slide count and the renderer's
   unsupported-feature report; `PresenterShowService` holding one `SlideShowSession` (the `SlideShowController`, a timer
   that resets, the keys) and the open deck's `SlideThumbnails` (offscreen, PNG or WebP at 160/240/480); the audience
   window (borderless, over the menu bar at the screen saver level, on the chosen display) and the presenter window on
   the other display, both drawing the same controller through `ShowSurface`; one display full screen, **Present in a
   window** beside it; every key Notcho's (`ShowKeys`); `ISlideShows` in the SDK for the Deck's slide keys, with the
   keystroke fallback and "4 / 12" on `slides.next`; **Start the slide show** as a presentation step (off); Carlito
   bundled in the macOS head for Calibri. `IShowWindows` is `MacShowWindows` on macOS; Windows and Linux register none,
   so the card isn't shown. Not yet: `slides.white` and `slides.goto`, the deck card's missing-font warning, a
   PresenterView toggle for rehearsing on one display, the offer to move the show back when a display returns, thinning
   `libHarfBuzzSharp.dylib` to arm64.
2. **The phone** (built, step 7): `PresenterModule` and Slides mode, the mode switch and the page turning to Slides for a
   show; **Notes on paired phones**. Thumbnails through `IDeckFiles` from the open deck's `SlideThumbnails`.
2b. **Loading and screen from the phone** (built, step 8): the Decks sheet (recents with first-slide pictures and counts,
   upload with progress, close), the deck checks on uploads, the uploads switch and folder (`PrunePhoneDecks` at start,
   **Delete phone decks**), **Full screen** as a setting the card and the phone share, moving a running show between
   full screen and a window, and the display picker moving it between displays. Not yet: a number pad on the counter
   (the strip has a number field instead).
3. **Windows** (built, step 9, not yet run on Windows): `WindowsShowWindows`, the same show and windows. Full screen is
   `AppWindow` moved onto the monitor, then the full-screen presenter, kept topmost above the plate; the audience window
   stays capturable. Keys come through a `WH_KEYBOARD` hook on the UI thread while a show window is in front; a power
   request (not Keep Awake's execution state) holds the display. No Carlito: Windows has Calibri.
4. **Hubs** (built, roadmap step 10): the module on a hub (`PresenterHub`, deck-pages phase 4), its three latest-value
   slots and upload news pushed through `IHubContext`; the phone's `PresenterLink` on the generated client.
5. **Later**: a virtual display as the show's target, a notch card with
   the slide and timer, **Follow the slide notes** on the notch, clips played in the surface.

## Risks

- Fidelity: a deck that looks wrong on the projector is worse than any missing feature. Phase 0 is go or no-go.
- App size: SkiaSharp views, HarfBuzz, OpenXml and the Office controls in a release that just slimmed down.
- SkiaSharp's MAUI views on the maui-labs AppKit head are untried in Notcho.
- The modal show page, if the library change doesn't land: one live surface only, and its own chrome to keep hidden.
- Very large decks (hundreds of MB of video): opening time and memory; clips read only when played.
- A crafted deck aimed at the parser (OpenXml, Skia, HarfBuzz): the checks catch ZIP tricks and macros, not bugs in a
  parser. That's why uploads are off by default and limited to paired phones.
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
6. **Uploads from phones**: off by default, 250 MB at most. Decided (8 Dec 2026), for now: the only phone feature that
   writes files and parses an outside file.
7. **Loading from the phone opens, doesn't start**: same as dropping a deck. Decided (8 Dec 2026): the projector may
   be showing something else while the presenter sets up.
8. **Who owns the Prompter page's modules**: Prompter chip `teleprompter`, Presentation chip `presenter`, one page
   library. Recommended (confirm): each module sits with its data.

## Appendix: Shiny Controls issue

Ready to paste into shinyorg/controls. Found in phase 0 against 3.1.3 (decompiled `SlideReader` and painters, synthetic
decks validated with `OpenXmlValidator`, Apple's Quick Look as a second renderer); the decks and renders are in the
spike's folder if asked for.

Title: **Office slides: placeholders positioned on the master are dropped, and theme-styled shapes lose fill and outline**

> **Context.** A desktop app presents .pptx decks with `SlideDeck`, `SlideShowController` and `SlideShowPainter`
> (3.1.3), drawn in its own `SKCanvasView`s. The show model, transitions, animation order, notes, tables and charts are
> right. Two gaps make decks built from PowerPoint's own default template unpresentable; a few smaller ones show on
> real decks.
>
> **1. Blocker: a placeholder whose position is only on the slide master is skipped.** When a slide placeholder has no
> `a:xfrm`, `FindInheritedPlaceholder` takes the matching layout placeholder and reads only its `xfrm`; if the layout
> placeholder has none either, it doesn't go on to the master's placeholder of the same type, and the shape is dropped
> with its text. PowerPoint's built-in **Office Theme** (`Office Theme.thmx`) is built exactly that way for **Title and
> Content** and **Title Only**, so every deck made from the default template loses its titles and body text on most
> slides (the slide renders blank). Expected: position (and size, and the rest of `spPr` and `bodyPr`) inherited
> slide, then layout, then master, as PowerPoint and Quick Look do.
>
> **2. Blocker: `p:style` references other than `fontRef` are ignored.** A shape inserted in PowerPoint with the default
> style has no fill or line in `spPr`, only `p:style` with `a:fillRef idx="1"` / `a:lnRef idx="2"` (and `effectRef`)
> pointing into the theme's `a:fmtScheme`. Only `fontRef` is used today, so such a shape draws with no fill and no
> outline, and its white text (from `fontRef`'s `lt1`) disappears on a white slide. Expected: `fillRef` and `lnRef`
> resolved against `fillStyleLst` / `lnStyleLst` with the reference's colour as `phClr`; `idx="0"` meaning none, and
> 1001+ the background fills.
>
> **Smaller, seen on synthetic and real decks:**
>
> 3. Line ends (`a:headEnd` / `a:tailEnd`) aren't drawn: connectors and arrows lose their arrowheads.
> 4. Picture crop (`a:srcRect` in `p:blipFill`) is ignored, and a picture with non-rectangular geometry
>    (`a:prstGeom prst="ellipse"` on a `p:pic`) isn't clipped to it.
> 5. Text that overflows its shape is clipped to the shape's bounds (`ShapeTextPainter`); PowerPoint lets it spill
>    (unless autofit shrinks it). A wrapped heading on a real deck lost the lower half of its second line.
> 6. Fonts: with Calibri found (Office installed), regular italic falls back to upright (bold italic is right). Without
>    Office, Calibri goes to Carlito only if Carlito is installed, else Helvetica Neue, which moves line breaks; Aptos has
>    no metric-compatible substitute. Embedded fonts (`p:embeddedFontLst`) aren't read.
>
> **Would help too:** the unsupported-feature report (`IUnsupportedFeatureSink`) covering what's drawn differently
> rather than only what's skipped (a placeholder with no position, a style reference not resolved, a missing font), so
> an app can warn before a talk; and embedded audio and video played in the surface rather than handed to the
> launcher (`PlayMediaAsync` is private).
>
> **Not needed any more** (from our earlier wish list): a public show surface and a public `SlideView.Show`. The public
> `SlideShowController` and `SlideShowPainter` in an `SKCanvasView` already make a show surface that can be placed in
> any window, twice over one controller.
