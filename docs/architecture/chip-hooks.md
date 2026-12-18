# Chip hooks

[Back to the index](README.md)

Everything a chip brings, it registers in `Configure(ChipBuilder chip)`. The methods are on `ChipBuilder`
(`src/Notcho.Sdk/Chips/ChipBuilder.cs`) and its extension methods beside the interfaces they take (`WebGrant` in
`WebPairing.cs`, the three `Notcho*` in `NotchoPairing.cs`, `AiTools` in `AiTools.cs`). A type registered through one of
them is made by the container, so its constructor asks for what it needs. What isn't a method is a plain service on
`chip.Services`, which some other part finds as an `IEnumerable<T>`.

Each diagram goes from the method, to what it takes, to where the person meets it.

## In the notch and in Settings

```mermaid
flowchart LR
    builder(["ChipBuilder"])

    builder --> settingsM["Settings of T<br/>a ChipSettings, version, migrations"]
    builder --> tabM["Tab of T<br/>a View and its TabOptions"]
    builder --> itemM["Item of T<br/>a NotchItem"]
    builder --> notchM["Notch of T<br/>a NotchBehaviour"]
    builder --> dropM["DropTarget of T<br/>an IFileDropTarget"]
    builder --> pageM["SettingsPage of T<br/>a ChipSettingsPage"]
    builder --> permM["Permission of T<br/>an IChipPermission"]

    settingsM --> doc["The chip's document, id/settings<br/>backed up, synced but for MachineKeys"]
    tabM --> strip["The strip, All tabs, search,<br/>desktop widgets, plate tiles"]
    itemM --> peek["The closed notch's peek<br/>and the plate"]
    notchM --> panel["Each notch: opening it,<br/>holding it open, updating in place"]
    dropM --> droptab["The drop tab, while files<br/>are dragged over the notch"]
    pageM --> sidebar["Settings' sidebar, in its SettingsGroup"]
    permM --> perms["Settings, General, Permissions,<br/>or atop the chip's page if OnChipPage"]
```

## On the Deck, phones and other computers

```mermaid
flowchart LR
    builder(["ChipBuilder"])

    builder --> deckM["DeckActions of T<br/>an IDeckActionSource"]
    builder --> deckpageM["DeckPage of T<br/>an IDeckPageModule"]
    builder --> grantM["WebGrant of T<br/>an IWebGrant"]
    builder --> featureM["NotchoFeature of T<br/>an INotchoFeature"]
    builder --> channelM["NotchoChannel of T<br/>an INotchoChannel"]
    builder --> streamM["NotchoStream of T<br/>an INotchoStream"]
    builder --> presentM["PresentationStep of T<br/>an IPresentationStep"]

    deckM --> keys["Deck keys and dials<br/>in the Deck tab and on the phone's Keys page"]
    deckpageM --> phonepage["A phone page, served at /api/p/id<br/>Settings, Deck, Phone pages"]
    grantM --> phonegrant["A switch per phone<br/>Settings, Paired Devices"]
    featureM --> perComputer["A switch per computer<br/>Settings, Computers"]
    channelM --> messages["Messages at /link/v1/c/id"]
    streamM --> pipes["Binary pipes at /link/v1/s/id"]
    presentM --> presenting["Presentation mode turning it on<br/>and putting it back after"]
```

## Running, guiding, and the Assistant

```mermaid
flowchart LR
    builder(["ChipBuilder"])

    builder --> lifeM["Lifecycle of T, phase<br/>an IChipLifecycle"]
    builder --> refreshM["Refresh of T, every<br/>an IRefreshable"]
    builder --> blockM["UpdateBlocker of T<br/>an IUpdateBlocker"]
    builder --> reqM["Requires<br/>another chip's id"]
    builder --> guideM["GuideStep<br/>id, goal, GuideStepBuilder"]
    builder --> tourM["Tour<br/>id, version, TourBuilder"]
    builder --> aiM["AiTools of T<br/>an IAiToolSource"]
    builder --> servicesM["Services<br/>the IServiceCollection"]

    lifeM --> launch["Started at launch, Early, Normal or Late,<br/>stopped at quit, told of settings changes"]
    refreshM --> clock["Asked on the clock, once a minute at most"]
    blockM --> wait["An automatic update waits"]
    reqM --> deps["Left out when that chip didn't start"]
    guideM --> getstarted["The setup window and the Guide tab<br/>under one of GuideGoals"]
    tourM --> tours["A guided tour, run by TourService"]
    aiM --> assistant["The Assistant's tools,<br/>writing ones behind a Settings switch"]
    servicesM --> shared["The generated AddKvmChipServices and the like,<br/>strings, and SDK interfaces others find"]
```

## Every hook at a glance

| Method | Takes | Where it shows up | For example |
|---|---|---|---|
| `Settings<T>(version, migrations)` | `ChipSettings` | The chip's stored document, backups, Settings sync | every chip with settings |
| `Tab<TTab>(configure)`, `Tab(build, configure)` | a `View`, `TabOptions` | The strip, All tabs, search, desktop widgets | Tidy, Assistant |
| `Item<T>()` | `NotchItem` | The closed notch's peek, the plate | Kvm's "On Studio" |
| `Notch<T>()` | `NotchBehaviour` | One per notch, beyond rebuilding the tab | Deck's pairing prompt |
| `DropTarget<T>()` | `IFileDropTarget` | Files dragged over the notch | Tray, Converter, Share |
| `SettingsPage<T>()` | `ChipSettingsPage` | Settings' sidebar, by `SettingsGroup` | Kvm, Lights, Tidy |
| `Permission<T>()` | `IChipPermission` | Settings ▸ General ▸ Permissions, or the chip's page | Kvm's Accessibility |
| `DeckActions<T>()` | `IDeckActionSource` | Deck keys and dials | `kvm.home`, `kvm.next` |
| `DeckPage<T>()` | `IDeckPageModule` | A phone page's server side | Lights, Scan, Draw |
| `WebGrant<T>()` | `IWebGrant` | A per-phone switch the server checks | `scan`, `draw`, `input` |
| `NotchoFeature<T>()` | `INotchoFeature` | A per-computer switch | `clipboard`, `drop`, `sync`, `kvm` |
| `NotchoChannel<T>()` | `INotchoChannel` | Messages between paired computers | `sync`, `kvm` |
| `NotchoStream<T>()` | `INotchoStream` | A binary pipe between paired computers | `kvm` |
| `PresentationStep<T>()` | `IPresentationStep` | What presentation mode changes and puts back | Lights' key light |
| `Lifecycle<T>(phase)` | `IChipLifecycle` | Background work from launch to quit | `KvmService`, `TidyAutoClean` |
| `Refresh<T>(every)` | `IRefreshable` | Fetching on the clock | Lights, every 30 seconds |
| `UpdateBlocker<T>()` | `IUpdateBlocker` | Holds an automatic update | Timer, Presentation, Deck |
| `Requires(chipId)` | a chip id | The chip runs only if that one started | Kvm requires `computers` |
| `GuideStep(id, goal, configure)` | `GuideStepBuilder` | Setup window, Guide tab | Tidy's Scan step |
| `Tour(id, version, configure)` | `TourBuilder` | A guided tour | `tray`, `deck` |
| `AiTools<T>()` | `IAiToolSource` | The Assistant's tools | Contacts, Calendar |

Through `chip.Services` instead, found by whoever wants them: `IVoiceInput`, `IPhotoSource`, `IPhotoTarget`,
`IFileShare`, `INotchAttention`, `INotchDressing`, `IAiChat`, `ITextTranslation`, `IRecordingTranscriber`,
`ITaskSink`, `IMeetingNow`, `IDavShare`, and `LocalSecret` and `PairingIdentity` for secrets that stay on this computer.
The steps for adding a chip are in `AGENTS.md`, **Adding a chip**.
