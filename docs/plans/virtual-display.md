# Plan: Virtual displays in the Display tab

The Display tab gets a way to add a display that isn't there: a virtual monitor at a size you pick, which the system
treats like one plugged in. Two uses, on macOS, Windows and Linux alike:

1. **Shown in a window**: the virtual display is drawn live in a Notcho window, as DeskPad does. Share that one window
   in Zoom or Teams and the audience sees a clean 1920 × 1080 desktop, whatever your real monitors are; drag the apps
   you want to show onto it.
2. **Extra workspace**: the display simply exists, at the size you chose, as BetterDisplay's virtual screens do. Use it
   for Sidecar, AirPlay or screen sharing to another computer, a headless Mac, or a resolution your monitor doesn't
   offer.

Presentation mode and recording a fixed canvas aren't part of this plan, but both fall out of it later: a virtual
display is a monitor like any other to the Capture tab, and a presentation profile could add one the way it sets
resolutions.

## Status (December 2026)

Phases 1 to 3 are built for macOS, view only: `IVirtualDisplays` and `IVirtualDisplayWindow`, `VirtualDisplayPlan`
(tested), `VirtualDisplayService`, the Display tab's Virtual cards and Add card, Bring Back at Start, `MacVirtualDisplays`
(the private classes through `objc_msgSend`, from .NET inside Notcho.app) and `MacVirtualDisplayWindow`
(ScreenCaptureKit into a sample buffer layer), and DevFlow actions `virtual-display-add`, `-resize`, `-remove`,
`-window` and `-state`. Tried on this Mac: add, resize (plain to HiDPI to 2560 × 1440), remove, gone when Notcho quits
and back when it starts.

Learned while building: **macOS remembers a display's mode by vendor, product and serial**, and a remembered mode wins
over the one asked for (serial 1 made plain, then HiDPI, came back plain, even after being removed). So the serial macOS
sees carries the size too (`MacVirtualDisplays.SystemSerial`): each size of each display keeps its own arrangement and
mode. The pointer (Phase 3b) is built: a ⌘-click on the window's picture puts the pointer on that spot of the display,
and a window dragged by its title bar over the picture is moved onto the display. **Still not built: Custom sizes, and
the Deck key to add or remove one (Phase 7).** The window's
capture is untested on a build with Screen Recording allowed (Debug builds lose it at every rebuild).

**Windows and Linux (Phases 4 to 6) are built, and untried**: neither head can run on the Mac they were written on
(the Windows files are type-checked in a scratch project against the SDK and MAUI; the Linux head builds). Decisions 1
and 2 are made: the Virtual Display Driver, bundled, installed on demand. What was built:

- **SDK**: `IVirtualDisplays` is async (`CreateAsync`, `RemoveAsync`, `ResizeAsync` in place where it can), with
  `SetupNeeded`/`InstallAsync`, `OutlivesNotcho`, `ListedAsMonitor`, `RemoveLeftoversAsync`, `Note` and `Ended`, all
  defaulted so the Mac only gained two one-line wrappers. `VirtualDisplayAbilities.MaxCount` (Windows: 4).
- **Service and plan**: one change at a time; `VirtualDisplayRestore` (never backed up or synced) records the ones alive
  where they outlive Notcho, emptied when they're taken away at quit (`StopAsync`), so what's left at start is a crash's
  and is taken away (`VirtualDisplayPlan.LeftoversToRemove`, tested, as are `CanAdd` and `ToBringBack`). The tab shows
  the setup line and **Install Driver**, and Linux's cards without waiting for a monitor.
- **Windows**: `WindowsVirtualDisplayDriver`, `WindowsVirtualDisplays`, `WindowsVirtualDisplayWindow`. The release
  workflow downloads the driver's 26.12.3 driver-only packages (x64, ARM64), checks their SHA-256, and puts them in
  `VirtualDisplayDriver\` beside the exe; the installer copies them and nothing more. **Install Driver** starts Notcho's
  own exe elevated (`runas`, one UAC prompt) with `--notcho-virtual-display-setup`; `App`'s constructor sees it before
  anything else, writes the driver's settings, makes the `Root\MttVDD` device node through SetupAPI if it's missing and
  runs `UpdateDriverForPlugAndPlayDevices` (what `devcon install` does), then exits.
- **Linux**: `LinuxVirtualDisplays` and `LinuxVirtualDisplayWindow`, as planned, except `OpenPipeWireRemote` (below).

Learned from the driver's source (26.12.3, `Driver.cpp`), which changed the Windows design: **the driver reads
`vdd_settings.xml` only when its device starts** (`loadSettings` is called from `DeviceAdd`; the pipe's `RELOAD_DRIVER`
re-initialises the adapter with the count and modes already loaded, and `SETDISPLAYCOUNT` only rewrites the file), so a
rewrite would take a device restart, which needs administrator rights each time. And **every output offers every size in
the file**. So the driver is set up once, as it's installed (4 outputs, the tab's four sizes at 60 Hz, replacing whatever
settings it had), and a virtual display is one of its outputs put on the desktop at a size, resized and taken off again
through `ChangeDisplaySettingsEx`, as Settings ▸ Display's Extend and Disconnect do: no administrator rights after the
install, and no other virtual display blinks. Serial n is the driver's n-th output (`\\.\DISPLAYn` order), so its
monitor id is known before it's read and leftovers are found again. The driver's pipe (`\\.\pipe\MTTVirtualDisplayPipe`,
`PING`, `SETDISPLAYCOUNT n`, `RELOAD_DRIVER`, `GETSETTINGS`, open to everyone) isn't used. The settings live where the
driver looks: `HKLM\SOFTWARE\MikeTheTech\VirtualDisplayDriver\VDDPATH`, else `C:\VirtualDisplayDriver`.

Linux, like Shiny.ScreenRecorder, reads the stream's node through the PipeWire daemon's own socket rather than
`OpenPipeWireRemote`'s descriptor, which only a sandboxed app needs and .NET can't hand to a child process. The size is
asked for as GStreamer caps on what `pipewiresrc` reads; when that read fails at once, it's read again at the desktop's
size and the card says so. **One reader for the display's life** (`VirtualFrames`), scaling frames for a window and
keeping the latest: tried on GNOME 50, the desktop sends a virtual monitor's picture only when something on it changes,
so the window's own reader (as first built, taking over from a `fakesink` one) showed nothing when it opened on a still
display, and a second reader on the same stream is refused. A still display sends nothing, so the read costs nothing
then. Each reader runs under a small shell that ends it once the pipe Notcho holds to the shell closes (`WithNotcho`):
GStreamer otherwise waits for ever on a stream the desktop took away with Notcho's session, and one was left behind
after every quit or crash.

Still to try by hand: on Windows, the install on a clean Windows 11 (the signature, the UAC prompt, whether the four
outputs come up without a restart), whether `EnumDisplayDevices` lists an IddCx adapter's detached outputs so they can be
attached (if not, `SetDisplayConfig` with all paths is the fallback), and the window's capture. **Tried on Linux**
(GNOME 50 in a VM): add (a monitor `Meta-0` at the size asked for), the window (the picture at once, opened late or
again), resize (1280 × 720 to 1920 × 1080, honoured), remove, two at once, brought back at start without the dialog
(the restore token), and gone with Notcho when it quits or is killed, nothing left running and GNOME Shell carrying on.
Plasma isn't tried. Uninstalling Notcho leaves the driver installed (it's removed from Device Manager).

## Spike results (December 2026)

Run on macOS 27.2.1, Apple M5 Pro, with two external monitors, from a throwaway Objective-C program (not in the repo).

**macOS**
- **Making and removing works.** `CGVirtualDisplay` with one `CGVirtualDisplayMode` shows up as an active display at
  once. Releasing the object removes it within a second, with the `terminationHandler` never needed. macOS gives it
  standard smaller sizes too (640 × 480 up to the size asked for).
- **Calling `applySettings:` again doesn't resize it.** It changes the sizes offered (2560 × 1440 joins the list) but the
  display stays at the size it started with. **Every way of changing its mode fails** with error 1001
  (`kCGErrorFailure`): `CGDisplaySetDisplayMode`, and `CGCompleteDisplayConfiguration` for the app or the session. So
  the reported "can't be removed after a mode change" can't happen through Notcho, and resizing means **making the
  display again**. Still to try: whether a mode change works from Notcho.app itself rather than a command-line tool.
- **HiDPI works, sub-4K included**, but the starting size is macOS's choice. Made with a 3840 × 2160 maximum and HiDPI on,
  a display starts at 1920 × 1080 HiDPI (3840 × 2160 pixels), which covers the common "1080p, sharp" case. Made at
  2560 × 1440, it offers 1280 × 720 HiDPI but starts at 2560 × 1440 plain, and a smaller physical size (a higher density)
  only makes it start at 1280 × 720 plain. HiDPI below 4K is offered only as a 4K-class display for now.
- **ScreenCaptureKit gets it right.** With two virtual displays, each `SCDisplay` had the virtual display's id and size,
  and a capture of each showed its own window's colour (red and blue). The reported confusion didn't happen here.
- **Arrangement:** new virtual displays go to the left of the main display and push the others further left. Everything
  goes back when they're removed. A stable serial should let macOS remember where the user put one; still to check.
- No permission was needed to make a display; Screen Recording only for the capture, as expected.

**Windows (from the Virtual Display Driver's repository and source)**
- **MIT licence** (keep its notice). Release builds are signed through SignPath (SignPath Foundation's certificate) as
  x64 and ARM64 driver-only packages; whether that loads on a stock Windows 11 without trusting anything by hand still
  needs a clean machine. Installing needs administrator rights. Windows 10 and 11.
- **Control:** the named pipe `\\.\pipe\MTTVirtualDisplayPipe` takes `PING`, `SETDISPLAYCOUNT n` (writes the count to its
  settings and restarts the driver), `RELOAD_DRIVER`, `GETSETTINGS` and logging and GPU switches. **There's no command to
  size one display**: sizes come from `C:\VirtualDisplayDriver\vdd_settings.xml` (and registry overrides), read when the
  driver loads. So adding, removing or resizing one display rewrites the settings and reloads the driver, which
  restarts every virtual display for a moment.
- It's built on Microsoft's IddSampleDriver and carries a Microsoft copyright header; those terms, and the other credited
  pieces (EDID generator and others), need a look before bundling.

**Linux:** not spiked yet (needs a GNOME 47+ or Plasma 6 Wayland session).

## What it looks like

- Under the monitor cards in the Display tab, an **Add virtual display** chip. It opens a row of sizes: 1280 × 720,
  1920 × 1080, 2560 × 1440, 3840 × 2160, and **Custom…**. On a Mac, a **HiDPI** chip beside them (a 1920 × 1080 that
  draws at 3840 × 2160, as a Retina display does; only sizes macOS starts in HiDPI are offered, see Spike results).
  60 Hz unless the platform offers more.
- Each virtual display then has a card like any monitor, marked **Virtual**, with **Show in window** and **Remove**.
  Brightness and contrast aren't offered (there's no panel); resolution chips change its size by making the display
  again at the new size (on Windows, by changing that output's mode where it is: see Status).
- **Show in window** opens a window of its own, outside the notch, like an AirPlay device's: keep on top, Fit / 50% /
  100%, a screenshot button. Closing the window leaves the display; Remove takes both away.
- Virtual displays are removed when Notcho quits, and brought back when it starts if **Bring back when Notcho starts**
  is on (the default). Each one keeps the same identity, so the system remembers where it was arranged.
- DevFlow actions `virtual-display-add`, `virtual-display-remove` and `virtual-display-state` for testing.

## What each platform offers

| | macOS | Windows | Linux |
|---|---|---|---|
| How a display is made | `CGVirtualDisplay`, private CoreGraphics classes reached through the Objective-C runtime (what DeskPad and BetterDisplay use) | An indirect display driver (IddCx). Windows has no way to add a monitor without one | The desktop portal's ScreenCast with source type `VIRTUAL` (4): the desktop makes a monitor and streams it over PipeWire |
| Setup | None | The driver is installed once, which needs administrator rights (one UAC prompt) | None, but the desktop's own dialog asks the first time (a restore token skips it after) |
| Permission | Screen Recording, for the window only (Capture already asks for it) | None | The portal's dialog |
| Lifetime | Lives as long as Notcho holds the object; macOS removes it if Notcho quits or crashes | Lives until it's removed, a crash included: Notcho keeps a leftover record and removes it at the next start | Lives while the PipeWire stream is read: Notcho reads it even when no window shows it |
| Sizes | Any, set when it's made (its mode can't be changed afterwards). HiDPI starts only on a 4K-class display | Any, from the driver's settings file; a change reloads the driver and every virtual display with it | Asked for in the stream's format. KDE has been reported to give 1920 × 1080 whatever is asked; GNOME reportedly honours the size |
| Window | ScreenCaptureKit stream of that display into an `AVSampleBufferDisplayLayer` (the AirPlay window's layer) | Windows.Graphics.Capture of that monitor (Shiny.ScreenRecorder already uses it) | The same PipeWire stream, read through GStreamer's `pipewiresrc` |
| Not offered | | Windows 10 before 1903 (no IddCx 1.4) | X11, and Wayland desktops whose portal has no `VIRTUAL` (wlroots) |

## Decisions to make

### 1. Which Windows driver

Notcho can't make a display on Windows without a signed kernel-mode-free (UMDF) IddCx driver.

- **(a) Recommended:** bundle the open-source Virtual Display Driver (VirtualDrivers/Virtual-Display-Driver). MIT,
  signed through SignPath, IddCx, any size. The catch (see Spike results): one display's size can't be changed on its
  own, so every change rewrites `vdd_settings.xml` and reloads the driver, blinking every virtual display. Still to
  check: that its signature loads on a clean Windows 11, and the licences of what it's built on.
- **(b)** Parsec's virtual display driver (parsec-vdd). Signed and widely used, but it's Parsec's, and its
  redistribution terms would need asking about.
- **(c)** Our own driver from Microsoft's IddSampleDriver, signed through Microsoft's attestation signing. Full control,
  but it needs an EV certificate and a Partner Center account, and a driver to maintain.

### 2. When the Windows driver installs

- **Recommended:** on demand. The Display tab says what's needed and **Install driver** asks for administrator rights
  once (an elevated `pnputil /add-driver` and creating the device node). Nobody who never uses it gets a driver.
- In the installer, as an optional component. Simpler code, but a driver for everyone who ticks it.

### 3. X11 on Linux

- **Recommended:** not offered. X11 has no general way to add a monitor (xrandr's `VIRTUAL` outputs exist only on some
  drivers; `--setmonitor` only splits real ones).
- Offer it where the `evdi` kernel module (DisplayLink's) is installed. Later, if asked for.

### 4. The pointer in the window (macOS first)

- **Recommended:** view only first (Phase 3), then pointer (Phase 3b): clicking into the window moves the real pointer
  onto the virtual display at that spot (`CGWarpMouseCursorPosition`), the way DeskPad does, and moving off its edge
  brings it back. Keyboard needs nothing: the app under the pointer has focus.
- Forward clicks and keys as events into the window's picture. Harder, and it fights the system's own focus.

## Where it goes in the code

| Piece | Where | What it does |
|---|---|---|
| `IVirtualDisplays` | `Notcho.Core/Platform` | One per head: `IsSupported`, what setup is missing (`SetupNeeded`: the driver on Windows, nothing elsewhere), what sizes it can do (HiDPI, custom, a maximum), `CreateAsync(request)`, `RemoveAsync(id)`, the ones alive now, and an `Ended` event for a display the system took away (a portal stream closed, a driver restarted) |
| `IVirtualDisplayWindow` | `Notcho.Core/Platform` | Shows one display in a window: keep on top, sizes, screenshot, closed. Shares what it can with `IAirPlayWindow` |
| `VirtualDisplay`, `VirtualDisplayRequest` | `Notcho.Core/Services` | Records: id (the same id `MonitorInfo` uses, so the card matches), name ("Notcho 1920 × 1080"), size, HiDPI, rate, and a stable serial so the system remembers its arrangement |
| `VirtualDisplayPlan` | `Notcho.Core/Services` | The decisions, apart from the system so they're tested: checking a custom size against what the platform can do, naming, which remembered displays to bring back, and which leftover records still need removing |
| `VirtualDisplayService` | `Notcho.Core/Services`, `[Singleton]` | Adds and removes displays, remembers them (`AppSettings.VirtualDisplays`, one line each), brings them back at start, keeps leftover records where a display outlives Notcho (`VirtualRestore`, kept out of backups like `PresentRestore*`), opens and closes windows, and asks `DisplayService` to read the monitors again after each change |
| `MonitorInfo.IsVirtual` | `Notcho.Core/Platform/IDisplayControls.cs` | Each head marks the monitors that are virtual displays, so the card shows the pill, Show in window and Remove, and hides brightness and contrast |
| Display tab | `Notcho.Core/Views/DisplayTab.cs` | The Add chip and its sizes, the setup line (Install driver), the virtual cards. A size picked on a virtual card changes the display's size through the service, never through `SetMode` (see Risks) |
| macOS | `Notcho/Platform/MacVirtualDisplays.cs`, `Notcho/VirtualDisplay/MacVirtualDisplayWindow.cs` | `CGVirtualDisplayDescriptor` (name, maximum pixels, size in millimetres, vendor, product, serial, queue, termination handler), `CGVirtualDisplaySettings` with one `CGVirtualDisplayMode` (and HiDPI), `applySettings:`. The display is released to remove it. The window is an `SCStream` filtered to the display |
| Windows | `Notcho.Windows/Platform/WindowsVirtualDisplays.cs`, `WindowsVirtualDisplayDriver.cs`, `WindowsVirtualDisplayWindow.cs` | Finds the driver's outputs by adapter name, installs it elevated (SetupAPI), puts output n on the desktop for serial n at its size and takes it off again (`ChangeDisplaySettingsEx`). The window is Windows.Graphics.Capture, copied to memory and drawn with GDI |
| Linux | `Notcho.Linux/Platform/LinuxVirtualDisplays.cs`, a window beside it | The portal's ScreenCast over Tmds.DBus (as `LinuxScreenCapture` already talks to it): `CreateSession`, `SelectSources` with `types = 4` and `persist_mode = 2`, `Start`, `OpenPipeWireRemote`. The restore token is kept in settings. GStreamer's `pipewiresrc` reads the stream into the window, or into a `fakesink` when there's no window, which keeps the monitor alive |
| Strings | `.resx` beside each, English, French and Spanish | |

## Phases

0. **Spikes**, each a throwaway that answers one question:
   - macOS: done, see Spike results. Left over: the same calls from .NET (Notcho's Objective-C runtime interop), a mode
     change from Notcho.app rather than a command-line tool, HiDPI below 4K, and whether a stable serial keeps the
     arrangement.
   - Windows: the licence and the pipe are read (Spike results). Left over: install VDD on a clean Windows 11, check
     its signature loads without test mode, write `vdd_settings.xml` and reload, and see how long the displays blink.
   - Linux: the portal's `VIRTUAL` on GNOME 47+ and Plasma 6: which sizes are honoured, whether the restore token skips
     the dialog, and how long the monitor lasts once the stream stops being read.
1. **Core**: the interfaces, records, `VirtualDisplayPlan` with its tests, `VirtualDisplayService` with a fake
   `IVirtualDisplays`, settings, `MonitorInfo.IsVirtual`, the Display tab's chips and cards, DevFlow actions.
2. **macOS workspace**: add, resize, remove, remember, bring back at start.
3. **macOS window**: the ScreenCaptureKit window, view only. 3b: the pointer (Decision 4).
4. **Linux**: the portal session for both uses at once, since the stream is the display; the window reads the same
   stream.
5. **Windows workspace**: the driver's setup line and install, add, resize, remove, leftover records.
6. **Windows window**: Windows.Graphics.Capture.
7. **Words**: README (the Display section and the permissions table), the website's Display card and demo, release
   notes, a Deck key to add or remove one.

## Risks

- **Private API on macOS.** `CGVirtualDisplay` isn't in the SDK, and Apple has said so. Notcho already ships SkyLight
  and `IOAVService` calls the same way, and isn't sandboxed or in the Mac App Store, so the stance is the same: look the
  classes up at run time and don't offer the feature when they're missing.
- **Changing a virtual display's mode on macOS** was reported to leave it impossible to remove until restart. In the
  spike every mode change failed outright, so sizes change by making the display again, and presentation mode and the
  Display tab's trial skip virtual monitors (a failed change would only show as an error).
- **HiDPI below 4K** isn't where macOS starts a virtual display, and its mode can't be changed afterwards, so only
  4K-class HiDPI is offered until a way is found.
- **Resizing on Windows blinks everything**: the driver has no per-display size, so a change reloads it. Avoided as
  built: every output offers every size, so only the one display's mode changes (see Status).
- **The window on its own display.** A window showing a virtual display, dragged onto that display, draws itself
  forever. The window is kept off the display it shows.
- **Windows drivers** bring signing, antivirus and administrator prompts, and a display that outlives a crash. The
  leftover record and a removal at start cover the last; the rest is Decision 1 and 2.
- **Linux portals vary.** The dialog every time without a restore token, KDE's fixed 1080p, and a monitor that ends when
  nothing reads its stream. The tab says what the desktop gave, not what was asked for.

## Testing

- `VirtualDisplayPlanTests`: sizes, names, bringing back, leftover records.
- `VirtualDisplayService` against a fake `IVirtualDisplays`: add, remove, remember, a display the system ended,
  failures shown on the tab.
- DevFlow actions to add, list and remove from a running Notcho, and screenshots of the window.
- By hand: a Mac with and without an external monitor (Intel and Apple silicon), Windows 11 on a clean machine, GNOME
  and Plasma on Wayland, and X11 to see it isn't offered.
