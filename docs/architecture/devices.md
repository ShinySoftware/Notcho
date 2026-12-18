# Devices: phones and computers

[Back to the index](README.md)

Notcho talks to two kinds of device, each through one pairing that every feature shares. A phone pairs with the Deck's
server (`IWebPairing`, Settings ▸ Paired Devices) and uses the phone pages in a browser. Another computer pairs over
Notcho Link (`INotchoPairing`, Settings ▸ Computers). A feature never pairs anything of its own: it registers a page
module and a grant for phones, or a feature, a channel and a stream for computers.

## A phone and the Deck's server

The Deck chip runs `DeckServer` (`src/Notcho.Deck.Server`) over HTTPS with its own certificate. It serves the phone app
(`Notcho.Deck.Web`, Blazor WebAssembly), and each running chip's `IDeckPageModule` at `/api/p/` followed by the module's
id. A phone pairs once with a code (`DeckPairing`, behind `WebPairingService`); after that every call carries its token.
Before a module hears of a phone, the server checks that it's paired, that the module is shown on this computer, that
the phone has the module's `Grant` if it names one, and the page's Origin.

```mermaid
flowchart LR
    subgraph phone["The phone's browser"]
        page["A page from src/DeckPages"]
        hubclient["Hub client<br/>UseDeckHttp"]
        socketjs["deck-socket.js"]
        uploader["Resumable uploads"]
    end

    subgraph computer["Notcho: the Deck chip"]
        server["DeckServer<br/>HTTPS, DeckCertificate"]
        checks{"Paired? Shown?<br/>Grant allowed? Origin?"}
        pairing["WebPairingService<br/>IWebPairing, DeckPairing"]
        grants["Grants per phone<br/>DeckPhoneGrants, IWebGrant"]
        hubmod["IDeckHubModule<br/>a chip's DeckHub"]
        sockmod["IDeckSocketModule<br/>RunAsync with an IDeckPeer"]
        upmod["IDeckUploads<br/>UploadedAsync"]
        filesmod["IDeckFiles"]
    end

    page --> hubclient
    page --> socketjs
    page --> uploader
    hubclient -- "WebSocket, or Server-Sent Events at /sse" --> server
    socketjs -- "WebSocket, or /open, /stream and /send" --> server
    uploader -- "tus at /u" --> server
    page -- "files" --> server
    server --> checks
    checks --> pairing
    checks --> grants
    checks --> hubmod
    checks --> sockmod
    checks --> upmod
    checks --> filesmod
```

A new page prefers a hub. A socket module suits a steady one-way stream in order (the phone's microphone). Both fall
back to plain HTTP by themselves, because iOS won't open a WebSocket to the Deck's certificate until it's trusted.
Taking a grant away closes the phone's connections to the modules that need it.

```mermaid
sequenceDiagram
    autonumber
    participant Phone as Phone page
    participant Server as DeckServer
    participant Pairing as WebPairingService
    participant Module as A chip's module

    Phone->>Server: pair with the code shown in Settings
    Server->>Pairing: allowed, or asked first when Settings says so
    Pairing-->>Phone: a token, kept by the phone
    Phone->>Server: open the module at /api/p/id, with the token
    Server->>Server: paired, shown, grant, Origin
    alt refused
        Server-->>Phone: closed, not paired, not shown or not allowed
    else allowed
        Server->>Module: the phone connected
        Module-->>Phone: frames or hub calls, both ways
    end
```

## Computer to computer: Notcho Link

The Computers library (`src/Libraries/Notcho.Computers`, chip `computers`) runs `NotchoPairingService` over
`src/Notcho.Link`: HTTPS with a certificate on both ends, found by mDNS as `_notcholink._tcp` on port 47952, paired
with a code through SRP (`LinkSrp`, `/link/v1/pair`). It keeps the one list of computers and each computer's switch for
every `INotchoFeature`. A message is taken only with its channel's feature on at both ends.

```mermaid
flowchart LR
    subgraph here["This computer"]
        featA["A feature<br/>Clipboard, Tray, Kvm, SettingsSync"]
        pairA["NotchoPairingService<br/>INotchoPairing"]
        clientA["LinkClient"]
        serverA["LinkServer"]
    end

    subgraph there["A paired computer"]
        serverB["LinkServer"]
        clientB["LinkClient"]
        pairB["NotchoPairingService"]
        channelB["The feature's INotchoChannel<br/>ReceiveAsync"]
        streamB["The feature's INotchoStream<br/>AcceptAsync"]
    end

    featA -- "SendAsync, OpenStreamAsync" --> pairA
    pairA --> clientA
    clientA -- "/link/v1/c/channel id, a message and its answer" --> serverB
    clientA -- "/link/v1/s/stream id, a WebSocket" --> serverB
    serverB --> pairB
    pairB -- "feature on at both ends" --> channelB
    pairB -- "feature on at both ends" --> streamB
    clientB -.-> serverA
```

What goes back and forth many times a second is a stream: binary frames both ways in an `INotchoPipe`, which closes
when the computer is removed or the feature is turned off at either end. The rest is a channel: one message, one
optional answer, up to the channel's `MaxBytes`.

| Feature id | Chip | Channel | Stream |
|---|---|---|---|
| `clipboard` | Clipboard | yes | |
| `drop` | Tray (Notcho Drop's trust) | | |
| `sync` | Core (`SettingsSync`) | `sync` | |
| `kvm` | Keyboard and Mouse | `kvm` | `kvm` |

### Settings sync

`SettingsSync` in Core is a feature like any other. Each setting a chip stores is stamped with a hybrid logical clock
(`HybridClock`) where it's written, in `ChipStorage`, and the last change wins per setting. It carries every chip's settings and the synced
secrets, never `LocalKeys`, `LocalSecret`s, `PairingIdentity`s or a chip's `MachineKeys`.

```mermaid
sequenceDiagram
    autonumber
    participant Chip as A chip's settings
    participant Storage as ChipStorage
    participant Sync as SettingsSync
    participant Link as INotchoPairing
    participant Other as The other computer's SettingsSync
    participant Registry as Its ChipRegistry

    Chip->>Storage: a setting changes
    Storage->>Storage: stamp it with the HybridClock
    Storage->>Sync: changed
    Sync->>Link: a moment later, SendAsync a push on the sync channel
    Link->>Other: to each online computer with sync on, never MachineKeys, LocalKeys or local secrets
    Other->>Other: keep each setting whose stamp is later
    Note over Sync,Other: A computer coming online sends a digest of each chip's stamps instead, and both take what's newer
    Other->>Registry: SettingsSyncedAsync for the chips it changed
    Registry->>Registry: each chip's lifecycle hears OnSettingsChangedAsync
```
