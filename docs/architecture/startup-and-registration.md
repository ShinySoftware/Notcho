# Startup and registration

[Back to the index](README.md)

Notcho starts in two halves. Before the container is built, everything is only described: Core's hosting registers
what's shared, each chip's `Configure` registers its services and its `ChipDescriptor`, and the head registers its
platform services. Once the app's hidden first window exists, `Notches.StartAsync` runs the second half: the chip
registry loads every chip's settings, starts the lifecycles phase by phase, and only then is a notch built on each
display.

DI is Shiny's generator throughout. A class marked `[Singleton]` is registered by its project's generated method: a
chip's `Add<Chip>ChipServices()` (`AddKvmChipServices`, `AddTidyChipServices`), Core's `AddNotchoServices()`, the SDK's
`AddNotchoSdk()` and a head's `AddPlatformServices()`. A `[Singleton]` that implements an interface is registered as the
interface only; one also asked for by its class says `[Singleton(AsSelf = true)]`.

## Building the container

The macOS head, `src/Notcho/MauiProgram.cs`. The Windows head does the same with Mirror but not AirPlay, and the
Linux head with neither, registering only what its system has (no speech recognizer of the system's, Whisper only).

```mermaid
sequenceDiagram
    autonumber
    participant Head as Head MauiProgram
    participant Hosting as NotchoHosting.UseNotcho
    participant List as DefaultChips
    participant Chip as A chip's Configure
    participant Builder as ChipBuilder
    participant DI as Service collection

    Head->>Hosting: UseNotcho()
    Hosting->>DI: UseShiny, AddNotchoServices, AddNotchoSdk
    Hosting->>DI: ChipStorage as IChipSettingsHost and ISecretsBackend
    Hosting->>DI: AddLocalization, AddStronglyTypedLocalizations
    Hosting->>Chip: AddNotchoChip CoreChip, first
    Head->>List: AddNotchoDefaultChips()
    loop every chip, libraries first, then features in tab order
        List->>Chip: new TChip(), then Configure(builder)
        Chip->>DI: Services.AddKvmChipServices() and other generated registrations
        Chip->>DI: Services.AddStronglyTypedLocalizations()
        Chip->>Builder: Settings, Tab, SettingsPage, Item, Notch, Lifecycle
        Chip->>Builder: DeckActions, DeckPage, Permission, GuideStep, Tour, Requires
        Chip->>Builder: WebGrant, NotchoFeature, NotchoChannel, NotchoStream, AiTools
        Builder->>DI: AddSingleton(ChipDescriptor) with the chip's order
    end
    Head->>List: UseNotchMirror(), UseNotchAirPlay()
    Head->>DI: calendar, contacts, audio, speech, text to speech
    Head->>DI: AddPlatformServices(), the head's Singleton classes
    Head->>DI: Build()
```

`AddNotchoChip` runs `Configure` at once, so a chip can see what's already registered (the Lights, Deck and Computers
chips add the mDNS manager only if no chip before them did).

## Starting

```mermaid
sequenceDiagram
    autonumber
    participant App as App
    participant Notches as Notches
    participant Registry as ChipRegistry
    participant Storage as ChipStorage
    participant Steps as IPresentationStep
    participant Life as IChipLifecycle
    participant Notch as NotchController

    App->>App: CreateWindow, the Settings window, hidden at once
    App->>Notches: StartAsync() when the window is created
    Notches->>Registry: StartAsync()
    loop every ChipDescriptor
        Registry->>Storage: LoadAsync, read and migrate the chip's document
    end
    Registry->>Steps: PutBackLeftoversAsync, what presentation mode left changed
    loop StartPhase Early, then Normal, then Late
        Registry->>Life: StartAsync, the chips of a phase together
    end
    Registry->>Registry: leave out chips whose Requires didn't start
    Registry-->>App: one alert naming every chip that failed
    Notches->>Registry: DefaultStrip, Tabs, Items
    Notches->>Notches: ReconcileAsync, one notch per chosen display
    Notches->>Notch: StartAsync()
    Notch->>Registry: Tabs, Items, NotchBehaviours, DropTargets
    App->>App: desktop widgets and the plate
    App->>App: the update check, after GuideService.FirstSetupSettled
```

A chip that throws while loading or starting stays out of this run, and so does every chip that `Requires` it; the rest
start. A lifecycle's `StartAsync` must cope with the last `StopAsync` never having run.

## What the person sees

```mermaid
flowchart LR
    registry["ChipRegistry<br/>the chips that started"]
    registry --> strip["The strip and All tabs<br/>TabRegistration, TabOptions"]
    registry --> peek["The closed notch and the plate<br/>NotchItem"]
    registry --> panel["Each notch's panel<br/>NotchBehaviour, drop targets"]
    registry --> settings["Settings sidebar<br/>ChipSettingsPage by SettingsGroup"]
    registry --> perms["Settings, General, Permissions<br/>IChipPermission"]
    registry --> guide["Setup window and the Guide tab<br/>GuideStepDefinition"]
    registry --> deck["The Deck and phone pages<br/>IDeckActionSource, IDeckPageModule"]
    registry --> widgets["Desktop widgets<br/>tabs that CanBeWidget"]
```
