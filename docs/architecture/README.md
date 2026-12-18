# Notcho's architecture

How Notcho is put together, drawn. `AGENTS.md` at the root of the repository is the source of the rules; these pages
draw the same shape so it can be seen at a glance. Every diagram is Mermaid, so GitHub shows it in place. Every name in
them is a project, a type or a method in the code: when one is renamed, the diagram is changed with it.

| Page | What it covers |
|---|---|
| [Project layout](project-layout.md) | The projects and who references whom: the three heads, `Notcho.Chips`, the chips, the libraries, Core and the SDK; NotchoDeck's projects and the phone pages; the servers and protocol libraries; the tests. And who must never reference whom. |
| [The SDK](sdk.md) | What a chip builds on: the chip contract (`NotchoChip`, `ChipBuilder`, `ChipDescriptor` and what it holds), the shared look, the platform interfaces by group, the services chips share without knowing each other, and how Core consumes all of it. |
| [Startup and registration](startup-and-registration.md) | From a head's `MauiProgram` to a notch on the screen: Core's hosting, each chip's `Configure`, the platform services, the chip registry loading settings and starting lifecycles phase by phase, then one notch per display. |
| [Chip hooks](chip-hooks.md) | Every registration a chip can make on `ChipBuilder` (and the extension methods beside it), what each takes, and where it shows up: the strip, the closed notch, Settings, Get started, the Deck, phone pages, paired computers, the Assistant. |
| [Rules](rules.md) | The technical requirements: names that share one space, NativeAOT, the platform-service pattern, strings, settings, phone pages, and which test checks each. |
| [Devices](devices.md) | The data paths between devices: a phone and the Deck's server (hubs, sockets, their HTTP fallbacks, uploads, grants), and computer to computer over Notcho Link (channels, streams, Settings sync). |

Start with the project layout, then the SDK: everything else is a chip registering against it.
