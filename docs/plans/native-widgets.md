# Plan: native desktop widgets (WidgetKit on macOS)

Notcho's own desktop widgets (`DesktopWidgets`, `IDesktopWidgetWindows`) put any tab that allows it on the desktop,
live, drawn by MAUI. They stay. This plan adds a few **native** widgets beside them: SwiftUI widgets in macOS's own
widget gallery, showing what Notcho knows (the timer, the next meeting, the weather, what's playing, free space).
What native widgets give that ours can't: they're in the gallery with everyone else's, they sit in macOS's own widget
layout (and on the desktop's widget space, with Edit Widgets), and they stay up while Notcho isn't running, showing
the last it wrote.

## Status (December 2026)

Not started. Phase 0 is a spike to settle signing and the build before anything else.

## What can be built

| | macOS | Windows 11 | Linux |
|---|---|---|---|
| Framework | WidgetKit, macOS 14+ on the desktop | Widgets board (Win+W), Adaptive Cards from a widget provider | None shared: KDE Plasma widgets (QML), GNOME has none |
| Language | SwiftUI in a widget extension (`.appex`); .NET can't build one | C#, through the Windows App SDK | - |
| Where it shows | The desktop and Notification Centre | Only the Win+W board, never the desktop | - |
| Live? | A timeline the system redraws on a budget; `Text(date, style: .timer)` counts by itself; buttons run App Intents | The provider pushes updates whenever it likes | - |
| What blocks it | An App Group the app and extension share, which on macOS 15+ needs a provisioning profile in the Developer ID build | Package identity: Notcho installs unpackaged (Inno Setup, `WindowsPackageType None`); a sparse package might do, untested | No target to write for |

So: **macOS only**. Windows waits on a test of a sparse package on a PC (Decision 3); Linux isn't planned.

## How it fits together

```
Notcho (C#)                                  Notcho Widgets.appex (Swift, SwiftUI)
  NativeWidgetFeed (Core)                      TimelineProvider per widget kind
    <- INativeWidgetSource per chip              reads <group>/widgets/<kind>.json
    writes <group>/widgets/<kind>.json           draws it in SwiftUI
    asks IWidgetCenter to reload  ───────────>   WidgetCenter.reloadTimelines(ofKind:)
  notcho:// URLs  <──────────────────────────    widgetURL / Link, AppIntent buttons
```

- **The shared folder** is the App Group container, `<TEAMID>.net.shiny.notch` (macOS wants the Team ID prefix, not
  iOS's `group.`). Notcho finds it with `NSFileManager.GetContainerUrl(groupId)`. One small JSON file per widget kind,
  written whole (write to a temp name, then rename), so the extension never reads half a file.
- **The SDK** gets `INativeWidgetSource` (a chip says what one widget kind shows: `Kind`, and `Snapshot()` giving a
  small record the Swift side decodes) and `chip.NativeWidget<T>()`. A chip never knows about WidgetKit; the head
  does.
- **Core** gets `NativeWidgetFeed`: it asks each source for its snapshot when the source raises `Changed` (never on a
  timer of its own), writes the file only when the JSON differs, and calls the head's `IWidgetCenter.Reload(kind)`.
  WidgetKit doesn't count reloads asked for by the containing app while it's running against the budget the way it
  counts the extension's own, but they're still throttled, so changes are coalesced (at most one reload per kind every
  few seconds).
- **The Mac head** implements `IWidgetCenter` with `WidgetCenter.shared.reloadTimelines(ofKind:)`. WidgetKit has no
  .NET binding, so a tiny Swift shim built with the extension exposes `@_cdecl` functions (`notcho_widgets_reload`,
  `notcho_widgets_group_path`) that the head calls by P/Invoke. Windows and Linux register nothing, so the feed does
  nothing there.
- **Tapping a widget** opens Notcho on the tab through a new `notcho://` URL scheme (`notcho://tab/<tab id>`), which
  the head handles as the DevFlow `open-notch-tab` action does. Buttons (play/pause, start a timer) are App Intents
  in the extension that open `notcho://action/<deck action id>`, reusing the Deck's actions, so a widget button does
  exactly what the Deck key does (`DeckService.PressAsync`) and is counted the same (`deck/<action id>`, through
  `Usage`).
- **When Notcho isn't running** the widget shows the last snapshot, with its time. Each snapshot carries `until` (a
  timer's end, a meeting's start) so the timeline itself steps on without Notcho: a countdown ends, "in 5 min" becomes
  "now", the next meeting after that is already in the file.

## The widgets

The first ones, each from a chip that already has what it needs. Sizes are WidgetKit's small and medium.

| Kind | Chip | Shows | Buttons | Steps by itself |
|---|---|---|---|---|
| `timer` | Timer | The running countdown (`Text(end, style: .timer)`), or the last preset | Start a preset, stop | Yes, to zero |
| `next-meeting` | Calendar | The next event and the one after, time to it, join link | Join | Yes, from one event to the next |
| `weather` | Weather | Now and the next hours | - | Hourly, from the forecast in the file |
| `now-playing` | Music | Title, artist, artwork, playing or paused | Play/pause, next | No (Notcho reloads it) |
| `free-space` | Tidy | Free space, what a clean would give back | Scan | No |

Nothing personal goes in a widget that the tab wouldn't show; the calendar's widget respects the calendar chip's own
settings (hidden calendars stay hidden). Widget kinds are ids, saved in people's widget layouts: lower case, never
renamed (they join the **Names that share one space** table in AGENTS.md).

## Phases

### Phase 0: spike (signing and the build)

Settle the hard part with the smallest widget: `timer`, small size only, the time from a hand-written file.

1. An App ID for the extension (`net.shiny.notch.widgets`) and the App Groups capability on both App IDs, in the
   developer account; two **Developer ID** provisioning profiles, which on macOS list `<TEAMID>.*` as app groups.
2. `src/Notcho.Widgets/`: an Xcode project (or `Package.swift` plus `xcodebuild`), the extension target, its
   `Info.plist` (`NSExtensionPointIdentifier` `com.apple.widgetkit-extension`), its entitlements (sandbox on, as
   WidgetKit requires, and the app group).
3. Notcho's `Entitlements.plist` gains `com.apple.security.application-groups`; the profile is embedded as
   `Contents/embedded.provisionprofile`. (Notcho itself stays unsandboxed.)
4. In `Notcho.csproj`, the FairPlay helper's pattern: a target before the build runs `xcodebuild` when the Swift sources
   change, the `.appex` is copied to `Contents/PlugIns/`, and a `_CodesignItems` entry signs it with its own
   entitlements and profile before the app is signed (inside out, so `codesign --verify --deep --strict` passes).
5. The release workflow imports the two profiles from secrets (as it does the certificate), passes them to the build,
   and notarizes as now. The runner is the self-hosted Mac, so Xcode is there.
6. **Done when** a notarized build from the workflow, installed over `/Applications/Notcho.app` on a clean macOS 15+
   account, shows the timer widget in the gallery, the widget reads the file with **no** "would like to access data
   from other apps" prompt, and the app's other permissions (camera, calendar) still stick.

### Phase 1: the feed

`INativeWidgetSource`, `chip.NativeWidget<T>()`, `NativeWidgetFeed`, `IWidgetCenter` and the Swift shim; the `timer`
widget driven by `CountdownService`; tests for the feed's coalescing and atomic writes (the folder is a temp dir in
tests). A debug DevFlow action `native-widgets` that writes every source's snapshot and reports the files.

### Phase 2: opening Notcho

The `notcho://` scheme (`CFBundleURLTypes`), its handler in the head, `widgetURL` on every widget, and App Intents for
buttons through Deck action ids.

### Phase 3: the other widgets

`next-meeting`, `weather`, `now-playing`, `free-space`, each with medium sizes where they earn it, light and dark,
and the system's accent tinting (macOS 15 tints desktop widgets when they're not in front: the art must hold up in
one colour).

### Phase 4: words and docs

The extension's strings (widget names and descriptions in the gallery, what it says with no data yet) in English,
French and Spanish through a String Catalog in the extension; a test that checks every kind has all three, as
`LocalizationTests` does for `.resx`. The README, AGENTS.md (the rule: a chip offers a native widget through
`INativeWidgetSource`, never WidgetKit itself), the user guide's Widgets page and Get started (`chip.GuideStep`
under basics: "Add a Notcho widget to your desktop").

## Decisions

1. **Which widgets first.** The five above, or fewer. Recommended: `timer` and `next-meeting` in the first release,
   the rest after.
2. **Settings.** None to start with: macOS's own Edit Widgets is where people pick and place them. A Settings page
   only if a widget needs a choice the gallery's configuration (App Intents parameters) can't give.
3. **Windows.** Try a sparse package that registers a widget provider on a PC (a day's spike). If Windows launches it,
   the same `INativeWidgetSource` snapshots become Adaptive Card data with a template per kind, for the Win+W board.
   If not, Windows needs MSIX, which is a change of installer and not worth it for a panel that isn't on the desktop.
4. **Presentation mode.** Native widgets belong to macOS's desktop, not to Notcho, so presentation mode can't hide
   them as it does ours. Leave them, or write an empty snapshot while presenting (they'd show blank, not go). Recommended:
   leave them.

## Risks

- **Profiles in the release.** Expired or missing profiles fail the build late, on the release runner. The workflow
  checks both profiles' expiry before building, as it checks the certificate's identity.
- **The prompt on macOS 15+.** If the profile doesn't authorise the group, people see a prompt every launch. Phase 0's
  done-when tests exactly this on a clean account.
- **Budget.** A widget that needs Notcho to reload it often (now playing) can fall behind when the system throttles.
  Widgets that can step by themselves are preferred, and now playing says when it was last told.
- **Two languages in the repo.** Swift for the extension only, kept small: no logic but decoding and drawing; what to
  show is decided in C#.
