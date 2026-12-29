# The SDK: what a chip builds on

[Back to the index](README.md)

`Notcho.Sdk` is everything a chip may use, and everything Core and the chips agree on. It holds four kinds of thing:
the chip contract (how a chip says what it brings), the shared look (so every tab and Settings page looks like Notcho),
the platform interfaces (what a head can do on its system), and the services chips share without knowing each other.
Core implements the host's side of the contract and consumes what chips register; a head implements the platform
interfaces.

## The chip contract

A chip is a `NotchoChip`: an `Id` and a `Configure(ChipBuilder)`. It's made once, before the container is built, only to
describe itself. `ChipBuilder` collects what it registers into a `ChipDescriptor`, added to the container as a singleton;
everything that runs is resolved from the container later. The registration methods are listed in [Chip hooks](chip-hooks.md).

```mermaid
classDiagram
    direction LR
    class NotchoChip {
        <<abstract>>
        +string Id
        +Configure(ChipBuilder chip)
    }
    class ChipBuilder {
        +string ChipId
        +IServiceCollection Services
        +Settings~T~(version, migrations)
        +Tab~TTab~(configure)
        +SettingsPage~T~()
        +Lifecycle~T~(phase)
        +Item~T~()
        +DeckActions~T~()
        +Requires(chipId)
    }
    class ChipDescriptor {
        <<record>>
        +string Id
        +int Order
        +Tabs
        +Settings
        +Lifecycles
        +Items
        +SettingsPages
        +Permissions
        +GuideSteps
    }
    class TabRegistration {
        <<record>>
        +string Id
        +TabOptions Options
        +Build
    }
    class TabOptions {
        +Id
        +Symbol
        +Name
        +Group
        +CanBeWidget
        +IsAvailable
    }
    class SettingsRegistration {
        <<record>>
        +int Version
        +MigrationBuilder Migrations
        +Key
    }
    class ChipSettings {
        <<abstract>>
        +LocalKeys
        +MachineKeys
    }
    class ChipSettingsPage {
        <<abstract>>
        +Id
        +Group
        +Description
        +IsShown
        +Build()
    }
    class NotchItem {
        <<abstract>>
        +Id
        +Peek(PeekKit kit)
        +Plate(PlateKit kit)
    }
    class NotchBehaviour {
        <<abstract>>
    }
    class IChipLifecycle {
        <<interface>>
        +StartAsync(ct)
        +StopAsync(ct)
        +OnSettingsChangedAsync(change)
    }
    class IDeckActionSource {
        <<interface>>
        +Actions
        +Dials
    }
    class IChipPermission {
        <<interface>>
        +IsAuthorized
        +OnChipPage
        +RequestAsync()
    }
    class GuideStepDefinition {
        <<record>>
    }

    NotchoChip ..> ChipBuilder : Configure
    ChipBuilder --> ChipDescriptor : Build
    ChipDescriptor o-- TabRegistration
    TabRegistration --> TabOptions
    ChipDescriptor o-- SettingsRegistration
    SettingsRegistration ..> ChipSettings : creates
    ChipDescriptor ..> ChipSettingsPage
    ChipDescriptor ..> NotchItem
    ChipDescriptor ..> NotchBehaviour
    ChipDescriptor ..> IChipLifecycle
    ChipDescriptor ..> IDeckActionSource
    ChipDescriptor ..> IChipPermission
    ChipDescriptor o-- GuideStepDefinition
```

The descriptor also holds drop targets (`IFileDropTarget`), presentation steps (`IPresentationStep`), phone page modules
(`IDeckPageModule`), update blockers (`IUpdateBlocker`), refreshes (`IRefreshable`) and tours (`TourDefinition`).

## The shared look

A chip draws with the SDK's parts, never its own colours and sizes, so a tab or a Settings page fits beside the rest
and follows Settings' width.

```mermaid
flowchart LR
    subgraph look["Notcho.Sdk: the shared look"]
        ui["Ui<br/>colours, fonts, sizes"]
        tabparts["TabParts, GrowingList,<br/>SizedTab, Frost, Wings"]
        kits["PeekKit, PlateKit<br/>the closed notch and the plate"]
        kit["SettingsKit<br/>sections, rows, PermissionsSection,<br/>CellContentWidth, PageWidth"]
        form["SettingsForm<br/>text boxes with Revert and Save"]
        deckkit["DeckKit<br/>deck key looks"]
    end
    tab["A chip's tab"]
    item["A chip's NotchItem"]
    page["A chip's ChipSettingsPage"]
    keys["A chip's DeckAction"]

    tab --> ui
    tab --> tabparts
    item --> kits
    page --> kit
    page --> form
    keys --> deckkit
```

## The platform interfaces

Each is an interface in `src/Notcho.Sdk/Platform` and a `[Singleton]` class per head that can do it (`MacGlobalKey`,
`WindowsScreenDrawing`, and so on), registered by the head's `AddPlatformServices()`. A chip takes
`IEnumerable<IThing>` and uses the first, so a head without one hides the feature. Pure arithmetic every head shares
(`DrawGeometry`, `CaptionLayout`, `KvmLayout`, `ScreenRuler`, `SnapGeometry`) sits beside them, where it can be tested.

```mermaid
flowchart TB
    subgraph input["Keys and input"]
        i1["IGlobalKey, KeyShortcuts, KeyStroke"]
        i2["IInputCapture, IRemoteInput, IInputBlocker"]
        i3["ITextInserter, ITypingWatcher,<br/>IPointerPresence, IIdleTime"]
        i4["IHidDevices, IVirtualGamepads"]
    end
    subgraph screen["Screens and capture"]
        s1["IScreenCapture, IFrozenScreen,<br/>IMeetingRecorder, ICameraControls"]
        s2["IDisplayControls, IMonitorBrightness,<br/>IVirtualDisplays"]
        s3["IWindowSnapper, IShowWindows,<br/>IPresentationDesktop"]
    end
    subgraph overlays["Overlays over every display"]
        o1["IScreenDrawing, IScreenDecor"]
        o2["IEdgeLight, ISystemEdgeLight"]
        o3["ICaptionOverlay, IDictationOverlay,<br/>IDesktopWidgetWindows"]
    end
    subgraph sound["Sound and speech"]
        a1["ISoundDevices, IInputVolume"]
        a2["INowPlayingService, IAudioExtractor"]
        a3["IVoiceTranscriber"]
    end
    subgraph system["The system"]
        y1["IKeepAwake, IFocusMode, IScreenLock"]
        y2["IBatteryReader, ISystemControls,<br/>IListeningPorts, IHostsWriter"]
        y3["IFileHolders, IBusyWork,<br/>IMenuBarExtras, IMenuBarLook"]
    end
    subgraph shell["Windows and files"]
        h1["IPlatformShell, IPlatformUi,<br/>IDesktopAppearance"]
        h2["IFileDialogs, IFileActions,<br/>IShareSheet, IClipboardWatcher"]
        h3["IDeckLauncher"]
    end

    heads["Each head's Mac, Windows or Linux classes,<br/>marked Singleton"] --> input
    heads --> screen
    heads --> overlays
    heads --> sound
    heads --> system
    heads --> shell
```

Linux has the fewest: no overlays under Wayland, no capture of input, so those features are hidden there by their own
`IsSupported`, the tab's `IsAvailable` and the Settings page's `IsShown`.

## Services chips share without knowing each other

One chip offers something through an SDK interface; another takes it as an optional parameter or an
`IEnumerable<T>`, and goes without when no running chip registered one. Neither references the other.

```mermaid
flowchart LR
    assistant["Assistant"]
    mirror["Mirror"]
    scan["Scan"]
    episode["Episode"]
    tasks["Tasks"]
    calendar["Calendar"]
    minutes["Minutes"]
    translation["Translation"]
    capture["Capture"]
    share["Share"]
    tray["Tray"]
    timer["Timer"]
    decor["Decor"]

    iaichat(["IAiChat"])
    photo(["IPhotoSource<br/>and PhotoRequests"])
    transcriber(["IRecordingTranscriber"])
    sink(["ITaskSink"])
    meeting(["IMeetingNow"])
    translate(["ITextTranslation"])
    fileshare(["IFileShare"])
    celebrate(["Celebrations"])

    assistant -- "AssistantAiChat" --> iaichat
    iaichat --> episode
    iaichat --> minutes
    mirror --> photo
    scan --> photo
    photo --> assistant
    episode --> transcriber --> minutes
    tasks --> sink --> minutes
    calendar --> meeting --> minutes
    translation --> translate --> capture
    share --> fileshare --> tray
    timer -- "Celebrate" --> celebrate --> decor
```

More of the same kind:

- `VoiceInputs` and `IVoiceInput`: Dictation and the Assistant's voice, the push-to-talk inputs, call
  `VoiceInputs.TakeAsync(this)` as their key is pressed, so only one has the words. Hearing itself is shared: everything
  joins the Speech library's one listening (`SpeechToText.ListenAsync`), live captions (Presentation's) and the
  Teleprompter never taking turns. Captions implement `IVoiceInput` only so the phone's Microphone page offers them,
  after the push-to-talk inputs (`RemoteOrder`).
- `IPresentationMode` (the Presentation chip's `PresentationService`) and `ISlideShows`: what Decor, Pixel Pals, Uptime
  and Draw watch to step aside or follow a slide show (Presentation's own live captions follow it too).
- `IPhotoTarget`: the Assistant takes a photo nobody asked for (from the phone's Scan page).
- `IPortWatches`: Uptime watches a port on this computer when a row on the Ports tab asks it to.
- `IAiToolSource` (`chip.AiTools<T>()`): Contacts and Calendar give the Assistant tools.
- `IDavShare` (in the Dav library): Contacts and Calendar each serve their share through the one DAV server.
- `IComputerCertificate`: the Deck chip's certificate, which Share and Dav serve HTTPS with.
- `GuideMarks`: a feature marks a Get started step done where the thing happens (`GuideMarks.Mark(stepId)`).
- `FocusModeService`: Focus held by owner (`HoldAsync`), the last to let go turning it off.
- `Usage`: the one `ActivitySource("Notcho")`, with `Usage.Screen`, `Usage.Action` and `Usage.Time`.
- `Secrets`, `LocalSecret` and `PairingIdentity`: secrets that sync, secrets that stay on this computer, and identities
  that are never backed up.
- `INotchoPairing` with `INotchoFeature`, `INotchoChannel`, `INotchoStream` and `INotchoPipe`; `IWebPairing` with
  `IWebGrant`. These are drawn in [Devices](devices.md).

## How Core consumes it

Core implements the host's side of the SDK and reads what every chip registered. The libraries implement the two
pairings, so a feature asks for `INotchoPairing` or `IWebPairing` and never knows who serves it.

```mermaid
classDiagram
    direction LR
    class IChipHost {
        <<interface>>
    }
    class INotches {
        <<interface>>
    }
    class INotchSettings {
        <<interface>>
    }
    class IChipSettingsHost {
        <<interface>>
    }
    class ISecretsBackend {
        <<interface>>
    }
    class ISettingsSync {
        <<interface>>
    }
    class INotchoPairing {
        <<interface>>
    }
    class IWebPairing {
        <<interface>>
    }

    class ChipRegistry {
        <<Notcho.Core>>
    }
    class Notches {
        <<Notcho.Core>>
    }
    class AppSettings {
        <<Notcho.Core>>
    }
    class ChipStorage {
        <<Notcho.Core>>
    }
    class SettingsSync {
        <<Notcho.Core>>
    }
    class NotchoPairingService {
        <<Notcho.Computers>>
    }
    class WebPairingService {
        <<Notcho.Chips.Deck>>
    }

    ChipRegistry ..|> IChipHost
    Notches ..|> INotches
    AppSettings ..|> INotchSettings
    ChipStorage ..|> IChipSettingsHost
    ChipStorage ..|> ISecretsBackend
    SettingsSync ..|> ISettingsSync
    NotchoPairingService ..|> INotchoPairing
    WebPairingService ..|> IWebPairing
```

`ChipRegistry` holds every `ChipDescriptor` and hands out what's registered, only for chips that started:

```mermaid
flowchart LR
    descriptors["Every ChipDescriptor"] --> registry["ChipRegistry"]
    registry -- "Tabs, Items, NotchBehaviours, DropTargets" --> controller["NotchController<br/>one per display"]
    registry -- "SettingsPages, Permissions" --> settings["SettingsPage<br/>the Settings window"]
    registry -- "GuideSteps" --> guide["GuideService<br/>setup window, Guide tab"]
    registry -- "Tours" --> tours["TourService"]
    registry -- "UpdateBlockers" --> updates["UpdateService"]
    registry -- "DeckSources, DeckPages, PresentationSteps<br/>through IChipHost" --> chips["The Deck and Presentation chips"]
    storage["ChipStorage"] -- "each chip's settings document" --> registry
    controller -- "first INotchDressing, first INotchAttention" --> notch["The closed notch"]
```
