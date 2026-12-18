# Rules: the technical requirements

[Back to the index](README.md)

The rules that keep one feature from quietly breaking another, and a release from breaking on a system it wasn't tried
on. `AGENTS.md` has them in full; this page draws which apply to what you're adding, and says where each is checked.
Where no test checks a rule, it's on whoever adds the code.

## Which rules apply

```mermaid
flowchart TB
    start(["Adding something"])

    start --> name{"A name others look up?<br/>an id, a key owner, a setting"}
    name -- yes --> search["Search all of src for it first<br/>prefix with the chip, never rename"]
    search --> namesTest["ChipNamesTests, ChipTabIdsTests"]

    start --> platform{"Needs the system?"}
    platform -- yes --> iface["An interface in Notcho.Sdk/Platform<br/>a Singleton class per head that can"]
    iface --> first["The chip takes IEnumerable of it, uses the first<br/>none: IsSupported, IsAvailable, IsShown hide it"]

    start --> setting{"A setting?"}
    setting -- yes --> prefix["Named for the chip: DrawTools, not Tools"]
    prefix --> machine{"Fits only this computer?<br/>displays, ports, devices, folders"}
    machine -- yes --> mkeys["MachineKeys: backed up, never synced"]
    machine -- no --> synced["Synced to paired computers"]
    prefix --> save["Typed text saved by Save only<br/>SettingsForm"]

    start --> text{"Words on screen?"}
    text -- yes --> resx["Foo.resx, Foo.fr.resx, Foo.es.resx"]
    resx --> locTest["LocalizationTests"]

    start --> phone{"A phone page?"}
    phone -- yes --> hub["A hub, or deck-socket.js<br/>never a WebSocket of its own"]
    hub --> container["Laid out by @container page,<br/>cqw and cqh, never @media or vw"]

    start --> code{"Any code at all"}
    code --> aot["NativeAOT: no reflection, no JIT"]
    aot --> aotCheck["Release build with _IsPublishing:<br/>no trimmer warning names a Notcho type"]
```

## Names that share one space

Most of Notcho looks things up by name alone, across every chip. Two things with the same name don't fail: one quietly
wins, or both act at once.

| Name | Where it's used | Rule | Checked by |
|---|---|---|---|
| Chip id (`NotchoChip.Id`) | `<id>/settings`, `Requires` | Lower case, unique, never renamed | `ChipNamesTests` |
| Tab id (`TabOptions.Id`) | The strip, hidden tabs, widgets, plate tiles, backups | Unique, never renamed | `ChipNamesTests`, `ChipTabIdsTests` |
| Tab name | The strip, All tabs, search | Unique in every language | `ChipNamesTests` |
| Setting name (`ChipSettings` property) | Each chip's document, and the store from before chips | Prefixed with the chip, never renamed (migrate) | `ChipNamesTests` |
| Settings page id | `OpenSettings(id)` | The chip's tab id when it has one | |
| `IGlobalKey` owner | Which feature a key belongs to | Unique per feature: `Draw.<tool>`, `Kvm.Next` | |
| Focus holder (`FocusModeService.HoldAsync`) | Who wants Focus on | Unique per feature, never `IFocusMode` directly | |
| Deck action id | Saved in deck layouts | `<chip>.<action>`, never renamed | |
| Web grant id (`IWebGrant.Id`) | `DeckPhoneGrants`, a module's `Grant` | Lower case, unique, never renamed | |
| Notcho feature id (`INotchoFeature.Id`) | `ComputersFeatures`, a channel's `FeatureId` | Lower case, unique, never renamed | |
| Notcho channel and stream ids | On the wire, `/link/v1/c/` and `/link/v1/s/` | Lower case, digits, dashes; never renamed | |
| AI tool source id and tool name | The Assistant's switches, what the model calls | Source id is the chip's id; tool names unique across chips | Logged at run time |
| Voice input id (`IVoiceInput.Id`) | `VoiceInputs` | Lower case, unique, never renamed | |
| DevFlow action, tour id, phone page id, hub names | Debug builds, storage, the wire | Unique, never renamed | |
| Generated strings class (`<Class>Localized`) | Internal to each chip | Two of one name in a chip clash | The build |

## The rest of the rules

| Rule | Why | Checked by |
|---|---|---|
| NativeAOT: JSON only through a source-generated `JsonSerializerContext` (DocumentDb with `UseReflectionFallback = false`) | Every head's release is NativeAOT; reflection-based JSON throws there | The release build's trimmer warnings |
| Keep `[DynamicallyAccessedMembers]` on a `Type`, or keep the generic (as `ChipBuilder.Notch<T>` keeps a factory) | The trimmer removes constructors it can't see used | The release build's trimmer warnings |
| Native calls through `LibraryImport`; COM on Windows through source-generated interfaces, never `[ComImport]` | NativeAOT has no runtime marshalling or built-in COM | The release build (CsWinRT1033, IL3052) |
| Files shipped beside the code found through `AppContext.BaseDirectory`, never `Assembly.Location` | `Assembly.Location` is empty under AOT | `SourceRulesTests` |
| A platform feature is an SDK interface plus a `[Singleton]` per head; a chip uses the first of `IEnumerable<T>` | A head without it hides the feature instead of failing | |
| `[Singleton(AsSelf = true)]` for a service asked for by its class as well as its interface | Shiny's generator registers an implemented interface only | `ChipTabIdsTests` (what lifecycles need) |
| Every string in English, French and Spanish `.resx` beside its class | No language shows a missing string | `LocalizationTests` |
| Text typed in Settings saved by Save (a `SettingsForm`), never as typed or on losing focus | One deliberate change, one sync and one backup | |
| Settings sized by `SettingsKit.CellContentWidth` and `PageWidth`, never a number | Settings is resizable and rebuilds for a new width | |
| `MachineKeys` for what fits this computer only; `LocalKeys`, `LocalSecret` and `PairingIdentity` never travel | Settings sync would otherwise copy one computer's displays and ports to another | Per-chip tests (`PresentationCaptionsTests`, `InviteTests`) |
| A phone page reaches its module through a hub (`IDeckHubModule`, `UseDeckHttp`) or `deck-socket.js` (`IDeckSocketModule`) | iOS won't open a WebSocket to the Deck's certificate until it's trusted; both fall back to plain HTTP | `DeckFallbackTests`, `DeckHubModuleTests` |
| A phone page lays out by `@container page`, `cqw` and `cqh` | The same page is right on a phone, a tablet, split view or a fold | `SourceRulesTests` (no size `@media`, no `vw`/`vh` units in `src/DeckPages`) |
| No chip references another chip, and Core references no chip | A chip can be missing, fail or be turned off without taking others down | The project references |
| Presentation mode clears anything Notcho puts on the desktop, by watching `IPresentationMode`, never by changing a setting | Back as it was when presenting stops | |
| A new SF Symbol has a Segoe glyph in `SymbolGlyphs.cs` | Windows draws nothing otherwise | |
| No `continue` in loops, and no object constructed inside an `if` condition | The code's style | Review |

The commands for the release builds are in `AGENTS.md`, **Working rules**.
