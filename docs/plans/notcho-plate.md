# Plan: the Notcho Plate

The notch is a small place: a wing either side of the camera, at the camera's height, so everything on it is a symbol
and a number. The **Notcho Plate** is a bar docked along the bottom of the screen, above the Dock (macOS) or the
taskbar (Windows), where the same things get room: the album art at a size you can see, with the title and buttons
beside it; the weather with its high and low and the next few hours; a game's score with the clock; CPU as a line, not
just a percentage. Clicking a tile opens that tab's desktop widget above it.

It's off until turned on in Settings ▸ Plate, and independent of the notch: notch only, plate only, or both. The notch
is left exactly as it is.

macOS and Windows only. Linux doesn't get the plate: Settings ▸ Plate isn't shown there.

The model is CoolDock (cooldock.app), a second dock of widgets for macOS. What Notcho takes from it: a glass bar of
tiles, placement above the system dock or revealed at the edge, click for more, hover for a label, right-click for
options. What it leaves: app icons, folders, profiles and the dozens of third-party widgets. The plate shows Notcho's
own things.

## Status (December 2026)

Built for macOS and Windows: Phases 1 to 4 and 6, and the README part of Phase 7. Phase 5 (editing on the plate) is
partly built: the tiles are turned on and ordered in Settings ▸ Plate, not on the plate itself.

- **Core:** `PlateLayout` (tested in `PlateLayoutTests`), `PeekReader` (pulled out of `NotchController`, which now asks
  it), `PlateItem` / `PlateItemInfo`, `PlateView` with its tiles, `PlateHistory` for the sparklines, `NotchoPlate`,
  `DesktopWidgets.OpenFromPlate`, the settings, Settings ▸ Plate, and strings in English, French and Spanish.
- **macOS:** `MacPlateWindows` (a borderless window, so it never takes the keyboard, at the Dock's level less one, or
  above the desktop's icons) and `MacWindowKeeper` (Accessibility observers that move other apps' windows out of the
  band once they settle). Tried on this Mac: above the Dock (8 points above it, centred), Reveal hiding it, Floating
  with its grip, Large, the frosted fill, and a tile opening its widget centred above it and put away by the next
  click. Not tried yet: the keeper (a debug build has no Accessibility), and Reveal bringing the plate up (it needs the
  real pointer on the edge; the geometry is tested).
- **Windows:** `WindowsPlateWindows` (no frame, `WS_EX_NOACTIVATE`, topmost or held at the bottom, a bottom app bar for
  Keep clear, removed at quit and on a crash) and `Present` / `Rest` on `WindowsDesktopWidgetWindows`. **Not built or
  run on Windows yet**: the head can't build on a Mac (WinUI's XAML compiler and the manifest tool are Windows only).
- **Differences from the plan:** no right-click menus or dragging tiles on the plate yet (Settings has the list, with up
  and down, and the gear opens it); network in and out are a tile each; Mute is a volume tile that mutes when clicked;
  Inbox opens the Code tab, where the notifications are; a meeting tile has no Join (calendar items don't carry a
  link); Esc doesn't put a widget away (clicking elsewhere or on the tile does).
- DevFlow actions `plate-on`, `plate-state`, `plate-set`, `plate-items` and `plate-open-tile` are written, but this
  DevFlow agent didn't answer action calls in this session, so the plate was driven through Settings instead.

## What it looks like

- **The bar.** A rounded plate (corner radius 18) centred along the bottom of the screen, as wide as its tiles need and
  never wider than the screen less a margin; past that it scrolls. Three sizes: **Small** (48 high), **Medium** (64,
  the default) and **Large** (80), which scale the tiles and the gaps. Its surface is one of the notch's fills
  (`NotchFill`): frosted glass by default, Black, or the open notch's colour, so it matches the notch.
- **Tiles.** Each item is a tile on the plate, in the order set in Settings: a rounded inner card (or flat on the plate,
  **Tile backgrounds** off), with the item's colour as an accent. A tile is as wide as what it shows; a Large plate
  shows more on the same tile (a second line, a longer sparkline).
- **Hover** a tile: its name in a small label above it, and any buttons it keeps out of the way (a recording's Stop).
- **Click** a tile: the tab's **desktop widget** opens above the plate, centred on the tile, its bottom a gap (8) above
  the plate's top and kept on screen. It's the same widget Settings ▸ Tabs puts on the desktop (`DesktopWidgets`),
  opened from the plate: clicking the tile again, clicking elsewhere or pressing Esc puts it away, and dragging it by
  its header leaves it on the desktop as an ordinary widget (turned on in Settings ▸ Tabs, where it was dropped). A tab
  that's already a widget on the desktop just comes to the front. Tabs that can't be widgets (Tray, Converter,
  Capture, Mirror, Prompter, Deck, AirPlay; `TabFactory.CanBeWidget`) open in the notch instead. A tile with no tab of
  its own (Mute, Keep Awake) acts instead: click toggles it.
- **Right-click** a tile: **Open in the notch**, **Take off the plate**, **Plate settings…**.
- **Edit.** Right-click the plate's background: **Edit tiles**, where tiles wiggle and drag to reorder, with a ⊕ at the
  end that lists what isn't on it. Settings ▸ Plate has the same list for anyone who'd rather not drag (Phase 4).

### The tiles

The plate has its own ordered list (`AppSettings.PlateItems`), apart from the notch's: it starts as the notch's items
in the notch's order plus Keep Awake, Timer / meeting and Clock, so turning the plate on shows something straight away,
and from then on the two are set separately. Every closed-notch item (`PeekItem`) has a tile, plus a few new ones.
Bigger details is the point of each:

| Tile | In the notch | On the plate | Click |
|---|---|---|---|
| Music | Artwork and bars | Artwork (40), title and artist, previous / play / next, a thin position line | Now Playing widget |
| Weather | Icon and temperature | Icon, temperature, high and low, the next four hours as small icons | Weather widget |
| Sports | Logos and score | Both logos, score, period and clock, the league | Sports widget |
| CPU, GPU, Memory | `CPU 23%` | Percentage with a sparkline of the last minute | System widget |
| Network in / out, Disk read / write | A rate | Rate with a sparkline; in and out share one tile when both are on | System widget |
| Voice recording | Length | Length, a level meter, **Stop** | Notes widget |
| Screen recording | Seconds left or length | The same, with **Stop** | Capture, in the notch |
| Teleprompter | Symbol | Play / pause, speed, how far through | Teleprompter, in the notch |
| Builds | A tick or a spinner | The newest run's repo and workflow, its state, how many are running | Code widget |
| Inbox | Unread count | Count and the newest item's title | Feed widget |
| Tasks | Count | Count and the next task due | Tasks widget |
| Tray | File count | Count, and a drop target: drop files on the tile to tray them | Tray, in the notch |
| Stock | Symbol and change | Symbol, price, change, a sparkline of the day | Stocks widget |
| Mute | A crossed speaker | Microphone on or off | Toggles it |
| Battery | Percentage | Percentage, charging, time left | System widget |
| Share | People and speed | People, speed and which way, the link's state | Share widget |
| Keep Awake (new) | A cup | A cup and the time left, or **Off** | Toggles it (long-press: the Keep Awake widget) |
| Timer / meeting (new) | Countdown or meeting | Countdown with pause; or the meeting's title and time with **Join** when it has a link | Timer or Calendar widget |
| Clock (new) | | Time and date; a second time zone if asked | Calendar widget |
| Tab launchers (new) | | Your strip favourites as icons, at the plate's end | That tab's widget |

The badges the notch shows on its own (Deck Remote, a Whisper model downloading, AirPlay) show on the plate too, at the
right, whatever's turned on, as they do in the notch.

## Where it sits

Settings ▸ Plate ▸ **Position**, as cards like CoolDock's layout scenarios:

- **Above the Dock** (default): always there, its bottom a gap (8) above the top of the system dock or taskbar. When
  the system dock auto-hides, above the screen's bottom edge, clear of the dock's hot zone.
- **Reveal at the bottom**: hidden until the pointer rests on the bottom edge (or, when the system dock also hides
  there, a band just above its trigger), then slides up; slides away when the pointer leaves it and no widget it
  opened is showing. **Show delay** and **Hide delay**.
- **Floating**: always there, dragged anywhere by its background, remembered per display.

Settings ▸ Plate ▸ **Windows**, how the plate and app windows share the screen:

- **Keep windows clear of it** (default): the plate's band is reserved, as the taskbar's is. Maximized and newly placed
  windows stop above it, and the plate is above app windows.
- **Always on top**: nothing reserved; the plate floats over app windows, which can go underneath it.
- **Behind apps**: nothing reserved; the plate sits just above the desktop, like a desktop widget, and app windows cover
  it. Click the desktop (or show it) to reach it.

**Keep windows clear of it** only applies to **Above the Dock**; with **Reveal** or **Floating** it acts as **Always on
top**, as a band that comes and goes (or moves) can't be reserved.

Also: **Hide in full screen** (on by default), and **Display**: the primary display, the notch's displays, or a picked
one.

The plate never covers the system dock or taskbar and never moves it or changes its settings. It reads where it is and
goes above.

## What each platform offers

| | macOS | Windows |
|---|---|---|
| The window | `NSPanel`, non-activating, borderless, clear, on every Space (`CanJoinAllSpaces`, `Stationary`, not `FullScreenAuxiliary`). Its level follows the Windows setting: above app windows and below the Dock and menus (Keep clear, Always on top), or one above the desktop's icons as a desktop widget's (Behind apps) | A WinUI window with no frame, `WS_EX_TOOLWINDOW` and `WS_EX_NOACTIVATE`, acrylic and DWM's rounding as the desktop widgets have. Topmost (Keep clear, Always on top), or held at the bottom of the stack as a desktop widget is (Behind apps) |
| Where the system dock is | `NSScreen.VisibleFrame` against `Frame` (the Dock's side and size when shown), and `com.apple.dock` `orientation` and `autohide` | `SHAppBarMessage(ABM_GETTASKBARPOS)` and `ABM_GETSTATE` for auto-hide; per monitor, the monitor's work area |
| Keeping windows clear | No public way to reserve space. With Accessibility, windows that would overlap the band are moved and sized out of it when they open, move or resize (`AXObserver` on window created / moved / resized, then `kAXPositionAttribute` and `kAXSizeAttribute`), and a window zoomed to fill the screen is fitted to the area above the plate. Without Accessibility, Settings asks for it and the plate acts as **Always on top** until it's given | Register as an app bar (`ABM_NEW`, `ABM_QUERYPOS`, `ABM_SETPOS` at `ABE_BOTTOM`): Windows stacks it above the taskbar and shrinks the work area, and maximized windows stop above it |
| The pointer at the edge (Reveal) | `NSEvent.MouseLocation` read on a timer while hidden (no permission), or a one-pixel tracking panel at the edge | A one-pixel topmost window at the edge, or `GetCursorPos` on a timer |
| Full screen | The active Space being full screen (the panel isn't `FullScreenAuxiliary`, so it isn't drawn there) | `ABN_FULLSCREENAPP` while it's an app bar; otherwise `SHQueryUserNotificationState` (`QUNS_BUSY`, `QUNS_RUNNING_D3D_FULL_SCREEN`) |

## Decided

1. **Clicking a tile opens the tab's desktop widget** above it (see What it looks like), not a card of the plate's own.
2. **Three window modes**: Keep windows clear of it (the default), Always on top, Behind apps.
3. **Not on Linux.** The GTK head registers no `IPlateWindows`, so Settings ▸ Plate isn't shown.
4. **The plate keeps its own list** of tiles, apart from the notch's `PeekItems`.
5. **The notch is left as it is** with the plate on: its items and behaviour don't change.

6. **Keeping windows clear on macOS** moves other apps' windows out of the band with Accessibility, and acts as Always
   on top (saying so in Settings, with a button that asks for the permission) until it's given.

## Where it goes in the code

| Piece | Where | What it does |
|---|---|---|
| `PlateItem`, `PlateItemInfo` | `Notcho.Core/Views/PlateView.cs` | The tiles: each `PeekItem`, plus `KeepAwake`, `Timer`, `Clock`, `Launchers`. Name, symbol, colour, and the tab a click opens (null for a toggle) |
| `PeekReader` | `Notcho.Core/Services`, `[Singleton]` | What `NotchController.PeekStatus` builds today (recording, builds, unread, tasks, tray, stock, battery, share, the badges), pulled out so the notch and the plate read the same thing. Each notch keeps only what's per display; what it shows doesn't change |
| `PlateView` | `Notcho.Core/Views` | The bar: the tiles in order, scrolling past the screen's width, hover labels, and a `Key` like `PeekKey` that rebuilds it when what it shows changes. `ILiveView`, ticked every second for readings, lengths and the clock |
| `PlateTiles` | `Notcho.Core/Views` | One builder per tile, at a size (Small, Medium, Large). Sparklines from `SystemStatsService`'s history and `StocksService`'s day |
| `DesktopWidgets` | `Notcho.Core/Services` | Gains `OpenFromPlate(tab, anchor)`: opens the tab's widget (or brings an open one forward) with its bottom centre at a point on screen, kept on screen, and closes it when put away unless it was dragged off, which turns it on in `AppSettings.DesktopWidgets` where it was left. `IDesktopWidgetWindows` gains `BringToFront` and a dragged event |
| `NotchoPlate` | `Notcho.Core/Services`, `[Singleton]` | Like `DesktopWidgets`: opens the plate when turned on and closes it when off, follows Settings and displays coming and going, ticks it, places it from `IPlateWindows`, opens widgets from tiles, runs Reveal's show and hide, and hides it in full screen |
| `PlateLayout` | `Notcho.Core/Services` | The geometry, apart from the platform so it's tested: the plate's frame from the screen, the system dock's frame and auto-hide, position and size; a widget's frame from the tile's (kept on screen); the reveal band; clamping a floating plate back onto a display; which window mode applies (Keep clear falls back to Always on top for Reveal, Floating, or no permission) |
| `IPlateWindows` | `Notcho.Core/Platform` | macOS and Windows only: `Configure(window, mode)`, `GetDockArea(display)` (the system dock's edge, frame and whether it hides), `SetFrame(window, rect)`, `Reserve(window, rect)` and `Release(window)`, `CanReserve` (false on a Mac without Accessibility) and `AskToReserve()`, `PointerAtEdge`, `IsFullScreen(display)` |
| Settings | `AppSettings` | `PlateOn`, `PlateItems`, `PlatePosition`, `PlateWindows` (KeepClear, OnTop, Behind), `PlateSize`, `PlateFill`, `PlateTileBackgrounds`, `PlateDisplay`, `PlateShowDelay`, `PlateHideDelay`, `PlateHideInFullScreen`, `PlateFloatingPositions` |
| Settings ▸ Plate | `Notcho.Core/SettingsPage.Plate.cs` | Shown only with an `IPlateWindows`: on, position cards, window mode (with the Accessibility line on a Mac), size, fill, tiles list (on / off and order), display, the rest |
| macOS | `Notcho/Platform/MacPlateWindows.cs`, `Notcho/Platform/MacWindowKeeper.cs` | The `NSPanel` set up from the MAUI window (as `MacDesktopWidgetWindows` does), the Dock from `VisibleFrame` and `com.apple.dock`, the edge poll. `MacWindowKeeper`: the Accessibility observers that move other apps' windows out of the band, started only while Keep clear is in effect |
| Windows | `Notcho.Windows/Platform/WindowsPlateWindows.cs` | The window styles, the taskbar through `SHAppBarMessage`, registering as an app bar (and `ABM_REMOVE` on close and at quit), `ABN_POSCHANGED` and `ABN_FULLSCREENAPP` through the window's subclass |
| DevFlow | `src/Notcho/DevFlowActions.cs` | `plate-on`, `plate-off`, `plate-state` (frame, mode in effect, tiles, the dock area read), `plate-open-widget` |
| Strings | `.resx` beside each, English, French and Spanish | |

## Phases

0. **Spikes**, each a throwaway:
   - macOS: an `NSPanel` from a MAUI window at each level: above app windows and below the Dock, and above the desktop's
     icons; not over full-screen apps; not taking focus when clicked, with a click on a tile still reaching the MAUI
     view. And the window keeper: move a Safari and a Finder window out of the band, and fit a zoomed window above it.
   - Windows: register a borderless WinUI window as a bottom app bar on Windows 11, with the taskbar shown and
     auto-hidden, on two monitors; check maximized windows stop above it and what's left after a crash (Explorer keeps
     dead app bars' space until it restarts, see Risks).
1. **Core**: `PeekReader` out of `NotchController` (the notch unchanged, checked against screenshots), `PlateItem`,
   `PlateLayout` with its tests, `DesktopWidgets.OpenFromPlate`, settings, a fake `IPlateWindows`.
2. **macOS plate**: **Above the Dock**, Always on top and Behind apps, the tiles at Medium, click for the widget,
   Settings ▸ Plate (on, display, size, fill, window mode, tiles on and off). DevFlow actions.
3. **macOS Keep clear**: the window keeper, the Accessibility line in Settings, falling back to Always on top.
4. **macOS Reveal and Floating**, hide in full screen, delays.
5. **Edit**: reorder by dragging on the plate and in Settings, the ⊕ list, right-click menus, drop files on Tray.
6. **Windows**: the window, the taskbar, the three modes (the app bar for Keep clear), Reveal and Floating.
7. **Words**: README (a Plate section, and a line in Peek pointing to it), the website's card and demo, release notes,
   the "New! … in X.Y" sticker.

## Risks

- **Two docks fighting.** If the plate's reveal band and the system dock's overlap, neither can be reached. When the
  system dock auto-hides at the bottom, the plate's band goes above the dock's trigger, as CoolDock does (20 to 40
  points up), and the plate never moves the system dock or changes its settings.
- **The Dock on the side.** With the macOS Dock on the left or right, or the Windows taskbar at the top, the plate still
  goes at the bottom, its width the screen's less the Dock's.
- **Moving other apps' windows on macOS.** Some windows refuse a size (fixed-size dialogs, some Electron apps); those
  are moved up rather than shrunk, and left alone if they can't be. Windows in full screen, on other Spaces, sheets and
  panels aren't touched. The keeper stops the moment the mode changes or the plate is turned off, and puts nothing back
  (as a taskbar wouldn't).
- **Dead app bars on Windows.** If Notcho dies without `ABM_REMOVE`, Explorer keeps the space reserved until it
  restarts. Notcho removes its app bar at quit and on an unhandled exception, and checks the work area at start for a
  leftover.
- **Focus.** A plate that takes focus when clicked would pull focus from the app in front (and close menus). It's
  non-activating; only a widget it opens takes focus, for tabs that type (Calculator, Notes).
- **A busy timer.** Readings, sparklines and a clock tick every second on a window that's always there; tiles that
  don't change aren't rebuilt (the same `Key` approach as the notch), and nothing ticks while the plate is hidden.

## Testing

- `PlateLayoutTests`: the plate's frame against docks at the bottom, left, right and hidden, three sizes, narrow screens
  (scrolling), a widget kept on screen near the edges, the reveal band above an auto-hiding dock, a floating plate on a
  display that's gone, and the window mode in effect for each position and permission.
- `NotchoPlate` against a fake `IPlateWindows`: on and off, display changes, a widget opening, putting away and being
  dragged off, Reveal's show and hide.
- `PeekReader`: the notch's peek is the same before and after it moves (screenshots through DevFlow).
- By hand: a Mac with the Dock shown, hidden and on a side, with and without an external monitor, with and without
  Accessibility; Windows 11 with the taskbar shown, auto-hidden and on two monitors.
