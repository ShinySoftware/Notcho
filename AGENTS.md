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
  `UseDeckHttp()`) or the shared `deck-socket.js` (`IDeckSocketModule`), never a WebSocket of its own: iOS won't open a
  WebSocket to the Deck's certificate until it's trusted, and both fall back to plain HTTP on their own (the hub's
  Server-Sent Events at `/api/p/{id}/sse`, the socket's `/open`, `/stream` and `/send`). A new page prefers a hub.
- **Deck page layout**: every page lays out by the room it's given, never the screen's. `App.razor` puts each page in a
  `.deck-page`, a size container named `page`, so a page uses `@container page (...)` and `cqw`/`cqh`, never `@media`,
  `vw`/`dvh` or the screen's orientation: the same page is then right on a phone, a tablet, a monitor, half of split view
  or one side of a fold. The size classes (app.css) are compact under 600 wide, medium to 1024, expanded from there, and
  short under 480 high. Only the bar, which spans the screen, goes by `@media`. Split view (`deck.js`'s `watchLayout`,
  wide or a fold from viewport segments) draws a second page with `DeckPageContext.IsSecond`; a page that writes a title
  of its own uses `Context.TitleSection`, never `DeckBar.TitleSection`.
- **Popouts under the notch's parts**: a click on a part of the closed notch drops down `NotchItem.Popout` (a small view and
  its width), or the part's tab when that's null, in a second window (`NotchPopout`) joined to the notch as the open panel is
  to its neck. The notch's window never moves and goes on ticking above it. One thing is open on a display, the notch's panel
  or a popout, and both are `INotch.IsOpen`, on that tab. `PeekView.Join` and `PopoutView.Join` shape the two from one
  `PopoutJoin` (`TopPlateLayout`, tested); a popout stays on its part's side of the camera. Anything a part does in its
  popout works without knowing where it is. Usage name `popout/<item id>`; the DevFlow action `popout` opens one.
- **The top plate** (`TopPlate`, one per `NotchController`) is the wide part either side of the notch: a window of its own
  right behind the notch's, so the notch never moves or changes size for it. Solid and the whole width, it holds the closed notch instead
  (`HoldsNotch`, `ShowNotch`): the peek is drawn in its middle, hover and clicks there go to the controller as the notch's
  own would, and the notch's window is off screen until the panel or the volume shows (`NotchController.OneBar`). Anything
  that reads where the notch is goes through `NotchController.Middle`, never the notch window's `Frame` (zero while it's away). `TopPlateWidths` per display (0, just the
  notch, until widened; not synced), `TopPlateStyles` per display (solid, one shape with the notch; islands, a pill each side) and
  `TopPlateWidgets` (`Right|Weather|Medium`, each side's from the notch outwards). An item is drawn there by
  `NotchItem.Widget(kit, size)`, null at a size it doesn't have; small is never null, so a widget is always there to click.
  Every sum is `TopPlateLayout` (tested): the outermost shrink, then go, when there's no room. A click drops down the same
  popout as a part of the notch does, unless `WidgetPressed` says it acted itself. Holding Option on it moves it aside until
  the pointer leaves the top; the shortcut `TopPlateAsideKey` (`IGlobalKey` owner `TopPlate.Aside`, none to start with) until
  it's pressed again. Its ends are dragged by reading the pointer and the button (`TopPlate.FollowDrag`), as the end is built
  again at every width. What there was no room for is first in All tabs (`TabHost.LeftOut`). A head with an `ITopPlateWindows` has one (all three); the DevFlow action
  `top-plate` sets and describes it. Test clicks with a real mouse: a debug action goes round the window and its first click.
  - **The notch goes up with it.** Each `NotchController` has its own `NotchWindowOptions` (`NotchTop`), and `KeepAtTop`
    takes the plate's `TopInset` off its margin, so a band the plate holds never pushes the notch down under it. The plate's
    own top is `ITopPlateWindows.ClearTop` (0 on a Mac and Windows, under GNOME's top bar on Linux), never the notch's frame,
    which the band moves: that would loop.
  - **Mac**: at `Status` level, over the menu bar as far as it reaches. `AppMenu` (the front app's menus, `ISystemMenus`, read
    through Accessibility) and `MenuBarExtras` (the Menu Bar chip's status items) are widgets. While the plate covers the
    main display's bar whole, `IMenuBarLook.IsCovered` is true: the look draws nothing there and `MenuBarService` takes the
    dividers out (a dropped item can't be read or pressed), and Settings ▸ Menu Bar shows only its key. Never `Dispose` a short
    `NSString` handed to AppKit or AX (`"AXPress"`): it may be a shared tagged string.
  - **Be the menu bar** (`PlateMenuBar`, `TopPlateIsMenuBar`, a machine key): `TakeOver` sets the plate up (full, solid,
    every widget that `StandsInAt` put on it) and macOS hides its own menu bar (`IMenuBarHiding`: `_HIHideMenuBar`, set
    through System Events, so the Automation permission). Notcho puts the hiding back only if it turned it on
    (`TopPlateHidMenuBar`): at quit (`WillTerminate`, before the storage flush) and as the switch goes off; a crash is put
    right by the next start. A push up past the plate (`MenuBarPush`, tested; the pointer watch `IInputCapture.WatchPointer`,
    owner `TopPlate.MenuBar`, shared with the KVM's `Kvm`) moves it aside for the system's bar, kept aside while a menu is
    open (`ITopPlateWindows.IsMenuOpen`). While the bar is away the front app's titles have no size through Accessibility,
    so `MacSystemMenus` lays them out as the menu bar would; pressing one still opens the app's own menu, and macOS brings
    its bar out for it. `TopPlateKeepsWindowsClear` moves the front app's focused window down out of the band
    (`MacWindowClearance`, through Accessibility, never mid-drag or full screen). DevFlow `top-plate-menubar`.
  - **Windows**: a WinUI window has no per-pixel alpha, so the plate is cut with a window region (`SetWindowRgn`, at
    `GetDpiForWindow`'s scale). At full width it's an app bar at the top (`ABE_TOP`, asked again on `ABN_POSCHANGED`), given
    back on narrowing, hiding, closing and quitting. `WM_WINDOWPOSCHANGING` keeps it behind the notch, and it never takes
    focus (`GettingFocus` cancelled), or a widget would wear the focus box.
  - **Linux (X11 and XWayland)**: mutter keeps ordinary windows in the work area, so while the plate holds a band (a strut,
    `_NET_WM_STRUT_PARTIAL`) both it and the notch are `DOCK` windows, ordered with `_NET_RESTACK_WINDOW`; clicks reach only
    the pieces (an input region). KDE and XFCE are untried.
  - **Dress**: `INotchDressing.PlateDress` along the top plate's bottom edge (each island's), the notch keeping its showy
    piece; `PlateCap` (snow) along the top of the other plates. The decorations' top strip hangs from the work area, so from
    the plate's band where it holds one.
- **Several plates** (`NotchoPlates`): today's plate is the first, its `Plate*` settings as they always were
  (`FirstPlateSettings`); each added one is a `NotchoPlate` over an `AddedPlateSettings`, one line in `AddedPlates` (what
  syncs: on, tiles, look) and one in `AddedPlatePlaces` (display, edge, place, window mode, size: a `MachineKey`), ids
  `plate-<n>` from 2, never renamed. One docked plate an edge on a display, and none new along the top
  (`PlateSettings.FreeEdges`, tested). Each holds its own band: a window keeper per plate on a Mac, an app bar per plate on
  Windows. The DevFlow action `plates` adds, moves and removes them.
- **Platform services** are an interface in `Notcho.Sdk/Platform` and a `[Singleton]` class per head that can do it. A
  chip takes `IEnumerable<IThing>` and uses the first, so a head without one (Linux, mostly) just hides the feature
  (`IsSupported`, the tab's `IsAvailable`, the Settings page's `IsShown`).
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
  paired computers with it on, last change winning per setting by a hybrid logical clock stamped in `ChipStorage`. Never
  `LocalKeys`, `LocalSecret`s or `PairingIdentity`s; and never a chip's `MachineKeys` (backed up, not synced): anything
  that fits this computer's displays, windows, ports, devices or folders goes there when the setting is added.
- **ContactDAV and CalendarDAV** are the Contacts and Calendar chips', each an `IDavShare` with its switch on its own
  Settings page, served by the one server in `src/Libraries/Notcho.Dav` (chip `dav`, no tab or page), which keeps the
  port, the devices and their passwords for both (`DavSections` draws them on both pages).

### Adding a chip

1. `src/Chips/Notcho.Chips.<Name>/` with a one-line csproj (`<Project Sdk="Microsoft.NET.Sdk" />`; `src/Chips/Directory.Build.props` does the rest).
2. `Chips/<Name>Chip.cs`: a `NotchoChip` whose `Configure` adds its services, strings, `Settings<T>()`, `Tab(...)`,
   `SettingsPage<T>()`, `Lifecycle<T>()` and `DeckActions<T>()` as it needs.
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
| Tab name | All tabs, the strip, search | Unique in every language. Don't reuse another tab's word ("Draw" isn't "Drawing", "Presentation" isn't "Present"). |
| Setting names (`ChipSettings` property names) | Each chip's document, **and** first read from the one store Notcho had before chips, by name | Prefix with the chip: `DrawTools`, `MenuBarKey`, never `Key` or `Colour`. Never renamed (use a migration). |
| Settings page id | Opening Settings on a page (`OpenSettings(id)`) | The chip's tab id when it has one. |
| `IGlobalKey` owner | Which feature a watched key belongs to; Esc goes to every owner | Unique per feature (`"Dictation"`, `"Capture"`, `"MenuBar"`); a chip with several keys, or a key for one part of a chip, prefixes them (`"Draw.<tool>"`, `"Draw.Clear"`, `"Snap.<layout>"`, `"Presentation.Captions"`). A key is a key held on its own (`KeyBinding`) or a shortcut (`KeyShortcuts`, `Control+Option+Left`). Settings offers only keys no other owner has (`Watched`). |
| Focus holder (`FocusModeService.HoldAsync(owner)`) | Who wants Focus / Do Not Disturb on; the last to let go turns it off | Unique per feature (`"Presentation"`, `"Timer"`, `"Meeting"`). Never turn Focus on through `IFocusMode` directly: hold it, and keep a restore flag in the chip's settings for `PutBackLeftoverAsync`. |
| Deck action id | Saved in deck layouts | `<chip>.<action>`, unique, never renamed. |
| Web grant id (`IWebGrant.Id`) | Each paired phone's grants (`DeckPhoneGrants`), a phone page module's `Grant` | Lower case, unique, never renamed (`input`, `draw`, `microphone`). |
| DevFlow action name | `[DevFlowAction("...")]` in `src/Notcho/DevFlowActions.cs` | Unique; prefix with the feature. |
| Notcho feature id (`INotchoFeature.Id`) | Each paired computer's switches (`ComputersFeatures`), a channel's `FeatureId` | Lower case, unique, never renamed (`clipboard`, `drop`, `sync`). |
| Notcho channel id (`INotchoChannel.Id`) | On the wire between computers (`/link/v1/c/<id>`), so an older Notcho has to know it | Lower case letters, digits and dashes, unique, never renamed. |
| Notcho stream id (`INotchoStream.Id`) | On the wire between computers (`/link/v1/s/<id>`) | Lower case letters, digits and dashes, unique among streams, never renamed. |
| AI tool source id (`IAiToolSource.Id`) | The Assistant's tool switches (`AssistantToolsOff`, `AssistantToolsWrite`) | Lower case, unique, never renamed: the chip's id (`contacts`, `calendar`). |
| AI tool name (an `AITool`'s `Name`) | What the model calls, across every chip's tools in one turn | Unique across chips: a clash is dropped and logged, the first source (by id) keeping it. |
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
be starred onto the strip: new tabs go in **All tabs** until starred.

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
- **Linux**: none under Wayland; say so in the README.
- **Presentation mode clears the desktop**: decorations, the plate (`NotchoPlate`, closed, so a kept-clear band is
  given back), the top plate beside the notch (`TopPlate`; the notch stays), every desktop widget (`DesktopWidgets`, plate ones too) and Pixel Pals' desktop window (`PixelsWindows`)
  each watch `IPresentationMode` and go while it's on, back as they were when it stops; never by changing a setting.
  Anything new Notcho puts on the desktop does the same.
- The Windows head can't be built on a Mac (its XAML compiler won't run there). Type-check a Windows-only file in a
  scratch `net11.0` project that compiles it against `Notcho.Sdk` and SkiaSharp, and say it's untried on a PC.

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
- **Other chips that want a model to write** (Episode's titles and chapters, Meeting minutes' summary, Translation with AI picked) take `IEnumerable<IAiChat>` (SDK; the
  Assistant registers `AssistantAiChat`, its answering service's client) and go without when there's none or it isn't
  `IsReady`. Never a reference to the Assistant chip, and never a client of their own.
- **Tools** come from chips: an `IAiToolSource` (`chip.AiTools<T>()`) gives its read tools always and its writing ones
  only with `AssistantToolsWrite` on for it. `AssistantInterceptor` adds them per turn, so Settings and permissions
  apply at once. A tool source never adds approval cards: read or write is the Settings switch.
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
  `ITextToSpeechService`, silent where there's none. Its key is the `IGlobalKey` owner `"Assistant"`; a press is a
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

## Scan from your phone

- Chip `scan`, no tab; phone page, module, hub and web grant all `scan` (the grant on for a new phone: a scan only adds a
  picture for the person, never reads or drives the computer). The page is `src/DeckPages/Notcho.Deck.Pages.Scan`
  (`ScanPad`, `scan.js`), the wire `ScanWire.cs` in the contracts, the module `ScanModule` (a hub plus `IDeckUploads`).
- **The picture** is made upright and at most 3200 pixels a side on the phone (`scan.js`, `createImageBitmap` with its
  EXIF orientation), so no head has to turn one. It goes up over tus, one at a time; just before each, the page calls
  `SendTo` with where it goes, which the module reads when its last byte is in. The module believes its first bytes,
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

## Share's media viewer

- **Where**: `src/Notcho.Share.Viewer`, a Blazor WebAssembly app (Shiny's `ShinyImage` with `ImageViewer` for full screen,
  `MediaElement` for video and sound). `Notcho.Share.Server` publishes it, zips it (`Notcho.Share.Viewer.zip`, embedded
  as the Deck's phone app is) and serves it under `/_/view/` (`ShareViewer`); its page is the server's `Web/view.html`,
  rendered with `SharePage`'s strings in the visitor's language, so the viewer has no string table of its own. The
  file list stays plain script: only opening a picture, a video or a sound loads WebAssembly.
- **Reads only through the page's routes**: `/_/api/list`, `/_/dl` (a folder's file) and `/_/get` (a set's, by id), so
  the access code, read only, a set's ids and the activity record apply as they do to the list. Never a route of its
  own to a file. Its files are behind the same sign-in, and it has its own policy (`wasm-unsafe-eval`, inline styles).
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
- **Where it's said**: `NotchController.Open` (not a pop-open), `SettingsPage.Viewed` (opened, picked, a search result),
  the setup window's pages, `DeckService.PressAsync`; and, for what no one chip says, the feedback library's `UsageWatch`
  (a global key that came up with no other key pressed while held, a `GuideMarks` step).
- **Sent** by the feedback library: Glint's client listens to the source (`GlintOptions.ActivitySources`) while
  `FeedbackShareUsage` is on (a `MachineKey`: never synced), and sends it with the session's batches.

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
- **When the window opens**: on a new install (welcome: set up, or restore a backup through `SettingsPage.RestoreAsync`),
  and once after an update when a step is `New` since the version it last ran for (`GuideSetupVersion`), on those
  goals. A goal's page rechecks its steps every 1.5 s while it shows, so a permission given in System Settings ticks.
- **The first-run setup holds the update check**: it stays pending (`AppSettings.GuideFirstSetup`), opening at every
  start, until the window closes in any way (`GuideService.SetupClosed`); App starts `UpdateService` only after
  `GuideService.FirstSetupSettled`. Someone updating is settled at once.
- The tab is first on a new install's strip, put first once for someone updating (`GuideOffered`), and leaves it once
  everything picked is done. A tab's root is never a `ScrollView` (the panel loops): its list is a `GrowingList`.
- A `[Singleton]` that implements an interface is registered as the interface only: one also asked for by its class
  needs `[Singleton(AsSelf = true)]` (`ChipTabIdsTests` checks what lifecycles need).

## Meeting minutes

- Chip `minutes`, tab `Minutes` (the Settings page's id too; never a widget), Settings ▸ Meeting minutes in group Voice, the
  item `MeetingRecording`, deck key `minutes.record`, `IGlobalKey` owner `"Minutes"` (a shortcut, none to start with), Get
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
- Each tool's key is its own `IGlobalKey` owner, `Draw.<id>`, held to draw. Clear is `Draw.Clear`. A tool that's off
  keeps its key in Settings but isn't watched.
- **Keep is per tool**: until released or until cleared. The overlay marks where a drawing started and
  `Stop(discard)` takes away only what was drawn since, so the two can be mixed.
- Esc reaches Draw twice (the overlay's own watch, and `IGlobalKey` to every owner): it stops, and only a later
  press clears.
- **Pointer tools** (`Spotlight`, `Magnifier`, `Laser`; `PointerTools.FollowsPointer`) are kinds in the same list,
  held on their own `Draw.<id>` keys, but never in it to start with: they're added, with ids `<kind>-<n>` from 1. They
  never take the mouse and leave nothing behind, so Keep doesn't apply (stored `UntilReleased`), and `Width` is the
  kind's one size (`PointerTools.Size`: the spotlight's radius, the magnifier's zoom, the laser's dot). The
  magnifier's loupe is a capture of the screen under the overlay (macOS `CGWindowListCreateImage` below the panel,
  Windows `BitBlt` without `CAPTUREBLT`); on a Mac it needs Screen Recording, so `DrawService` won't start one
  without it (`CanMagnify`, asked through `IScreenCapture`).
- **A pointer tool's key** is held, or pressed on and off (`DrawToolEntry.Toggles`); `PointerKey` decides on the key's
  way up. The **magnifier pins** on the same key, never a second one: held, a tap pins it and the next press picks it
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
  is held or toggled through `PointerKey` (never pins). `Width` is its line (1 to 4). All its arithmetic is
  `ScreenRuler` in the SDK: the reading in the display's pixels and points (`Measure`, the overlay's points times the
  display's scale: `BackingScaleFactor` on a Mac, the monitor's DPI over 96 on Windows), the protractor angle, Shift
  keeping it level or upright (`Snap`, through `DrawGeometry.End`), ticks every round 1/2/5×10ⁿ pixels never closer than
  `MinTickGap` points, and the readout's text and place past the line's end. Units are symbols, not translated: `px`,
  and `pt` on a Mac or `epx` on Windows. Not on the phone's Draw page (it measures the screen under the mouse).
- **Show keys and clicks** is one setting (`DrawShowInput`), not a tool. Keys come from the same tap or hook as the
  watched keys (`IGlobalKey.WatchAll`/`Typed`, owner `Draw.ShowInput`), never a second one; only shortcuts and keys
  that type nothing are shown (`KeyStrokes.IsWorthShowing`), never typing. Clicks are heard by the overlay itself
  (a global mouse monitor on macOS, a low-level mouse hook on Windows). Both show in shares and recordings.

## Live captions (part of Presentation)

- **Part of Presentation** (chip `presentation`), not a chip of their own: the code is the Presentation chip's
  (`Services/Captions*.cs`, `CaptionsItem`, `CaptionsLifecycle`, `Pages/CaptionsSections.cs`, `Views/CaptionsCard.cs`),
  registered from `PresentationChip.Configure`. The tab has a **Live captions** card (`CaptionsCard`: Show or Hide, what
  they're doing, This computer or A phone, and Look and place, which opens Settings ▸ Presentation); the Presentation
  Settings page has their sections after presentation mode's (`CaptionsSections`: the switch and the preview, listening,
  text, background, place with the display and Start captions with a slide show, the shortcut). Both are built again on
  `CaptionsService.StatusChanged`, which goes only when on/off or `Status` changes, never for a retry failing the same
  way. Deck key `presentation.captions` (lit while they're up, with Presentation's keys), `IGlobalKey` owner
  `Presentation.Captions` (a shortcut, none to start with), voice input `captions` (`IVoiceInput.RemoteOrder` 100, so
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

## Keyboard and Mouse (the KVM)

- Chip `kvm`, no tab; Settings page `Kvm` (group Computers), feature, stream and channel all `kvm`, deck keys
  `kvm.home`, `kvm.next`, `kvm.lock`, `IGlobalKey` owners `Kvm.Next` and `Kvm.Lock`, Get started goal `computers`. The plan
  is `docs/plans/virtual-kvm.md`.
- **Home** (the computer with the hands on it) watches its pointer (`IInputCapture.WatchPointer`) only while a computer
  is placed, online and on; a push over an outer edge (`KvmLayout.PushedEdge`, never a corner, `KvmPush` for how hard)
  where one is placed (`KvmLayout.Cross`) starts a capture (`IInputCapture.Start`) and sends frames (`KvmWire`, binary)
  down the stream. Moves are gathered up between other frames, never queued one by one. The capture has a hard limit on
  the head's own thread, pushed on by each `Pong`: if the other computer stops answering, input comes back by itself.
- **The guest** (`KvmGuest`) keeps its own pointer from home's moves, on its displays, put absolutely
  (`IRemoteInput.MoveTo`); it decides leaving (it knows its displays), home decides where the pointer lands
  (`KvmLayout.Back`). It keeps track of every key and button it pressed and lets go of them all when the pointer leaves,
  home says `Release`, a second passes without a frame, the stream closes, or the person at it uses its own keyboard or
  mouse (`IInputCapture.WatchOwnInput`, which passes over what Notcho posted: `MacRemoteInput.PostedMark` in the event's
  source user data, `WindowsRemoteInput.PostedMark` in `dwExtraInfo`). One home at a time; another gets `Busy`.
- **Units**: each side's own (`SnapDisplay` frames: points on a Mac, pixels on Windows), with `UnitsPerPoint` on the
  channel's `screens` message; moves travel in points. Placing is kept in points, so it's the same at either end; the
  other side keeps the mirror (`KvmPlacement.Mirror`, sent as `place`). `KvmPlaces`, `KvmSwaps` and `KvmLocked` are
  `MachineKeys`: another computer reading them would take itself for one of them.
- **Keys** travel by DOM code (`InputKeys`, which has every key of a full keyboard with each system's code, `NoKey` where
  a system hasn't it). The shortcuts are caught in the capture's handler (`KvmKeys`), before anything is sent, so they
  work whatever the other computer is doing. ⌘ and Ctrl are swapped at home, never on the guest.
- A frame kind (`KvmFrameKind`) is never renumbered; a new one, or a new field at the end of one, is passed over by an
  older Notcho.
- Heads: `MacInputCapture` (an active HID tap while capturing, the pointer unhooked from the mouse; a listen-only session
  tap for the watches). Windows is driven (`WindowsRemoteInput`) but has no capture yet; Linux has neither.

## Ports (what's listening)

- Chip `ports`, tab `Ports` (no Settings page, no settings), usage actions `ports.open`, `ports.reveal`, `ports.stop` (with
  the result, never a port, process or path). `PortsService` reads the head's `IListeningPorts` (SDK) off the UI thread
  only while the tab shows (`PortsNotch` asks for seconds, the tab reads every third), never in the background, and the
  tab is rebuilt only when the rows change. A head without one has no tab (`IsAvailable`).
- Heads read listeners natively, never by running another program: libproc on a Mac (`MacListeningPorts`, fixed
  offsets from `sys/proc_info.h`), `GetExtendedTcpTable` on Windows (the working directory read from the process's
  parameters, the executable's folder where it can't be), `/proc/net/tcp{,6}` on Linux (`ProcNetTcp` in the SDK, tested).
- `PortList.Arrange` and `ProjectFolder.Find` (the chip's, tested) are the rules: only what `localhost` reaches (loopback
  or any), a row per process and port, the user's own servers first (theirs, above 1024, in a project or below the
  dynamic range), the rest under the fold; the project walk never counts home or the root.
- Stop is two clicks, then `AskToStop` (SIGTERM; a window asked to close on Windows) and `Process.Kill` after three
  seconds; never Notcho's own process, and a refusal is said on the tab.

## Uptime (sites and certificates)

- Chip `uptime`, tab and Settings page `Uptime` (group Glance), notch item `Uptime`, deck key `uptime.status` (a `watch`
  parameter: a watch's id, or empty for all). The watches are one setting, `UptimeWatches` (a JSON line each, its `id`
  never changing so deck keys keep finding it), synced: nothing in it is this computer's.
- **The rules are `UptimeRules`** (tested, no network or clock): up is a 2xx or 3xx (with the watch's text, if any); two
  failures in a row before down; a certificate inside its watch's days is expiring, an untrusted or expired one a
  problem; the next check is the interval, 30 s to confirm a first failure, then doubling to 30 min while down, all
  jittered. `UptimeProbe` (behind `IUptimeProbe`, its handler swappable for tests) does one check; `UptimeService` keeps
  the schedule and the last 30 results in memory, skips checks with no network and puts them off after a sleep.
- **The red notch** is the SDK's `INotchAttention` (a colour, a `Key`, `Changed`): Core washes and outlines the closed
  notch in the first that asks, under any `INotchDressing` and the parts, and knows no chip. It's for what's wrong and
  stays wrong, never news; a feature keeps it off while `IPresentationMode.IsOn`. The words go in a `NotchItem` of its own.
- `Usage` names are `uptime.check` (timed), `uptime.check-now`, `uptime.add`, `uptime.wrong`, `uptime.right`: never an
  address or a watch's name.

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
  let go of). From the tab, deck keys `decor.confetti`, `decor.nachos`, `decor.fireworks` (in the starting deck's
  Presentation folder) and keys of their own (`IGlobalKey` owners `Decor.<kind>`), decorations up or not. It goes over
  everything (macOS `ScreenSaver + 1` with `FullScreenAuxiliary`, Windows topmost) and in shares; on the slide show's
  display while one runs, else the decorations' displays; never stepping aside for presentation mode. Its timer runs at
  `FramesPerSecond` only while it plays; held still (`PrefersStill`) its pieces only fade. Linux has none (`CanCelebrate`).
- Edges sit on the desktop behind windows unless `DecorOverWindows` (Always on top, off to start with) is on.
- Edges, displays, always on top, size and still on battery are `MachineKeys`; the rest syncs.

## Working rules

- Commit on the current branch; don't create branches unless asked. Never push, open a pull request, or comment
  anywhere without asking first. No AI attribution in commits or pull requests.
- No `continue` in loops: filter first, or invert the condition and nest. Never construct an object inside an `if`
  condition: assign it to a local first.
- Doc comments are full sentences saying what a thing is for and why, as the rest of the code is written.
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
- Debug builds expose DevFlow actions (`maui_list_actions`) to drive the app: `open-notch-tab`, `open-settings`,
  `draw` and more.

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
