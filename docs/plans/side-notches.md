# Plan: side notches

A notch on the left and right edges of the screen as well as the top: a slim lip that swells as the pointer reaches the
edge and slides a panel out beside it, holding what's wanted beside the work rather than over it. Screenshots and
recordings land there, files wait there, the menu bar's hidden items drip out of it, and any tab can live there. With it
come new looks for everything Notcho draws, and motion that pours and drips rather than fades, so the sides feel as
made as the top.

Much of what goes in a side is built already (the File Tray, Capture, the menu bar's hidden items, the closed notch's
readings, Snap, the plate's revealed edge); the work is the edge itself, its looks and its motion, and the few new
things below.

## What we have to build on

- **The plate on a side** (`IPlateWindows`, Settings ▸ Plate ▸ Edge): already docks to the left or right, revealed when the
  pointer rests on its edge with show and hide delays, kept clear of the Dock and the taskbar, per display. Its reveal is
  the starting point for the side's trigger, on a Mac and Windows.
- **The panel** (`PanelView`, `PanelArea`): one size, a tab's view fitted to it (`FitBody`), the list folded away. A side
  is a second home for a tab's view at a narrower width, never a second kind of tab.
- **Looks** (`NotchFill`: black, one colour, a gradient, frosted glass, Liquid Glass on macOS 26): one set for the notch
  and the panel. The menu bar's look already has Clear and Paper presets.
- **What lands**: Capture's shelf (`CaptureShelf`), the File Tray (`FileTrayService`), the clipboard's history, voice
  notes, a phone's scans.
- **The menu bar's hidden items** (`IMenuBarExtras`, the Menu Bar tab): listed, opened one click away; the Mac's only.
- **Desktop widget windows** (`IDesktopWidgetWindows`): floated over apps on a Mac and Windows; the side's panel is one of
  these per display, as Pixel Pals' panel is.

## 1. The edge

- **Where**: the left, the right, or both (`SideNotchEdges`, a `MachineKey`), on the displays picked as the top notch's are
  (`SideNotchDisplays`), never on the edge the Dock or the taskbar is on (that edge isn't offered, and a Dock moved there
  moves the side away and says so). Where two displays meet, only an outer edge has one, as Keyboard and Mouse pushes
  only outer edges (`KvmLayout.PushedEdge`'s rules, shared).
- **The lip**: a pill a few points wide, half the display's height at most, centred unless dragged along the edge
  (`SideNotchPlace`, per display), in the side's look. Hidden (`SideNotchLip` off) the edge still works. It swells toward
  the pointer as it nears, the swelling worked out by distance alone (`SideEdge.Swell`, tested), so nothing animates while
  the pointer is elsewhere.
- **Opening**: a rest at the edge for a moment, half a second or a second (`SideNotchRest`); a shortcut (`IGlobalKey` owner
  `SideNotch.Left`, `SideNotch.Right`, none to start with); a tap of a key at the edge (the same tap rules as Draw's tools
  that play once: down and up with nothing between); a file dragged to the edge, which opens it at once for a drop; a
  Deck key (`sides.left`, `sides.right`: Deck ids are `<chip>.<action>`, and the chip is `sides`). Never by pushing against the edge alone with the mouse button held
  (that's a window being dragged to Snap's half).
- **Closing**: once the pointer has left and nothing holds it, as the top panel does (`HoldsOpen`, typing, its pin); Esc;
  the shortcut again.
- **Over or beside**: it slides out over the apps, never pushing them (a Mac can't reserve space, and moving every window
  each time would be worse). Full-screen apps and presentation mode have no side, as they have no plate.
- **Two at once**: an edge can hold two shelves, the top half and the bottom half, each opened by resting on its half of
  the lip.
- **The rules are `SideEdge`** (Sdk, tested, no views): which edges a display offers, where the lip sits, the halves, when
  a rest counts, the swelling.

## 2. What goes in a side

A side holds one shelf, or two (above); each is picked in Settings ▸ Sides from what the chips offer through a new SDK
`ISideShelf` (`chip.SideShelf<T>()`, an id, a name, a symbol, a view made for a width and a height), so Core knows no
chip. To start:

- **Landed** (Capture's chip): every screenshot and recording, grouped by day, with Kept at the top. Dragged out into any
  app, opened, copied, kept, moved to the Trash; arrow keys to move, Space to Quick Look (a Mac), Return to open, ⌘C, ⌘⌫,
  ⇧-click and ⌘-click to pick several, and typing finds by name and by the words in the picture (`RecogniseFileTextAsync`,
  where `ReadsFileText`). **Peek when something lands**: a small picture at the lip as a shot arrives, gone after a few
  seconds. On a Mac, **Skip the system's thumbnail**: Capture's own shots land at once already; for ⇧⌘3 and ⇧⌘4 the
  screenshot folder is watched, and the floating thumbnail can be turned off from here (`defaults` for
  `com.apple.screencapture show-thumbnail`, asked first). **Move to the Trash after** never, 7, 30 or 90 days, never what's
  kept. Downloads arriving (a Mac's AirDrop lands in Downloads) can be brought in too, off to start with.
- **The File Tray** (the tray chip): the tray as a shelf, so it's beside the work; a drop on the lip shelves files.
- **The menu bar's hidden items** (the Menu Bar chip, a Mac's): the items hidden behind the arrow, dripping down the side,
  each opening its menu, with a few readings above them (below).
- **Readings**: what's playing with its buttons, the battery with its time left, the sound's output and AirPods' levels, the
  Wi-Fi network, the clock with the next meeting and a second time zone: each the closed notch's own `NotchItem`s, drawn
  taller, so nothing new is read.
- **Any tab**: a tab chosen by the person, drawn at the side's width, as it is on its desktop widget (`ChipTabHost`), with
  its everyday settings (`TabSettings`). Tasks, the clipboard, Now Playing and the calendar suit a side.
- **Window sets** (Snap's chip, see 4): saved sets of windows, a row at the top of whichever shelf is first.

## 3. Looks and motion, for everything Notcho draws

One list of looks for the top notch, the open panel, the sides, the plate and the desktop widgets (`NotchFill`, kinds added
and never renamed), each picked per surface with a preview that follows it:

- **Liquid Glass** (macOS 26): as now.
- **Clear**: almost no tint, the most seen through it, with the text given a shadow so it reads over anything (a Mac).
- **Frosted**: today's frosted glass, calm over any wallpaper (a Mac).
- **Smoke**: glass tinted dark: Liquid Glass with a dark tint on macOS 26, frosted glass with one before it.
- **Paper**: cream cards and a serif for the titles, light by day and a warm dark at night; every head.
- **Solid**: black, one colour or a gradient, as now; the clearest to read; every head.

Windows can't blur what's behind a window and Linux can't either (both already say so for frosted glass), so there Clear
and Frosted aren't offered and Smoke is a dark solid; Windows 11's own Mica and Acrylic, which blur only the desktop
behind the app's own window, are looked at in Phase 0 as a stand-in.

**Motion**: the side pours out of its lip (its height grows from the lip's out, then its width), and a shelf's rows drip
in one after another; folding away pours back in. All of it is one function of time (`SideMotion.At(t)`, Sdk, tested), run
for the open and the fold only and never in between, so nothing costs anything while a side is still. The top panel takes
the same motion for its open and fold, picked in Settings ▸ Notch (`NotchMotion`: pour, slide, none), none while the system
asks for reduced motion.

## 4. More, beyond the edges

Each is its own piece, after the sides, and any can be left out:

- **Drop into any folder**: dragging a file, a rest over a folder in the Finder or Explorer opens its folders at the pointer,
  typing finds one at any depth, a new folder can be made mid-drag, and where that kind of file went last is offered first.
  A Mac (`IFileDrag` and the Finder's window under the pointer through Accessibility) and Windows (Explorer through UI
  Automation); Linux has no file manager that says what's under the pointer (a Reason).
- **Quick edits on a file**: a tap of a key with a file picked in the Finder or Explorer offers what can be done to it in
  place, always into a new file beside it: a picture cropped, converted, its background taken out, faces blurred, its text
  copied, several made into a collage; a video trimmed, joined, sped up, made a GIF, made smaller, its sound taken off; a PDF
  signed, combined, pages picked, made smaller, given a password, its text copied. Most of it is already Notcho's
  (the Converter, Capture's GIF maker, Scan's text, Shiny.DocumentConvert): this is a way to them.
- **Readings over the menu bar's own icons** (a Mac): resting on the battery, the sound, the clock, the Wi-Fi or what's
  playing shows a line about it, as the side's readings do.
- **A Dock app's windows** (a Mac): resting on its Dock icon shows every window it has, the minimised ones too, typing
  narrows them, a click brings one forward; dragging a file onto the icon and resting pours its windows out as places to
  drop it. Windows' taskbar does this itself (a Reason there); Linux's docks are the desktop's own.
- **Joined windows** (Snap): one window dragged onto another and let go joins them, moving and resizing together, in
  columns, a grid, a main window with a stack, or a bento of sizes; minimising one minimises the set, and it comes back
  joined. A set is saved by name and opened again from the side, the menu, a Deck key or the Assistant, its apps opened if
  they've quit, at their places and sizes. A Mac and Windows, as Snap is; Linux under Wayland can't move another app's
  windows (a Reason, as Snap's).

## Where each head goes without

- **Sides under Wayland**: Reason, with the other overlays: Wayland lets no app keep a window at an edge over the others.
- **Sides and the plate on Linux under X11**: built (Phase 5), untried on a screen.
- **Window sets and joined windows under Wayland**: Reason, as Snap's. On X11 they're built (`LinuxAppWindows`, EWMH).
- **Clear and Frosted on Windows and Linux**: Reason, as frosted glass is today.
- **The menu bar's items in a side, readings over the menu bar's icons, and a Dock app's windows on Windows and Linux**:
  Reason. They're the Mac's menu bar and Dock.

## Phases

0. **Find out** on a Mac (macOS 14, 15, 26, 27) and Windows 11: a window at the edge that takes the pointer without taking
   the keyboard; how near the edge a rest is heard beside the Dock's own reveal, Stage Manager's strip and Windows'
   Snap; whether Windows 11's Mica or Acrylic is worth offering for a side; how a dragged file is seen reaching the edge
   on each.
1. **The edge and one shelf**: `SideEdge`, the lip, opening and closing, the Landed shelf, on a Mac and Windows, with
   Settings ▸ Sides and its Get started step.
2. **The other shelves**: the File Tray, the menu bar's items, the readings, any tab, two shelves to an edge.
3. **Looks and motion**: the new looks for every surface, `SideMotion`, the top panel's motion.
4. **Beyond the edges**: joined windows and saved sets first (they put window sets in the side), then drop into any
   folder, quick edits, the menu bar's readings and the Dock's windows, each its own piece.
5. **Linux under X11**, with the plate.

## Where it's got to

**Phase 1 is built** (chip `sides`, see AGENTS.md's **Side notches**): `SideEdge` and `SideRest` in the SDK with their
tests, `ISideWindows` with `MacSideWindows` and `WindowsSideWindows`, `SideNotches` (the lips, the rest, the shortcuts, the
Deck keys, Esc, folding away, presentation mode and full screen), `ISideShelf` and Capture's Landed shelf, Settings ▸ Sides
and the Get started step `sides.opened`. Tested: the arithmetic and Landed's rules (`SideEdgeTests`, `SideRestTests`,
`LandedTests`). Built: the Mac head, and the Windows head (build and a NativeAOT publish for win-arm64 in the VM). Not yet
tried by hand on either: nothing here has been seen on a screen.

**Phase 2 is built**: the File Tray (`tray`), the readings (`readings`) and any tab (`tab.<id>`) as shelves, and two shelves to
an edge, the lip split into a pill for each half. Decided: the readings are the plate's own tiles (Settings ▸ Plate picks
and orders them), drawn as the plate draws them at its largest, rather than a second list of the closed notch's items; the
menu bar's hidden items are the Menu Bar tab in a side, rather than a shelf of its own with readings above (pick the
readings for the other half); a tab's shelf is offered for every tab that can be a desktop widget, as the same rules say
what lays out on its own. Since built: a file carried to the lip of a side that holds the tray opens it (the drag seen through
`IFileDrag`, a Mac's only, counted now so Keyboard and Mouse and the side can both watch), and a drop on the open side's
window is handed to its shelf (`ISideShelf.TakesFiles`, `Drop`: Shiny's file drop hears every MAUI window, the side's too). Tested:
`SideHalfTests`; the rest is views, untried on a screen.

**Phase 3 is built**: Clear, Smoke and Paper as fill kinds every surface's look can be (the closed notch, the panel and the
plate in Settings, with Liquid Glass, Frosted and Solid as they were), the sides' own look, `SideMotion` (the pour, the fold
and the rows, tested) for the sides, and the panel's Pour in Settings ▸ Notch. Decided: Paper is its warm dark only, a
gradient like card under a lamp, and its light cream while the system's appearance is light, with ink words and serif
titles; Clear's words have a soft shadow. Both come from `SurfaceText` (SDK), which dresses whatever a surface holds for
its fill as it's painted, and follows views added or recoloured later, so no view picks its colours for a look: the dark
palette's own colours become ink and paper, and accents stay (`PaperLookTests`). Untried on a screen: how a view that
sets a colour of its own outside the palette reads on cream. The panel's motion is Slide (the notch window's own morph, as it was) or Pour (that and the
rows dripping in), not a third "none": the morph is the head's and can't be left out from here. The desktop widgets keep
the panel's look rather than one of their own, which would be a setting more for little; the plate already has its own.
Windows' Mica and Acrylic stay as the shelf's backdrop on Windows (the plate's already), not offered as a look. Untried on
a screen, all of it.

**Phase 4, as far as it's gone**: window sets are built (chip `windowsets`, see AGENTS.md's **Window sets**): saved by a
name from a side, the Deck or Settings, opened again with each window where it was and the apps that have quit opened
first. Decided: a chip of its own rather than Snap's, as sets are a feature with their own settings, page, shelf and keys,
and Snap's own code is left to Snap (it only gains `IWindowSnapper.Windows()` and `SnapWindow.AppPath`); a shelf of their
own rather than a row at the top of whichever shelf is first, so an edge that wants them picks them; matched by each
window's place among its app's windows, as a window has no identity that lasts past its app quitting; frames in the head's
units, kept per computer. From the Assistant too (below). Tested: `WindowSetTests`. Untried on a screen: moving other apps' windows needs
Accessibility granted by hand.

**Joined windows and window sets everywhere are built**: every head has an `IAppWindows` (SDK: a Mac's and Windows' over
their snapper, with minimising through the window's Accessibility element or `ShowWindow`; Linux under X11's through EWMH's
client list, `_NET_MOVERESIZE_WINDOW` and `XIconifyWindow`), and `JoinedWindows` in the Window sets chip joins a window let
go over another's title, arranges them, keeps them together and minimises them together (AGENTS.md's **Window sets**).
The Assistant opens a set (`windowsets_list`, `windowsets_open`), and a saved set keeps which windows were joined. Decided:
the windows are looked at on a timer (every 50 ms while the button's held, 250 ms otherwise, and only while joining is on
or something's joined) rather than a Mac's `AXObserver` and Windows' `SetWinEventHook`, so the three heads are one code
and tested over a pretend desktop; a window joins by being let go over another's title band after half a second there,
not on any overlap, so an ordinary drag over a window never joins; joins last while Notcho runs and are kept only in a
saved set. Tested: `JoinRulesTests`, `JoinedWindowsTests`, `WindowSetTests`. Untried on a screen: whether the others keep
up with a drag at that pace without fighting the system's own dragging, and whether an app that refuses a size (a minimum)
sets the others off moving, need trying by hand.

**Readings over the menu bar's icons and a Dock app's windows are built** (chip `hover`, Settings ▸ Menu bar and Dock;
AGENTS.md's **Menu bar and Dock**): `MacDesktopIcons` finds Control Center's status items and the Dock's apps through
Accessibility, and `HoverService` shows a reading or the app's windows in the side notches' window after a rest. Decided: a
chip of its own, as neither is a side; the readings are from what Notcho already reads (the battery, the sound and its
device, the date and ISO week, the connection that reaches out with its address and speed, Now Playing), never the Wi-Fi
network's name, which macOS gives only with Location; typing to narrow an app's windows is left out, as the little window
never takes the keyboard and what's typed would go to the app in front (it lists at most twelve); files carried to an
app's icon and let go on its window are opened with the app, rather than each window being a place to drop. Tested:
`HoverRulesTests`, `HoverReadingTests`. Untried on a screen: whether Control Center's identifiers are the same on every
macOS from 14, and whether the Dock's icon frames move while it magnifies.

**Dropping into any folder and quick edits are built**, so every piece of Beyond the edges is (AGENTS.md's **Menu bar,
Dock and folders** and **Quick edits**). Dropping into any folder is the Hover chip's (a rest too): files carried and held
still over a Finder window or the desktop open its folders beside the pointer (`IDesktopIcons.FolderAt`, the element under
the pointer through Accessibility and the Finder's windows' targets through Apple events), held still on one opens its
folders, and let go on a row they're moved or copied there, never over a file. Quick edits is a chip of its own: a key
with files picked in the Finder or Explorer (`IFileSelection`: Apple events, and the shell's windows through generated COM)
offers at the pointer every drop target that wants them (`INotches.DropTargets`, so the Converter, the tray, sharing,
presenting, the Assistant and the rest, with nothing known of them) and a picture's text copied. Decided: quick edits are
what Notcho already does to a dropped file, rather than new editors (crop, trim, sign, a password): a new thing to do to a
file is a drop target, and is offered in both places; the results go where that feature puts them, not always beside the
file. Neither window takes the keyboard, so there's no typing to find a folder at any depth. Windows has no drop into any
folder yet (a Gap: it needs a drag seen in progress, and no `IFileDrag` there yet); Linux has neither (a Reason: no file
manager there says what's picked or what's under the pointer). Tested: `FolderDropTests`, `QuickEditRulesTests`. Untried:
all of it on a screen, the Finder's Automation prompt, and Explorer's selection with Windows 11's tabs.

**Phase 5 is built**: the sides and the plate on Linux under X11 (XWayland included, the default), `LinuxSideWindows` and
`LinuxPlateWindows`, registered only there, over `X11Desktop` (the pointer and its buttons, full screen from EWMH's active
window and its state, a window moved and sized at once, struts and a window's kind). Each lip is a plain GTK window drawn
with SkiaSharp as the edge light is, with an empty input region, no focus on map, kept above on every workspace; the shelf
and the plate are MAUI windows made frameless, kept from the keyboard as the notch's window is (`PanelKeyboard`), kept
above (the plate behind too), and placed again once mapped, as the window manager places a new window itself. Keep clear
makes the plate a dock window with `_NET_WM_STRUT_PARTIAL` (`PlateStruts`, tested), changed only by hiding it and showing
it again, as a window's kind is read as it's mapped. Decided: a band where two displays meet reserves nothing, as EWMH's
struts are measured from the whole desktop's edges and one there would reach across the other display; GTK's animations
switch is Linux's reduced motion. Built in the Ubuntu VM (a build, and a NativeAOT publish for linux-arm64); untried on a
screen: whether GNOME's Mutter keeps the struts of a dock window it didn't start with, and whether the lips stay above a
full-screen window's neighbours, need trying by hand.

**Builds after Phase 5**: the Core tests (3274, all passing), the Mac head and its NativeAOT build, the Windows head built
and published for win-arm64, and the Linux head built and published for linux-arm64 in the VMs, none with a warning of
their own naming a `Notcho.` type. The Windows VM couldn't try anything on a desktop (no one signed in), so everything
drawn on Windows is untried as well.

**Decided on the way**, where the words above were open or didn't fit the code:

- The sides are a chip of their own (`src/Chips/Notcho.Chips.Sides`), not Core's as the plate is: a chip gets its
  Settings page listed, its Get started step and its Deck keys with nothing added to Core, and Core still knows no shelf.
- The lip ignores the mouse, so it never takes a click meant for an app's scroll bar at the edge. It isn't dragged along
  the edge: Settings puts it near the top, in the middle or near the bottom (`SideNotchPlaces`, per display, a fraction).
  Dragging it can come with the looks, if it's missed.
- A rest counts beside the lip's span (24 points past either end), not anywhere along the edge: a maximised window's
  scroll bar lives at the right edge.
- Which display's edge: the displays picked (`SideNotchDisplays`, as the notch's, the primary alone when none), each edge
  turned on, where the display offers it. An edge half covered by another display keeps a side on its outer stretch.
- The Dock hidden on a side could come out on any display, so that edge has no side anywhere (a Mac); a taskbar on a side
  (Windows 10 only) takes that edge of its own display, or of every display when it hides.
- A side opened and folded away at the edge waits for the pointer to leave before a rest opens it again, and a button
  pressed at the edge does the same, so a window snapped there and let go doesn't open it.
- Esc comes through `IGlobalKey.WatchAll` while a side is out, as the Assistant's Screen does, since the shortcuts are
  none to start with; where keys can't be watched, the pointer leaving still folds it.
- Landed reads the capture folder each time it opens. In a folder that holds other things (the Desktop, where a Mac puts
  its screenshots, or the home folder, Documents, Downloads, Pictures), only files named as the system names captures (in
  English, French, Spanish and German) are taken, with Notcho's own latest always.
- **Move to the Trash after** a number of days is left out: AGENTS.md says what can't be made again is never taken by an
  automatic clean, and a screenshot can't be. It comes back only if that rule is changed for it on purpose.

**Still to do for Phase 1's Landed**, each its own piece:

- Dragging a file out into an app: Notcho has no drag source yet (the tray has none either); a head's piece, a Mac's
  `NSDraggingSource` and Windows' `DoDragDrop`.
- The keyboard on the shelf (arrows, Space for Quick Look, Return, ⌘C, ⌘⌫, ⇧- and ⌘-click, typing to find by name and by the
  words in the picture): the shelf's window never takes the keyboard now; it needs the panel's rule (`PanelMenu.LetType`,
  `IPlatformUi.AllowTyping`) for its own window.
- **Peek when something lands**, **Skip the system's thumbnail** and Downloads brought in.
- A tap of a key at the edge: which key is still open.

**Phase 0, as far as reading the code and the systems' documents goes** (the rest needs trying by hand):

- A window at the edge that takes the pointer without taking the keyboard: a borderless `NSWindow` (a Mac) and
  `WS_EX_NOACTIVATE` with `MA_NOACTIVATE` (Windows), as the plate already does; the lips take no pointer at all. To try:
  that a first click on the shelf's buttons acts with another app in front (the plate's tiles suggest it does), and that
  opening the shelf's MAUI window the first time doesn't bring Notcho forward.
- Beside the Dock's own reveal: there's no side on the Dock's edge at all, so they never meet. Stage Manager's strip is on
  the left: to try whether a rest at the left edge also brings the strip out (likely, with Stage Manager on: then the
  left side wants a longer rest, or the right edge). Windows' Snap is a drag with the button held, which never opens a side.
- Mica and Acrylic: the shelf's window already has `DesktopAcrylicBackdrop`, as the plate's does; whether it reads well
  beside the work is for Phase 3.
- A file dragged to the edge: a Mac sees it on the drag pasteboard (`IFileDrag`, Keyboard and Mouse's, its `Watch` counted
  now). Windows has no `IFileDrag` yet (a Gap already listed), so there a side is opened otherwise before a drop.

## Open questions

- Whether the side replaces the plate on a side edge or sits beside it: one edge can't hold both well. Not handled yet:
  both can be on one edge, the plate's reveal band under the lip.
- How the side and Keyboard and Mouse share an edge with another computer beyond it: likely the side gives the edge up.
  Not handled yet: a push there crosses before a rest can count, so the side is reached only by its shortcut.
- Whether the Landed shelf takes over Capture's tab's recent shots, so there's one place for them.
