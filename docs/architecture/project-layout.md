# Project layout

[Back to the index](README.md)

Notcho is one solution, `Notcho.slnx`. A head is the app for one system; it references Core and `Notcho.Chips`, which
lists every default chip. Chips and libraries build on the SDK alone, and Core knows the SDK and nothing of any chip.
What a chip offers another goes through an interface in the SDK, never a project reference.

## The app

The heads register their platform services and the chips. Each chip's csproj is one line: `src/Chips/Directory.Build.props`
adds the reference to `Notcho.Sdk`, and `src/Libraries/Directory.Build.props` imports it. Mirror and AirPlay are added by
the heads themselves (`UseNotchMirror`, `UseNotchAirPlay`) where they can be shown: both on a Mac, Mirror on Windows,
neither on Linux. A head's webcam controls (`ICameraControls`) are an SDK interface, so Linux keeps its own without
referencing the Mirror chip.

```mermaid
flowchart TB
    subgraph heads["Heads"]
        mac["Notcho<br/>macOS, AppKit"]
        win["Notcho.Windows<br/>WinUI"]
        lin["Notcho.Linux<br/>GTK"]
    end

    list["Notcho.Chips<br/>DefaultChips.cs"]

    subgraph chips["src/Chips: the features"]
        kvm["Notcho.Chips.Kvm"]
        lights["Notcho.Chips.Lights"]
        tidy["Notcho.Chips.Tidy"]
        more["every other chip"]
        mirror["Notcho.Chips.Mirror<br/>Notcho.Chips.AirPlay"]
    end

    subgraph libs["src/Libraries: shared services, each also a chip"]
        speech["Notcho.Speech"]
        computers["Notcho.Computers"]
        otherlibs["Notcho.Tray, .Clipboard, .Capture,<br/>.Convert, .Dav, .Feedback"]
    end

    core["Notcho.Core<br/>the notch, NotchController, Settings,<br/>ChipRegistry, ChipStorage, SettingsSync"]
    sdk["Notcho.Sdk<br/>chip contract, shared look,<br/>platform interfaces"]

    mac --> list
    win --> list
    lin --> list
    mac --> core
    win --> core
    lin --> core
    mac --> mirror
    win -- "Mirror only" --> mirror
    list --> chips
    list --> libs
    kvm --> computers
    more -- "some chips" --> speech
    more -- "some chips" --> otherlibs
    chips --> sdk
    libs --> sdk
    core --> sdk

    core -.->|never| chips
    kvm -.->|never| lights
    sdk -.->|never| core
```

- **Core never references a chip.** Core's own features are its own chip (`CoreChip`), added by `UseNotcho` before the rest.
- **A chip never references another chip.** It references a library when it needs a shared service (Speech, Computers,
  Tray, Clipboard, Capture, Convert, Dav), and reaches another feature through an SDK interface it may find missing.
- **The SDK never references Core.** It references only NotchoDeck's contracts and modules, so a chip can offer a phone page.

## NotchoDeck

The phone's app is a Blazor WebAssembly project made of pages, one Razor class library each under `src/DeckPages`, all
built on `Notcho.Deck.Web.Sdk`. The server that serves it runs inside Notcho, in the Deck chip. The contracts are the
wire types both ends share; the modules are the computer's side of each page, which a chip registers.

```mermaid
flowchart LR
    subgraph phone["Runs on the phone"]
        web["Notcho.Deck.Web<br/>Blazor WebAssembly"]
        pages["src/DeckPages<br/>Keys, Remote, Lights, Scan, Draw, Gamepad,<br/>Prompter, Music, Sound, Microphone"]
        websdk["Notcho.Deck.Web.Sdk<br/>DeckPage, DeckPageContext, DeckBar,<br/>hub clients, deck-socket.js"]
    end

    subgraph shared["Shared by both ends"]
        contracts["Notcho.Deck.Contracts<br/>DeckWire, DrawWire, ScanWire, ..."]
    end

    subgraph computer["Runs in Notcho"]
        modules["Notcho.Deck.Modules<br/>IDeckPageModule, IDeckHubModule,<br/>IDeckSocketModule, IDeckUploads"]
        server["Notcho.Deck.Server<br/>DeckServer, DeckPairing, DeckCertificate"]
        sdk["Notcho.Sdk"]
        deckchip["Notcho.Chips.Deck"]
    end

    web --> pages
    web --> websdk
    pages --> websdk
    websdk --> contracts
    web --> contracts
    modules --> contracts
    server --> modules
    server --> contracts
    sdk --> modules
    sdk --> contracts
    deckchip --> server
    server -.->|"serves the built app"| web
```

## Servers and protocol libraries

Some chips and libraries need a server or a protocol of their own. Each is a plain .NET project with no MAUI, so it can
be tested on its own.

```mermaid
flowchart LR
    deckchip["Notcho.Chips.Deck"]
    present["Notcho.Chips.Presentation"]
    sharechip["Notcho.Chips.Share"]
    dav["Notcho.Dav library"]
    server["Notcho.Deck.Server"]
    shareserver["Notcho.Share.Server"]
    shareviewer["Notcho.Share.Viewer<br/>Blazor WebAssembly"]

    computers["Notcho.Computers library"]
    traychip["Notcho.Chips.Tray"]
    clipchip["Notcho.Chips.Clipboard"]
    kvmchip["Notcho.Chips.Kvm"]
    link["Notcho.Link<br/>LinkServer, LinkClient, LinkSrp"]
    drop["Notcho.Drop"]

    airplaychip["Notcho.Chips.AirPlay"]
    airplay["Notcho.AirPlay"]
    convert["Notcho.Convert library"]
    shinyconvert["Shiny.DocumentConvert<br/>Shiny.ImageConvert<br/>Shiny.MovieConvert"]

    deckchip --> server
    present --> server
    sharechip --> server
    sharechip --> shareserver
    shareserver -.->|"serves the built media viewer"| shareviewer
    dav --> server

    clipchip --> computers
    kvmchip --> computers
    traychip --> computers
    traychip --> drop
    computers --> link
    link --> drop

    airplaychip --> airplay
    convert --> shinyconvert
```

## Tests

`tests/Notcho.Core.Tests` builds the whole app's chip list (`Notcho.Chips`) without a head, which is how it checks names,
tab ids, lifecycles and translations across every chip. `tests/Notcho.Deck.Tests` runs the Deck's server against the
chips that have phone pages.

```mermaid
flowchart LR
    coretests["Notcho.Core.Tests"]
    decktests["Notcho.Deck.Tests"]
    metatests["Notcho.Metadata.Tests"]
    airtests["Notcho.AirPlay.Tests"]

    core["Notcho.Core"]
    list["Notcho.Chips<br/>every default chip"]
    headchips["Notcho.Chips.Mirror<br/>Notcho.Chips.AirPlay"]
    pages["src/DeckPages<br/>and Notcho.Deck.Web.Sdk"]
    deck["Notcho.Deck.Server, .Modules, .Contracts"]
    pagechips["Chips with phone pages<br/>Deck, Presentation, Prompter, Media,<br/>Sound, Lights, Scan"]
    libs["Notcho.Clipboard, Notcho.Convert"]
    image["Shiny.ImageConvert"]
    airplay["Notcho.AirPlay"]

    coretests --> core
    coretests --> list
    coretests --> headchips
    coretests --> pages
    decktests --> deck
    decktests --> pagechips
    decktests --> pages
    decktests --> core
    decktests --> libs
    metatests --> core
    metatests --> list
    metatests --> image
    airtests --> airplay
```
