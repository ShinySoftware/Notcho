# Plan: Plates

Everything Notcho keeps on an edge of the screen becomes a **plate**. The one at the top holds the notch and is always
there. The person makes it as wide as they like, up to the whole top of the screen, and adds other plates on other
edges. Clicking something on a plate opens its tab **from where it is**, not from the middle.

Follows `notcho-plate.md`, which built today's single plate. macOS, Windows and Linux.

Status: being built on the `plates` branch, macOS first. **Spike** marks a belief to check before building on it.

## Measured (macOS 27.3, a notched MacBook, December 2026)

- **Covering works.** A borderless panel at level 25, the menu bar's 39 points deep and edge to edge, covers it whole.
- **Reading menus is quick.** Titles and places took 7 to 20 ms, and one menu's items 30 ms at most, in eleven running
  apps (Finder, Rider, OneNote, Edge, Discord and others), without bringing any of them to the front.
- **The real menus open from underneath.** `AXPress` on a covered title opened the app's own menu in about 50 ms, below
  the plate and above it in level (101), under our title. The same covered or not, in Finder, Edge and Warp.
- **A press can be lost.** It returned success and opened nothing once on a first press in Warp, and once in six when going
  straight from an open menu to the next title. So `MacSystemMenus` looks for the menu's window, and presses again if
  there's none after 150 ms.
- **Something of the system's is drawn above us** while the screen is captured: a 28 point window at the far right, at
  the highest level there is, 3 points in from the edge. It's taken for the recording indicator. The plate keeps 34
  points clear there. To check by eye, with the microphone and camera too.
- **Long menus meet the camera.** Rider's end 12 points short of it, on an 1800 point wide display.

Not tried yet: full screen, Spaces, Stage Manager, a second display, and moving along the titles with the real mouse.

## The rules

1. **The notch comes first**, on every display, style and width, as it does now:
   - It's at the very top of the screen, it's the way to every tab, and nothing moves it, shrinks it, hides it or covers it.
   - Everything is laid out from it. Nothing is ever drawn in a Mac's camera, and each side has its own room beside it.
   - Where there's no camera it can still be dragged along the top, and its size settings still apply. The plate grows from
     wherever it is, so the two sides needn't match.
   - Popouts open on their own side of it. Decorations go round it.
   - Opening it, dropping files on it and the volume and brightness display work as they do today.
2. **A plate is as big as the person makes it.** If it covers something, it covers it. No measuring of what's beneath,
   no sharing modes, no refusing a size.
3. **What's covered can always be reached.** One gesture moves the plate aside (see **Stepping aside**).
4. **Two things are never covered or dropped**: the system's camera, microphone and screen recording indicators, and
   Notcho's own always-shown items (a meeting being recorded above all). Both tell people they're being heard or seen.

## The top plate

- Always there, can't be deleted, one on each display the notch is on.
- **Width**: dragged by its ends, or set in Settings, from just the notch to the full width. **Notch**, **Wide** and
  **Full** are stops along the way, not modes. Each display has its own.
- **Fills from the centre.** Widgets sit either side of the notch in order, the nearest mattering most. Always-shown
  items sit beside the notch and are never shrunk away or dropped.
- **Style**, on every platform and at every width: **Solid**, one black shape that popouts grow out of, or **Islands**, the
  black notch with a see-through pill round each group and popouts floating below them. Full, Wide and Islands in the
  designs are a width and a style, so any mix of the two can be picked, per display.
- **Still a notch.** On a solid plate it always dips a little below the rest, and with Islands it's the one black shape. On a Mac with a camera, the centre is the camera.
- Today's closed notch is this plate at its narrowest, so an update changes nothing until someone widens it.

## Other plates

- As many as wanted: bottom, left, right or floating, each with its own name, items, size, fill, display and window mode.
  Today's plate becomes the first of them, exactly where it was.
- One per edge per display, so they never stack. Floating ones have no limit.
- A plate at the top that isn't the notch's can't be made. Someone who has one now is offered its tiles on the top plate.
- The same item can be on several plates.

## Widgets

What goes on a plate is a **widget**: one feature, at a size, with a popout of its own. Today's notch items and plate
tiles are the same widgets drawn two ways, so they become one.

| Size | Shows | Weather | Music | CPU |
|---|---|---|---|---|
| **Small** | A symbol, or a number | Icon and temperature | Artwork | `23%` |
| **Medium** | The same with its words | And the high and low | And the title | And a sparkline |
| **Large** | Room to act | And the next hours | And the artist and buttons | And memory beside it |

- The size is chosen for each widget on each plate. Along the top it only changes the width, as the height is the menu
  bar's. On other plates it's the tile's width, at that plate's own thickness (today's `PlateSize`, a separate setting).
- A feature needn't have all three: a missing one falls back to the next smaller. Small starts as today's peek, and on
  the other plates Large starts as today's tile. The top plate is too shallow for those tiles (about 32 points against
  48 and up), so its Medium and Large are drawn for it, the most used widgets first.
- **When there isn't room, widgets shrink before they go**: the outermost from Large to Medium to Small, and only then
  off the plate. They grow back when there's room again.

**Popouts.** Clicking a widget opens its popout. It's the feature's tab unless the feature has a smaller one made for
it, with a button to open the whole tab. Most will never need one; Music, Weather, Timer and Calendar probably do.

**All Notchos** (today's All tabs) keeps plates from filling up. Every feature is there, searchable, on a plate or not,
so a plate only needs the few things worth seeing all day. It opens from the notch and has a widget of its own, and a
widget that didn't fit is listed first. From there a feature can be put on a plate. Its stored id doesn't change. A new
plate starts with four or five widgets, not everything.

## Opening something

**One open panel per display, which moves.** `NotchController` keeps its one panel and gains an anchor: the notch, or an
item on the top plate. `INotch` stays as it is, so chips that ask whether their tab is showing, or hold the panel open,
go on being right.

- **From the notch**: today's panel, with the strip and All Notchos. Songs, pairing and anything that opens by itself come
  from here too.
- **From a widget on the top plate**: its popout alone, under the widget, kept on screen near the ends. Resting on another
  item slides it along, as menus do.
- **From another plate**: its popout beside the widget, as the tab's desktop widget opens now.
- Dragged off by its header, it becomes a desktop widget. That's how to keep two open.
- Files dragged onto the top plate open the tray's drop targets under the pointer.

Shiny's notch window (`shinyorg/controls`) ignores `HorizontalPosition` on a display with a camera. It needs an anchor
that works there while the panel is open. That's made and released there first.

## What each system does

| | At the top today | A full top plate | What it covers |
|---|---|---|---|
| Windows | Nothing | An app bar on the top edge: maximized windows start below it. Auto-hide as a choice | Nothing |
| macOS | The menu bar | A window one level above the menu bar (25 over 24) | The app's menus, status items, the clock |
| GNOME | The top bar | An override-redirect X11 window drawn over it. **Spike** | Activities, the clock, the system menu |
| KDE, XFCE | Nothing, or a panel the person can move | A dock window that reserves the edge (`_NET_WM_STRUT_PARTIAL`) | A panel, if they left one there |

**Windows** is the simplest and the showcase. `WindowsPlateWindows` already makes app bars on any edge.

**macOS.** Measured on 27.2 for the menu bar's look: a window at 24 is behind the menu bar's text, one higher covers it.
The Mac goes on keeping windows out of the menu bar's band, so nothing has to be moved. A plate no deeper than the menu
bar needs no Accessibility to cover it. What it covers can be put back as items, each turned on if wanted:

- `AppMenu`: the Apple menu and the front app's menus. See **The Mac's left side**.
- `MenuBarExtras`: the status items, from the Menu Bar chip's list, pressed with `PressAsync`. Accessibility, and Screen
  Recording for their pictures.
- The clock, battery and volume are Notcho's own items already.

When the plate first grows over the menus, Settings offers to add these. It doesn't insist.

### The Mac's left side

The Menu Bar chip already runs the right side (hiding, showing and pressing status items). `AppMenu` does the left: the
Apple menu, the app's name, File, Edit and the rest, drawn by Notcho on the plate. The real ones can't be moved,
restyled or removed by another app, so they stay underneath, covered, and shortcuts such as ⌘S go on working.

It shows one of three ways, chosen in Settings:

- **All the menus**, in the plate's own look.
- **Just the app**: its icon and name, the menus one level down. This gives back most of the left side, and on a
  MacBook stops a long row of menus running into the camera.
- **Nothing**, with ⌥ to reach them.

Titles and places come from `AXMenuBar` (`MacAx`), read again when the front app changes, off the main thread, with its
time limit. Opening a menu, best first:

1. **The app's own menu.** With all the menus shown, each title is drawn exactly over the real one, and a click presses
   the real one (`AXPress`). The app's own menu should then open under our title, complete: ticks, shortcuts, recent files.
   **Spike**: that it opens above the plate, and that moving along to the next title still works.
2. **A copy.** With just the app shown, nothing lines up, so its menus are read and shown as an `NSMenu` under our
   item, and a pick presses the app's. Some apps fill in late or leave things out.
3. **Neither**: an app that doesn't answer gets the plate stepped aside, and its real menus.

Needs Accessibility. Without it the left side is just covered, and Settings says what allowing it would add.

### The Menu Bar page, built in

Menu Bar is a page, a tab and a look of its own today, because it was about Apple's bar. With a plate there, it's about
ours, so a person sets it up as part of the top plate and never has to know there were two features:

| Menu Bar today | With the top plate |
|---|---|
| Colour, gradient, glass, presets, border, shadow | The plate's own look, on every platform. The presets come across |
| Shapes: Full, Rounded, Split, Fit | Solid or Islands, at any width. Fit is what Islands does |
| Hide items, always hide items, the arrow | `MenuBarExtras`, a widget: which status items are on the plate, and the rest in its popout |
| The tab listing every item | That popout |
| The key that shows hidden items | Opens the popout |
| Space between items | Only for Apple's own bar |

- **It stays a chip.** Core still never references one: the widgets come from the Menu Bar chip like any other, and what it
  adds to the top plate's settings comes through an interface in the SDK. Its ids and stored settings keep their names.
- **A narrow plate leaves Apple's bar showing**, so hiding, spacing and the look go on working on it as they do now. They
  show in Settings only then. The look has nothing to draw once the plate covers it, and stops.
- **The dividers come out while it's covered.** A status item macOS has dropped can't be read or pressed, so behind the
  plate as many as possible should be there. On a MacBook some may still not fit beside the camera: those can't be
  offered, and the popout says so, as the tab does today.
- **Pictures** of the items are taken when the popout opens, not on a timer, as taking them shows the recording
  indicator.

**GNOME.** The notch sits *below* the top bar today, because the notch window is placed in the work area. Rule 1 says
the top of the screen, so this is worth fixing even without wide plates. If drawing over the bar fails, a small GNOME
extension that hides the bar is the fallback: dependable, but installed separately and kept up with each release.

**Wayland** goes through XWayland, as the notch does. **Spike**: that the window goes over the bar, and struts hold.

## Stepping aside

- Hold ⌥ (Alt on Windows and Linux) with the pointer on the top plate and it shrinks to the notch until the pointer
  leaves the top. The same from a global key, for anyone not using a mouse.
- Full screen and presentation mode: the top plate goes to its narrowest, as the closed notch is now. Other plates go
  away, as now.
- Quitting, or anything failing, leaves the notch or nothing. No system setting is changed, so there's nothing to undo.

## Decorations

Today the closed notch wears a trim (`INotchDressing`), and strips along the edges of the desktop hang lights and the
rest (`IScreenDecor`), the top one from just under the menu bar. A plate changes both:

- **The plate is what things hang from.** The top strip starts at the plate's bottom edge and follows it: round the notch
  where it dips, and from pill to pill with Islands. On a narrow plate it runs either side of the notch, as now.
- **The plate wears the trim, not just the notch.** Fur, melting cheese or frost along the whole bottom edge of a solid
  plate, or of each island. The notch keeps the fancier piece (the hat), as it's still the star.
- **Never under the words.** The trim has the few points below the widgets (about 6 of a 39 point plate) and no more;
  the notch's dip can take deeper. It never hangs out of the plate over an app's window. What hangs lower is the strips',
  behind windows unless Always on top is on.
- **Other plates** can wear something too: snow settled along the top of one at the bottom. Off the edges, not over tiles.
- **Corners** (holly, cobwebs, chips) start below a full width plate, and stay at the top of the screen beside a narrow one.
- **Popouts aren't dressed**, and open over the decorations.
- **Attention beats dress.** Uptime's red still shows on the notch, over whatever it wears.
- **Presentation mode** takes it all away, as now.

The decorations' cost rules hold. A trim is one picture, drawn once per width, style and theme. Nothing in a plate's
window blinks or moves: the lights stay in the strips, where that's been measured. `INotchDressing` grows to say which part
it's dressing (the notch, a plate's edge, an island), and one that only knows the notch goes on dressing only that.
`DecorLayout.Strips` is given the plate's outline, and keeps its tests.

The trim is the Decorations chip's, so each theme needs a full width version of what it draws for the notch. Holiday and
Notcho first; a theme without one dresses the notch only.

## In the code

| Piece | Where | What it does |
|---|---|---|
| `Plate` (record) | `Notcho.Core/Services` | One plate: an id, its edge, display, size, items, fill, window mode. Stored one line each in `Plates` |
| `PlateLayout` | `Notcho.Core/Services` | Grows the top plate's sums: filling from the centre, what drops first, where a panel hangs |
| `NotchoPlates` | `Notcho.Core/Services` | Today's `NotchoPlate`, for a list of them: one host each for the window, ticking and hiding |
| `TopPlateView` | `Notcho.Core/Views` | Either side of the notch, at its height. A side is rebuilt on its own when its items change |
| `NotchItem.Widget(kit, size)` | SDK | One widget at a size (`WidgetSize`), falling back to `Peek(kit)` and `Plate(kit)` until a feature has its own |
| `NotchItem.Popout(host)` | SDK | A smaller view than the tab, for a feature that has one; null opens the tab |
| `IPlateWindows` | Core, the heads | Several windows, a level over the menu bar, and a Linux one |
| `ISystemMenus` | SDK, Mac head | The front app's menus for `AppMenu`: titles and places, pressing one, reading one |

**Settings ▸ Plates**: a picture of the screen with its plates. Pick one to change its items, or **+** to add one. It takes
over Settings ▸ Plate and the closed notch's items in Settings ▸ Notch. Plates' places and sizes are this computer's;
items and fills sync. `PlateOn`, `PlateItems`, `PeekItems` and the rest are read once to make the first plates and never
renamed.

## Phases

0. **Spikes**: macOS, a full width window over the menu bar with the indicators, Spaces, Stage Manager and full screen,
   and an app's real menus pressed from under it, then copied (Finder, Safari, an Electron app, Office). GNOME, a window over the top bar.
   The AppKit head rebuilding one side of a wide window.
1. **The panel under the icon** (built on the Mac): each part of today's notch drops down a popout of its own, or its tab, under
   itself. Two windows a display rather than one that moves, so the notch stays where it is and goes on ticking. They're
   drawn as one shape (`PopoutJoin`): square where they meet, curved where one reaches past the other, the popout unrolling
   out of the notch and back up into it. Windows and Linux compile against it and are untried.
2. **A wide top plate** (built on the Mac): filling from the centre, widgets at three sizes, All Notchos, widths up to Full, Solid and
   Islands, stepping aside with ⌥, all in Settings ▸ Plate. Medium and Large are drawn for Music, Weather, the readings, World
   clock and (Medium) Clock, Battery, Keep Awake and the volume; the rest are Small. The ends
   drag, a shortcut moves it aside too, files dropped on it go to the tray, and widgets that didn't fit are first in All
   Notchos. The drag, the shortcut's real key, ⌥ and file drops still need trying by hand.
3. **The Mac's two sides** (built): `AppMenu` on the left, `MenuBarExtras` on the right. While a plate covers the menu bar
   whole, Menu Bar takes its dividers out, its look draws nothing, its key opens the items in the notch, and its page shows
   only the key with a way to Settings ▸ Plate; all of it comes back as the plate narrows. The look's presets haven't moved
   into the plate's fill: the plate has the notch's fills already.
4. **Windows Full** (built, tried in a VM at 200%): the app bar at full width, given back when narrowed or closed, and by
   Explorer when Notcho is killed; the region at the window's scale; the notch in front, at the very top. Untried: clicks and
   popouts (the VM had no input), auto-hide taskbars, several monitors and mixed scales, a real PC.
5. **Several plates** (built): today's plate is the first, its settings unchanged; added plates are a synced line each and a
   line of this computer's, with one docked plate an edge and none new at the top. Settings ▸ Plate stays one page with a
   plate picker rather than the picture of the screen, which can come later.
6. **Linux** (built for GNOME, tried headless on GNOME Shell 50 under XWayland): the plate under the top bar, a strut at full
   width with the plate and notch as dock windows, Islands, narrowing. Untried: typing in the notch while it's a dock window,
   KDE and XFCE, clicks and popouts, a real Wayland session (there's no plate there, as for the other overlays).
7. **Decorations** (built): the trim along the top plate and each island, the strips hanging from the work area (so from the
   plate's band), Windows laying them out again as the work area changes, snow along the top of other plates for Holiday
   and Winter. The strips don't follow the islands' outline.
8. **Words** (built): three languages for every string, Get started's **Widen the notch** (`core.top-plate`, with no `New`
   yet: it's for the release to say), the README's Notcho Plate, the guide's plate page. The website's pages and release
   notes wait for the version it ships in.
9. **The plate as the menu bar** (built, Mac): Settings ▸ Plate ▸ **Be the menu bar** sets the plate up whole and has
   macOS hide its own menu bar while Notcho runs, put back at quit. A push up past the plate brings macOS's down; windows
   are kept clear of the plate. Tried: hiding and putting back through a quit and a start, the menus laid out and opened
   with the bar away (macOS brings its bar out for an open menu). Untried: the push by hand, a window moved down by hand,
   a second display, macOS's full-screen apps with the bar hidden.
10. **One bar** (built, Mac): a solid plate the whole width holds the closed notch itself, drawn in its middle, so the top
   is one surface with no seam (`TopPlateLayout.HoldsNotch`, `TopPlate.ShowNotch`). Hovering and clicking it there act as on
   the notch. The notch's own window is off screen until the open panel or the volume shows: it comes back as the closed
   notch, grows into the panel, and folds back before it goes. Aside, full screen, narrower or in islands, the notch is
   in its own window again. Tried through DevFlow: open and fold, a part's popout, aside and back, narrowing and widening.
   Untried: hover by hand, file drops on the notch, the volume, a tour, Windows and Linux.

## Risks

- **The indicators.** If macOS draws them under our window, Full stops short of their corner. That's the one size limit.
- **macOS changes the menu bar** often. Covering it depends on one window level; only phase 3 depends on more.
- **Menus through Accessibility** are only as good as each app: some answer slowly or fill in late. ⌥ is the way round.
- **⌃F2 and VoiceOver** go to the real menu bar, now covered. The plate steps aside for them if that can be noticed.
- **The top edge** is used for hot corners and Snap's drags. Both need trying, Notcho's own Snap first.
- **GNOME's clock** opens its notifications. Covered, that's Super+V.

## Testing

`PlateLayoutTests`: widths from notch to full, with and without a camera, what shrinks and then drops first, always-shown items never
dropping, panels kept on screen. Several plates over a fake `IPlateWindows`. An existing plate and closed notch
unchanged by the update. By hand: a notched MacBook with a monitor, Windows 11 on two scales, GNOME and KDE.

## To decide

1. **New installs on Windows**: Wide, with Full offered in setup (recommended), or Full from the start.
