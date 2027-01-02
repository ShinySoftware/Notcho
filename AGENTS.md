# AGENTS.md

How Notcho is put together, and the rules that keep one feature from quietly breaking another. For people and coding
agents alike. The README's **How it works** has the detail of each feature; this is the shape and the rules.

## The shape

- **Heads.** `src/Notcho` (macOS, the AppKit head of maui-labs), `src/Notcho.Windows` (WinUI) and `src/Notcho.Linux`
  (GTK). A head registers its platform services (`Platform/Mac*.cs`, `Windows*.cs`, `Linux*.cs`) and the chips.
- **`Notcho.Core`** holds the notch, its controller, Settings, the chip registry and storage. It never references a chip.
- **`Notcho.Sdk`** is what a chip builds on: the chip contract (`ChipBuilder`, `ChipSettings`, `TabOptions`), the shared
  look (`Ui`, `SettingsKit`, `TabParts`) and the platform interfaces (`Platform/I*.cs`). Pure arithmetic both heads
  share lives here too, so it can be tested (`DrawGeometry`, `CaptureGeometry`).
- **Chips** (`src/Chips/Notcho.Chips.<Name>`) are the features: each brings its tab, settings, Settings page, deck keys,
  lifecycle and strings. `src/Notcho.Chips` lists every default chip (`DefaultChips.cs`, and a `ProjectReference` in
  its csproj). Shared services that several chips use are under `src/Libraries`.
- **NotchoDeck**: `Notcho.Deck.Contracts`, `.Server`, `.Modules`, `.Web` (the phone app, Blazor WebAssembly) and
  `src/DeckPages` (its pages). A page reaches its module through a hub (`IDeckHubModule`, the client registered with
  `UseDeckHttp()`) or the shared `deck-socket.js` (`IDeckSocketModule`: only Remote's input and the Microphone), never a
  WebSocket of its own: iOS won't open a WebSocket to the Deck's certificate until it's trusted, and both fall back to
  plain HTTP on their own (the hub's Server-Sent Events at `/api/p/{id}/sse`, the socket's `/open`, `/stream` and
  `/send`). A new page prefers a hub. Every page is a module, the Deck page's keys too (`KeysModule`, `keys`, in the Deck
  chip; the page's id stays `deck`): the server keeps only the shell (pairing, `/api/hello`, `/api/pages`,
  `/api/computers` and `/api/events`, which says only `hello`, `pages` and `revoked`), so nothing a page does is in it.
- **Hub delivery** (Shiny.UniversalHubs 4): an event that's the whole of what a page shows is
  `[HubDelivery(HubDelivery.Latest)]`, so a slow phone jumps to now; such pushes aren't kept for a phone whose line
  dropped, so `DeckHubLink` joins again after a resume, and every module's `Join` may be called again. What the phone
  sends many times a second is a one-way call (a `void` contract method): every one, in order, where each counts (Draw's
  strokes, the Gamepad's buttons; `CallsInOrder()` when they must run one at a time), `Latest` where only the newest does
  (a slider by its key, Draw's pointer, the Gamepad's sticks). A file is a `HubFile` on the call it belongs to, with
  `hub.Files(max)` (Scan's pictures); the Presenter's decks stay on tus (`IDeckUploads`), as they're big enough to need
  resuming after the page is reloaded. Only a `HubException`'s message reaches the phone. A refusal for an older protocol
  has the page reloaded once (`DeckSession.ReloadForNewerComputerAsync`).
- **Deck page layout**: every page lays out by the room it's given, never the screen's. `App.razor` puts each page in a
  `.deck-page`, a size container named `page`, so a page uses `@container page (...)` and `cqw`/`cqh`, never `@media`,
  `vw`/`dvh` or the screen's orientation: the same page is then right on a phone, a tablet, a monitor, half of split view
  or one side of a fold. The size classes (app.css) are compact under 600 wide, medium to 1024, expanded from there, and
  short under 480 high. Only the bar, which spans the screen, goes by `@media`. Split view (`deck.js`'s `watchLayout`,
  wide or a fold from viewport segments) draws a second page with `DeckPageContext.IsSecond`; a page that writes a title
  of its own uses `Context.TitleSection`, never `DeckBar.TitleSection`.
- **Every feature is built for every head** (macOS, Windows and Linux) unless there's a reason it can't be, and that
  reason is written in AGENTS.md, in **Where a head goes without** below. "Not done yet" isn't a reason: something built
  for one head first is a gap there until the others have it, listed as one. A new platform service comes with a class
  for each head that can do it, and a line below for each that can't.
- **Platform services** are an interface in `Notcho.Sdk/Platform` and a `[Singleton]` class per head that can do it. A
  chip takes `IEnumerable<IThing>` and uses the first, so a head without one (Linux, mostly) just hides the feature
  (`IsSupported`, the tab's `IsAvailable`, the Settings page's `IsShown`).
- **Updates** are an `IAppUpdater` per head (Core's `Platform/IAppUpdater.cs`), found and offered by `UpdateService` from
  the GitHub releases on the same terms everywhere (releases, and betas too with `UpdatePreviews` on), in the same update
  window and Settings ▸ General rows; a release is offered only once it carries this head's file (`AssetName`), so one
  still being built isn't. `MacAppUpdater` installs the signed zip's bundle over itself (checked by its signature and
  team), automatically too with `UpdateAutomatically`. `WindowsAppUpdater` and `LinuxAppUpdater` say `OpensDownload`: the
  button is Download in Browser, which opens this architecture's setup.exe (Windows) or the release's page with the .deb
  and .rpm (Linux), and nothing installs by itself (no automatic switch). The file names are the release workflow's
  (`UpdateChoiceTests` pins them against a real release): never rename them.
- **DI** is Shiny's generator: `[Singleton]` classes, registered per project by the generated
  `Add<Chip>ChipServices()`.
- **Permissions** a chip needs the system to allow (`IChipPermission`, `chip.Permission<T>()`) show under Settings ▸
  General ▸ Permissions, or at the top of the chip's own Settings page when they say `OnChipPage` (the calendar's and
  the contacts'). Both are drawn by `SettingsKit.PermissionsSection`.
- **Web pairing** (phones, for every feature's phone page) is `IWebPairing` in the SDK, behind Settings ▸ Paired Devices; the Deck's
  server serves the pages and holds the pairings. A page that needs more than a paired phone names an `IWebGrant`
  (`chip.WebGrant<T>()`, the module's `Grant`), given phone by phone; the server turns away a phone without it. A feature
  never pairs phones of its own.
- **Notcho pairing** (computer to computer, for everything a person's computers do together) is `INotchoPairing` in the
  SDK, behind Settings ▸ Computers; the Computers library (`src/Libraries/Notcho.Computers`, chip `computers`) runs it
  over `src/Notcho.Link` (HTTPS with a certificate on both ends, SRP pairing with a code, `_notcholink._tcp`, port 47952)
  and keeps one list of computers. A feature registers an `INotchoFeature` (`chip.NotchoFeature<T>()`, a switch per
  computer) and an `INotchoChannel` (`chip.NotchoChannel<T>()`) for its messages, sends with `SendAsync`, and says
  `chip.Requires(ComputersLibrary.ChipId)`; a message is taken only with the channel's feature on at both ends. What
  goes back and forth many times a second is an `INotchoStream` (`chip.NotchoStream<T>()`, opened with
  `OpenStreamAsync`): a WebSocket at `/link/v1/s/<id>` with the same certificates and checks, binary frames both ways in
  an `INotchoPipe` that closes when the computer is removed or the feature turned off at either end. Clipboard
  sharing (`clipboard`), Notcho Drop's trust (`drop`) and Settings sync (`sync`, in Core) use it. A feature never pairs
  computers of its own.
- **Settings sync** (`SettingsSync` in Core, over Notcho pairing) carries every chip's settings and the secrets between
  paired computers with it on, last change winning per setting by a hybrid logical clock stamped in `ChipStorage`; a
  setting in a chip's `MergedKeys` (a collection changed in parts on each computer: the tasks) is put together by its
  `Merge` instead, the same whichever side does it, and what the sender lacks is stamped and sent back. Never
  `LocalKeys`, `LocalSecret`s or `PairingIdentity`s; and never a chip's `MachineKeys` (backed up, not synced): anything
  that fits this computer's displays, windows, ports, devices or folders goes there when the setting is added.
- **ContactDAV and CalendarDAV** are the Contacts and Calendar chips', each an `IDavShare` with its switch on its own
  Settings page, served by the one server in `src/Libraries/Notcho.Dav` (chip `dav`, no tab or page), which keeps the
  port, the devices and their passwords for both (`DavSections` draws them on both pages).

### Adding a chip

1. `src/Chips/Notcho.Chips.<Name>/` with a one-line csproj (`<Project Sdk="Microsoft.NET.Sdk" />`; `src/Chips/Directory.Build.props` does the rest).
2. `Chips/<Name>Chip.cs`: a `NotchoChip` whose `Configure` adds its services, strings, `Settings<T>()`, `Tab(...)`,
   `SettingsPage<T>()`, `Lifecycle<T>()` and `DeckActions<T>()` as it needs. A tab has `Keywords` and `About`, the line
   saying what it's for in the notch's menu.
3. A Settings page says where it's listed in Settings' sidebar (`ChipSettingsPage.Group`: the user guide's groups,
   `SettingsGroup`; a page without one goes under Other, last) and a one-line `Description` (a `Description` key in
   its `.resx`) for the header over it. Content made to a width uses `SettingsKit.CellContentWidth`/`PageWidth`, never
   a number: Settings is resizable and builds the page again for a new width.
   Text typed in Settings is saved only by a Save the person presses: a `SettingsForm` (kept in a static field) gives the
   boxes and the Unsaved changes / Revert / Save row under them, and Return saves too. Never save as it's typed (a
   debounce) or when a box loses focus. Switches, chips and buttons act at once.
4. Add it to `Notcho.slnx`, `src/Notcho.Chips/Notcho.Chips.csproj` and `DefaultChips.cs`, and its tab id to
   `ChipTabIdsTests`.
5. Every string in a `.resx` beside its class, in English, French and Spanish (`Foo.resx`, `Foo.fr.resx`,
   `Foo.es.resx`). A key with `{0}` becomes `FooFormat(...)`. `LocalizationTests` fails on a missing translation.
6. A new SF Symbol name needs a Segoe glyph in `src/Notcho.Windows/Platform/SymbolGlyphs.cs`, or Windows draws nothing.
7. If it's something people come to Notcho for, give it Get started steps (`chip.GuideStep`, see **Setup and Get started**)
   under one of the `GuideGoals`, and mark where its code sees each one done.

## Names that share one space

Most of Notcho looks things up **by name alone**, across every chip. Two things with the same name don't fail: one
quietly wins, or both act at once. Before adding any of these, search the whole of `src/` for the name.

| Name | Where it's used | Rule |
|---|---|---|
| Chip id (`NotchoChip.Id`) | Each chip's stored document (`<id>/settings`), `Requires` | Lower case, unique. Never renamed. |
| Tab id (`TabOptions.Id`) | The strip, the last tab, hidden tabs, widgets, plate tiles, backups | Unique. Never renamed (saved in people's settings). |
| Tab name | The open notch's list, search | Unique in every language. Don't reuse another tab's word ("Draw" isn't "Drawing", "Presentation" isn't "Present"). |
| Setting names (`ChipSettings` property names) | Each chip's document, **and** first read from the one store Notcho had before chips, by name | Prefix with the chip: `DrawTools`, `MenuBarKey`, never `Key` or `Colour`. Never renamed (use a migration). |
| Settings page id | Opening Settings on a page (`OpenSettings(id)`) | The chip's tab id when it has one. |
| `IGlobalKey` owner | Which feature a watched key belongs to; Esc goes to every owner | A key that presses an action is a binding, owner `Press.<binding id>` (`Presses`, below), never a feature's own watch. What's left of feature owners is what isn't pressing an action: `Draw.ShowInput` (every key), `Assistant.Screen` (Esc while it acts), `Kvm.Next` and `Kvm.Lock` (caught in the capture's handler), `SideNotch.Left`/`.Right` (not moved yet). A new one is unique per feature, prefixed by it. A key is a key held on its own (`KeyBinding`) or a shortcut (`KeyShortcuts`, `Control+Option+Left`). Settings offers only keys no other owner has (`Watched`, `IPressBindings.TakenKeys`). |
| Binding id (`PressBinding.Id`) | The one store of keys and gestures (`AppSettings.Bindings`), its `IGlobalKey` owner | `b-<n>`, the lowest free, given by `Presses`; never changed. |
| Trigger kind and place (`PressTriggers`) | Each binding's `trigger` and `place` | `key`, `shortcut`, `button-bar`, `button-notch`, `edge`, `corner`, `mouse-edge`, `mouse-corner`; a key's place as `KeyBinding`'s name or `KeyShortcuts.Format`; an edge's `left`, `right`, `top`, `bottom` and a corner's `top-left` and the rest (`TouchPresses.PlaceOf`), an edge's `slide` parameter `dial`, `more` or `less`. Never renamed. |
| Focus holder (`FocusModeService.HoldAsync(owner)`) | Who wants Focus / Do Not Disturb on; the last to let go turns it off | Unique per feature (`"Presentation"`, `"Timer"`, `"Meeting"`). Never turn Focus on through `IFocusMode` directly: hold it, and keep a restore flag in the chip's settings for `PutBackLeftoverAsync`. |
| Deck action id | Saved in deck layouts | `<chip>.<action>`, unique, never renamed. |
| Web grant id (`IWebGrant.Id`) | Each paired phone's grants (`DeckPhoneGrants`), a phone page module's `Grant` | Lower case, unique, never renamed (`input`, `draw`, `microphone`). |
| DevFlow action name | `[DevFlowAction("...")]` in `src/Notcho/DevFlowActions.cs`, compiled into every head's debug build | Unique; prefix with the feature. What only one head has goes under its `#if` (`MACOS`). |
| Notcho feature id (`INotchoFeature.Id`) | Each paired computer's switches (`ComputersFeatures`), a channel's `FeatureId` | Lower case, unique, never renamed (`clipboard`, `drop`, `sync`). |
| Notcho channel id (`INotchoChannel.Id`) | On the wire between computers (`/link/v1/c/<id>`), so an older Notcho has to know it | Lower case letters, digits and dashes, unique, never renamed. |
| Notcho stream id (`INotchoStream.Id`) | On the wire between computers (`/link/v1/s/<id>`) | Lower case letters, digits and dashes, unique among streams, never renamed. |
| AI tool source id (`IAiToolSource.Id`) | The Assistant's tool switches (`AssistantToolsOff`, `AssistantToolsWrite`) | Lower case, unique, never renamed: the chip's id (`contacts`, `calendar`, `tasks`, `deck`). |
| AI tool name (an `AITool`'s `Name`) | What the model calls, across every chip's tools in one turn; each tool's choice (`AssistantToolChoices`) | Unique across chips: a clash is dropped and logged, the first source (by id) keeping it. Never renamed. |
| Quick tool id (`QuickToolsBar`, `QuickToolsNotch`) | Only what's carried over to buttons | Gone: a button is a binding of an action (**Quick buttons**). The old ids are read once, never renamed. |
| Photo target id (`IPhotoTarget.Id`) | What a phone's Scan page names to send a picture to | Lower case, unique, never renamed (`assistant`). |
| Voice input id (`IVoiceInput.Id`) | Which push-to-talk feature has the turn (`VoiceInputs.TakeAsync`), what the phone's Microphone page offers | Lower case, unique, never renamed (`dictation`, `assistant`, `captions`). |
| Tour id, phone page id, hub module names | Stored or sent over the wire | Unique, never renamed. |
| Generated strings classes | `<Class>Localized`, internal to each chip | Two classes of the same name in one chip clash; keep views, pages and services named for the feature. |

`ChipNamesTests` checks chip ids, tab ids, setting names across chips and tab names in each language, and
`ChipTabIdsTests` pins the full list of tab ids. Run them after adding a chip, a tab or a setting. The rest of the
table is on you: search first.

**A missing tab is usually something else.** Before suspecting a collision, check that the running build has the chip
(`/Applications/Notcho.app` is the last release; a debug build is `dotnet build src/Notcho/Notcho.csproj -t:Run`).
Also check its `IsAvailable` (the head has the platform service, a permission is granted), and that it may simply not
be a favourite: new tabs are under their group in the open notch's list until starred.

## Platform overlays

Full-screen windows over every display (the edge light, capture, Draw) follow one pattern on each head:

- **macOS**: a borderless window or `NSPanel` per `NSScreen`, `CanJoinAllSpaces | FullScreenAuxiliary | Stationary`.
  The slide show's audience window is at `ScreenSaver`, so anything over it is `ScreenSaver + 1`. Anything that takes
  the mouse without stealing the keyboard is a `NonactivatingPanel` that can't become key. The window server sends
  clicks on fully clear pixels to the window below, so a window that must catch clicks is washed with a near-invisible
  colour. Laid out again on `DidChangeScreenParametersNotification`.
- **Windows**: plain Win32 layered windows (`WS_EX_LAYERED`) drawn with SkiaSharp into a DIB and `UpdateLayeredWindow`,
  on a thread of their own with a message loop, per-monitor DPI aware. `WS_EX_TRANSPARENT` lets clicks through;
  `WS_EX_NOACTIVATE` and `MA_NOACTIVATE` keep the app in front. `WDA_EXCLUDEFROMCAPTURE` only for what shouldn't be seen
  in a share (the edge light), never for what should (Draw). `WM_DISPLAYCHANGE` lays them out again.
- **Linux**: none under Wayland (a Reason in **Where a head goes without**); on X11 they're possible, so one a Mac
  and Windows have and Linux on X11 doesn't is a Gap there. Say which in the README.
- **Presentation mode clears the desktop**: decorations, the plate (`NotchoPlate`, closed, so a kept-clear band is
  given back), every desktop widget (`DesktopWidgets`, plate ones too) and Pixel Pals' desktop window (`PixelsWindows`)
  each watch `IPresentationMode` and go while it's on, back as they were when it stops; never by changing a setting.
  Anything new Notcho puts on the desktop does the same.
- The Windows head can't be built on a Mac (its XAML compiler won't run there). Type-check a Windows-only file in a
  scratch `net11.0` project that compiles it against `Notcho.Sdk` and SkiaSharp, and say it's untried on a PC.

## Where a head goes without

Each line is a feature, or part of one, that a head doesn't have, and why. **Reason** is something the platform doesn't
allow or doesn't have; **Gap** is only not built yet, and is to be filled. A feature that's missing from a head and isn't
here is a gap nobody wrote down: add it.

- **Overlays under Wayland** (Draw, live captions, the Assistant's screen highlight, the tours, the edge light, the
  plate, desktop widgets floated over apps, the camera bubble, On air's cards, Snap): Reason. Wayland lets no app keep a
  window over the others, place its own windows or move another's.
- **Draw and live captions on Linux under X11** (`IScreenDrawing`, `ICaptionOverlay`): Gap. X11 allows them, as the
  edge light and the Assistant's highlight (`LinuxAgentHighlight`: a click-through border window and a pill window
  whose buttons never take the keyboard, GTK's CSS over clear windows, kept above) show.
- **The Assistant's highlight left out of its own looks on Linux** (`LinuxAgentHighlight`): Gap on X11, with the
  feed's other windows (above); under Wayland there's no highlight.
- **Virtual displays on Windows on ARM** (`IVirtualDisplays`): Reason, for now. Windows on ARM installs only drivers
  Microsoft has signed, and the Virtual Display Driver is signed through SignPath (its makers' open issue #465); the
  install's refusal (CERT_E_UNTRUSTEDROOT) is said as such. Gone once they ship a Microsoft-signed ARM64 package.
- **Notcho Plate under Wayland** (`IPlateWindows`): Reason. On X11 it's `LinuxPlateWindows`, a band kept clear by a dock's
  struts (`PlateStruts`, tested), which EWMH measures from the whole desktop's edges: a band where two displays meet
  reserves nothing there (Reason).
- **Side notches under Wayland** (`ISideWindows`): Reason, with the other overlays. On X11 they're `LinuxSideWindows`.
- **Dragging a file out of Landed on Linux** (`IFileDragOut`): Gap. GTK 4 starts a drag from a window's surface with the
  pointer's device (`gdk_drag_begin`, a file list as its content); only that isn't built.
- **Saving the system's screenshots at once on Windows and Linux** (`ISystemScreenshots`): Reason. Neither holds a
  screenshot back behind a thumbnail: it's saved as it's taken.
- **Snap on Linux** (`IWindowSnapper`): Gap on X11, Reason under Wayland.
- **Window sets and joined windows under Wayland** (`IAppWindows`): Reason, as Snap's. On X11 they're `LinuxAppWindows`.
- **Dropping into any folder on Linux** (`IDesktopIcons.FolderAt`): Reason. No file manager there says what's under the
  pointer.
- **Quick edits on Linux** (`IFileSelection`): Reason. No file manager there says what's picked in it.
- **Readings over the menu bar's icons and a Dock app's windows on Windows and Linux** (`IDesktopIcons`,
  `HasMenuBarAndDock`): Reason. They're the Mac's menu bar and Dock: Windows' taskbar shows an app's windows itself, and
  Linux's docks are the desktop's own. Windows' `WindowsDesktopIcons` has only the folder under the pointer.
- **Decorations falling and celebrations on Linux** (`CanFall`, `CanCelebrate`): Reason. Without a compositor every piece
  would mean redrawing the screen.
- **An AirPlay device's sound on Windows** (`WindowsAirPlayWindow`): Reason. A mirroring device sends AAC-ELD, which no
  decoder that comes with Windows reads, and Notcho carries no decoder of its own for it; the picture is shown, the
  sound let go of.
- **Recording an AirPlay device on Windows and Linux** (`IAirPlayDisplay.CanRecord`): Gap. Media Foundation's sink
  writer and GStreamer's qtmux both take the device's H.264 as it is; only the recorders aren't built, so the tab and
  the deck don't offer it. On Linux the window's keep on top does nothing under Wayland itself (a Reason, with the
  other overlays); under X11 and XWayland it floats.
- **Meeting minutes on Windows and Linux** (`IMeetingRecorder`): Gap. WASAPI loopback and PulseAudio's monitor hear the
  computer's sound already (`IComputerSound`); only the recorder of both sides into one file isn't built.
- **The on-device model on Windows and Linux** (`IOnDeviceModel`): Reason. It's macOS's FoundationModels; neither system
  has a model that comes with it for every computer.
- **Share's photo library on Windows and Linux** (`IPhotoLibrary`): Reason. Windows has no public photo library, Linux none.
- **Files dragged over the edge in Keyboard and Mouse, files carried to a side's lip opening it, and dropping into any
  folder, on Linux** (`IFileDrag`): Gap on X11 (an XDND drag's source owns `XdndSelection`, which any client may ask for
  as `text/uri-list`), Reason under Wayland, which shows a drag's data only to the window it's over. A drop on a side
  opened otherwise is taken everywhere.
- **The person's own hands taking a Linux computer back under Wayland, and Next from home** (`IInputCapture.WatchOwnInput`,
  `StartsOnlyAtEdges`): Reason. Wayland shows no app another's input, and the InputCapture portal captures only once the
  pointer is pushed against a barrier.
- **The window in front for Capture's and the Assistant's screenshots on Windows and Linux** (`FrontWindowAsync`): Gap on
  Windows (the foreground window's bounds through DWM), Reason under Wayland, which never says which window is in front.
- **Where the Assistant's Screen controls are, on Linux under Wayland** (`ScreenElement.Frame`, `ScreenFrame.Window`):
  Reason. AT-SPI gives each control's place in its window only, and Wayland never says where a window is, so the
  controls (`LinuxScreenElements`, read and used through AT-SPI, the window in front being the one it marks active) are
  listed and used by id, never pointed at. Under X11 AT-SPI's screen places are used. The look is `LinuxScreenFeed` (the
  portal's Screenshot of the main display), which can't leave Notcho's windows or the hidden apps out (Reason under
  Wayland, Gap on X11); pointing and marking go with Draw on Linux (`IScreenDrawing`, above).
- **A control's menu through the Assistant's Screen on Windows** (`ScreenActionKind.ShowMenu`): Reason. UI Automation has
  no pattern that opens a context menu; only a right click or the menu key do, which the Screen's controls never use
  (with Drive on, `right e4` does it).
- **The Assistant's Drive on Linux under Wayland** (`ScreenTools.CanDrive`): Reason. Wayland shows no app the person's
  own input (`WatchOwnInput`), so a pause can't be told from Notcho's own moves, and keeps no highlight over the others;
  a Wayland session with Notcho on XWayland is the same (its typing is the portal's, and XWayland hears only X windows).
  In an X11 session it's offered: `X11InputCapture` tells the person's hands from XTest's, `LinuxScreenElements.Focused`
  finds the control with the keyboard, and `LinuxAgentHighlight` shows the pill. Its controls stay.
- **Dictation's overlay on Linux** (`IDictationOverlay`): Gap on X11, Reason under Wayland (with the other overlays).
- **Text expansion on Linux** (`ITypingWatcher`): Gap on X11 (XInput2 hears keys), Reason under Wayland, which gives no
  app another's keys.
- **Clean's keyboard and screen modes on Linux** (`IInputBlocker`): Gap on X11, Reason under Wayland.
- **Apps (the uninstaller) on Linux** (`IInstalledApps`): Reason. Its package managers own what's installed and how it goes.
- **Leftovers of apps already gone, on Windows** (Uninstall): Reason. Only a Mac can say which apps it knows of
  (Spotlight), which is what makes a leftover safe to call an orphan.
- **Clones told from copies in Duplicates, on Windows and Linux**: Reason. Only APFS makes clones and says which they are.
- **Scan's text on Linux** (`IScreenCapture.ReadsFileText`): Reason. No text recognition comes with the system.
- **The share sheet on Linux** (`IShareSheet`): Reason. Linux desktops have none.
- **Installing an update on Windows and Linux** (`IAppUpdater.OpensDownload`): Reason. Their installer and packages aren't
  signed, and a Linux package needs root and the system's own package manager, so the person installs the download;
  they're told of it as a Mac is.
- **Focus on Windows** (`IFocusMode`): Reason. Windows' Do Not Disturb has no setting an app may change.
- **Game controllers from phones on Windows** (`IVirtualGamepads`): Gap. Taken out with NativeAOT (7.1), as its ViGEmBus
  client couldn't run ahead of time; a source-generated one brings it back.
- **The menu bar's hidden items and its look** (`IMenuBarExtras`, `IMenuBarLook`), **the Mac's own Edge Light**
  (`ISystemEdgeLight`) and **App Nap** (`IBusyWork`): Reason. They're the Mac's: Windows and Linux have no menu bar of
  icons to hide, no system edge light, and nothing that slows an app in the background.
- **Typing in the panel under Wayland** (`CanTypeInPanel`): Reason. Wayland gives an app no way to hand the keyboard back
  to the one it took it from, so there Settings' pages with boxes open in the Settings window (`SettingsPage`) and the
  panel's search, Tasks, the poll editor and the rest ask in the quick entry popup. X11 (XWayland, the default) has it.
- **The keyboard's light on Windows** (`IKeyboardLight`, the `media.keylight` dial): Reason. Windows has no API for it;
  each maker's keyboard has a tool of its own.
- **Night Shift on Windows, and on Linux desktops without GNOME's settings daemon** (`INightShift`, `display.nightshift`):
  Reason. Windows' Night light has no setting an app may change (as Focus); KDE and the rest keep a night light of their
  own, or none, behind no shared setting.
- **Back to the last app on Windows, and on Linux under Wayland** (`IAppSwitcher`, `snap.lastapp`): Reason. Windows brings
  another app forward only for the one in front or the one given the last input, which a phone's key or a slide never is
  (never rounded); Wayland (XWayland included) says nothing of other apps' windows.
- **Magic Mouse gestures on Windows** (`ITouchSource.ReadsMagicMouse`): Reason. Windows' Magic Mouse driver hands an
  app scrolls, never the fingers on its back.
- **Trackpad gestures on Linux** (`ITouchSource`): Reason. Under Wayland no app is given a touchpad's fingers (libinput
  reads them for the compositor alone), and X11 hands an app a touchpad's motion and the desktop's gestures, not its
  fingers.
- **The pointer leaving the notch** (`IPointerPresence`, Linux only): Reason. Only XWayland loses the news; the other
  heads always hear it.

## Side notches

- Chip `sides` (no tab), Settings page `Sides` (group Screen, `ShowsInPanel`), deck keys `sides.left` and `sides.right`
  (lit while out) and `sides.here` (the side at the pointer's edge), `IGlobalKey` owners `SideNotch.Left` and `SideNotch.Right` (shortcuts, none to start with), Get started
  step `sides.opened` (goal files, marked by a rest at the edge opening one), `Usage` `sides.open` (with `from`: rest, key,
  deck, here; the side; the shelf's id), `sides.peek` (the shelf's id) and `sides.edge`. Settings are `SideNotch*`; the edges, the displays, the lips' places
  and the shortcuts are `MachineKeys`. Off until an edge is turned on.
- **The arithmetic is `SideEdge` and `SideRest`** (SDK, tested): which edges a display offers (never the Dock's or
  taskbar's, and only an outer stretch, by `KvmLayout.OuterStretches`, the rule Keyboard and Mouse crosses by), the
  lip's span (30% of the usable height within 80 to 220 points, never over half, where it was put, inside its stretch),
  the swelling by distance alone in steps, when the pointer is at the edge, the halves, the shelf's frame and when the
  pointer keeps it out. A rest opens once it's lasted `SideNotchRest` without a mouse button (a button held there is a
  window dragged to Snap's half), and the edge then waits for the pointer to leave before another counts. A rest counts
  only beside the lip's span (`SpanSlack`, 24 points past either end), as a maximised window's scroll bar is at the right
  edge; the lip ignores the mouse and isn't dragged (Settings places it). A Dock that hides on a side could come out on
  any display, so that edge has no side anywhere; a taskbar on a side takes that edge of its display, or every display's
  when it hides.
- **The head's part is `ISideWindows`** (SDK): the displays, the pointer and its buttons, full screen, the lips and the
  shelf's window. `MacSideWindows` (a non-activating `NSPanel` per lip that ignores the mouse, one `CALayer` pill set with
  actions off; the shelf a borderless MAUI window, both just under the Dock's level) and `WindowsSideWindows` (a layered
  window per lip, `WS_EX_TRANSPARENT | WS_EX_NOACTIVATE`, topmost, drawn with SkiaSharp only when it changes; the shelf
  borderless, topmost, `MA_NOACTIVATE`) and, on Linux under X11, `LinuxSideWindows` (a GTK window per lip drawn with SkiaSharp,
  an empty input region, no focus on map, EWMH's above and sticky; the shelf kept from the keyboard through `PanelKeyboard`
  and placed by `XMoveResizeWindow`; the pointer, buttons and full screen from `X11Desktop`). None under Wayland. Never a
  Core Animation animation for the lip.
- **`SideNotches`** looks at the pointer on a timer only while a side is on: every 200 ms far from every lip, every 40 ms
  near one or while one's out; the lips are drawn again only when their swelling changes. It folds the side away once the
  pointer's been off it 350 ms (unless its shelf holds it), on Esc (every key handed on through `WatchAll`, owner
  `SideNotch`, only while one's out), on the shortcut or Deck key again. No side while presentation mode is on or on a
  display a full-screen app has. It slides out over the apps and never moves them.
- **The key at the edge** (`sides.here`, `SideNotches.ToggleHere`): a key bound to it (Settings ▸ Sides ▸ At the edge,
  `KeysRow`, a key held on its own, none to start with) opens the side whose lip the pointer is within `SwellReach` of, at
  once, with no rest, or folds the one that's out. It's how a side opens where Keyboard and Mouse crosses that edge.
- **A shelf's keys** (`ISideShelf.TakesKeys`, `Key`): while it's out its card may take the keyboard, as the panel may while
  the pointer's on it (`IPlatformUi.AllowTyping`, let go of as it folds, giving the keyboard back), and its keys
  (`IPlatformUi.TrackKeys`, named as the Mac names them) go to the shelf first. The window takes the keyboard on a click,
  or at once when the side was opened by a key (the shortcut, the key at the edge: `TakeKeyboard`). Esc still folds it
  away. `TrackKeys` is every head's now: Windows' `TrackedKeys` (a `WH_KEYBOARD` hook on the UI thread, the foreground
  window's newest view, never a text box's keys) and Linux's key controller per window, so the Prompter tab's keys work
  there too.
- **Peeks** (`SidePeeks`, SDK): a feature asks for its shelf by id (`Peek`) without knowing the sides; the side holding it
  slides out on the pointer's display first, only while none is out, and folds after `SidePeeks.For` (3 s) unless the
  pointer comes onto it. Never while presenting (no sides then).
- **Sharing an edge**, decided so it isn't asked again:
  - **The plate and a side on one edge** both stay: the plate reveals as the pointer reaches its band, a side opens on a
    rest at its lip (or by a key), so they don't take each other's pointer. Whoever wants both places the lip
    (`SideNotchPlaces`: top, middle or bottom) away from where the plate is shown; neither moves for the other.
  - **Keyboard and Mouse beyond an edge** has that edge: a push crosses before a rest could count, and the side there is
    opened by the key at the edge, its shortcut or its Deck key, never by a rest. Settings ▸ Sides says so under At the
    edge.
  - **Landed and the Capture tab's latest shots** both stay, over one list of files (`CaptureShelf`): the tab's few latest
    with their actions, for what was just taken, and Landed the shelf of everything, by day, beside the work.
  - **Landed's peek** is the side itself sliding out for a moment (`SidePeeks`), the new file at the top, rather than a
    picture on the lip; and Space shows a file big on the shelf rather than in Quick Look, so every head has it.
- **What a side holds is an `ISideShelf`** (SDK, `chip.SideShelf<T>()`, id lower case and never renamed), or one of an
  `ISideShelfSource`'s (`chip.SideShelves<T>()`, registered by it alone, never `[Singleton]` as well), picked per edge
  (`SideNotchShelves`: `side|id`, and `side.Bottom|id` for a second in the lip's bottom half, which splits it into two pills
  with `SideEdge.HalfGap` between, each swelling and opening its own); its view is made fresh each time the side opens,
  for the width and height it's given, its state in the chip's services, `Changed` making it again (raised only while it's
  out), `Closed` letting go of anything it watched. A live view (`ILiveView`, or a `ScrollView` round one) is ticked every
  second while it's out. The side knows no chip. The shelves: `landed` (Capture), `tray` (the tray's own tab, three tiles a
  row), and Core's `CoreSideShelves`, as only Notcho knows the tabs and items: `readings` (the plate's tiles, Settings ▸
  Plate's, stacked at the plate's largest on a clear fill) and `tab.<tab id>` for every tab that can be a desktop widget,
  built by `TabFactory.Build` as a widget is, its `OnOpen` and refresh as it opens and every minute, watched only while
  it's out. The menu bar's hidden items are the Menu Bar tab's shelf (`tab.menubar`), so a Mac's alone.
- **Files dropped on a side**: a shelf that `TakesFiles` (the tray's) is handed what's dropped on its open side's window
  (`Drop`, from Shiny's `IFileDropService`, which every MAUI window has); `Usage` `sides.drop` (the shelf, the count). While
  a side holding one is on, the head's `IFileDrag` is watched (counted, as Keyboard and Mouse watches it too), and files
  carried to that lip with the button held count as a rest (`from` `drag`), where a plain button held never does.
- **Looks and motion**: the sides have a look of their own (`SideNotchLook`: empty for the panel's, or Solid, Clear,
  Frosted, Smoke, Paper, Liquid Glass), the lip its colour made solid. Clear, Smoke and Paper are `NotchFillKind`s
  (stored by name, never renamed) that every surface's fill can be, painted as the kinds a head already draws by
  `NotchFill.For` (Clear a barely tinted glass, offered only where the head blurs; Smoke Liquid Glass, frosted glass or a
  dark solid; Paper a warm dark gradient, and a cream one while the system's appearance is light), through `Ui.Paint`. What
  a surface holds is dressed for its fill by `SurfaceText` (SDK, `NotchFill.TextLook`): over Clear every label has a soft
  shadow; on Paper's cream the dark palette's colours (`Ui.Text`, `Secondary`, `Tertiary`, the raised and separator
  greys) become ink and paper (`SurfaceText.Ink`, tested), symbols are tinted again, and bold titles from 15 points are set
  in a serif. It follows the views added later and a colour set later, so a view never picks its colours for a look. A side pours out of its lip and folds back in, its rows
  dripping in, by `SideMotion` (SDK, tested: one function of time each, no clock), set by a MAUI `Animation` only while it
  moves; the open panel's rows drip in by the same rule with `NotchMotion` Pour (Settings ▸ Notch ▸ Motion, Slide to
  start with: the notch's own morph alone), through `MotionKit.Drip`. Nothing moves where the system asks for less motion
  (`IPlatformUi.PrefersReducedMotion`: Reduce Motion on a Mac, animation effects off on Windows, GTK's animations off on Linux).
  The panel's motion is Slide or Pour, never none (the morph is the head's own); the desktop widgets keep the panel's look;
  Windows' Mica and Acrylic stay the shelf's backdrop there, not a look of their own.
- **Landed** (Capture's, `LandedShelf`, `LandedService`, `LandedRules`, tested): the capture folder's screenshots and
  recordings (in a folder of the person's that holds other things, the Desktop or the home folder, only those named as the
  system names captures) and Notcho's latest, read off the main thread each time it opens; kept ones at the top
  (`CaptureLandedKept`, paths, `LocalKeys`), then by the computer's day, at most 80. A row opens its file; keep, copy, show
  and the Trash (a second press, never a kept file, `ProtectedPlaces` asked, only where `CanTrash`, never deleted).
  Settings ▸ Capture ▸ Landed: **Peek when something lands** (`CaptureLandedPeek`, off to start with: `SidePeeks` as a
  capture lands, or a download with those on) and **Downloads too** (`CaptureLandedDownloads`, off: Downloads' top level,
  what's finished there (no browser's unfinished extension, `LandedRules.IsLandedDownload`) in the last week, the newest
  40, by day among the captures, a `FileSystemWatcher` on it only while it's on, a file read 1.5 s after it lands). Its
  keys (`LandedRules.Key`, tested): Up, Down, Home and End pick a row (lit, scrolled to), Return opens it and folds the
  side, Space shows it big over the list (the picture itself, a movie's frame), Primary+C copies, Primary+Backspace asks
  for the Trash as its button does, and typing finds by name (any case, with or without accents; Space is part of the
  words once finding, Backspace takes one off), the first found picked. What the keys do happens on the main thread's
  next turn, as a head may hear them inside a hook. A row dragged past 6 points drags its file out (`IFileDragOut`, SDK:
  `MacFileDragOut`, an AppKit dragging session with the file's URL and icon; `WindowsFileDragOut`, the shell items' data
  object through `SHDoDragDrop`), copied or linked where it's let go, never moved. `Usage` `landed.preview`, `landed.drag`
  (the kind, whether it started), `capture.thumbnail`; a download's kind is `download`, never its name.
  **Save screenshots at once** (a Mac's, `ISystemScreenshots`, `MacSystemScreenshots`) is the screenshot tool's own
  `show-thumbnail` in `com.apple.screencapture`, read as the page is made and written at once, never a setting of
  Notcho's: without the thumbnail a shot is saved straight away, so it lands (and peeks) at once. Not the shelf's
  multiple picks, nor finding by the words in a picture: it's one file at a time, by name. Nor a Move to the Trash after
  some days: a screenshot can't be made again, and nothing takes what can't by itself.

## Menu bar, Dock and folders (resting on the system's icons)

- Chip `hover` (no tab), Settings page `Hover` (group Screen, `ShowsInPanel`: Menu bar, Dock and folders), `Usage`
  `hover.reading` (the kind), `hover.dock` (the count, `from`: rest, drag), `hover.bring`, `hover.drop`, `hover.folders`,
  `hover.folders.drop` (counts moved and copied, the row's kind), `hover.folders.failed`; never an app, a title, a folder
  or a file. `HoverMenuBar`, `HoverDock` and `HoverFolders` are off to start with; `HoverFolderLast` is a `MachineKey`.
- **The head's part is `IDesktopIcons`** (SDK; `MacDesktopIcons` through Accessibility, as Snap is, and Windows'
  `WindowsDesktopIcons` with only the folder, so its Settings page offers only the folders): Control Center's
  status items by their identifiers (`HoverRules.MenuBarKind`: only `com.apple.menuextra.*`), the Dock's application items
  (title, app, running), an app's `AXWindows` (minimised ones too), `AXRaise`, and files opened with the app through the
  workspace. The little window is the side notches' (`ISideWindows.Configure`), so it never takes the keyboard.
- **`HoverService`** looks at the pointer only while one is on: every 250 ms, every 60 ms near a display's edge, the
  icons read at most every two seconds and only near an edge; a rest (`SideRest`, `HoverRest`) with no button held opens
  it, and files carried to a Dock icon count (the head's `IFileDrag`, counted). Over the menu bar a reading from what the
  heads already have (`IBatteryReader`, `IAudioControl` and `ISoundDevices`, the clock's date and ISO week, the connection
  that reaches out, `INowPlayingService`), never fetched, and never the Wi-Fi network's name (macOS gives it only with
  Location); over the Dock the app's windows, a click bringing one forward and
  files let go on it opened with the app. It stays while the pointer is on the icon, the window or between them
  (`HoverRules.Keeps`) and folds 300 ms after. Nothing while presentation mode is on. The arithmetic is `HoverRules`
  (tested), the words `HoverReadingTests`.
- **Dropping into any folder** (`HoverService.Folders.cs`): files carried and held still (`HoverRest`) over a file manager's
  window or the desktop ask the head for its folder once (`IDesktopIcons.FolderAt`: the element under the pointer through
  Accessibility, its window matched by frame among the Finder's windows and their targets through Apple events; on
  Windows the window under the pointer matched among the shell's windows, the tab showing, its view's folder), and the
  folders window opens beside the pointer: Here, where this kind of file went last (`HoverFolderLast`, by extension), the
  folders inside by name (hidden ones left out, at most `FolderDrop.MostInside`) and a new folder. Held still on one while
  still dragging opens its folders; let go on a row and the files go there (the row by the drop's place in the window),
  moved on the same disk and copied to another, never over a file that's there (`FolderDrop.Target`, a number after the
  name), never a folder into itself. It goes once the drag ends. No typing to find a folder: the window never takes the
  keyboard, and during a drag the keys are the app's under it. The rules are `FolderDrop` (tested).

## Quick edits (what Notcho can do to the files picked)

- Chip `quickedits` (no tab), Settings page `QuickEdits` (group Tools, `ShowsInPanel`: what it does, its key through
  `KeysRow`, and Try it), deck action `quickedits.offer` (a key is a binding of it, none to start with), `Usage`
  `quickedits.offer` (`from`, counts) and `quickedits.do` (the offer's id); never a file.
- **What's picked** is the head's `IFileSelection` (SDK): `MacFileSelection` (the Finder's selection through Apple events,
  only while the Finder is in front; Automation, asked the first time) and `WindowsFileSelection` (the shell's windows
  through source-generated COM: the one whose browser is the foreground window, or the desktop's view, its selection as
  shell items and their paths). None on Linux.
- **What's offered** knows no chip: every drop target the notch offers a drag (`INotches.DropTargets`, Core's `Notches`:
  the tray, the Converter, sharing, presenting, Episode, the Assistant, In use, trusting an app) that `Offers` the paths,
  handed them by `INotches.Drop` as a drop on the primary display's notch would be, and a picture's text copied where
  `IScreenCapture.ReadsFileText`. A new thing to do to files is a drop target, and is offered here with nothing more. The
  little window is the side notches' (`ISideWindows`) at the pointer, which never takes the keyboard, folding once the
  pointer has left it or if it's never reached. The rules are `QuickEditRules` (tested).

## Window sets

- Chip `windowsets` (no tab), Settings page `WindowSets` (group Screen), side shelf `windowsets`, deck keys `windowsets.open`
  (a `set` parameter, the set's name) and `windowsets.save`, `Usage` `windowsets.save`, `.open` (with `from`: side, deck,
  settings; counts only), `.replace`, `.delete`; never a set's name, an app or a title.
- A set is what's open (the head's `IAppWindows`, SDK: `MacAppWindows` and `WindowsAppWindows` over Snap's
  `IWindowSnapper`, `LinuxAppWindows` on X11 through EWMH's client list and `_NET_MOVERESIZE_WINDOW`, front to back, each
  with `SnapWindow.AppPath`: a Mac's bundle, a Windows program's .exe, a Linux process's executable) saved as each window's
  app, its place among that app's windows, its frame in the head's units, and which joined group it was in. Opening moves each open window to its one's frame, then opens the apps that have none through the
  head's `IAppLauncher` (by path, once each) and places their windows as they come, for ten seconds. All of it is
  `WindowSetRules` (tested: written as a line with its names and paths escaped, matched by path before name, names made
  unique). `WindowSets` is a `MachineKey`: frames fit this computer's displays. Minimised windows and those on another
  Space or virtual desktop aren't saved. It needs what Snap needs (Accessibility on a Mac); none under Wayland.
- **Joined windows** (`JoinedWindows`, a lifecycle; `WindowSetsJoin`, off to start with, and `WindowSetsJoinLayout`, a
  `JoinLayout` by name, never renamed): a window dragged by its title onto another's title band, held there
  `JoinRules.JoinHold` and let go, joins it (and its set), and the set is arranged in the room it had (columns, a grid, a
  main window and a stack, a bento). Moving one moves the others as much; resizing one moves the edges that met its edges,
  so shared edges stay shared (`JoinRules.Follow`); one minimised takes the set, one brought back brings them; one gone for
  two seconds leaves. It's heard by looking at the windows (`IAppWindows.Windows()`, the pointer and the button) on the
  main thread's timer only while joining is on or something's joined, every 250 ms and every 50 ms while the button's
  held, never by the system's window events, so every head is the same code; what Notcho moved is told from what the
  person moved by the frame it put it at. Joins last while Notcho runs, kept only in a saved set, which joins them again as
  it opens them. Deck keys `windowsets.arrange` (a `layout`, empty for the next) and `windowsets.unjoin`, for the set the
  window in front is in; Settings ▸ Window sets has the switch, the layout and each set joined now. All its arithmetic is
  `JoinRules` (SDK, tested), the rest `JoinedWindowsTests` over a pretend desktop. `Usage` `windowsets.join` (the count,
  the layout), `.arrange`, `.unjoin`, `.minimize`.
- **The Assistant's tools** (`WindowSetsAiTools`, source `windowsets`): `windowsets_list` (each set's name and apps) and,
  with writing on, `windowsets_open` through `WindowSetsService.OpenAsync` (`from` `assistant`). Saving is left to the person.

## Assistant (AI chat)

- Chip `assistant`, tab `Assistant`. Conversations are Shiny.AiConversation sessions (`IAiSessionManager`, SQLite in
  `LocalApplicationData/Notcho/Assistant`); the tab is the list, and the open one an `AgentView` over an `AgentRunner`
  that `AssistantService` keeps (so a rebuild never drops a streaming reply). `AssistantAgentSession` turns the stored
  messages into AG-UI ones for the view and runs turns through `RunAgUiAsync`; A2UI surfaces come from the lazy
  `render_ui` tool.
- **Services** are `AiProvider` lines in `AssistantProviders` (`id|kind|model|endpoint|name`), one answering
  (`AssistantProvider`), all through Microsoft.Extensions.AI: Notcho's own `ClaudeChatClient` for Claude
  (`Services/Claude`, the Messages API over `HttpClient` with a source-generated `ClaudeJson`), the OpenAI client for
  every other kind at its endpoint (`AiProviderInfo.All`). Never Anthropic's SDK: its JSON is all reflection, which
  NativeAOT can't run (every request threw). A Claude feature the Assistant needs is added to `ClaudeChatClient`, with
  a canned-HTTP test in `ClaudeChatClientTests`. Keys are `Secrets` (`AssistantKey|<id>`), so they sync;
  Copilot's GitHub token too (`CopilotSignIn`, the device flow, exchanged for Copilot's short-lived token per call).
  `IChatClientProvider` has no session, so the answering service is global, from the next message on.
  The computer's own model is the kind `OnDevice` (stored by name: never renamed), the head's `IOnDeviceModel` (SDK;
  `MacOnDeviceModel` only, so Windows and Linux never offer it): macOS 26's FoundationModels, which is Swift only, so it's
  reached through Notcho's own Swift library (`src/Notcho.OnDevice`, `@_cdecl` C functions, built by `swiftc` in the Mac
  csproj, FoundationModels weakly linked for macOS 14, in MonoBundle as a `PluginLibrary` so it's signed with the app),
  loaded by its path under `AppContext.BaseDirectory` and called through function pointers with an `UnmanagedCallersOnly`
  callback. `OnDeviceChatClient` is its `IChatClient`: a fresh session given the whole conversation each call, snapshots
  handed on as what they add, tokens the system's count or an estimate (so compaction works), and no tools
  (`AiProviderInfo.TakesTools` false: the framework runs tools inside its own session, outside the session's loop).
  `OnDeviceRules` says when it's offered (the system has it and this computer can run it, even while it's off or getting
  ready) and why it can't answer; its context is the model's own `ContextSize` (`AiClients.ContextWindow`).
- **The person's own words**: `AssistantInstructions` (typed behind a `SettingsForm` Save in `AssistantPromptsSections`)
  goes into every turn's system prompt straight after the persona (`AssistantPromptRules.InstructionsPrompt`), and
  `AssistantPrompts` (`id|name|text`, names lower case and unique: `AssistantPromptRules.CleanName`/`UniqueName`) are
  offered over the AgentView's own message box (found by its `AgentViewComposer` id, `AssistantPromptPicker`, slots made
  once and shown in place) while it's a slash and a name; a message that's `/name` alone is expanded in
  `AssistantService.OnRunPreparing`, so the model never sees the bare name. Placeholders are `{clipboard}`, `{date}` and
  `{time}` only. Both sync.
- **Searching conversations** is the library's store (`IAiSessionStore.SearchMessages` for what was said, its session
  list for titles, matched by its `SearchText`), put together by `AssistantSearch.FindAsync` (tested over
  `InMemoryAiSessionStore`): a conversation once, titles first. What's typed and found are `AssistantService`'s
  (`SearchText`, `Found`), as the tab is built again for each result; `AssistantSearchBox` follows `TaskBox`'s keyboard
  rules and takes the keyboard back in the rebuilt tab (`SearchTakesOver`), and holds the panel open (`IsTyping`); where
  the panel can't be typed in, `AssistantSearchEntry` asks in the quick entry popup. The words are never in `Usage`.
- **What it costs**: a conversation's tokens are the library's (`AiSessionDocument.Usage`, on its row). The month's per
  service are Notcho's: `AssistantUsageInterceptor` takes the answering service as a turn starts and adds the turn's
  `AiTurnResult.Usage` to `AssistantUsageLog` (`usage.json` beside the conversations, source-generated JSON, never a
  setting, so never synced or backed up); the title interceptor's own requests aren't counted. An estimate is made only
  from the person's own price per service (`AssistantPrices`, `id|in|out` per million, synced, typed in the service's
  form); Notcho has no price table, and the services on this computer take none. All of the arithmetic is
  `AssistantCosts` (tested).
- **Other chips that want a model to write** (Episode's titles and chapters, Meeting minutes' summary, Translation with AI picked) take `IEnumerable<IAiChat>` (SDK; the
  Assistant registers `AssistantAiChat`, its answering service's client) and go without when there's none or it isn't
  `IsReady`. Never a reference to the Assistant chip, and never a client of their own.
- **Tools** come from chips: an `IAiToolSource` (`chip.AiTools<T>()`, registered by it alone) gives its read tools always
  and its writing ones only with `AssistantToolsWrite` on for it. `AssistantInterceptor` adds them per turn, so Settings
  and permissions apply at once. A tool source never asks the person itself: approval is Settings' per-tool choice
  (below), applied by the Assistant for every source alike, and its `Instructions` say what to confirm first. Every
  source describes its tools for Settings (`Describe()`: an `AiToolInfo` each, its name, a title and a line in the
  person's words in all three languages, whether it writes, and its `Default`), and `AssistantToolChoiceTests` checks that
  every registered source describes every tool it gives. A tool is written by hand (SDK `AiToolKit.cs`: `HandMadeTool` or
  `AiToolKit.Tool`, a JSON schema and a function, its arguments read with `ToolArgs` or `AiToolKit`'s `Text`, `Flag`,
  `Number`, `Day` and `Cut`), never made from a method by reflection, which NativeAOT can't do; it answers compact JSON
  built from `JsonNode`s, or a sentence when there's nothing to give. Its name starts with its source's id
  (`ChipAiToolsTests`, `WorkAiToolsTests`), it acts through its chip's own service so the same rules hold as on the tab or
  in Settings, and nothing a call carries goes into `Usage` or breadcrumbs. The sources so far:
  - `contacts` and `calendar` (Shiny's own tools), `tasks`.
  - `minutes` (`minutes_search`, `minutes_get`; read only, never starting a recording), `today` (`today_overview`,
    `today_wrapup`; read only), `uptime` (`uptime_status`; `uptime_check_now`, `uptime_add_watch`) and `ports`
    (`ports_list`; `ports_stop`, never Notcho's own process, one read on demand that never starts the tab's reading).
  - `clipboard` (off until switched on, `OnByDefault` false: the recent text clips, cut short, never a picture; `clipboard_copy` to write, through
    `ClipboardService.Copy`: what a password manager marks concealed never reaches the history, so never the model);
    `tray` (`tray_list`, `tray_read` giving a file's text: a text file's, a PDF's or an office document's through
    Shiny.DocumentConvert as Markdown, a picture's through `IScreenCapture.RecogniseFileTextAsync` where `ReadsFileText`,
    cut to `TrayAiTools.MostText`; `tray_add_text` to write, a file in Documents/Notcho put in the tray); `weather`
    (`weather_now`, the chip's own places only, fetched only when stale); `currency` (`currency_convert`); `stocks`
    (`stocks_quote` for any symbol, `stocks_followed`). A file is given as its text, never its bytes: a tool's answer can
    carry a picture to Notcho's Claude client, but other services would get it as base64 text, and
    `AssistantAttachments` is the Assistant's own.
  - `capture` (`CaptureAiTools`, the Capture chip's): only `capture_screenshot`, a writing tool, so only with writing on
    for it. A `scope` of `window` (the window in front, `IScreenCapture.FrontWindowAsync`, taken without pointing; the
    Mac's only, so none elsewhere), `screen` or `area` (the person drags it out; Esc comes back `cancelled`), taken through
    `CaptureService.StartAsync` as its buttons are (the panel folded away through `INotches.FoldAway`, Capture's
    settings applying), which returns the saved path for the tool to wait on. It answers the file's name and folder,
    and puts it on the clipboard or in the tray only when asked (`copy`, `tray`). Refused while presenting, while Capture
    is busy, and without Screen Recording (it says where to allow it, never `RequestPermissionAsync` from a call).
    `Usage` `capture.screenshot` with `from` `assistant`, the scope and the outcome, never the file. Capture's Deck keys
    (`capture.area`, `.window`, `.screen`) are left to it: `DeckAiRules.OwnTools` keeps them out of
    `list_actions`, and `run_action` points at the tool. An action an AI tool of its own does better goes there too.
  - **Every Deck action** is one source, `deck` (`DeckAiTools`, the Deck chip's): `list_actions` (a query, over the
    catalogue, or the chips' own `IDeckActionSource`s without it) and, with writing, `run_action` (an id, a `value`,
    `parameters` by name), run through `DeckService.RunActionAsync` as a key's press is (`Usage` `deck/<id>` with
    `from` `assistant`). One tool for them all, never one per action. What it shows, runs and fills in is
    `DeckAiRules` (tested): it leaves out what the search does (`DeckAction.NeedsPicking`: a script, or an address, a
    file or text with no default), fills in a number, a choice or a colour as the search does, never runs
    `PersonOnly` (`minutes.record`) and runs `StartsOnlyByPerson` (the camera bubble, On air's cards, the lights'
    music) only to stop them. An action AGENTS.md says only a person's press starts goes in one of those two lists as
    it's added.
- **Each tool's choice** (Settings ▸ Assistant: a section per source that's on, after the Tools section's switches, its
  read tools apart from those that change things, each a row with a tick and, while ticked, an Ask first chip; never a
  fold that builds the page again) is **Allowed**, **Ask first** or **Never** (unticked), kept in `AssistantToolChoices`
  (`name|choice` lines, a part as `tool/part|choice`, only what differs from its default; synced, never in `Usage`). The
  source switch and Allow changes stay the masters: a choice counts only while its tool is given. The rules are
  `AssistantToolRules` and `AssistantInterceptor.Chosen` (tested): Never isn't given and the model is told nothing of it;
  Ask first is wrapped (`AskFirstFunction`), its description saying the person is asked. Everything is Allowed to start
  with but `ports_stop` (`Default`) and what runs scripts or Shortcuts (`DeckAiRules.DefaultChoice`), which ask first. A
  tool with parts gives them as `AiToolInfo.Parts`, and `PartOf` names the part a call is for: every Deck action under
  `run_action`, in a section of its own: a search and Show all over one cell holding the actions' list, grouped as the
  catalogue groups them, shown and hidden in place (a table row hidden keeps its line, so many rows that come and go are
  one cell's list instead); the Deck reads the choices through the SDK's `IAiToolChoices` (the Assistant's), so `DeckAiRules` leaves a Never action out of
  `list_actions`, refuses it by name (`DeckAiRefusal.Never`) and marks one that asks first `asks_first`. `PersonOnly` is
  "Only you", `OwnTools` points at its tool and one that `NeedsPicking` is only on a key, all without a choice;
  `StartsOnlyByPerson` has one, for stopping it.
- **Ask first** is Notcho's own, as Shiny.AiConversation's AG-UI bridge interrupts only for `ask_user`, which ends the
  run and leaves the answer to the model: the wrapped call waits on `AssistantApprovals`, which posts an AG-UI activity
  (`notcho-approval`) into the run the AgentView is drawing (`AssistantAgentSession.RunAsync` merges it among the
  session's events), drawn by `AssistantApprovalCard` with Allow and Don't. Only that press answers; no answer within
  `AssistantApprovals.Wait` (two minutes), the turn stopping, or no conversation on screen (a spoken turn) is a no, and
  the call's result tells the model why. `Usage` `assistant.tool.asked` and `assistant.tool.declined`, with the source's
  id only, never the arguments.
- **Screen** (`Screen/`, tool source `screen`) is the one source off until switched on (`IAiToolSource.OnByDefault`
  false, `AssistantToolsOn`). Reading: `screen_look`, `screen_point`, `screen_mark`. With Allow changes on for it:
  `screen_act` (a batch of steps, one a line, on the latest look's controls by id: press, focus, type, pick, scroll,
  show, increase, decrease, menu, wait; `ScreenSteps`, tested) and `screen_open` (an app by name, an address or a file,
  the head's `IAppLauncher`). **Controls first**: those steps are the control's own accessibility action
  (`IScreenElements.Act`: AX actions and attributes on a Mac, UI Automation's patterns on Windows, AT-SPI's Action,
  EditableText, Value, Selection and Component on Linux), and without Drive the pointer never moves, no key is posted,
  and `ScreenSteps` refuses a click at a place, a key or a drag by name, saying where Drive is turned on. A password
  field is never typed into.
  - **Drive** (`AssistantScreenDrive`, Use the mouse and keyboard, a `MachineKey`, off to start with, under Allow changes;
    Accessibility on a Mac through `ScreenDrivePermission`, in the Screen section's permissions while it's on) is the only
    way the mouse and keyboard are used, and only where the head can drive (`ScreenTools.CanDrive`: an `IRemoteInput`, the
    highlight, `IInputCapture.CanWatchOwnInput` and `IScreenElements.CanTellFocus`), never while presenting. It adds
    `ScreenSteps`' `click`, `double`, `right`, `middle`, `drag … to …`, `hover`, `scroll x,y`, `key`, `write`, `hold` and
    `let go` (`ScreenStepRules`; at most `MostSteps` a batch, `LongestWait`, `LongestWrite`; `cmd` is ⌘ on a Mac and Ctrl
    elsewhere). A place is the look's picture pixels and carries the words for what's there (`"Send"`), which
    `ScreenRisk` weighs with the control the look has at that place, the riskier counting; keys have their own risks
    (shortcuts that send, delete, quit, close or empty; Return beside a send button or a recipient's field; any key in a
    terminal or the system's settings). `ScreenDrive` runs a batch: the pointer glides there (`GlideMoves`, fewer where
    motion is reduced) with the ring where it clicks, and goes back where the person left it at the end unless the
    batch ended on a hover; what's held is let go (`HeldInput`, the SDK's, the KVM's too) at the end, on Stop, a pause or
    any failure. Just before a `key` or `write`, the focused control is asked (`IScreenElements.Focused`): a secure field,
    secure input on a Mac, Notcho's own window or a hidden app refuses it; a click over Notcho or a hidden app
    (`AppAt`) likewise. While it drives it pauses on the person's own hands (`IInputCapture.WatchOwnInput(owner)`, owner
    `Assistant.Screen`, which passes over what Notcho posted), and the Esc watch passes over Notcho's own keys
    (`KeyStroke.Posted`, the event's mark), so a posted Esc never stops it. Dry run shows each place with the ring, a
    drag with an arrow and each key as Draw shows keys, and posts nothing. Get started step `assistant.screen-drive`.
    On Linux the keyboard's control is found by walking the active window for AT-SPI's focused state (the password role
    is `Secure`), within 1.5 s; a window too big to walk in that time gives its app alone, as an app that doesn't
    answer does elsewhere.
  - **Claude's computer actions** (`ComputerUseSteps`, tested): with Drive on and a Claude model that takes the
    `computer_toolset_20260801` toolset (`IComputerUseService`, `ClaudeToolset.TakesComputer`: no Claude 3, Opus 4.x or
    Sonnet 4.x), `ScreenTools` gives `screen_computer` beside `screen_act`, a `ClaudeToolset` that `ClaudeChatClient`
    declares as the toolset (zoom and the mouse's down and up turned off, as `Off`), each of its calls sent back as the
    toolset's own (`toolset_name`) and found through an Ask first wrapper by `GetService`. Each action becomes the same
    `ScreenStep`s, so the gate, the pill, the pause, the password rule and dry run hold: a screenshot is a look, a click
    with modifiers is held round them, a triple-click is a `double` of 3, a wait at most `LongestWait`. The pointer stays
    where the model put it. A failure is `Error: …` (the API's `is_error`) and the rest of that reply's actions answer
    `NotExecuted` (its batch is the reply's id). A conversation carried on with another service gets its computer calls
    as text. Usage `assistant.screen.computer`.
  - **A look** is the head's `IScreenFeed` (a still of the display with the window in front, Notcho's windows
  and the apps in `AssistantScreenHiddenApps` left out, at most `ScreenMap.LongSide`, JPEG) and `IScreenElements` (the
  window's controls, a secure field by its role alone; the last read's elements held until the next, so a step names
  one by id); places are the picture's pixels, turned into the desktop's points only by `ScreenMap` (tested), and drawn
  through `IScreenDrawing` (`ScreenMarks`). A control without a place (Linux under Wayland) is listed and used by id,
  never pointed at.
  - **What waits for the person** is `ScreenRisk` (tested, English, French and Spanish, whole words): pressing or
    picking what sends, deletes, buys, pays, installs or signs out; typing into a recipient's field or typing an address;
    any change in a terminal or the system's settings. Steps that only move (focus, scroll, show, menu, wait) never wait.
    The pill counts down (`AssistantScreenConfirmSeconds`, 3 to start with, 0 for until pressed) in amber with Cancel and
    Now (`IAgentHighlight.Show`'s `go`, `GoPressed`); Cancel stops that step and the rest, not the turn. Without a
    highlight it asks through `AssistantApprovals`, and with nobody to ask it's a no.
  - **Stopping**: the pill's Stop, Esc twice within a second while it acts (`ScreenTask` watches every key through
    `IGlobalKey.WatchAll`, owner `Assistant.Screen`, only while acting), the deck key `assistant.stop`
    (`ScreenDeckActions`, lit while it's working) and presentation mode starting. The person using the keyboard or the
    mouse (a key typed, or `IIdleTime` since the step began) pauses it before the next step, the pill grey.
  - **Settings ▸ Assistant ▸ Screen**: the colour (`AssistantScreenColour`, `ScreenColours`), the countdown, Dry run
    (`AssistantScreenDryRun`: shows each step on the screen and does none), a checker (`AssistantScreenChecker`, a
    service asked yes or no after a batch, within 8 s, so a look without a picture is enough when it says yes:
    `ScreenChecker`, never the on-device model) and the apps kept from it (`AssistantScreenHiddenApps`, by name: left
    out of the picture where the head can, their controls never read, never opened). Dry run and hidden apps are
    `MachineKeys`. Get started steps `assistant.screen`, `assistant.screen-guide`, `assistant.screen-act`.
  - `ScreenTask` keeps one turn's look, the head's `IAgentHighlight` (border and pill, never in a capture) and the
    marks, ended by `AssistantInterceptor.OnAfterTurn` through `ITurnAiToolSource`. A picture of the screen is never
    stored: in a tool's result the library keeps a line for it, `NewestScreenOnly` sends only the newest, and a service
    without images in tool results (`SupportsImagesInToolResults`, only Claude's) is sent it as a `DontStore` follow-up
    (`ScreenFrames.FollowUp`, hidden when read back). Not given while `IPresentationMode.IsOn`, which also stops it.
    `Usage` names are `assistant.screen.look`, `.point`, `.mark`, `.act` (steps, kinds, drive, dry run, outcome),
    `.computer`, `.open` (its kind), `.gate`, `.check`, `.stop` (with `from`): never an app, a label, a place, a key, a
    step's text or anything on screen. DevFlow `assistant-screen-drive` reads and dry-runs a Drive batch, and
    `assistant-screen-bench` times a request through the service answering with dry run forced on; neither posts input.
  - **Left out for now: realtime services** (spoken sessions over Microsoft.Extensions.AI's `IRealtimeClient`). It's
    there in 11.1.0 but experimental (`MEAI001`), with only OpenAI behind it; a realtime session is a conversation
    outside Shiny.AiConversation's, so nothing of it would be stored, searched, compacted or counted in `Usage`'s month,
    and Ask first has no AG-UI run to post into; and its replies are audio, which no head plays (`ITextToSpeechService`
    takes text). Once the client is out of preview and the voice library takes one, the Screen needs nothing new: the
    same tools, gate and highlight, with `ScreenLive`'s frames as the session's input when the screen changes.
  - **Live** (`ScreenLive`): only while a turn works on the screen (`ScreenTask.WorkingChanged`), it takes a look every
    half second (at most 2 a second) through the same feed, size and hidden apps, and keeps a 32×18 thumbnail of each
    (`IScreenThumbnails`, SkiaSharp; `FrameDiff` in the SDK, tested: changed when more than `CellsChanged` cells move by
    more than `CellLevel`). Looks go through it, so a batch's end settles by the screen (`SettleAsync`: until it's still
    for a look, at most 2 s) rather than a fixed wait, and a Claude computer action that changed the screen answers with
    the picture (only where `SupportsImagesInToolResults`; never in dry run). Nothing of it is stored. Pruning older
    pictures (`NewestScreenOnly`) changes earlier turns, which preserved thinking on the newest Claude models checks:
    watch for dropped thinking blocks on long screen turns.
  - **Planning from the first pause** (`AssistantScreenEarlyPause`, Start while I'm still talking, 600 ms to start
    with, 0 for off, synced): only with the Assistant's voice and Screen given. `EarlyPhrase` (tested) ends the phrase
    handed to the voice once the partial has been still that long, and the words after it go to `ScreenTalk`; a batch
    runs what only moves (focus, scroll, show, menu, hover, wait) at once, waits on the rest while the person's still
    talking (the pill saying so, at most `LongestWait`), and stops before it when they said more, handing the model
    what they said to plan again with (outcome `changed`). The voice library reads an empty final as nothing said, so
    it's the adapter's alone (`AssistantSpeechToText`). Typing while it acts isn't a change of course: Stop, Esc twice
    and push to talk are.
  - **Instant phrases** (`InstantPhrases`, tested in English, French and Spanish; the phrases are lines of
    `InstantPhrases.resx`, alternatives between `|`): a typed message that's nothing but "scroll down 3", "go back",
    "next tab", "zoom in", "open Safari", "press command T" or "click Send" is done at once by `ScreenTools.InstantAsync`,
    never sent to a model: only with Screen on, Allow changes on for it and (for keys) Drive, through the same look,
    gate, pill and steps as `screen_act` (a press by the look's control with that label), answered as a run of
    `AssistantAgentSession`'s own that isn't stored. Anything more goes to the model. Usage `assistant.screen.instant`
    (its kind). Not by voice: the voice library has no way to take a phrase from it before the model does.
  - **Coding agents** (`ScreenMcpServer`, `AssistantScreenMcp`, a `MachineKey`, off to start with; Settings ▸ Assistant
    ▸ Screen ▸ Coding agents): the Screen's tools over MCP (Shiny.Net.HttpServer.Mcp) at `http://127.0.0.1:47960/mcp`,
    loopback only, each request carrying this computer's token as a bearer token (`AssistantScreenMcpToken`, a
    `LocalSecret`; Copy the MCP setup puts the configuration on the clipboard, New token turns the old one away) and no
    `Origin`, so no web page reaches it. `ScreenMcpTools` (tested) gives what the Assistant would be given, through
    `AssistantInterceptor.Chosen` (Never left out, Ask first asked in the conversation on screen, a no without one),
    never Claude's computer actions, pictures in the results; an agent's look ends once it's been quiet for
    `ScreenMcpTools.Idle`. Usage `assistant.screen.mcp` (the tool's name).
- **A source the model isn't given still tells it how to get it** (`AssistantInterceptor.Hints`, tested): switched off,
  its `IAiToolSource.WhenOff` (Screen's: switch on Let the Assistant see the screen in Settings ▸ Assistant ▸ Screen, and
  allow Screen Recording where it isn't yet, in the person's language), so "what am I looking at?" gets how rather than
  "I can't see your screen"; switched on but not `IsAvailable`, its `Unavailable`; given without writing, where Allow
  changes is. Screen's `Instructions` say to `screen_look` first for anything about what's on the screen.
- **Files** wait in `AssistantAttachments` (never on the tab, which is rebuilt) until the runner's `RunPreparing`
  puts them on the last user message as AG-UI parts (`AgUiAttachments`, which the speech library turns into the turn's
  input); a bubble finds them by message id (`SentWith`) or, read back, in the message's parts. They come from a drop
  (`AssistantDropTarget`), the paperclip's panel (files, the File Tray, screenshots), a photo, or a phone's scan: a
  feature that wants a photo asks through `PhotoRequests` in the SDK, offering every `IPhotoSource` that `IsAvailable`
  by its own `Title` (the Mirror's selfie, a phone on the Scan page) and opening its `TabId` when it has one; whichever
  takes one first hands it back (`Deliver`). A photo sent unasked comes through `IPhotoTarget` (`AssistantPhotoTarget`).
  No chip references another (see **Scan from your phone**).
- **Voice** is Shiny.AiConversation.Voice's `VoiceConversation`, built by `AssistantVoice` (never
  `AddShinyAiConversationVoice`): it hears through `AssistantSpeechToText`, an adapter whose `Start` joins Notcho's one
  listening (`SpeechToText.ListenAsync`) and whose `Stop` leaves it, never registered as an `ISpeechToTextService` (that
  list is the heads' recognizers), and speaks through the head's
  `ITextToSpeechService`, silent where there's none. Its key is a binding of `assistant.talk` (one carried over
  from before bindings keeps `press=Tap`, a press then a push-to-talk tap; a new one is held to talk), a tap being a
  push-to-talk tap on the conversation the tab has open, and the view is given the conversation again after a spoken turn.
  From a phone (the Microphone page) the button is the key, and the listening hears the phone while it's attached: the
  voice needs nothing of its own for it.
- **Speech is shared; only push to talk takes turns.** Everything that hears (Dictation, the Assistant's voice, live
  captions, the Teleprompter, Translation's Speak, voice notes, and anything new) joins one listening,
  `SpeechToText.ListenAsync(SpeechListenOptions)`, and gets a `SpeechListening`: an async enumerable of `SpeechHeard`
  (a phrase growing, then final; or a problem, passing or `IsFatal`, the last thing before it ends) from when it joined.
  The first in asks for access and starts the microphone and recognizer, a feature arriving while that start is under way
  waits for it (one failing fails them all, nothing left on), and the last out stops them. Leaving is the enumeration
  ending (`break`, its token, `DisposeAsync`: at once) or `StopAsync` (the last out hears the phrase being said to its
  end, as Parakeet and Whisper finish it; one leaving while others stay waits up to 1.5 s for the final of a phrase it saw
  begin, else leaves at once). Never `ISpeechToTextService.Start` of a feature's own, never the `IAudioSource` directly:
  the head's microphone takes one capture at a time. The core is `SpeechListeners` over `ISpeechEars` (what to hear
  with, picked afresh at each start), tested with fake recognizers.
  - **Options** are combined (`SpeechSessionOptions.Combine`): words if anyone wants them, the last named language, on
    the device if anyone asks, the shortest pause asked for, echo cancellation if anyone asks, no processing only when
    all ask. A joiner needing more restarts the session underneath (`NeedsRestart`); leaving restarts it only to put the
    language back. The microphones are always Settings ▸ Speech's: a voice note listens live only when that's the
    microphone it records from (else its file is transcribed). A feature that works the audio out itself asks
    `Words = false` and takes `Audio` (16 kHz PCM, copied in the callback): Dictation with Parakeet or Whisper, so the
    recognizer runs only while someone wants words.
  - **Underneath** it restarts without ending anyone's enumeration when another engine is picked, other microphones are
    picked or plugged in so another is heard, a phone is attached or let go, or the recognizer stops by itself (three
    short-lived sessions in a row and everyone gets a fatal problem). Each listener reads its own inbox (`SpeechInbox`,
    64 waiting, a newer partial replacing an unread one, partials dropped before finals), so a slow one holds nobody up.
    `IsListening` (anyone in), `ListeningChanged` and `LevelChanged` are for what shows it.
  - **Push to talk** (Dictation, the Assistant's voice) is the one exclusive pair: each is an `IVoiceInput` (its own
    `[Singleton]` service implements it) and calls `VoiceInputs.TakeAsync(this)` (the SDK's singleton) as its key is
    pressed, which asks the other to let go if it's still listening (`LetGoAsync`: Dictation types what it has, the
    Assistant's voice pauses, its reply silent, until its key is pressed again). Captions and the Teleprompter never take
    a turn and are never asked to let go: they go on hearing. A new feature is added the same way, never by checking
    another chip's settings or state.
- **A phone as the microphone** (the Deck's Microphone page, module and grant `microphone`, in the Speech library) is
  `PhoneMicrophone`, a Shiny.Audio `IAudioSource` over the phone's 16 kHz PCM, registered by its class only (as an
  `IAudioSource` it would replace the head's microphone everywhere). While a phone is attached (`SpeechToText.FromPhone`)
  the shared listening hears it, for everyone in, with Parakeet or Whisper (`SpeechToText.ForPhone`: the picked one if it's
  a model that's downloaded, else whichever is, Parakeet first; the platform recognizer opens its own microphone, so
  never), restarting onto it as it attaches (`PhoneMicrophone.Changed`) and back onto the computer's microphone once it's
  let go. Settings' choices are never changed for it. An input offers itself to the phone with `IVoiceInput`'s default
  members (`CanStartRemotely`, `Name`, `RemoteProblem`, `StartRemotelyAsync`, `StopRemotelyAsync`): Dictation (hands free
  until the phone stops, then types), the Assistant's voice (a push-to-talk tap; the end of the phone's audio ends the
  phrase) and live captions (on, hearing the phone while it talks). Dictation and the Assistant still take their turn
  through `VoiceInputs.TakeAsync`. The module attaches the phone before starting the input (what's said meanwhile waits
  for the listening's next capture), ends the audio before stopping it, and lets the phone go once the input isn't
  `IsListening` (captions: once the phone stops talking to them), or the socket ends, or two seconds pass without audio:
  Dictation types what it has.

## The open panel's menu

- **One way to everything** (`PanelMenu`): the list down the panel's side, favourites first by name, then each other tab
  in its group, one group open at a time, every tab in it once; and along the top the search, the open tab's star, the
  pin and Settings (on the open tab's page); that bar goes along the bottom instead with `PanelBarAtBottom` (Settings ▸
  Notch), moved in place. There's no strip, no page of tabs and no recents: a new way to reach a tab
  goes in the list or the search, never beside them.
- **It closes** by itself once the pointer has left and nothing holds it (the pin, typing, a feature's `HoldsOpen`), asked
  again until whatever held it lets go. Settings put the pin on once, as they open; the pin taken off stays off from page to
  page.
- **A tour's step opens what it points at** (`OnTab`, or `Prepare` for a page of Settings), as it's started from anywhere,
  and names what to point at when its target isn't always there (`Otherwise`). `ChipTabIdsTests` fails on one that doesn't.
- **It opens** as the notch does, on the last tab. The nacho at the closed notch's right end (`PeekView.WithMenu`,
  `NotchMenuButton`) and a shortcut (a binding of Core's `notch.menu`, none to start with; `NotchMenuKey` is only what's carried over) open the same
  panel with the search ready to type, and fold it away again (`NotchController.OpenMenu`).
- **The keyboard**: the search is there on every tab, so the panel's window may take the keyboard only while the pointer is
  on it or it's being typed in (`PanelMenu.LetType`), or any click in the panel would take it from the app in front, which
  Snap and pasted snippets act on. Typing holds the panel open. Each head lets the window take it only while allowed
  (`IPlatformUi.AllowTyping`) and gives it back to the app that had it when typing ends: the Mac's `canBecomeKeyWindow`
  answered yes for that window, Windows' `WS_EX_NOACTIVATE` taken off (`PanelKeyboard`, the foreground handed back to the
  window `WM_ACTIVATE` named), and on Linux under X11 the notch kept ICCCM's "no input" kind otherwise (`PanelKeyboard`:
  the input hint off and no `WM_TAKE_FOCUS`, set again on every map) and `_NET_ACTIVE_WINDOW` asked for the one before.
  `TakeKeyboard` brings the window forward only as the system allows (Windows' foreground lock, the window manager's focus
  stealing rules): after a click on the notch, yes; after a shortcut it may be refused, and a click in the box brings it.
  Never round those rules.
- **The panel is one size**, whatever's open, so nothing moves from under the pointer: `Ui.PanelWidth` beside the list, and
  the height its bottom edge was dragged to on that display (`AppSettings.PanelHeight`, 620 to start with, 320 to 760, within the
  display). Never size it to a tab. `PanelView.FitBody` fits the tab to it: its `GrowingList` grows into the room or, a
  scrolling one, gets shorter; whatever's still too tall scrolls whole, from the top. So a new tab lays out at the width it's
  given, gives its list or its boxes a `GrowingList`, and needs no scroller of its own round everything.
- **Never a scroller within a scroller.** Either the tab's list scrolls and the panel is still, or the panel scrolls and
  the list shows everything (`GrowingList.Grow`; one attached by hand round a scroller says `scrolls: true`). A scroller
  with nothing to scroll (a table as tall as its rows, a strip that goes sideways) passes the wheel on: AppKit's keeps it,
  so `MacScrollWheel` does it there.
- **The closed notch keeps its width too** (`SteadyWings`): it widens by whole steps for what comes, and stays that wide for
  ten minutes after it was last needed. Nothing may size it by what it's showing at the moment.
- **The layout** is `PanelArea` (its sums tested). A tab with a size of its own
  (`ResizeBy`: the Teleprompter) has the panel to itself close under the camera: the header goes underneath, with the list folded away.
- **Every tab says what it's for**: `TabOptions.About`, one short line in each language (an `...About` key beside its
  `...Keywords`), what it does for the person, never its settings: a row's hint, and under its name in the search.
  `ChipTabIdsTests` fails on a tab without one.
- **Tabs with parts** (`TabOptions.PartOf`): a tab can be shown as a part of another (Units and Currency of Calculator,
  In use and Ports of Processes, RSS and Social of News, Minutes of Episode, the World clock of Timer, Clean's keyboard
  and screen and the Disk map, Duplicates and Apps of Tidy; pinned in `ChipTabIdsTests`), so the list is shorter without merging chips. A host named for the
  whole family says its own segment's name with `PartName` (Tidy is Clean in the list, Disk space on its switch). A part has no row; in the panel its host has a switch
  along the top (`TabFamilyView`, made by `TabFactory.Build`, host first, parts by `GroupOrder`), each segment opening that
  tab. Otherwise a part is a whole tab by its own id: built, rebuilt, refreshed and given its gear as itself, opened by a
  tour, a Deck key, the search or the last tab as itself, its own desktop widget (which has no switch). Its host's row is
  lit while it's open and opens on the part last open; a favourite of it is its host's (`NotchTabInfo.Leads`, written once
  at start, and the star takes the whole family off). `INotch.Body` is the tab's own view under the switch, so a chip
  finds its tab there. A part whose host isn't here (not available on this head) has its own row again. Merging tabs is
  done this way, never by renaming a tab id or moving a chip's settings.
- **Above the favourites** is Today alone (`TabOptions.AboveFavourites`): its own row at the top, over the list rather than
  in it (`PanelMenu.pinned`), so it never scrolls away; never starred, never in its group. It's where the day starts, not a tab that matters more; anything else that matters is a favourite.
- **Favourites** (`StripTabs`, named for the strip they were on) have no limit, and their order is the person's, never
  changed by what they use.
- **The list is quiet**: one thing stands out, the open tab (its row lit, its symbol in its group's colour). Everything
  else is grey and light in weight, with a group's colour (`HostTabs.GroupColor`) only a dot by its name, and on what the
  search finds. Favourites fold as the groups do (open to start with); opening a favourite folds the group left open.
  Don't add badges, buttons or colours to the rows.
- **The search is `AskMenu`** (no views, tested): tabs by name and keywords, the Deck's actions (`IActionCatalog`, the Deck
  chip's catalogue; the chips' own `IDeckActionSource`s without it) and pages of Settings. A number or a named choice fills
  in the action's parameter; one that needs an address, a file or a script isn't offered. Return does the first: a typed
  number's action, then a tab by its own name, then other actions, so a feature's name alone never does something. A new
  Deck action is found by its name with nothing more to do. It folds the panel away before it acts.
- **The list folds away** (`PanelListFolded`, its button at the start of the header): the panel is as narrow as the tab, and
  the same button slides the list out over it (`PanelArea.Place`), until something's picked or the tab is pressed; the
  button again, or Keep the list here at the list's end, puts it back beside the tab. It starts beside it, so what Notcho can do is seen. The Teleprompter always
  has it folded.
- **The gear turns the panel over** to the open tab's Settings page (`PanelSettings`, a `ChipSettingsPage`). Opening
  settings pins the panel, and leaving them puts the pin back. While they show the tab's changes don't build it again.
- **Settings are all in the panel; there's no Settings window but on Linux under Wayland itself.** What isn't the open tab's is **Notcho settings**
  (the list's last row, lit while it shows): General, Notch, Tabs and Plate (`CoreSettingsPage`, one class over
  `CorePages`), and More, a row for each feature's page that no tab's gear opens (Computers, Keyboard and Mouse, Lights,
  Paired Devices, Feedback). So a new page needs nothing done to be reached. `NotchController.OpenSettingsPage` decides
  where a page goes, and everything that opens one gets there (the gear, the search, a tab's links, a widget, a tour,
  `INotches.OpenSettings`).
- **The window** (`SettingsPage`) is only for Linux on Wayland itself (`NOTCHO_WAYLAND=1`), whose panel can't be typed in
  (`CanTypeInPanel` false; see **Where a head goes without**): a page with text boxes opens there, one without says
  `ShowsInPanel` true and shows in the panel. It shows the same pages, Notcho's own included.
- **A page lays out for the panel's width**, never the window's (`SettingsKit.CellContentWidth`), and one page is one
  feature's: a part of it that's opened from elsewhere is a section with `SettingsPageHost.StartAt` set to it (the polls in
  Presentation's), never a page of its own.
- **`Disappearing` comes before a page is built again**, not only when it's left: never forget a confirmation there.
- **A tab with room to spare has its everyday settings on it** (`TabSettings` in the SDK: a card of switches and steppers
  under what the tab does, as on Timer and Keep Awake), in the Settings page's own words, so the gear is only for the rest.
  Only in the panel (`ChipTabHost.InPanel`), never on its desktop widget.
- **What's over something else is added after it** (`PanelArea.Swap`): `ZIndex` says what's drawn on top, but AppKit gives
  the click to the view added last.
- Nothing is added once it's on screen (AppKit never realises it): there's a row per tab and a slot per result, shown,
  hidden and restyled in place. The menu is made once each time the panel opens, and stays as tabs change.

## Held presses (one list of actions, many ways to press them)

- **A Deck action can be held** (`DeckAction.Hold`: started on a trigger's way down, disposed on its way up; its token
  cancelled first when the hold is called off: Esc, another key with it, a lost trigger, a tap of a push to talk). How a
  trigger's down and up are read is the action's `PressStyle` (`DeckPressStyle`: `Tap`, `TapOnUp`, `Held`, `Hold`,
  `HoldOrToggle`, `HoldTapPins`), asked at each press with the key, so it can follow a parameter (a Draw tool's kind);
  `Toggles`, `Pin` and `Escape` beside it. `Run` is still every action's, and what any trigger that can't be held gives
  it (a quick button, the search): every action can be tapped. An action without a `Hold` is tapped whatever style it says.
- **`PressRules`** (SDK, no clock, tested in `PressRulesTests`) is the one place downs, ups and keys between become
  `PressStep`s: Draw's pointer keys' rules came there whole, and push to talk's tap (`TapTime`, 250 ms, which
  `PushToTalkGesture.TapLength` is). **`DeckPress`** is one trigger pressing one key of an action: it keeps the hold
  going, does each event's steps in order (an up waits for a hold still starting), lets a stale hold go before a new one,
  and ends what something else started with the action's own `Run`. Never a press rule of a feature's own: a new held
  key is an action with a style.
- The held actions so far: `dictation.talk` (`Hold`: listening while held, typed on the way up; tapped as Dictation's key
  taps, a double tap listening hands free; `dictation.toggle` stays the plain on and off), `assistant.talk` (`Hold`:
  talking while held, the phrase ended on the way up by leaving the voice's listening; tapped, talking until a pause) and
  `draw.tool` (a `tool` parameter, the tool's id, pressed as `DrawService.PressStyleOf` its kind says), with
  `draw.clear`. Every key pressing them is a binding (**Keys**, below). Push to talk is in
  `DeckAiRules.StartsOnlyByPerson`: the model never opens the microphone.
- **A phone holds a key** whose action is held (`KeyView.Held`: a `Hold`, a style that isn't `Tap`, and no Confirm): the
  Deck page sends the key's down and up (`IKeysHub.KeyDown`, one-way, and `KeyUp`, which answers what the press came to)
  in place of `Press`, each with the page's number for the press, and says it's still held every
  `KeysRoutes.HeldEvery` (half a second). `PhoneHolds` (the Deck chip's, tested in `PhoneHoldsTests`) puts them in order
  by that number, as one-way calls overlap (an up first is a tap, its late down passed over), and calls off a hold not
  heard of for `PressRules.LostHold` (two seconds) or whose connection ends, as the KVM lets go of keys. The deck
  (`DeckService.KeyDownAsync`, refused for what a press is) presses it through a `DeckPress` per connection and key, on
  the main thread, `Usage` `deck/<id>` from `device` as a press. The keys hub stays without `CallsInOrder`, so a press
  that runs a while never holds up a phone's other keys or dials. A page from before presses a held key: a tap.

## Keys (bindings)

- **One store of every key** that presses an action: `AppSettings.Bindings`, a `PressBinding` a line (id, trigger and place,
  the action's id and its parameters, a `DeckKey`'s, and on), JSON through `PressBindingJson`; not synced, as keys fit this
  computer's keyboard (backed up). `IPressBindings` (SDK) is what a chip reads and writes it through; `Presses` (Core) is
  it, and the one thing that watches: a key binding that's on, whose action is here, `IsAvailable` and `Pressable` for its
  key, and that no other owner or binding has, is watched as `Press.<id>`, and its downs and ups go through a `DeckPress`
  (kept per binding, made again only when the binding changes) to the action, `Usage` `deck/<id>` with `from` `key`. Esc
  reaches each action's `Escape` once and calls every press off. It follows again on its own `Changed`, the keys'
  `Changed` and the Deck's `DeckChanged`; a feature whose `Pressable` changes calls `Follow()`.
- **A chip never watches a key that presses an action.** It gives the action (with `Pressable` when its key may work only
  while a setting's on; `CatchesOwnKeys` when it must catch the key itself, the KVM's), and its page shows the key with
  `KeysRow.Picker` (SDK: None, the head's keys or the suggested shortcuts, taken ones left out), reading and writing the
  bindings. **Settings ▸ Keys and gestures** (`KeysPage`, Core, a More row, `ShowsInPanel`) lists every binding, each
  turned off, changed or removed, and adds one for any action a key can press (available, not `NeedsPicking`), with the
  choice it takes. `PressRules.StyleParameter` (`press`) on a binding gives it a style of its own.
- **Carrying keys over**: each chip that had a key setting gives an `IPressMigration` (`chip.PressMigration<T>()`): its
  settings by name and the bindings they become; the settings are left as they were (some sync, and an emptied one
  would reach another computer before it had carried its own keys over), and nothing reads them again. `Presses` runs them
  once, before it watches (`AppSettings.PressesMoved`), by `Order` then chip id, the first to claim a key keeping it
  (Dictation first). `PressesTests.EveryKeySetting_IsCarriedOver` fails when a chip adds a key setting without one: a
  new key is a binding from the start, never a setting.
- **Nothing is bound for the person**: a chip suggests no key of its own (only what it had is carried over), and nothing
  binds `minutes.record`, which only a person's own press starts; a key, button or gesture they bound is their press.
  `Usage` and breadcrumbs carry an action's id and the trigger's kind, never a parameter's value or the key. A slide over
  the quick buttons' bar was left out on purpose.
- The head's `IGlobalKey.Describe(owner, words)` says what a binding does where the desktop shows it (the portal's
  dialog under Wayland); the feedback library's `key/<owner>` usage leaves `Press.` owners to `deck/<id>`.

## Trackpad gestures

- **An edge slid along or a corner tapped twice** presses an action, as a key does: a binding (`edge`, `corner`, and
  `mouse-edge`, `mouse-corner` for a Magic Mouse's back) in the one store. An edge moves a dial (`slide=dial`, the dial's
  id as the action: an absolute one from where it was, `TouchGestures.FullSlide` of the pad across its range; a relative
  one stepped) or presses an action each way (`slide=more` up or right, `slide=less`), once a `SlideStep`; a corner taps
  its action through a `DeckPress`. `Usage` `deck/<id>` from `trackpad` or `mouse`.
- **The head only reads** (`ITouchSource`, SDK): every finger on every pad as frames in the pad's unit square, on a
  thread of its own, taking nothing from the system. `MacTouchSource` reads MultitouchSupport (private, no permission
  asked; devices looked for again every 3 s), the Magic Mouse too; `WindowsTouchSource` a precision touchpad's HID reports
  through Raw Input (read by the device's own description, a hybrid pad's reports put together by the contact count, a
  contact it isn't confident of handed on as a palm; Shift Alt for fine, Control for the gate); Linux has none (a
  Reason), and Settings hides the section. **`TouchGestures`** (SDK, no clock, tested with recorded frames) is the one place frames become gestures: a
  slide only once it's gone `SlideStart` along a bound edge in its part (a brush is nothing, a finger heading into the
  pad the pointer's), a second finger cancelling it until every finger's lifted, palms (`PalmSize`) passed over, and two
  quick still taps in a square corner within `CornerTapTime`. `EdgeSlide` is a slide's value and steps, ⇧⌥ (Fine) a
  quarter. Never a gesture rule of a feature's own.
- **`TouchPresses`** (Core) reads the pads only while a gesture binding is on, never while presenting or while Keyboard
  and Mouse captures (`IInputCapture.IsCapturing`: a slide meant for the other computer). While a slide is under way the
  pointer is held (`HoldPointer`: a Mac's `CGAssociateMouseAndMouseCursorPosition`, never moving it; `TouchHoldsPointer`,
  on), and the **slide pill** shows in the volume flash's place (`SlideShown`, `HudView.ShowSlide`): the action's button
  symbol or a slider, its level and words, gone `PillLinger` after the lift; never over the open panel, never a window
  that takes the mouse. An absolute dial is set one value at a time, the newest waiting.
- **Corners only while a tap doesn't click** (`ITouchSource.TapsClick`, the system's Tap to click): a corner's taps
  would click where the pointer is too, and dropping those clicks means holding every click in a corner back for the
  double tap's time and posting the lone ones again, which Notcho doesn't do to a person's clicks. Settings says why.
- **The feel** (Settings ▸ Keys and gestures ▸ Trackpad feel, `MachineKeys`): where each side edge starts
  (`TouchLeftPart`, `TouchRightPart`, an `EdgePart` by name), only while Fn or Control is held (`TouchGated`, slides only),
  the pointer held, and the Magic Mouse (`TouchMagicMouse`, off to start with: its back is where a hand rests). A Magic
  Mouse's slide holds the scrolls instead of the pointer (`HoldScroll`: `MacScrollHold`, an active tap on scroll events
  only while the slide lasts, never past `Longest`), and its corners never wait for Tap to click off, as its back
  doesn't tap a click.
  `TouchSection` lists each edge and corner, each set beneath it (a dial, or an action each way; a corner's action).

## Actions for gestures (the keyboard's light, Night Shift, the last app, rewriting)

- **Each over a platform service of its own**, taken as `IEnumerable<>` and offered only where the head has one: the
  keyboard's light is the Media chip's dial `media.keylight` (`IKeyboardLight`: `MacKeyboardLight`, CoreBrightness's
  `KeyboardBrightnessClient`, turning its automatic dimming off as the keys do; `LinuxKeyboardLight`, UPower's
  `KbdBacklight`), Night Shift the Display chip's `display.nightshift` (`INightShift`: `MacNightShift`, CoreBrightness's
  `CBBlueLightClient`, lit while it's on), back to the last app Snap's `snap.lastapp` (`IAppSwitcher`: `MacAppSwitcher`,
  the workspace's activation news with Notcho never counted, and `NSRunningApplication.activate`, never a posted ⌘Tab),
  and the next display is Snap's own `snap.layout` with `NextDisplay`. CoreBrightness is private, looked up by name at
  run time (`objc_getClass`, never `Class.GetHandle` of a constant, which a release build links directly): where a class
  isn't there, the action isn't offered. On Linux, Night Shift is GNOME's Night Light (`LinuxNightShift`, GSettings'
  `night-light-enabled`, only once its schema is found, as GSettings ends the process for a missing one), and the last app
  is EWMH's `_NET_ACTIVE_WINDOW` looked at twice a second in an X11 session and asked for as a pager does
  (`LinuxAppSwitcher`).
- **Rewriting the selection** (`translation.rewrite`, the Translation chip's, a `style` of `Concise` or `Professional`,
  stored by name) reads what's picked through the system's accessibility (`ISelectedText`: `MacSelectedText`, the focused
  control's `AXSelectedText`, nothing while Secure Keyboard Entry is on; `WindowsSelectedText`, UI Automation's focused
  element's TextPattern selection through the vtables on an MTA thread within 2 s; `LinuxSelectedText`, AT-SPI's focused
  object under each app's active window and its Text selection; never a password field), never by copying it, sends
  it to the Assistant's service (`IAiChat`) with `RewriteRules` (tested: the text is never a request, the answer read as
  the text alone, ending as the original did, at most `MostText`), and pastes the answer over it through `ITextInserter`
  with the clipboard put back, only while the same text is still picked; else the answer is left on the clipboard. Only
  from a press. Nothing picked or written goes into `Usage` (`translation.rewrite`, timed, with the style) or the log.

## Quick buttons

- **Any action can be a button** under every tab (beside the volume and brightness, `ControlsBar`) or on the closed notch's
  left wing (`QuickToolsItem`, first of the parts, only with `ClickToOpen`, as the music buttons are), with its
  parameters (a Draw tool, a light, a number). A button is a binding (`button-bar`, `button-notch`; place `bar` or
  `notch`) in the one store, in its order; there's no list of tools of a chip's own (`IQuickToolSource` is gone).
  `QuickToolsService` (Core) is the buttons' view of it: a button shows while its action is here, `IsAvailable` and
  `Pressable`, and looks as the action says: `DeckAction.Button` (an SF Symbol and a tint, which can follow the key: a Draw
  tool's own colour), else the Deck's icon (`MotionIconView`) in its accent, lit in the tint while its `State` is on.
- **A press is the action's tap** (`Run`, as a Deck key's), looked up again as it's pressed so it never acts on how it was
  drawn, `Usage` `deck/<id>` with `from` `bar` or `notch`. An action that wants the screen clear says `FoldsPanel`
  (Draw's tools, Dictation's hands free, Clean's modes): its button in the panel folds it away first, only when it starts
  something. Capture's fold it themselves. A button can't be held: a held action's button is its tap.
- Settings ▸ Notch ▸ Buttons and Settings ▸ Keys and gestures show the same section (`ButtonsSection`): each button, where
  it goes, earlier or later, Remove, and Add a button (`ActionPicker`: a group, an action, the choice it takes; an action
  that `NeedsPicking` isn't offered). The bar is built again only when the buttons shown change; one lighting is restyled
  in place (`ILiveView.Tick`).
- The quick tools once picked (`QuickToolsBar`, `QuickToolsNotch`, left as they were) became buttons once
  (`AppSettings.ButtonsMoved`, `PressesMigration.Buttons`): each tool's id is its action's, but a Draw tool's
  (`draw.<tool>`, now `draw.tool` with the tool, through `IPressMigration.Button`). The actions that were tools only got
  one: `timer.toggle` (pause or resume the countdown, else start one as long as the last, five minutes before any).

## Scan from your phone

- Chip `scan`, no tab; phone page, module, hub and web grant all `scan` (the grant on for a new phone: a scan only adds a
  picture for the person, never reads or drives the computer). The page is `src/DeckPages/Notcho.Deck.Pages.Scan`
  (`ScanPad`, `scan.js`), the wire `ScanWire.cs` in the contracts, the module `ScanModule` (a hub only).
- **The picture** is made upright and at most 3200 pixels a side on the phone (`scan.js`, `createImageBitmap` with its
  EXIF orientation), so no head has to turn one. It goes on the hub as a `HubFile`, one at a time, on the call that says
  where it goes (`IScanHub.Send`, with the page's own key for its news), carrying on after a dropped link within the
  hub's resume window; the hub refuses one over `MaxUpload` (`hub.Files`) before any of it moves. The module believes its first bytes,
  never its name (`ScanFiles.ExtensionOf`), and moves it to Pictures/Notcho (`ScanFiles.PathFor`, one name for the
  picture and its text).
- **Where it goes**, in `ScanModule.RouteAsync` (tested): `asked`, the photo another feature is waiting for through
  `PhotoRequests` (the tray once nobody is); a place's id, an `IPhotoTarget` that `IsReady` (the tray once it isn't);
  else the File Tray, with its text read by `IScreenCapture.RecogniseFileTextAsync` (`ReadsFileText`: Vision on a Mac,
  `Windows.Media.Ocr` on Windows, none on Linux) into a .txt beside it, also in the tray, never on the clipboard.
  `ScanService` does everything that touches another feature on the main thread, and the notch pops open on the tab it
  went to (`ScanNotch`).
- **Photos between features** are SDK-only: `IPhotoSource` (somewhere a photo can be taken when asked: the Mirror's tab,
  `ScanPhotoSource` while a phone is on the page), `PhotoRequests` (one ask at a time; the Mirror's banner and the phone
  both show it, whichever shoots first answers), `IPhotoTarget` (a feature that takes one unasked). A new camera or a
  new taker is one of these, never a reference to the Assistant, the Mirror or Scan.

## Polls (the audience view's)

- Part of Presentation. Written in the **poll editor**, which takes the Presentation tab's place in the panel while it's
  open (`PollEditor` keeps what it has open, `PollsScreen` draws it; a window with the same screen where the panel can't
  be typed in, Linux on Wayland itself), opened from the Polls card, and from the presenter window and Settings ▸ Presentation (one button there,
  never the polls themselves), which open the panel on it. Its boxes (`PollBox`) take the keyboard as the Tasks tab's do,
  and typing holds the panel open. What's typed is kept by Save or Return, as in Settings; the chips and switches act at
  once. While it's open, votes don't build the tab again (`PollEditor` passes the audience's changes on only when closed).
- **How a poll runs** is `PollRules` (time limit, hidden results, a right answer, picks, changing a vote), kept with a
  `SavedPoll` in `PresentationPolls` (each only when not the default, so a plain poll is stored as before) and carried
  into the room's poll. A saved poll's right answer is by its box's place, empty boxes and all; `RoomRules` moves it to
  the room's place among the options that aren't empty. A quiz takes one pick.
- **The room has the rules** (`AudienceRoom`, tested): it closes a timed poll itself on its `TimeProvider` timer, refuses a
  vote after the time is up even before the timer fires, counts a changed vote in place without taking more of the
  address's share, and puts hidden results on the slides as the poll closes. `Total` is the phones that voted, not the
  picks.
- **Never early on a phone**: `AudienceServer.Wire` leaves the counts out while they're hidden and the right answer out
  until the poll closes. The time left goes as seconds, counted down by the phone's own clock, never as a time of day.
- **Questions the room upvotes** (`PresentationAudienceQuestionList`, on to start with; the card's Upvoting chip): the
  phones list every question not dismissed, answered ones marked, a name only where it was given; each phone upvotes one
  once (`AudienceRoom.Upvote`, `up: false` takes it back), only a waiting question, only while questions are taken and
  listed. Upvotes have their own limiters (`UpvotesPerPhonePerMinute`, `UpvotesPerAddressPerMinute`) and an address's
  share of a question (`UpvotesPerAddress`, as `VotesPerAddress` holds a poll), never the questions', votes' or reactions'
  share. `AudienceRoom.Ranked` is the one order (waiting before answered, upvotes, then newest), for the card, the
  presenter window and the phones.
- **What a room change touches** (`RoomChange`): `Changed` always (the presenter's views), `StateChanged` for what
  `/api/state` shows, `QuestionsChanged` for the list. The phones follow the list at `/api/questions` with a version of
  its own (`AudienceSignal`, at most one answer a `QuestionsEvery`, a second), so a question or an upvote never sends
  every phone the state again; the list (at most `ListedQuestions`) is made once a version and only each phone's
  `upvoted` is its own. Anything new the phones follow many times a second gets its own `AudienceSignal` too.
- **A question as a lower third**: the card's Lower third puts it on the SDK's `ILowerThird` (On air's, through
  `AudienceService.ToggleLowerThird`, taken as `IEnumerable<>`; Presentation never references On air): the question,
  and its asker's name or "From the audience". Only from a press.
- **Questions don't close with the slide show**: nothing turns them on with one (taking them is a saved choice,
  `PresentationAudienceQuestions`, not a state a show sets), so there's nothing for a show's end to undo.
- **Reactions**: the page's buttons send one of `AudienceReactions.All` by its name (`/api/react`, `heart`), never text;
  `AudienceRoom.React` holds them to `ReactionsPerPhonePerSecond` and `ReactionsPerAddressPerSecond` (their own limiters,
  never the questions' share) and raises `Reacted`, which changes nothing a page waits on. `AudienceService` hands each to
  the SDK's `IReactionPlayer` (Draw's `DrawReactions`, so Presentation knows no Draw) for the slide show's display, and
  `IScreenDrawing.React` floats it up over everything (`ReactionFloat`, tested; at most `MaxShown` a display). On to start
  with (`PresentationAudienceReactions`), off where there's no player; the state's `Reactions` shows the buttons while a
  show runs.
- **On a slide**: a saved poll's `PollSlide` names the deck by its file's name (polls sync, paths don't) and the slide by
  its number. `AudienceService` opens it as the show reaches it, once a show, only while the audience view is on.
- Every view of the time writes it with `PollClock.Format` ("0:45"); a view that shows it ticking uses `PollCountdown`,
  which ticks itself, so nothing is built again every second.

## Share's photo library

- **A third source** beside the folder and the set (`ShareServerOptions.Photos`, a `SharePhotos`), decided once per
  request, the library first: not one abstraction the routes go through, as the three differ in what the routes do. It
  takes the folder's shape for the page: albums are folders and their items files in `/_/api/list` (`IsPhotos`, each
  entry's `Kind`, `Count`, `Thumbnail`, `Original`), downloaded by path through `/_/dl`, so the page, the viewer and its
  `#/f/` addresses need nothing of their own. It adds `/_/thumb` (not in the activity: a page of thumbnails would bury
  it). Always read only (`CanWrite`), whatever `ShareAllowWrite` says, which the tab says rather than offers; no zip.
- **Names, never ids**: a browser names an album and a photo by the names the listing gave out (`SharePhotos.NameFiles`:
  safe, a HEIC as `.jpg`, a clash told apart by a tag hashed from the item's id), looked up among the picked albums'
  items, never turned into a library identifier. An album is read once (its newest `MaxListed`) and kept a short while.
- **The server knows no platform**: it reads an `ISharePhotoSource`; the chip hands it the head's `IPhotoLibrary` (SDK)
  through `PhotoLibrarySource`, and the tests a fake. Only the Mac has one (`MacPhotoLibrary`, PhotoKit): Windows has no
  public photo library and Linux none, so `ShareService.CanSharePhotos` is false there and Photos isn't offered.
- **A photo as browsers show it** is the current version as PhotoKit hands its data over (JPEG, PNG, GIF as they are,
  anything else written again as a JPEG with its metadata), `original=1` the photo's own resource; a video its own
  movie file (the edited one when edited), exported only when the library keeps no rendered file. Everything sent is
  written to a copy in the user's temporary folder first (named by a hash, deleted after six hours unused), so ranges
  and iCloud fetches happen once.
- **Access** is `SharePhotosPermission` on Settings ▸ General's Permissions (Share has no Settings page), asked for only
  when Photos is picked or sharing starts with it picked, never at launch. `SharePhotosOn` and `SharePhotoAlbums` (the
  library's ids, empty for every album) are `LocalKeys`. Never an album's or a photo's name in `Usage` or breadcrumbs
  (an album's row is `Named("share.album")`).

## Share's grid

- **The page's list or grid** (`app.js`, the switch `#views` beside the crumbs, the visitor's pick in their browser's
  `localStorage` as `notcho-share-view`; until they pick, a folder that's mostly pictures and videos opens as a grid). Tiles
  and rows go by the listing alone: `Thumbnail` says a picture is at `/_/thumb`, `Kind` which open in the viewer.
- **Thumbnails are made on the computer** (`ShareThumbnails`, SkiaSharp, which every head ships): a folder's picture by
  its `path`, a set's by its `id`, reached by the same rules as its download (inside the folder and not hidden; only
  what's in the set), JPEG, PNG, GIF, WebP and BMP only (`CanMake`, which the listing's `Thumbnail` follows). Decoded
  small where the format allows, else in strips, a whole decode only under 50 megapixels; turned upright by the file's
  EXIF origin; a few at a time, kept in memory (48 MB) and never written; an ETag by the file's length, time and size.
  The library's own thumbnails stay the head's (`ISharePhotoSource`). Neither is in the activity.
- **A video's first frame is the browser's**: a tile of a video the viewer plays, without a thumbnail, reads it through
  its download with `preview=1` (`IsPreview`: only ever a video; anything else asked so is an ordinary download), which
  isn't in the activity and never shows on the notch as a transfer. The page reads two at a time as tiles come into view,
  draws each into a canvas and lets the video go, so a grid of films never holds the browser's few connections open.

## Share's media viewer

- **Where**: `src/Notcho.Share.Viewer`, a Blazor WebAssembly app (Shiny's `ShinyImage` with `ImageViewer` for full screen,
  `MediaElement` for video and sound). `Notcho.Share.Server` publishes it, zips it (`Notcho.Share.Viewer.zip`, embedded
  as the Deck's phone app is) and serves it under `/_/view/` (`ShareViewer`); its page is the server's `Web/view.html`,
  rendered with `SharePage`'s strings in the visitor's language, so the viewer has no string table of its own. The
  file list stays plain script: only opening a picture, a video or a sound loads WebAssembly.
- **Reads only through the page's routes**: `/_/api/list`, `/_/dl` (a folder's file, or a photo of the library) and
  `/_/get` (a set's, by id), so the access code, read only, a set's ids and the activity record apply as they do to the
  list; a video of the library's poster is `/_/thumb`, the list's own thumbnails (`ShareViewerRoute.ThumbnailUrl`).
  Never a route of its own to a file. Its files are behind the same sign-in, and it has its own policy (`wasm-unsafe-eval`, inline styles).
- **One rule for what's media**: `ShareMedia.KindOf` (by extension, only what browsers show), carried in each listing
  entry's `Kind`. `ShareContracts.cs` and `ShareViewerRoute.cs` (the `#/f/<path>` and `#/s/<id>` addresses, previous and
  next) are compiled into both the server and the viewer, and tested in `ShareViewerTests`. Every file keeps its
  download button on the list.

## Usage data

- **One source**: `Usage` in the SDK (`ActivitySource("Notcho")`). A feature says `Usage.Screen(name)` for a screen,
  `Usage.Action(name)` for something done, `using var _ = Usage.Time(name)` for work worth timing (tag counts and kinds;
  an error's status is its exception's type, never its message). Never a reference to Glint, and never its own source.
- **Names are ids**: `tab/<tab id>`, `settings/<page id>`, `setup/<stage>`, `setup/goal/<goal>`, `deck/<action id>`,
  `key/<IGlobalKey owner>`, `guide/<step id>`, spans `<chip>.<what>` (`assistant.turn`, `sync.push`). Never a file, a
  message, a title, a contact or anything typed, in a name or a property: the footer of Settings ▸ Feedback promises it.
- **Where it's said**: `NotchController.Open` (not a pop-open), `NotchController.OpenSettingsPage` (and `SettingsPage.Viewed` in the window),
  the setup window's pages, `DeckService.PressAsync`; and, for what no one chip says, the feedback library's `UsageWatch`
  (a global key that came up with no other key pressed while held, a `GuideMarks` step).
- **Sent** by the feedback library: Glint's client listens to the source (`GlintOptions.ActivitySources`) while
  `FeedbackShareUsage` is on (a `MachineKey`: never synced), and sends it with the session's batches.

## Breadcrumbs (the trail with a crash)

- **One channel**: `Breadcrumbs` in the SDK, a sink the feedback library sets (`BreadcrumbWatch`), Glint's trail sent only
  with an error or a crash. Never a reference to Glint. `Usage.Screen` and `Usage.Action` are on it whether or not usage
  data is shared (Glint puts a shared one there itself, so `Usage` adds one only when no activity was made).
- **The shared controls say themselves what was done**: `Ui.Pressable` (so `Ui.Chip`, cards and tiles), Settings' switch,
  button, stepper, slider and choice rows, and `TabSettings`' switch and stepper. A control of a feature's own says it with
  `Breadcrumbs.Pressed`, `Toggled`, `Picked` or `Set`; a tap a feature wires up itself (a `TapGestureRecognizer` of its own)
  with `Breadcrumbs.Tapped("<chip>.<what>")`, and nothing tapped on in its data (never the day, the place, the file).
- **Named by id, never text**: a control goes by `Breadcrumbs.Named` (or `.Tour`) on it or up to three parents around it,
  then its symbol, then its kind ("a button"); never its text or `AutomationId` (`Ui.Chip` makes that its text, which may
  be a file's name). A choice by its index. Name a control whose press matters with `.Named("<chip>.<what>")`.
- **Glint's own monitors are kept to the Feedback page's promise** (`GlintBreadcrumbs`): logs by their template only
  (`LogTemplates`: Notcho's from Information, others' from Warning), never the values filled in; a request by its method,
  host, status and time, never its path. Lifecycle: the panel opening and folding, presentation mode, the displays.
  `BreadcrumbTests` pins all of it.

## Setup and Get started

- **What it's for**: helping someone set Notcho up for what they'll actually use, not showing its parts (that's tours). Two
  views over one list of steps: the setup window (`SetupPage`, opened by `GuideService.ShowSetup`) and the `Guide` tab.
- **Goals** are fixed in the SDK (`GuideGoals`: files, assistant, dictation, present, phone, tidy, plus basics, always
  shown); a goal is pickable only when some running chip has a step for it that's available here. Picked goals are
  `AppSettings.GuideGoals` (null until picked), not backed up or synced.
- **Steps** are a chip's (`chip.GuideStep(id, goal, s => ...)`): `Setup()` ones (a permission, a key, an account) are done
  while their `DoneWhen` check says so, so one undone later shows again; try ones are done for good once marked or
  checked (`AppSettings.GuideDone`). A step's `DoIt` sets it up or opens where it's done (`DoItOpens`, `DoItSettings`),
  `ShowMe` runs one of the chip's tours, `AvailableWhen` hides it where the head can't, `New("6.2")` says which release
  brought it. Ids are `<chip>.<what>`, stored: never renamed. The rules are `GuideService.Arrange` (tested).
- **Marks**: the feature's own code calls `GuideMarks.Mark(stepId)` (an optional `GuideMarks? guide = null`
  constructor parameter) where the thing happens: a file reaching the tray, a key pressed on a phone. Never a chip
  checking another's state.
- **When the window opens**: on a new install (welcome: set up, or restore a backup through `CoreSettingsPage.RestoreAsync`),
  and once after an update when a step is `New` since the version it last ran for (`GuideSetupVersion`), on those
  goals. A goal's page rechecks its steps every 1.5 s while it shows, so a permission given in System Settings ticks.
- **The first-run setup holds the update check**: it stays pending (`AppSettings.GuideFirstSetup`), opening at every
  start, until the window closes in any way (`GuideService.SetupClosed`); App starts `UpdateService` only after
  `GuideService.FirstSetupSettled`. Someone updating is settled at once.
- The tab is first on a new install's strip, put first once for someone updating (`GuideOffered`), and leaves it once
  everything picked is done. A tab's root is never a `ScrollView` (the panel puts it in one): its list is a `GrowingList`.
- A `[Singleton]` that implements an interface is registered as the interface only: one also asked for by its class
  needs `[Singleton(AsSelf = true)]` (`ChipTabIdsTests` checks what lifecycles need).

## Meeting minutes

- Chip `minutes`, tab `Minutes` (a part of Episode's, under its switch; the Settings page's id too; never a widget), Settings ▸ Meeting minutes in group Voice, the
  item `MeetingRecording`, deck key `minutes.record` (a binding of it is the shortcut, none to start with), Get
  started step `minutes.recorded` (goal assistant). Tab names: Minutes, Comptes rendus, Actas. It holds no Focus.
- **Recording** is the head's `IMeetingRecorder` (SDK): the microphone and the computer's sound into one file. macOS is
  `MacMeetingRecorder`, one ScreenCaptureKit stream's audio and microphone (macOS 15; on 14 it's unsupported rather than
  one-sided) as two AAC tracks of a fragmented QuickTime file; with the computer's sound on and Screen Recording not
  allowed it refuses to start, never recording one side quietly. Windows and Linux have none, so there's no tab there.
- **It starts only from the person's own press** (the tab's button, the deck key, the shortcut). Nothing may start it on
  its own: not a calendar event, not a guide step, not a deck page.
- **Never hidden.** While it records, `MinutesItem` is on the closed notch: `AlwaysInPeek`, no `PeekSettingsOrder` (so no
  switch in Settings ▸ Notch), no `RightEndPriority` (so it never takes turns at the right end), and a `PlateBadge`. The
  closed notch's items are `NotchController.PeekItemsOf`, which never filters an always item out, and nothing that hides
  things for presentation mode, full screen or hidden tabs touches the closed notch. Keep it so: anything new that hides
  peeks has to leave a recording's dot alone (`MinutesTests` pins it). A click opens the tab; stopping is a deliberate press.
- **No other chip is referenced**, each an SDK interface taken as `IEnumerable<>` and gone without: Episode transcribes
  (`IRecordingTranscriber`, `EpisodeTranscriber`: Episode's decoders and Whisper, never its queue, so a meeting never shows
  in Episode's list; `EpisodeWhisperTurn` keeps it to one transcription at a time with Episode's own), the Assistant writes
  (`IAiChat`), Tasks takes the action items (`ITaskSink`, `TasksSink`) and the calendar names the meeting (`IMeetingNow`,
  `CalendarMeetingNow`). Without a transcriber ready a meeting waits; without an AI service it's done with its transcript
  and `WriteWhenReady`, written by the minute's `MinutesRefresh` once one is.
- **The Assistant reads them** (`MinutesAiTools`, source `minutes`, read only): `minutes_search` (newest first, at most 20,
  each summary cut to 600 characters) and `minutes_get` (the whole summary, the action items and the transcript, cut at
  `MostTranscript` characters with a note saying so). No tool starts, stops or changes a recording.
- **Storage**: a JSON file per meeting (`MinutesJson`) in `LocalApplicationData/Notcho/Minutes`, written before a sound is
  recorded, so a quit mid-meeting is found at the next start: its recording transcribed (`Interrupted`), or `Failed` if
  nothing was written. Never synced or backed up. The recording is deleted once transcribed unless `MinutesKeepRecording`.
- **The model's answer** is asked for under three English headings (`TITLE`, `SUMMARY`, `ACTION ITEMS`) and read however
  it's dressed, with a JSON fallback (`MinutesText.ReadAnswer`, tested). A calendar's name is never replaced by the AI's.

## Draw (presenter tools)

The design, so it isn't redone:

- `DrawService` (chip `draw`, tab `Draw`) over `IScreenDrawing` (`MacScreenDrawing`, `WindowsScreenDrawing`).
- **Tools are the person's own list** (`DrawSettings.DrawTools`, one `DrawToolEntry` per line: id, kind, colour,
  width, key, keep, on). The four defaults (`pen`, `circle`, `arrow`, `rectangle`) are always there, put back if
  missing, start off, and can't be removed. Added tools get ids `<kind>-<n>` and a colour their kind doesn't have yet.
- **Clear is not a tool**: there is exactly one, with one key (`DrawClearOn`, `DrawClearKey`).
- Each tool's key is a binding of `draw.tool` with the tool's id (`tool`), held to draw; Clear's is a binding of
  `draw.clear`. `DrawService.KeyFor`/`SetKey` read and write them, and `DrawToolEntry.Key` and `DrawClearKey` are only
  what's carried over. A tool that's off keeps its key but isn't watched (the action's `Pressable`).
- **Keep is per tool**: until released or until cleared. The overlay marks where a drawing started and
  `Stop(discard)` takes away only what was drawn since, so the two can be mixed.
- Esc reaches Draw twice (the overlay's own watch, and `IGlobalKey` to every owner): it stops, and only a later
  press clears.
- **A pointer tool is put away** by Esc, a right click and Clear, as a drawing tool is stopped. The overlay lets every
  click through while one shows, so the right click is heard beside it: macOS a global monitor (which can't swallow it,
  so the app below has it too), Windows the low-level mouse hook (which swallows its down and up, staying in until the
  up). A pinned magnifier leaves every click to the app below. Clear stops a tool that `LeavesNothing`; a drawing tool
  goes on drawing.
- **Pointer tools** (`Spotlight`, `Magnifier`, `Laser`; `PointerTools.FollowsPointer`) are kinds in the same list,
  held on their own `Draw.<id>` keys, but never in it to start with: they're added, with ids `<kind>-<n>` from 1. They
  never take the mouse and leave nothing behind, so Keep doesn't apply (stored `UntilReleased`), and `Width` is the
  kind's one size (`PointerTools.Size`: the spotlight's radius, the magnifier's zoom, the laser's dot). The
  magnifier's loupe is a capture of the screen under the overlay (macOS `CGWindowListCreateImage` below the panel,
  Windows `BitBlt` without `CAPTUREBLT`); on a Mac it needs Screen Recording, so `DrawService` won't start one
  without it (`CanMagnify`, asked through `IScreenCapture`).
- **A pointer tool's key** is held, or pressed on and off (`DrawToolEntry.Toggles`); `PressRules` decides on the key's
  way up (`DeckPressStyle.HoldOrToggle`, the magnifier's `HoldTapPins`). The **magnifier pins** on the same key, never a second one: held, a tap pins it and the next press picks it
  up; toggled, a long press pins or unpins. Pinned, it stays put (`IScreenDrawing.Pin`) and clicks and scrolls reach the
  app below; Esc puts it away. Scrolling over it zooms (`Width`), and with the left ⌥ (Windows: left Ctrl; the right
  modifiers are tool keys) sizes its lens (`DrawToolEntry.Lens`, `DrawStyle.Lens`), all in `PointerTools.Scrolled`.
  The overlay hears the scroll (macOS: a global scroll monitor, which can't swallow it; Windows: the low-level mouse
  hook, which does) and raises `Restyled`; `DrawService` keeps it on the tool only once it stops. `Toggles` and `Lens`
  are written at the end of a tool's line only when not the defaults, so a tool without them stays seven parts.
- **The phone's magnifier** (the Deck's Draw page, **Magnify**) is the same loupe shown through `IScreenDrawing.PointAt`,
  as the phone's laser is, never `Start`: it sits where the finger is, not the mouse. Frames `magnify` (x, y, zoom, lens)
  and `hide`; the zoom and lens are the phone's own (kept in its browser), starting from the first magnifier tool's, and
  nothing is written back to the tool. Magnifier tools aren't in the phone's tool list. `ready` carries
  `DrawMagnifierView` (can, why, ranges); without `CanMagnify` the page says why and `DrawModule` shows nothing. Pin is
  the page not sending `hide` on lift.
- **The ruler** (`DrawTool.Ruler`) is a kind in the same list, added (never there to start with, ids `ruler-<n>` from 1)
  and on its own `Draw.<id>` key. It takes the mouse and drags as a drawing tool does, but only measures: what it drags
  out is never a shape (no `Drawn`, never kept, never `Mark`ed), it stays to be read until the next drag, and goes when
  the tool stops. So it `LeavesNothing()` with the pointer tools: Keep doesn't apply (stored `UntilReleased`) and its key
  is held or toggled through `PressRules` (never pins). `Width` is its line (1 to 4). All its arithmetic is
  `ScreenRuler` in the SDK: the reading in the display's pixels and points (`Measure`, the overlay's points times the
  display's scale: `BackingScaleFactor` on a Mac, the monitor's DPI over 96 on Windows), the protractor angle, Shift
  keeping it level or upright (`Snap`, through `DrawGeometry.End`), ticks every round 1/2/5×10ⁿ pixels never closer than
  `MinTickGap` points, and the readout's text and place past the line's end. Units are symbols, not translated: `px`,
  and `pt` on a Mac or `epx` on Windows. Not on the phone's Draw page (it measures the screen under the mouse).
- **Finding the pointer** (`DrawTool.Locate`) is a kind in the same list, added (ids `locate-<n>` from 1) and on its own
  `Draw.<id>` key, but it **plays once**: each press (the key going down, its tile, its quick tool) calls
  `IScreenDrawing.Locate`, never `Start`, so it's never `Active`, never takes the mouse, and whatever tool is drawing
  carries on under it (`PointerTools.PlaysOnce`; its key is never held or toggled, so Settings offers neither). Rings
  close in on the pointer, or on a phone's pointer while one is shown through `PointAt`, then one pops out as they land:
  all of it `PointerLocate.At(elapsed, Width)` in the SDK (tested), `Width` being how far out they start. It `LeavesNothing`
  (stored `UntilReleased`), and isn't on the phone's Draw page.
- **The highlighter, numbered steps and the blur** are drawing tools (they take the mouse; Keep applies), added from
  Settings. The highlighter is freehand as the pen is (`DrawGeometry.IsFreehand`), one path at `DrawMarks.HighlighterAlpha`.
  A step is a badge at each click, following the drag until let go, numbered by its place among the steps on its display
  (`DrawMarks.Number`, worked out as it's drawn, so a step discarded or cleared renumbers nothing before it). A blur is a
  box drawn under everything else from a picture of what's under it (macOS `CGWindowListCreateImage` below the panel,
  Windows `BitBlt` without `CAPTUREBLT`), shrunk to `DrawMarks.Blocks` and drawn back without smoothing, taken again every
  `DrawMarks.BlurRefresh` while any blur is up (the timer stops with none). It needs to see the screen as the magnifier
  does (`SeesScreen`, `CanMagnify`). Steps and blurs start kept until cleared (`KeepsUntilCleared`). Neither is on the
  phone's Draw page; the highlighter is.
- **The text tool** (`DrawTool.Text`, `AsksFirst`) asks for its words in the shared quick entry popup (`DrawTextEntry`,
  behind `IDrawTextAsk`) on a tap of its key or its button, the last words to start with; once added it's the tool drawing
  (`DrawStyle.Text`), and each click puts a label there in its colour, `Width` the text's size, following the drag until
  let go (`DrawMarks.Lines`, `LabelPadding`). Words are kept in memory only, never in settings. Not on the phone.
- **Tools that play once** (`PointerTools.PlaysOnce`: Locate and the celebrations) play on a tap of their key (down and
  up with nothing pressed between, so a modifier used in a shortcut plays nothing), never on the way down.
- **Show keys and clicks** is one setting (`DrawShowInput`), not a tool. Keys come from the same tap or hook as the
  watched keys (`IGlobalKey.WatchAll`/`Typed`, owner `Draw.ShowInput`), never a second one; only shortcuts and keys
  that type nothing are shown (`KeyStrokes.IsWorthShowing`), never typing. Clicks are heard by the overlay itself
  (a global mouse monitor on macOS, a low-level mouse hook on Windows). Both show in shares and recordings.

## Camera bubble (part of the Mirror)

- `MirrorBubble` (Mirror chip): the camera in a round desktop widget window, floated over apps (`IDesktopWidgetWindows.Float`),
  dragged by the whole bubble, mirrored with the tab's camera and look. Deck key `mirror.bubble`, quick tool
  `mirror.bubble`, and a card on the **On air** tab with its size, through the SDK's `ICameraBubble` (On air knows no Mirror). Only ever from a press; whether it's up is never a
  setting. `MirrorBubbleSize` is a `MachineKey`, `MirrorBubblePlace` (kept as it's dragged, used again only while it's on a
  display: `MirrorSettings.Fits`) is local. It's for the people watching: shown in shares and recordings and left up in
  presentation mode. None without desktop widget windows (Wayland).

## On air (cards for streams)

- Chip `onair`, tab and Settings page `OnAir` (group Presenting; never a widget), deck keys `onair.lowerthird` and `onair.brb`
  (a `minutes` parameter, empty for Settings'), quick tools of the same ids, their shortcuts bindings of those actions (none to start
  with), `Usage` `onair.lowerthird.on`/`off`,
  `onair.brb.on`/`off` (with `countdown`); never the words.
- `OnAirService` puts up two cards, each a desktop widget window floated over apps, so every head with those has them and
  they're in shares: the **lower third** (the name and a second line on a banner low on the main display, sized to its
  words) and **be right back** (the main display's work area filled with a message and a countdown, its words set in
  place each second). The tab has a third card for the camera bubble when there's an `ICameraBubble`. Only from a press; whether one is up is never a setting. They stay up in presentation mode: they're
  for the people watching. A card up is made again when what it says changes. The sums are `OnAirRules` (tested). The
  words are typed in Settings (a `SettingsForm`); the shortcuts are `MachineKeys`.
- **The lower third is another feature's too**: `OnAirService` is the SDK's `ILowerThird` (registered by the chip), whose
  `Show(title, line)` puts another feature's words on it for that showing (the audience's questions), the first line
  wrapping to `OnAirRules.MaxNameLines` (`NameLines`); Settings' words are never changed, and come back the next time it's
  put up from On air. A feature never references On air for it.

## Live captions (part of Presentation)

- **Part of Presentation** (chip `presentation`), not a chip of their own: the code is the Presentation chip's
  (`Services/Captions*.cs`, `CaptionsItem`, `CaptionsLifecycle`, `Pages/CaptionsSections.cs`, `Views/CaptionsCard.cs`),
  registered from `PresentationChip.Configure`. The tab has a **Live captions** card (`CaptionsCard`: Show or Hide, what
  they're doing, This computer or A phone, and Look and place, which opens Settings ▸ Presentation); the Presentation
  Settings page has their sections after presentation mode's (`CaptionsSections`: the switch and the preview, listening,
  text, background, place with the display and Start captions with a slide show, the shortcut). Both are built again on
  `CaptionsService.StatusChanged`, which goes only when on/off or `Status` changes, never for a retry failing the same
  way. Deck key `presentation.captions` (lit while they're up, with Presentation's keys), its shortcut a
  binding of it (none to start with), voice input `captions` (`IVoiceInput.RemoteOrder` 100, so
  the phone lists it after Dictation and the Assistant though Presentation is added first), notch item `Captions`, Get
  started step `presentation.captions` (goal present), `Usage` `presentation.captions.on` (with `from`: person, phone,
  show) and `presentation.captions.off`; never the words. Settings are `Captions*` in Presentation's `DesktopSettings`
  (a partial, `Services/CaptionsSettings.cs`), and only those lay the overlay out again; `CaptionsDisplay`,
  `CaptionsPosition`, `CaptionsMargin` and `CaptionsSource` are `MachineKeys`. Whether captions are on is never a
  setting: on means the microphone is open, which neither a restart nor sync should do. They stay on until turned off.
- **The overlay** is `ICaptionOverlay` (SDK): `MacCaptionOverlay` (a non-activating `NSPanel` that ignores the mouse, at
  `ScreenSaver + 1`) and `WindowsCaptionOverlay` (a layered, transparent, no-activate topmost window drawn with SkiaSharp,
  every call a `LibraryImport`); none on Linux. Both are in shares and recordings, never excluded from capture. The window
  is the region (`CaptionLayout.Region`: 80% of the display wide, as high as the most lines), so it never moves as words
  come; only the box inside it does. Every sum (wrapping with the head's measuring, the lines kept, the nine places, the
  box and each line's x) is `CaptionLayout` in the SDK, tested; a head only measures and draws.
- **Which display**: the slide show's while one fills a display (`ISlideShows.Screen`), else `CaptionsDisplay`, the main
  one when that's empty or unplugged. Display ids are the notch's (`MacPlateWindows.DisplayIds`, a monitor's device name
  on Windows).
- **Presentation mode doesn't hide captions**: they're for presenting. Unlike decorations, widgets and Pixel Pals, they
  never watch `IPresentationMode`. `CaptionsWithShow` turns them on as a slide show starts and off as it ends, only when
  the show turned them on.
- **Listening** is the shared listening behind `ICaptionsHearing` (`CaptionsHearing`), so the rules are tested over a fake
  recognizer. A partial replaces the phrase being said, a final commits it (`CaptionsTranscript`). Captions never take a
  turn and are never asked to let go: what's said to Dictation or the Assistant is captioned too. A fatal problem is said,
  and they join again after `RetryAfter` (`TickAsync`). With `CaptionsSource` Phone they listen only while a phone talks
  to them. A phone's `StartRemotelyAsync` turns them on (the listening hears the phone underneath); `StopRemotelyAsync`
  leaves the listening once the phrase is shown with the phone as the source, and with the computer as the source they
  carry on hearing its microphone once the module lets the phone go (their `IsListening` is the phone talking to them).
- **On the audience's phones** (`AudienceCaptions`, tested): while captions are up, the audience view is on and
  `PresentationAudienceCaptions` says so (on to start with; the Audience card's chip), `AudienceService` hands it each
  phrase said (`CaptionsService.PhraseSaid`) and the one being said (`Partial`). Phones follow `/api/captions` with a
  version of their own (an `AudienceSignal`, at most an answer every 300 ms, the latest), so partials never move the
  state; the state says only `captions` on or off. Each phone may pick a language (`/api/languages`, the SDK's
  `ITextTranslation.Languages`, each by its own name): a phrase is translated once a language (`TranslateAsync`, the
  Translation tab's engine, never its state), only into languages asked for within `LanguageLapse`, at most
  `MaxLanguages` at once (one past them is told it's `crowded` and gets the words as spoken), with a cache for the same
  words again. The phrase being said goes only to phones reading as spoken (a translated phone is told someone's
  `speaking`): another language mixed into its own, many times a second, and a request a word, would be worse than a
  phrase arriving once it's said. Without a translator everyone reads the words as spoken. Off, every word, translation
  and the cache go, and a translation on its way is dropped. Never in `Usage`.

## Hearing the computer (Now Playing's visualizer, the lights' music)

- **One capture for everyone**: `ComputerSound` (SDK, `[Singleton]`) over the head's `IComputerSound`: what the computer
  plays, never the microphone. The first `ListenAsync` starts it, the last leaving stops it after `ComputerSound.Linger`
  (3 s, so a tab built again for a new song doesn't restart it), and one `SoundAnalyser` (SDK, no clock, tested) turns
  it into `Latest`, a `SoundFrame` (bands, a wave, the level, the low end, a beat count) that readers poll at their own
  pace. Never `IComputerSound` directly, and never a capture of a feature's own.
- **Heads**: `MacComputerSound` (a ScreenCaptureKit stream with sound and a 2×2 picture thrown away, as Meeting minutes
  hears a call; Screen Recording, asked and remembered by Capture's key), `WindowsComputerSound` (WASAPI loopback of the
  default output, source-generated COM in `CoreAudio`), `LinuxComputerSound` (libpulse-simple on `@DEFAULT_MONITOR@`,
  PulseAudio or pipewire-pulse). Each hands over mono floats on a thread of its own.
- **It listens only while something shows or does it**: the visualizer (`SoundView`, on the Now Playing tab in the
  panel, never its widget, with `MediaVisualizer`, bars or a wave by `MediaVisualizerStyle`, Settings ▸ Now Playing)
  joins only while it's on screen and a track plays; without permission it's a quiet line that asks. Nothing records or
  keeps the sound.
- **The lights following the music** (`LightsMusicSync`, Lights chip): started only by a press (the deck key
  `lights.music`, the quick tool `lights.music`, Settings ▸ Lights ▸ Music), never by itself, and whether it's on is never a
  setting. What each light was doing is written first (`LightsMusicRestore`, never backed up) and put back when it stops,
  at quit, or at the next launch. What each light is sent is `LightsMusicPlan` (tested): a pulse with the low end, the
  artwork's colours (`ArtworkAccent.Palette`) moving on at each beat, neighbours a colour apart; white-only lights only
  pulse. Sent through `LightsSender` with each light's spacing, the latest only, by `LightsService.SetQuietlyAsync` (so
  Settings and the keys aren't rebuilt ten times a second). Presentation mode starting stops it.

## Keyboard and Mouse (the KVM)

- Chip `kvm`, no tab; Settings page `Kvm` (group Computers), feature, stream and channel all `kvm`, deck keys
  `kvm.home`, `kvm.next`, `kvm.lock`, Get started goal `computers`. Their keys are bindings of `kvm.next` and `kvm.lock`
  (`CatchesOwnKeys`: `Presses` never watches them), which `KvmService` reads and watches itself as `Kvm.Next` and `Kvm.Lock`,
  as they have to be caught in the capture's handler.
- **Home** (the computer with the hands on it) watches its pointer (`IInputCapture.WatchPointer`) only while a computer
  is placed, online and on; a push over an outer edge (`KvmLayout.PushedEdge`, never a corner, `KvmPush` for how hard)
  where one is placed (`KvmLayout.Cross`) starts a capture (`IInputCapture.Start`) and sends frames (`KvmWire`, binary)
  down the stream. Moves are gathered up between other frames, never queued one by one. The capture has a hard limit on
  the head's own thread, pushed on by each `Pong`: if the other computer stops answering, input comes back by itself.
- **The guest** (`KvmGuest`) keeps its own pointer from home's moves, on its displays, put absolutely
  (`IRemoteInput.MoveTo`); it decides leaving (it knows its displays), home decides where the pointer lands
  (`KvmLayout.Back`). It keeps track of every key and button it pressed (`HeldInput`, the SDK's, which the Assistant's
  Drive shares) and lets go of them all when the pointer leaves,
  home says `Release`, a second passes without a frame, the stream closes, or the person at it uses its own keyboard or
  mouse (`IInputCapture.WatchOwnInput`, which passes over what Notcho posted: `MacRemoteInput.PostedMark` in the event's
  source user data, `WindowsRemoteInput.PostedMark` in `dwExtraInfo`). One home at a time; another gets `Busy`.
- **The clipboard goes with the pointer** (`KvmShareClipboard`, on to start with): home sends what's on its clipboard
  (`ClipboardService.Copied` and `Received`, the clipboard library's, never the head's watcher) as the pointer crosses,
  the guest sends its own back as it leaves (over the edge, home's Release, or taken back), each only when that computer
  doesn't have it yet (`KvmClipboard`, tested, by hash, what each side sent or was sent). A channel `clip` message (the
  text's UTF-8 or a PNG, at most `KvmClipboard.MaxTextBytes`/`MaxImageBytes`), answered with an empty `clip` once it's
  on the clipboard there; no answer (an older Notcho, offline) and it's sent again next time. Never to a computer the
  Clipboard chip's own switch is on for (`ClipboardFeatureId`): it has every copy already.
- **Files dragged over the edge** (`KvmSendDraggedFiles`, on to start with): as the pointer crosses, home asks the head's
  `IFileDrag` (SDK; `MacFileDrag`, the drag pasteboard while the button's held and changed since the last mouse down;
  `WindowsFileDrag`, below; none on Linux yet) on the main thread, calls the drag off there (Escape, with Notcho's mark, which the
  capture passes through), sends a `Files` frame after `Enter`, and sends the files through `IComputerFiles` (SDK; the
  tray chip's `DropComputerFiles`, Notcho Drop found by the pairing's certificate, so a paired computer with Drop on takes
  them without asking, into its tray). The guest pops the tray open (`KvmNotch`, `PopOpen("Tray")`) when files from the
  computer that sent `Files` land (`KvmGuest.Landed`, within `FilesFor`). The guest never presses the drag's button: it
  went down at home before the crossing and its up stays there (`CapturedButtons`). Never a reference to the Tray chip.
- **Another app's drag on Windows** (`WindowsFileDrag`): OLE tells only a drop target what's dragged, so while it's
  watched a thread of its own (an OLE apartment) looks at the button every 30 ms, and once a press has moved past the
  system's drag distance a 96-pixel window painted at 1 in 255 (a drop target) follows the pointer for at most 1.5 s. The
  drag's next move enters it, `DragEnter` reads CF_HDROP and refuses, and it goes at once, so the drag carries on where it
  was going; each press is looked at once and its files kept until the button comes up. Never a hook: nothing is taken
  from the drag, and a click never reaches the window (the app dragging holds the button). Cancel is Escape with
  `PostedMark`, which OLE's drag loop ends on.
- **Units**: each side's own (`SnapDisplay` frames: points on a Mac, pixels on Windows), with `UnitsPerPoint` on the
  channel's `screens` message; moves travel in points. Placing is kept in points, so it's the same at either end; the
  other side keeps the mirror (`KvmPlacement.Mirror`, sent as `place`). `KvmPlaces`, `KvmSwaps` and `KvmLocked` are
  `MachineKeys`: another computer reading them would take itself for one of them.
- **Keys** travel by DOM code (`InputKeys`, which has every key of a full keyboard with each system's code, `NoKey` where
  a system hasn't it). The shortcuts are caught in the capture's handler (`KvmKeys`), before anything is sent, so they
  work whatever the other computer is doing. ⌘ and Ctrl are swapped at home, never on the guest.
- A frame kind (`KvmFrameKind`) is never renumbered; a new one, or a new field at the end of one, is passed over by an
  older Notcho.
- **A button held as the pointer crosses** (a drag reaching the edge) is let go of at home and never sent
  (`CapturedButtons`, both heads): its up goes through there, as a key's does, so home doesn't think it still held.
- **Linux in an X11 session** drives through `X11InputCapture`: XInput2's raw events (selected on the master devices, so
  each comes once naming its slave) on a display connection and thread of its own, the person's own being every device
  but the server's XTEST ones, which is what `X11Input` posts (so `WatchOwnInput` passes over Notcho's own, as the Mac's
  mark and Windows' `dwExtraInfo` do). Capturing grabs the pointer and keyboard on a second connection, warps the pointer
  back after each move and hides it with XFixes; a relative device's raw deltas are the moves (so a push against an edge
  counts), an absolute one's (a virtual machine's pointer) its places diffed. The limit is kept on the reading thread.
  Another app's grab (an open menu, a screen locker) refuses `Start`.
- **Linux under Wayland** drives through `PortalInputCapture`: the InputCapture portal's pointer barriers only on the stretches
  of edge a computer is beyond (`IInputCapture.WatchEdges`, worked out by `KvmLayout.Barriers`, tested), as the desktop stops
  the pointer only there; it says it's pushed (`PointerMoved`) as it's activated and for each move held there, lets go on a
  pull back or a pause, and `Start` takes over the activation (`StartsOnlyAtEdges`). What's captured comes as an EIS stream
  read by libei (`Libei`, a receiver). GNOME takes barriers only while the session is disabled, so new edges disable it,
  set them and enable it again. It's driven through `LinuxRemoteInput`: XTest under X11 (`X11Input`), the RemoteDesktop
  portal under Wayland (`PortalRemoteDesktop`: keyboard and pointer, with the screens as ScreenCast streams of the same
  session so `MoveTo` lands on the right display, the desktop's dialog once and a restore token after; Settings ▸ Keyboard
  and Mouse asks for it at its top). The displays are `IDisplayLayout` (`LinuxDisplayLayout`, GTK's monitors), as Linux has
  no `IWindowSnapper`. DevFlow `kvm-input` and `kvm-capture` try each side without another computer.
- Heads: `MacInputCapture` (an active HID tap while capturing, the pointer unhooked from the mouse; a listen-only session
  tap for the watches). `WindowsInputCapture` (low-level keyboard and mouse hooks swallowing while capturing, the moves
  from Raw Input (`RawPointerMotion`: the mouse's counts times Windows' pointer speed, absolute reports diffed), the
  pointer held by putting it back (never `ClipCursor`, which would outlast a stuck thread) and hidden under a near-clear
  window of its own; the edges watched with Raw Input beside `GetCursorPos`, so a push against an edge is seen; the
  person's own hands with the hooks taking nothing). Both drive and are driven; Windows' is untried on a PC.

## Disk map (part of Clean)

- Chip `diskmap`, tab `DiskMap` (a part of Tidy's, under the Clean tab's switch between Disk space and Keyboard and screen;
  never a widget), no Settings page and no settings, usage `diskmap.scan` (timed, with counts and the kind of place only)
  and `diskmap.trash` (the outcome and file or folder); never a path or a name. Tab names: Disk map, Carte du disque,
  Mapa del disco.
- **Only on a press** (Scan, Scan again): the home folder, a disk (`MapPlaces.Disks`, read as the tab opens) or a folder
  from `IFileDialogs.PickFolderAsync`. The map is `MapNode`s in `DiskMapService`, in memory only, never stored or synced.
- **Measuring** is `MapScanner` (tested on temporary trees): each file by `FileAllocation.Read` in the SDK (`lstat`'s
  `st_blocks` × 512 on a Mac and Linux, read at fixed offsets of each system's `struct stat`; `GetCompressedFileSizeW` and
  `GetFileInformationByHandle` on Windows), its length where that fails; a file with more than one name once, by device and
  inode or volume and file index; links and reparse points never followed; another device inside never measured. The top
  two levels of folders go side by side on the thread pool. A folder that can't be opened is `CantRead`, counted in
  `Unreadable`, never guessed. A folder keeps its `KeptFiles` biggest files, the rest one `IsRest` node. A Mac's startup
  disk is scanned at `/System/Volumes/Data`, and `MapPlaces.AsShown` gives a path there its firmlinked name for the
  protected places, the Trash and the file manager.
- **The view** is rebuilt on `Changed` (a scan starting or ending, the folder shown, the filter, a move); progress is set in
  place on `Tick`. The rows are a `GrowingList`, at most 120 made per folder. The treemap is `Treemap.Layout` (squarified,
  tested) drawn by a `GraphicsView` once per folder shown, never animated. Kinds are `MapKinds` by extension, everything in
  a `.app` an app.
- **The Trash only** (`MapTrash`): offered only where `IFileActions.CanTrash`, never for the root or a folder's smaller files,
  after a confirmation naming the row and its size, through `MoveToTrashAsync`; never deleted outright. Every row is asked
  of `ProtectedPlaces.Why(path, ProtectedUse.Picked)` as it's drawn (a protected one shows a lock and why instead) and
  again just before it moves. `MapTrash` takes the places and the file actions, so tests give it fakes.

## Duplicates (part of Clean)

- Chip `duplicates`, tab and Settings page `Duplicates` (a part of Tidy's, under the Clean tab's switch after Disk space;
  group Tools, `ShowsInPanel`; never a widget), Get started step `duplicates.scanned` (goal tidy), `Usage`
  `duplicates.scan` (timed, with counts) and `duplicates.trash` (counts); never a path or a name. Tab names: Duplicates,
  Doublons, Duplicados. `DuplicatesFolders` is a `MachineKey` (Downloads, Documents, Desktop and Pictures while unset).
- **Only on a press**, in memory only. `DuplicateFinder` (tested against temp folders) walks without following a link
  (`AttributesToSkip` takes reparse points, hidden and system items), never into a package (`DuplicateFinder.IsPackage`:
  known extensions, or an extension and its own `Contents/Info.plist`), `node_modules`, or anywhere `ProtectedPlaces`
  refuses for `Picked` but the person's own folders and home; then three stages, each only on what the last left: the
  same size, the SHA-256 of the first 4 KB, the SHA-256 of the whole file. Several files are read at once, it stops on its
  token, and the tab's `Tick` shows how far it's got without building it again.
- **Copies that share their space** are told apart by the head's `IFileIdentities` (SDK; `MacFileIdentities`, one
  `getattrlist` for the device, inode, link count, APFS clone id and clone count; `WindowsFileIdentities`, the volume
  serial and file id from the handle; `LinuxFileIdentities`, `statx`). A file's `Space` is its clone id, else its inode,
  else its path; names of one space are hashed once, and a space also held by a name the scan didn't see (`Elsewhere`)
  frees nothing. Only the Mac tells clones from copies; elsewhere the tab says they're counted as duplicates.
- **The rules are `DuplicateRules`** (tested): the copy kept (oldest, or shortest path), what Select all takes (never a
  copy sharing the kept one's space), what a selection frees, and **a group is never emptied**: `Toggle` refuses the last
  unselected file, and `Enforce` takes the kept copy back out of any group wholly selected. A tap restyles the row in
  place; the tab is built again only as a scan or move starts or ends.
- **Removing** is only ever to the Trash (`IFileActions.MoveToTrashAsync`, offered only where `CanTrash`), after a
  confirmation listing what goes and what stays. `DuplicateTrash.Plan` checks every file again just before: protected
  places refused, and a file goes only with the size and time it had when hashed, and only while one of its group's kept
  copies is still there as it was. Anything else stays, and the tab says how many.

## Apps (the uninstaller)

- Chip `uninstall`, tab `Uninstall` (a part of Tidy's, under its switch; Apps, Applications, Aplicaciones; never a widget), no
  Settings page, usage actions `uninstall.<what>` (never an app's name or a path). The head's `IInstalledApps` (SDK) lists
  what's installed: `MacInstalledApps` (the Applications folders, Info.plists, one `mdls` for last opened and size, the
  Mach-O header read by `MachOHeader`), `WindowsInstalledApps` (the Uninstall keys, read by `WindowsUninstallKeys`); none
  on Linux. The system's own (`IsSystem`: SIP's `restricted` flag, Apple's apps without an App Store receipt, a Windows
  component) are never offered but always count as installed. Notcho itself is never offered.
- **The rules are `LeftoverRules`** (the chip's, tested against a pretend library in a temporary folder), fed the folders
  of `LeftoverPlaces` per system: **Guaranteed** is the bundle id exactly where the system names things by it (and on
  Windows, the publisher's folder then the program's name); **Very likely** is the app's name in Application Support or
  Caches, or its id with more after it; **Possible** (a loose name, a helper of the same vendor) is never ticked to start
  with. Nothing another installed app also matches (the system's apps and a second copy included) is ever offered.
  Leftovers of apps already gone (Mac only) are Guaranteed-shaped names only, untouched for a month, whose id nothing
  installed or known to Spotlight is or holds; with Spotlight off or missing an installed app, none at all.
- **Trash only.** Everything goes through `IFileActions.MoveToTrashAsync`, and nothing is offered where `CanTrash` is false;
  what only an administrator may move is `mv`'d into `~/.Trash` by `TrashAsAdministratorAsync` (`do shell script … with
  administrator privileges`, as the Hosts chip does), asked once per run. Never a delete.
- **Protected places**: every path is checked with `ProtectedPlaces.Why(path, ProtectedUse.Found)` before it's offered and
  again just before it goes (`UninstallRun.MayGo`, with `HoldsProtected` for a folder); `ProtectedPlaces` is injectable
  for tests.
- **Never force-quit.** The app is asked to quit as its own Quit does (`QuitAsync`); one still running stops the run before
  anything is touched. The bundle goes first; if it can't, nothing else goes. On Windows the program's own
  `UninstallString` runs (never the quiet one), and its leftovers are offered only once it's gone from the registry.

## Ports (what's listening)

- Chip `ports`, tab `Ports` (a part of Processes', under its switch; no Settings page, no settings), usage actions `ports.open`, `ports.reveal`, `ports.stop` (with
  the result, never a port, process or path), `ports.watch` (with the result, never the port). `PortsService` reads the head's `IListeningPorts` (SDK) off the UI thread
  only while the tab shows (`PortsNotch` asks for seconds, the tab reads every third), never in the background, and the
  tab is rebuilt only when the rows change. A head without one has no tab (`IsAvailable`). A row's Watch is there only
  with an `IPortWatches` (SDK; Uptime's), taken as `IEnumerable<>`: Ports never references Uptime.
- Heads read listeners natively, never by running another program: libproc on a Mac (`MacListeningPorts`, fixed
  offsets from `sys/proc_info.h`), `GetExtendedTcpTable` on Windows (the working directory read from the process's
  parameters, the executable's folder where it can't be), `/proc/net/tcp{,6}` on Linux (`ProcNetTcp` in the SDK, tested).
- `PortList.Arrange` and `ProjectFolder.Find` (the chip's, tested) are the rules: only what `localhost` reaches (loopback
  or any), a row per process and port, the user's own servers first (theirs, above 1024, in a project or below the
  dynamic range), the rest under the fold; the project walk never counts home or the root.
- Stop is two clicks, then `AskToStop` (SIGTERM; a window asked to close on Windows) and `Process.Kill` after three
  seconds; never Notcho's own process, and a refusal is said on the tab.
- **The Assistant's tools** (`PortsAiTools`, source `ports`): `ports_list` (the user's own servers, the rest counted unless
  asked for) and, with writing on, `ports_stop` (by pid or port, told to confirm first) through the tab's own
  `PortsService.StopAsync`. Each call reads once with `ReadNowAsync` (projects found before it answers), which keeps
  nothing and raises nothing, so it never starts the tab's reading. Processes gives no tools: its CPU figures need two
  samples a second apart from the tab's own sampling.

## Uptime (sites, certificates, ports, names and pings)

- Chip `uptime`, tab and Settings page `Uptime` (group Glance), notch item `Uptime`, deck key `uptime.status` (a `watch`
  parameter: a watch's id, or empty for all). The watches are one setting, `UptimeWatches` (a JSON line each, its `id`
  never changing so deck keys keep finding it), synced: nothing in it is this computer's.
- **Kinds** (`UptimeKind`): a page (`http`), a certificate alone (`certificate`), a port (`tcp`), a name (`dns`) and a
  ping (`ping`), stored by those names in the line's `kind` (never renamed). `kind` is written only once a watch has one;
  a line without it is read by its target's look (`://` a page, else a certificate), so every watch saved before kinds
  reads as it did, and a kind this version doesn't know leaves the line out. A target is kept per kind by
  `UptimeWatch.Normalise(typed, kind)` (`host:port` for a certificate or a port, a host alone for a name or a ping; an
  address typed where a host is wanted gives its host, so a kind can be changed in Settings). `Contains` is a page's text
  or a name's expected address. Certificates are read only by `HasCertificate` watches (an https page, a certificate
  watch), and `Assess` ignores any other's.
- **The rules are `UptimeRules`** (tested, no network or clock): up is a 2xx or 3xx (with the watch's text, if any); a
  port's socket error says why (`SocketProblem`: refused, timed out, no such name); a name is up resolving to the expected
  address when there is one (`Resolved`, compared as addresses); a ping by its `IPStatus` (`PingProblem`), and one the
  system refuses is `NotAllowed` (`PingRefusedBySystem`), never the host down; two failures in a row before down; a
  certificate inside its watch's days is expiring, an untrusted or expired one a problem; the next check is the interval,
  30 s to confirm a first failure, then doubling to 30 min while down, all jittered. `UptimeProbe` (behind `IUptimeProbe`,
  its handler, `Connect`, `Resolve` and `Echo` swappable for tests) does one check per kind; `UptimeService` keeps the
  schedule and the last 30 results in memory (a watch whose kind or target changes starts afresh), skips checks with no
  network and puts them off after a sleep. The notch item, the deck key, the red notch and Today read only the
  assessment, so they work for every kind.
- **The red notch** is the SDK's `INotchAttention` (a colour, a `Key`, `Changed`): Core washes and outlines the closed
  notch in the first that asks, under any `INotchDressing` and the parts, and knows no chip. It's for what's wrong and
  stays wrong, never news; a feature keeps it off while `IPresentationMode.IsOn`. The words go in a `NotchItem` of its own.
- **Adding**: Settings has the kind (`UptimePage.AddKind`, kept while Notcho runs, never a setting) and the address box in a
  `SettingsForm`; the tab's chip for a kind sets it and opens the page, as the panel can't be typed in everywhere.
- **The phone page** is `src/DeckPages/Notcho.Deck.Pages.Uptime` (`UptimeDeckPage`, no script), page, module and hub all
  `uptime`, the wire `UptimeWire.cs` in the contracts, the module `UptimeModule` (a hub only, over `IDeckUptime`,
  `DeckUptime` the real one). `Changed` is `[HubDelivery(HubDelivery.Latest)]`, the whole board each time, every value
  sent as an enum (`UptimeCheck`, `UptimeState`, `UptimeWhy`, kept name for name with the chip's, tested) so the phone
  says it in its own language, and when it was checked as seconds ago, counted on by the phone's clock. No `IWebGrant`:
  it's read only, never an address, and Check now only checks sooner what's checked anyway.
- **Ports can watch a port** through the SDK's `IPortWatches` (`UptimePortWatches`): a port watch on `localhost`, every
  minute, named for the project. Ports knows no Uptime.
- **The Assistant's tools** (`UptimeAiTools`, source `uptime`): `uptime_status` (every watch with its address, which is the
  person's own), and with writing on `uptime_check_now` (through `CheckNow`, waiting for the checks to come back) and
  `uptime_add_watch` (through `UptimeService.Add`, so a target is read as Settings reads it).
- `Usage` names are `uptime.check` (timed), `uptime.check-now` (with `from`: notch, phone, assistant), `uptime.add` (with `kind`),
  `uptime.wrong`, `uptime.right`: never an address or a watch's name.

## Today

- Chip `today`, tab `Today` (above the favourites, a widget too), Settings page `Today` (group Glance, `ShowsInPanel`: only
  the wrap-up's hour). It shows only what other chips offer
  through `ITodaySource` (SDK, `chip.Today<T>()`): `TodayEntry`s (an event, a task, a birthday, something running, something
  wrong, a headline; a day, maybe a time, maybe an action) and `TodayGlance`s (the weather along the top). Today knows no
  chip: a feature that wants to be on it adds a source, its `Order` placing it among the others.
- A source is registered by `chip.Today` only, never `[Singleton]` as well (it would show twice; `ChipTabIdsTests` checks).
  It answers from what its chip already has, quickly and on the UI thread; fetching is `RefreshAsync`, which Today calls
  as the tab opens and every five minutes while it shows. `Changed` says it has something new.
- Where each thing goes is `TodayPlan.Arrange` (tested): all day, then by the clock with the line at now; to do is tasks
  due before today or today without a time; tomorrow; what's running, what's wrong and headlines by kind. `TodayService`
  rebuilds the tab only when the plan's `Key` changes, and ticks once a minute only while someone's listening.
- Currency's part is the computer's own currency (`CurrencyCodes.Home`) in US dollars (`CurrencyOnToday`, on to start
  with, none where that's the dollar), fetched as Today refreshes and kept ten minutes. With three glances the date goes
  on a line of its own over them.
- Stocks' part (`StocksToday`, a `Market` entry each, under Markets on the right) is the followed symbols last traded today
  that moved at least `StocksTodayMove` percent (2 to start with, 0 for never), biggest first, at most five
  (`StocksToday.Movers`, tested); Today's refresh fetches every stale symbol, as the tab does.
- Sports' part (`SportsToday`, only with a favourite team) is read from the favourites' schedules, fetched as Today
  refreshes (`SportsService.RefreshFavouritesAsync`): a game on now is running, with its score; today's and tomorrow's
  are events at their start (all day while ESPN says TBD); each team's last result of the three days before today is a
  headline, over the news. Where each goes is `SportsToday.Arrange` (tested).
- **The wrap-up** (`TodayWrapUp`, the panel only, never the widget): from `TodayWrapUpHour` (17 to start with, 0 for never;
  `DayWrapUp.IsOffered`, its crossing caught by the minute's look as part of `TodayService`'s key) a card offers to wrap the
  day up. A press gathers every `IDayRecapSource` (SDK, `chip.DayRecap<T>()`, registered by it alone, never `[Singleton]` as
  well; `ChipTabIdsTests` checks): asynchronous and asked once, unlike `ITodaySource`, so the calendar reads the day's events
  already over (`CalendarService.EventsOnAsync`) and Meeting minutes, which isn't a part of Today, has a say. Tasks gives
  what was checked off today and what's still open due today or before (`TasksRecap.Of`), calendar the timed events started
  by now (`CalendarRecap.Of`), minutes the day's recordings with their summaries (`MinutesRecap.Of`). `DayWrapUp` (tested,
  no clock or view) puts them together (minutes and their event, by name within the hour, as one meeting), writes the
  prompt, reads the answer and the copied text. The words come from the first `IAiChat` that `IsReady`, else it's the list.
  **Move to tomorrow** hands the open items back to their own source (`IDayRecapSource.Move`; Tasks' `PutOff`, stamped and
  saved once, so merging holds). What's gathered and written is kept in memory for the day only, never in settings, synced,
  or in `Usage` (`today.wrapup` with counts and whether a model wrote, `today.wrapup.copy`) or breadcrumbs.
- **The Assistant's tools** (`TodayAiTools`, source `today`, read only): `today_overview` (today's plan by section, fetching
  what's stale first, or tomorrow's part of it) and `today_wrapup` (`TodayWrapUp.GatherAsync`: the gathered items, which
  neither start the wrap-up on the tab nor write it, nor count in `Usage`).
- **Tasks' due dates** are typed at the end of a task (`TaskDue.Read`: today, tomorrow, a weekday, a time, in English,
  French and Spanish; only at the end, so "Book Friday's table" stays as typed) or picked on the tab. A time alone is
  today if it's still to come, else tomorrow.

## Tasks

- Chip `tasks`, tab and Settings page `Tasks` (group Tools, `ShowsInPanel`), notch item `Tasks`, AI tool source `tasks`
  (`list_tasks`; `add_task`, `complete_task` with writing on), usage actions `tasks.<what>` (never a task's text or a
  list's name). The tasks and the lists are `Tasks` and `TasksLists`, JSON through `TasksJson`, backed up and synced as
  `MergedKeys`: `TaskMerge` keeps each task and list as it was last changed on either computer (`Changed`, stamped by
  every change in `TasksService`), saves them in one order (`TaskMerge.Order`), and a deleted one stays as a `Deleted`
  marker without its words for `TaskMerge.KeepDeleted`, or another computer's copy brings it back. So anything that
  changes a task goes through the service, and never removes one outright. A field added to `TaskItem` has a default
  that reads an older task right (one saved before lists is on `TaskLists.Default`, which is never deleted or renamed by
  id).
- **The rules are `TaskRules`** (tested, no clock or view): which tasks a view shows (`TaskViews`: `myday`, `important`,
  `planned`, `all`, `list:<id>`; My Day is only today's), the sorts, Planned's groups, a repeat's next day (stepping past
  days already gone, its reminder moved by as many days), My Day's suggestions, the reminder times offered, and a day
  typed to pick (`ReadWhen`, over `TaskDue.Read`).
- What the tab has open (the task opened, the folds, the search, a Delete waiting for its second press) is kept in
  `TasksService`, as the tab is built again on every `Changed`. Text is typed on the tab where the panel can be
  (`CanTypeInPanel`) in a `TaskBox`, which lets the panel take the keyboard only while the pointer is on it or it's typed
  in; which box is typed in and what's in it (`TypingIn`, the drafts) are the service's, so the box the rebuilt tab makes
  takes the keyboard back, and typing holds the panel open (`TypingChanged`, never `Changed`, which would rebuild under
  it). Elsewhere the quick entry popup asks (`TaskEntry.Show` to add, `Ask` for one answer). Chips in `ChipRows` are
  given their width (`TasksTab.Chip`).
- Reminders are given on the minute's clock (`TasksClock`, with the clean-up of checked-off tasks), once each
  (`Reminded`); `TasksNotch` plays the alert and pops the notch open on the task, as Settings says.

## Currency (exchange rates)

- Chip `currency`, tab and Settings page `Currency` (the tab a part of Calculator's; group Tools, `ShowsInPanel`: no boxes), usage actions `currency.from`,
  `currency.day`, `currency.copy`; never an amount. `CurrencyFrom` and `CurrencyList` sync; the amount, the currency
  charted and the range are `MachineKeys`. The currencies offered are `CurrencyCodes.All` (a name for each in
  `CurrencyNames.resx`, tested in every language), the ECB's flagged.
- **Rates** are `CurrencyRates`: Yahoo Finance's chart answer for every pair (`<FROM><TO>=X`, a browser user agent), the
  ECB's reference rates through Frankfurter when Yahoo won't answer and both currencies are the ECB's. Every answer is read
  by `RateAnswers` (no network, tested with canned replies): a daily bar is the day it starts in London (UTC + 2 h), a
  past day is its close or the last trading day's before it, and a chart is thinned to `MostPoints`.
- **`CurrencyService`** fetches only while the tab shows (`RefreshWhileShown`, and as it opens), one refresh at a time:
  live rates after a minute, a failure after a minute, a chart by its range, a past day's rate never again. It raises
  `Changed` only when something shown changed; typing raises `AmountChanged`, and the tab redraws its numbers in place.
- The amount is typed on the tab's own keys (`AmountInput`), as the panel can't be typed in everywhere. A day not before
  today is live.
- **The Assistant's `currency_convert`** (`CurrencyAiTools`, source `currency`, read only) asks `CurrencyRates` itself as it's
  called, tab or no tab, and changes nothing the tab shows; a day not before today is live there too.

## Pixel Pals (8-bit scenes)

- Chip `pixels`, tab `Pixels` (`CanBeWidget = false`: it goes on the desktop its own way). The scenes are plain C# in
  `Scene/`, with no MAUI: a `PixelScene` draws a frame into a `PixelCanvas` (one ARGB `uint` per pixel), so tests run a
  day in a moment. `PixelSceneView` draws it ten times a second as runs of one colour, never smoothed, and stops once
  it's off screen. `PixelWorlds` keeps a scene per place (`tab`, `desktop`), so a character carries on where it was.
- **Sprites** are rows of letters from one palette (`Ink`), facing right, drawn flipped to face left; a sprite with
  uneven rows or a letter that isn't in the palette throws as it's made. People are one set of frames recoloured
  (`PersonLook.Dressed`). All of the art is drawn for Notcho: nothing comes from another project.
- **Characters** pick `Act`s by weight at the hour on the computer's clock, walk to the act's spot and play it there.
  `Visitor`s pass through (a mouse, a bus, a fish leaping) and come from a scene's `Happen` by chance per hour. A new
  theme is a `PixelScene` subclass, a `PixelTheme` value (stored by name, never renamed) and a case in
  `PixelWorlds.Create`.
- **Speech bubbles** (`Speech`, in `PixelFont`, capitals five pixels high) are drawn into the frame like everything else, one
  at a time. The words are `PixelTalk`'s strings, a group a key with `|` between its lines, each of which has to fit three
  lines of a bubble in letters the font has (tested in every language). What happens reaches a scene as a `PixelNews`
  (`PixelWorlds.Tell`), from the SDK's interfaces only (`Celebrations`, the player, the battery, `INotchAttention`), and is
  kept two minutes for a scene nobody's looking at. It says that something happened, never a name: the desktop is anyone's to see.
- **On the desktop** (`PixelsSettings.PixelsPlacement`, a machine key) is a desktop widget window
  (`IDesktopWidgetWindows`) opened by `PixelsWindows`: the widget, the strip along the bottom of the work area, or the
  panel, which is the same window floated over apps with `IDesktopWidgetWindows.Float`.

## Decorations (seasonal themes)

- Chip `decor`, tab `Decor` (the Settings page's id too; never a widget): a still of the theme (`DecorPreview`, the
  scene's strips composed once into a PNG and kept, never animated), what's up and the quick choices; Settings ▸
  Decorations (`DecorPage`, group Screen) for the rest. Deck keys `decor.toggle`, `decor.next`,
  `decor.confetti`. `DecorService` picks the theme (`DecorSeasons.For`: off, through the year, or one all year) at
  start, at midnight and on any `Decor*` setting, and hands a `DecorScene` to `IScreenDecor` only when its `Key`
  changes. Themes (`DecorTheme`) are stored by name: never renamed.
- **Nothing may cost CPU or memory you'd notice.** That's the design, so keep it:
  - Every picture is painted once, in plain C# (`DecorCanvas`, signed-distance shapes, no MAUI), into premultiplied
    BGRA (`DecorImage`) and cached per scale and edge on its `DecorSprite`; pieces of a kind share one picture. A head
    turns it into its own picture once (a `CGImage`, an `SKImage`) and lets go of it with the scene.
  - Edges are strips only as deep as their pieces (`DecorLayout.Strips`, in the SDK and tested), never a window the
    size of the screen. Corners go in the top and bottom strips; the sides run between them.
  - Blinking is a `DecorBlink` (steady, twinkle, chase) worked out from the clock, never stepped, and set only at the
    scene's `StripInterval` (a chase's step, a twinkle 8 times a second, steady never). **Never a Core Animation
    animation or emitter on a Mac**: while one runs the window server composites at the display's full rate (60 or
    120 Hz) whatever frame rate it's asked for, measured at 10 to 15% of a core. `MacScreenDecor` sets layer
    properties from an `NSTimer` with implicit actions off instead (about 1%).
  - What falls is a `DecorFall` (at most `MaxCount` on a display), also closed form (`At(index, seconds)`). A Mac
    moves a layer per piece 20 times a second in a window on the desktop; Windows a tiny layered window per piece,
    only moved (`DeferWindowPos`). Neither touches what can't be seen (a Mac: the window's occlusion; Windows: locked,
    the displays off, full screen, or a maximised window over it), and the timers stop with nothing to do.
    Linux has none (`CanFall` false): without a compositor it would mean redrawing the screen.
  - Held still (`IScreenDecor.PrefersStill`: Reduce Motion, Low Power Mode, Battery Saver; or on battery, a setting)
    means steady bulbs and nothing falling. Presentation mode and full screen hide them.
- **The notch's dress** is an `INotchDressing` (SDK): an `IDrawable` drawn along the notch's bottom edge, clipped to
  it, and a `Key` that's part of the peek's key so the notch is rebuilt only when it changes. Core knows the interface,
  never the chip.
- **Celebrations** (`Celebrations` in the SDK) is how a feature says something's done (`Celebrate("timer")`) without
  knowing about decorations; `DecorService` plays the celebration Settings picks (`DecorCelebrateWith`) if they're up
  and the setting's on. Take it as an optional constructor parameter.
- **A celebration played on purpose** (`DecorCelebrationKind`: confetti, nachos, fireworks; stored by name) is a
  `DecorCelebration` in the SDK (`DecorRain`, `DecorFireworks`), every piece placed by `At(index, seconds)` alone and
  capped at `MaxPieces` a display, played by `IScreenDecor.Celebrate` and then torn down whole (windows closed, pictures
  let go of). **They're Draw's tools** (`DrawTool.Confetti`, `Nachos`, `Fireworks`: added in Settings ▸ Draw, a tap of
  their own `Draw.<id>` key, a tile, a quick tool), played through `ICelebrationPlayer` (SDK, `DecorService` the only
  one: the art and the length and amount stay the decorations'), and from deck keys `decor.confetti`, `decor.nachos`,
  `decor.fireworks` (in the starting deck's Presentation folder) and Settings ▸ Decorations' Try it, decorations up or not.
  The keys they had in the decorations (`DecorConfettiKey` and the rest) are handed to Draw once (`GiveUpKeys`,
  `DrawCelebrationsMoved`); without a player the tools aren't offered or shown (`DrawService.Offers`). It goes over
  everything (macOS `ScreenSaver + 1` with `FullScreenAuxiliary`, Windows topmost) and in shares; on the slide show's
  display while one runs, else the decorations' displays; never stepping aside for presentation mode. Its timer runs at
  `FramesPerSecond` only while it plays; held still (`PrefersStill`) its pieces only fade. Linux has none (`CanCelebrate`).
- Edges sit on the desktop behind windows unless `DecorOverWindows` (Always on top, off to start with) is on.
- Edges, displays, always on top, size and still on battery are `MachineKeys`; the rest syncs.

## Disk space (Tidy) and anything that cleans

- Chip `tidy`, tab and Settings page `Tidy` (Disk space, a part of Clean). Rows are `TidyItem`s in `DevSpace.Items` (ids stored
  in ticks, automatic cleans and the history: never renamed), measured only on Scan, cleaned only after the confirmation
  (or by an automatic clean the person set up), one row at a time by `TidyCleaner`.
- **`ProtectedPlaces` (SDK) has the last word** for everything Notcho cleans, on top of a feature's own rules: every target a
  scan offers and every path a clean is about to delete is asked (`TidyGuard`: `ProtectedUse.Found` with the project folders
  as `chosen` for what a rule found, `ProtectedUse.Picked` for what the person picked, `ProtectedUse.Remade` for what the system makes again by its name
  wherever it is, the `.DS_Store` row's), and a folder going whole is `HoldsProtected` just before, with `remade: true`
  for what a tool makes again (build output, caches: an editor's folder a package shipped inside doesn't count, a `.git`
  or a secret does; the uninstaller's leftovers aren't remade). Refused at clean time, it's left and counted (`Freed.Protected`), and the tab says how
  many. The service takes it as an optional `ProtectedPlaces` (tests give a fake system). A new cleaning feature asks the
  same way, never a list of its own.
- **What can't be made again only ever goes to the Trash** (`IFileActions.CanTrash` / `MoveToTrashAsync`): Disk space's
  Your files (`TidyHow.Trash`: large files, installers, phones' backups and software updates), and anything new of the kind
  (duplicates, apps, the disk map). Shown only where `CanTrash`, listed item by item, never ticked to start with, picks kept
  in memory only (paths never in settings, which sync, nor in `Usage`), never taken by an automatic clean (`AllRowIds` and
  `CleanByItselfAsync` leave them out), and the confirmation lists each with its size and says it goes to the Trash. A
  head's Trash never falls back to deleting: what it won't take is listed in `TrashResult.Left` and stays.
- Rows a tool cleans (`TidyHow.Tool`: simulators, Docker's build cache, Time Machine's snapshots) are asked of the tool with a
  time limit; a size the tool won't give is `Blocked` and shows as —. Paths with `*` (browser profiles, JetBrains'
  versions) are `DevSpace.Expand`ed as they're measured. A new cache inside the system's caches folder is added before
  `app-caches`, which then leaves it to its row.

## Working rules

- Commit on the current branch; don't create branches unless asked. Never push, open a pull request, or comment
  anywhere without asking first. No AI attribution in commits or pull requests.
- No `continue` in loops: filter first, or invert the condition and nest. Never construct an object inside an `if`
  condition: assign it to a local first.
- Doc comments are full sentences saying what a thing is for and why, as the rest of the code is written.
- MAUI's essentials are taken from the container as their interfaces (`IClipboard`, `ILauncher`, `IAppInfo`, and the rest),
  never their statics (`Clipboard.Default`, `Launcher.OpenAsync`, `AppInfo.Current`), and the main thread is the injected
  `IDispatcher`, never `MainThread`: the Mac and Linux heads register their own in the container and set the statics only
  by reflection, so a static can be the wrong one or none. The Windows head registers WinUI's in `MauiProgram`, the one
  place their statics are read. A static helper that needs one is handed it (`TabParts.Open(launcher, link)`).
- Every date and time comes from a `TimeProvider`, in the app and in tests: a service takes `TimeProvider? time = null`
  (`?? TimeProvider.System`), and a view asks its service (`Now`), never `DateTime.Now`, `DateTime.UtcNow` or
  `DateTimeOffset.Now`. A test hands over a clock of its own (`TestClock.Fixed()`; `TestClock.FromFiles()` where it
  makes real files, which the file system stamps with the computer's clock).
- Tests pass on all three systems: a path is built with `Path.Combine` and compared as the system running the test
  writes it, and what a system won't let a test do (a symbolic link on Windows without Developer Mode) is skipped there
  (`Links.SkipUnlessAllowed`), never failed.
- Every head's release is NativeAOT (`dotnet publish`, see the comments in `src/Notcho/Notcho.csproj`,
  `src/Notcho.Windows/Notcho.Windows.csproj` and `src/Notcho.Linux/Notcho.Linux.csproj`), so Notcho's own code, and
  anything it takes in, works without reflection or a JIT: JSON only through a source-generated `JsonSerializerContext` (DocumentDb with
  `UseReflectionFallback = false`), never a `Type` that's lost its `[DynamicallyAccessedMembers]` (keep the generic,
  or a factory made from it, as `ChipBuilder.Notch<T>` does), and `Type.GetType` only on a constant name. Check with
  `dotnet build src/Notcho/Notcho.csproj -c Release -p:_IsPublishing=true -p:TrimmerSingleWarn=false` on a Mac, and
  `dotnet publish src/Notcho.Windows/Notcho.Windows.csproj -c Release -r win-arm64 -p:TrimmerSingleWarn=false` on a PC
  (it needs Visual Studio's C++ tools), and
  `dotnet publish src/Notcho.Linux/Notcho.Linux.csproj -c Release -r linux-arm64 -p:TrimmerSingleWarn=false` on Linux
  (it needs clang or gcc): no warning may name a `Notcho.` type. On Linux a type a package finds by reflection (Shiny's
  desktop controls read a GTK window's `Handle` off `GObject.Object`) is kept with a `[DynamicDependency]`, as
  `MauiProgram.CreateMauiApp` does. On Windows that takes in COM: through
  source-generated interfaces (`ComInterop`, `CoreAudio`, `Wmi` in `Platform/`), never `[ComImport]`, a cast to one,
  `Marshal.ReleaseComObject` or System.Management, none of which NativeAOT has (CsWinRT1033 and IL3052 say so). A file shipped beside the code (`MonoBundle`) is found through `AppContext.BaseDirectory`,
  which `Program.Main` points there (under AOT it would be `Contents/MacOS`), never `Assembly.Location` (empty).
- Tests: `dotnet test tests/Notcho.Core.Tests` (and `tests/Notcho.Deck.Tests` for the Deck). Build the Mac head with
  `dotnet build src/Notcho/Notcho.csproj`; `-t:Run` launches the build already there, so build first.
- Debug builds of every head expose DevFlow actions (`maui_list_actions`) to drive the app: `open-notch-tab`,
  `open-settings`, `draw` and more. In a VM, the agent listens on the VM's own 127.0.0.1:9223, so the Mac reaches it
  through a relay.

## Releasing

1. `release-notes/<version>.md` (see `release-notes/README.md`), committed on main.
2. The README: a `> **New in X.Y: …**` block at the top and a `### X.Y: Title` entry at the top of
   `## Release history`, same wording as the website's. Versions only, never dates; point releases are bullets
   under their minor version.
3. The website, changing words and versions only, not the design. It's four pages under one menu bar, each with
   the working notch: `index.html` (the pitch and every fixin), `features.html` (In depth: the headliners, 4.0's
   demos, the plate, screenshots, New in 5), `deck.html` (NotchoDeck) and `releases.html`; the technology is the
   guide's `docs/technology.html`.
   - The home page's hero sign: the `.v2-sticker` ("New! <b>Two words</b> in X.Y"), the `.neon-two` version and
     the flip in `app.js` (`neonFlip`, previous version to this one), and the eyebrow "Version X.Y · …".
   - The home page's **New in X.Y** block: three `wn-card`s with their CSS mockups and a `wn-list` linking to the
     feature cards below it. The previous release's cards move into **New in 5** at the end of `features.html`
     (`#new-in-5`), and its list goes.
   - The home page's `.rel-strip` (the version and the release's title, under the cards for each page), and the
     closer's "Version X.Y …" and "Download Notcho X.Y".
   - Not the Download buttons' files: `downloads.js` points every `data-download` button and `data-download-os` card
     at the visitor's file from `downloads.json`, which `scripts/website-downloads.py` writes from the GitHub releases
     when the Website workflow deploys. The words written in the page are only what shows without it.
   - The home page's feature list (`.flist`): a nacho chip (`fcard wn-card`) per new feature under the "NEW IN X.Y"
     rule, with its pill, and the previous release's chips moved below "The rest of the plate" (their pills stay).
     Each chip has a thumbnail (a guide screenshot from `assets/docs`, or a site one, made 264px wide into
     `assets/thumbs`; else the card's icon as `.fc-icon`) whose `alt` is the feature's name, and its `fc-how` link to
     the guide's page for it.
   - On `releases.html`, the release's entry at the top of the list with `id="vX-Y"` (`rel-current` and "Latest"
     move to it), and its major version in the `.rel-jump` links.
   - On every page: the meta description and social tags where they name the version, and the `?v=` on
     `styles.css`, `deck.css`, `i18n.js`, `app.js` (and `deck.js` on `deck.html`), and on the table in `i18n.js`.
   - Then `python3 scripts/website-i18n.py extract` and `check fr es`, and translate everything it lists. A new
     page goes in its `PAGES`.
4. `python3 scripts/licenses.py` (after a restore), which writes `src/Notcho.Core/Services/OpenSourceLicenses.cs`, the
   list Settings ▸ General ▸ Open source licenses shows, from the packages the app references and their .nuspecs; commit
   it if it changed (`--check` only says whether it would). A piece that isn't a package goes in its `bundled()`.
5. Push, then `gh workflow run release.yml --ref main -f version=X.Y.Z`. It tags, builds and publishes, then deploys
   the website, so the site never announces a version that can't be downloaded yet.

**A preview** (a beta of the next version) is the same run with a label: `-f version=X.Y.Z-beta1` (then `-beta2`, or
`-rc1`). It needs its own `release-notes/X.Y.Z-beta1.md`, is published as a GitHub prerelease, and leaves the website,
the README's "New in" block and the release history alone. Only people who turned on **Get previews of new versions**
(Settings ▸ General) are offered it; the release X.Y.Z then replaces it for them, and is everyone else's update.
