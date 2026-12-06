# Plan: chips (pluggable panels)

Make every panel in Notcho a **chip**: one project per feature, registered by the head, that brings its tab, its settings, its deck actions, its indicators and its background work. The notch, the plate, the deck and Settings stop knowing features by name and ask the chips instead.

This plan covers:

1. **The chip contract.** What a chip registers, and what the host gives every chip.
2. **Storage and lifecycle.** Each chip's settings in a DocumentDb SQLite file, migrated, backed up and restored; start and stop.
3. **Moving every panel.** All built-in panels become chips in one change, with the UI as it is today.

Out of scope: loading chips that aren't compiled into the app (that is [WASM plugins](wasm-plugins.md), which can sit on top of this as one more kind of chip), a chip store, and any change to how a panel looks.

## Decisions

| Decision | Choice | Why |
|---|---|---|
| Name | **Chip**: `NotchoChip`, `AddNotchoChip<T>()` | One word for "a feature", larger than its tab. |
| What is a chip | Every built-in panel, plus the features with no tab (Dictation, Speech, Presentation) | No second kind of panel to maintain. |
| Projects | One project per chip, under `src/Chips/`. Shared services chips use go in libraries under `src/Libraries/` | Chips never reference other chips. |
| Generators | Each chip project runs its own DI, localization and JSON generators | AOT-safe; each chip's generated code stays in its own namespace. |
| Moving over | All at once: no running the old enum tabs and chips side by side | No throwaway wrapper code. The cost is one large change. |
| Settings | One document per chip in a DocumentDb SQLite file (`chips.db`), written through a `ChipSettings` class whose properties look like today's `AppSettings` ones, read from today's keys the first time | Each setting moves into its chip as it was, with the same key, so moving over, backups and restores need no per-setting code. |
| Chip fails at launch | Left out of the run, named in one alert; its place in saved settings kept | One broken chip never takes the notch down, and comes back where it was. |
| UI | Identical to today | The tabs are the same classes, moved. The order, names and icons come from the chips but match what's there now. |

## Where it landed

Done on branch `chips` (worktree `../ShinyNotch-chips-spike`). Every panel is a chip, Core references only `Notcho.Sdk`, and the heads register the chips. Where the build differs from the plan below:

- **Settings are a bag, not typed documents.** Each chip has one `ChipSettings` subclass (`"<chip>/settings"`) with properties written as `AppSettings`' were (`Text`, `Double`, `Bool`, `List`, `Set`). The keys are today's, learnt by reading every property once, so the first launch copies each one over by key, backup format 2 groups them by chip with a checksum, a format 1 backup is shared out by key, and `LocalKeys` never travel. No `FromLegacy` or migration code per setting.
- **Tab ids are today's enum names** (`"Media"`, `"Rss"`, `"AllTabs"`), so the strip, the last tab, deck keys and automation ids carry over unchanged. No lower-casing.
- **Presentation mode** is a tab-less Presentation chip: the switch (`IPresentationMode`), its Settings page, the `present.*` keys and the desktop's own steps (appearance, icons and the Dock, Focus). Display brings the resolutions step, Keep Awake keeping the screen on, the Deck Remote, the slide keys and phones' input. The host runs every chip's `PutBackLeftoversAsync` after the documents load and before any chip starts. The summary line is joined from each step's phrase, so it reads as before.
- **Deck keys** come from every chip's `IDeckActionSource`, placed by its `Order` so the picker's groups stay in today's order.
- **Libraries** under `src/Libraries`: Tray, Clipboard, Speech, Convert, Capture. Share uses `Notcho.Deck.Server` for the network addresses and asks for the computer's certificate through `IComputerCertificate`, which the Deck chip provides. No chip references another: the capture folder and the latest captures are the Capture library's (`CaptureShelf`, id `capture-files`), which the Capture chip and AirPlay both require, so AirPlay saves its screenshots and recordings there without the Capture tab.
- **Mirror and AirPlay** are registered by the heads that can show them (`UseNotchMirror`, `UseNotchAirPlay`), in place of the `MirrorSupport` and `AirPlaySupport` markers.
- **Tests:** the localization test covers every chip's strings in all three languages, and the presentation tests follow the split (`PresentationPlan` for the desktop, `DisplayPlan` for monitors). The Windows head can't be built on a Mac (its XAML compiler needs Windows), so it still needs a build there.

## What the spike found

The spike (branch `spike/chips`, worktree `../ShinyNotch-chips-spike`) moved **Timer** and **Weather** into chip projects and the **file tray** service into a library. It also added the SDK, the registry, the storage and 10 tests. The macOS and Linux heads build. All 389 Core tests pass (1 skipped, as before).

### What works

- **Chip projects are small.** `src/Chips/Directory.Build.props` (29 lines) holds everything chips share. Timer's csproj is one line (`<Project Sdk="Microsoft.NET.Sdk" />`), and Weather's is six because it adds Shiny.Gps. A chip class is 24 to 30 lines.
- **Per-project generators work** once each project has its own `RootNamespace` (`Notcho.Chips.Timer`) and DI method name (`AddTimerChipServices`), both derived from the project name in the shared props.
- **The AOT and trim analyzers run per chip, and earn their keep.** They caught a `JsonArray.Add<T>` in Weather's migration that would have broken under AOT.
- **The tabs are unchanged.** `TimerTab` and `WeatherTab` are the same classes. Weather's only change is taking a `ChipTabHost` in place of an `Action openSettings`.
- **Settings moved with no change to the service's logic.** `WeatherService`'s `settings` field changed type from `AppSettings` to `WeatherSettingsAccess`, a small class in the chip with the same property names, backed by the chip's two documents.
- **Deck actions move as they are.** The timer's four keys and its dial moved out of `DeckCatalog` into the chip, with the same ids, so saved layouts keep working.
- **Storage behaves as designed**, and tests cover each of these:
  - the first read comes from today's settings, and later launches read the chip's own document
  - a setter followed by a getter reads the new value
  - an older document is migrated on load
  - a document from a newer Notcho keeps that chip out, with an alert
  - backups round-trip, with migration on restore and chips this build doesn't have kept untouched
  - a format 1 backup (from before chips) is read through each chip's legacy reader
  - a backup from a newer Notcho is turned away before anything is written
  - a chip whose start throws is left out, and so is a chip that requires it
  - a stop that hangs doesn't hold up the quit

### Costs, measured

| | main | spike |
|---|---|---|
| Clean build, macOS head | 31.3 s | 32.2 s |
| Rebuild after editing `TimerTab` | 11.9 s | 10.7 s |
| Chips loaded at launch (Tray, Weather), first launch, cold | | 77 ms |
| Same, once the file exists and the code is warm | | 2.5 ms |
| Assemblies added | | 4 (SDK, Timer, Weather, Tray) plus 5 for DocumentDb and SQLite |

These are single runs. The cold figure includes loading SQLite's native library, JIT and creating the table. The app's own launch time wasn't measured, because another Notcho was running and a second one would have meant two notches on screen. The Windows head wasn't built: WinUI's XAML compiler only runs on Windows.

### Snags, and the rule each one turns into

1. **Two generated localization classes in one namespace collide.** The localization generator emits `ServiceCollectionExtensions_Generated` in each project's root namespace. The SDK briefly had `InternalsVisibleTo` for Core, and Core's call became ambiguous. *Rule:* each project has its own root namespace, localizers stay internal, and there's no `InternalsVisibleTo` between the SDK, Core and chips.
2. **The DI generator can't see generated types.** A `FooLocalized` constructor parameter has to be fully qualified (`Notcho.Chips.ChipRegistryLocalized l`), as `AppSettings` already does. The generator also produced broken code for a class with two constructors (`ChipStorage`) and for a primary constructor (`LegacySettings`). *Rule:* register those by hand, and add both points to the chip author notes.
3. **`ActivatorUtilities` refuses an argument no constructor takes.** The builder passes a `ChipTabHost` only to tabs whose constructor asks for one.
4. **`IPlatformShell` mixes calls chips need (`PlayAlert`) with notch internals (`TrimMorphToWings`).** In the spike, the `Wings` record moved to the SDK so the interface could follow. *Rule:* split it into a host interface in Core and small chip-facing interfaces in the SDK.
5. **Shared helpers hide in feature services.** Keep Awake formatted its time with `CountdownService.Format`. *Rule:* those go to the SDK (`Durations.Format`, `DeckKit`).
6. **Shared libraries have state.** The tray's file list has to load before Converter, Notes, Mirror, Capture and Drop can use the tray. *Rule:* a library registers itself as a chip with no tab (`TrayLibrary`, id `tray-files`) to own its document. Chips that use it say `chip.Requires("tray-files")` and are left out with a reason if it didn't start.
7. **Writes must land in memory straight away.** Existing services set a value and read it back on the next line (`WeatherService.Add`). `IChipStore.UpdateAsync` changes the value in memory before it saves to the file.

### What still knows chips by name

These are the reasons all panels have to move together, and the extension points each one needs. The spike left them as marked project references from Core to the chips (`// SPIKE: host reaching into a chip`).

| Host code | Uses of Timer or Weather | Needs |
|---|---|---|
| `NotchController` | 23 | Its own subscriptions to feature events go: the registry rebuilds tabs from each tab's `RebuildOn`. The peek's change key comes from indicators. |
| `PeekView` | 19 | **Indicators**: each chip's peek items, with a priority and "active now", in place of the `PeekItem` enum and the hard-coded wing choice (Timer, then Calendar, then Weather). |
| `PlateView`, `NotchoPlate` | 16 and 10 | The same indicators, drawn at plate size. |
| `SettingsPage` | 19 | **Settings pages**: each chip's page, built with Settings' helpers (`Section`, `Switch`, `RadioCell`), which move to the SDK. |
| `TrayTab` | Uses `DropService` and `ConverterService` | **Tray contributions**: Drop's incoming offers and Converter's drop target are added to the tray by those chips, not built into it. |

## The contract

The SDK (`src/Notcho.Sdk`) is what a chip references. The spike's version is close to the final shape.

```csharp
public sealed class WeatherChip : NotchoChip
{
    public override string Id => "weather";                 // stored in settings and backups: never renamed

    public override void Configure(ChipBuilder chip)
    {
        chip.Services.AddWeatherChipServices();             // this project's own generators
        chip.Services.AddStronglyTypedLocalizations();

        chip.Settings(WeatherJson.Default.WeatherSettings, version: 1, m => m.FromLegacy(WeatherSettingsAccess.FromLegacy));
        chip.Local(WeatherJson.Default.WeatherLocal, version: 1, m => m.FromLegacy(old => new JsonObject { ["selected"] = old.Text("WeatherSelected") }));

        chip.Tab<WeatherTab>(t =>
        {
            t.Symbol = "cloud.sun.fill";
            t.Name = sp => sp.GetRequiredService<WeatherTabLocalized>().Weather;
            t.Group = TabGroup.Now;
            t.OnStripByDefault = true;
            t.RebuildOn<WeatherService>((s, h) => s.Changed += h, (s, h) => s.Changed -= h);
        });
        chip.Refresh<WeatherService>(TimeSpan.FromMinutes(5));
        chip.Lifecycle<WeatherService>();
    }
}
```

| `ChipBuilder` | What it registers |
|---|---|
| `Tab<TTab>(options)` | A tab: zero or more per chip (News and RSS share one chip). Made by the container, with a `ChipTabHost` if its constructor asks for one. Several can exist at once (one per display, plus a widget), so state lives in services. |
| `Settings<T>` / `Local<T>` | A document, backed up or kept on this computer only. `FromLegacy` reads it from today's settings as version 1, and `From(n, step)` migrates the raw JSON one version at a time. |
| `DeckActions<T>` | An `IDeckActionSource`: the deck's own `DeckAction` and `DeckDialAction`, unchanged. |
| `Refresh<T>(every)` | Asked on the shared one-minute clock, whether or not the tab shows. |
| `Lifecycle<T>(phase)` | `StartAsync`, `StopAsync` and `OnSettingsChangedAsync(reason)`, where the reason is Edited, Restored or Migrated. |
| `Requires(chipId)` | Another chip (usually a library) this one can't run without. |
| To add | `Indicator<T>()` (peek and plate), `SettingsPage<T>()`, `TrayContribution<T>()`, `PresentationStep<T>()` (see [Presentation mode](#presentation-mode)). |

What the host gives every chip:

- `IChipStore<T>`
- `ChipTabHost` (open Settings, rebuild, fold away)
- `TimeProvider` and `IDispatcher`
- the chip-facing platform interfaces
- the look: `Ui`, `Drawing`, `GrowingList`, `Frost`
- `DeckKit` and `Durations`
- `Strings.For<T>()`

## Storage and lifecycle

- **One file.** `chips.db` (DocumentDb SQLite, table `chips`) sits beside Notcho's other data. Each document is stored as `{ id: "weather/WeatherSettings", chip, name, scope, version, body }`, with the body kept as JSON text, so the store never needs a chip's types.
- **At launch**, for each chip in turn:
  1. Load each document. With nothing stored, read it from today's settings (`FromLegacy`) or start from the defaults.
  2. Migrate an older document. Refuse a newer one.
  3. Read it once as the chip's type, so a bad document fails here and not inside a tab.
  4. Run `StartAsync` phase by phase (Early, Normal, Late), with the chips in a phase together.
  5. Leave out chips whose requirements didn't start.
  6. Show one alert naming each chip that was left out, and why.
- **At quit**, `StopAsync` for every chip, with 2 seconds for all of them together. `StartAsync` has to cope with a stop that never ran.
- **Backups**, format 2:
  - only Settings-scope documents, each with its version
  - restoring checks and migrates everything first, writes it all in one transaction, then raises `Restored`
  - documents for chips this build doesn't have are kept for a build that does
  - a format 1 backup goes through each chip's legacy reader
  - Local documents and secrets never travel
- **Secrets** stay in the keychain or credential store, behind the existing `Secrets`, keyed by chip.
- **Today's keys** are only read, never deleted, so an older Notcho still finds them. Deleting them is a cleanup for a later release.

## Presentation mode

Presentation mode belongs to no single panel. Starting it changes things owned by several features, and stopping it puts back only what it changed:

| Step | Owner |
|---|---|
| Hide desktop icons, hide the Dock, set light or dark, turn on Focus | A tab-less **desktop** chip (platform) |
| Keep the Mac awake | Keep Awake chip |
| Turn on the deck remote, give phones input, open the slide keys folder | Deck chip |
| Switch display resolutions | Display chip |

What it does today, which the design keeps:

- **Only change what isn't already that way.** If the Dock was already hidden, stopping leaves it hidden (`PresentationPlan.Steps` and `Restore`).
- **Put things back after a crash.** Put-back records (`PresentRestore*`) are saved before anything changes, and `PutBackLeftovers()` runs at launch, before anything else touches the desktop.
- **Report what happened.** Each step adds to a list of what was done or what failed, which the UI shows.
- **Some steps are async** (displays, Focus, the remote).
- **Other features watch it:** `NotchController`, the Keep Awake, Deck and Prompter tabs, and the deck's `present.mode` key.

### Steps, contributed by chips

A chip registers `chip.PresentationStep<T>()` for each thing it can change. Every step is **profile-ready**: its options are stored per profile id, and today's single profile is `"default"`.

```csharp
/// <summary>Something a chip changes while presenting, and puts back afterwards.</summary>
public interface IPresentationStep
{
    /// <summary>Stored with the step's options: never renamed. "display.resolutions".</summary>
    string Id { get; }

    /// <summary>Where its row sits in Settings, and when it runs: today's order (appearance, icons, Dock, ... displays, Focus).</summary>
    int Order { get; }

    /// <summary>This computer can do it at all (a monitor that changes resolution, a Dock to hide).</summary>
    bool CanDo { get; }

    /// <summary>The profile asks for it. Read from the chip's own document.</summary>
    bool IsIncluded(string profileId);

    /// <summary>Its phrase in the summary line ("sets 2 monitors' resolutions"), or null when not included.</summary>
    string? Describe(string profileId);

    /// <summary>Its rows in Settings ▸ Presentation, or a section of its own.</summary>
    void BuildSettings(PresentationSettings settings);

    /// <summary>
    /// Changes only what isn't already the way a presentation wants it, saving a put-back record before each change.
    /// Reports as it goes: some steps finish after Start has returned.
    /// </summary>
    Task StartAsync(string profileId, PresentationReport report, CancellationToken ct);

    /// <summary>Puts back only what this run changed, then clears its record.</summary>
    Task StopAsync(CancellationToken ct);

    /// <summary>At quit, with no later to wait for: whatever is still changed goes back now.</summary>
    void PutBackNow();

    /// <summary>At launch, Early phase: what a Notcho that quit too soon left changed.</summary>
    Task PutBackLeftoversAsync(CancellationToken ct);
}

/// <summary>Where a step says how it went: Settings ▸ Presentation's "Done" and "Couldn't" lines.</summary>
public sealed class PresentationReport
{
    public void Done(string text);
    public void Problem(string text);
}

/// <summary>Settings ▸ Presentation as a step sees it.</summary>
public sealed class PresentationSettings
{
    public string ProfileId { get; }
    public bool IsOn { get; }                       // "applies next time" while presenting
    public SettingsSection WhenItStarts { get; }    // the shared section: most steps add one row here
    public SettingsSection AddSection(string title, string? footer);   // a section of its own, after the shared one
    public SettingsKit Kit { get; }                 // Switch, Chip, ChipRows, Captioned, Button, Label: Settings' helpers, in the SDK
    public Action Rebuild { get; }
}
```

The rules each step follows:

- **Options live in the chip's own document**, in the Settings scope if they travel to another computer, or the Local scope if they name this computer's hardware.
- **The put-back record goes in the chip's Local document *before* each change.** Today the display record is written after the mode is set, and only on platforms where it outlives the app. Writing it first is the only order that survives a crash mid-change.
- **Leftovers are put back from the chip's own `StartAsync` in the Early phase**, which is the "before anything else touches the desktop" order the lifecycle phases already give.

#### Example: Display

Display is the most involved step: a whole settings section, options that name this computer's monitors, and async changes. Today they're `PresentDisplays`, `PresentDisplayModes` and `PresentRestoreDisplays` in `AppSettings`, all kept out of backups, so they move to a **Local** document of the Display chip:

```csharp
/// <summary>Presentation's resolutions, per profile: monitors on this computer, so never backed up.</summary>
public sealed record DisplayPresentation
{
    public IReadOnlyDictionary<string, ProfileModes> Profiles { get; init; } = new Dictionary<string, ProfileModes>();

    /// <summary>What this run changed, to put back. Written before each change.</summary>
    public IReadOnlyList<DisplayChange> Changed { get; init; } = [];
}

public sealed record ProfileModes(bool SetResolutions, IReadOnlyList<SavedDisplayMode> Modes);

// In DisplayChip.Configure: today's three keys become the "default" profile, and a pending put-back record carries over.
chip.Local(DisplayJson.Default.DisplayPresentation, version: 1, m => m.FromLegacy(DisplayPresentation.FromLegacy));
chip.PresentationStep<DisplayPresentationStep>();
```

The step is mostly today's code moved: `BuildSettings` is `PresentationDisplaysSection` from `SettingsPage.Presentation.cs` nearly line for line, `StartAsync` is `StartDisplaysAsync`, and `StopAsync` is `PutBackDisplaysAsync`. The display parts of `PresentationPlan` (`MatchDisplays`, `WithMode`, `LeftoverDisplays`) move with it, as `DisplayPlan`.

```csharp
sealed class DisplayPresentationStep(DisplayService displays, IChipStore<DisplayPresentation> store, DisplayPresentationLocalized l) : IPresentationStep
{
    public string Id => "display.resolutions";
    public int Order => 80;
    public bool CanDo => displays.IsSupported;

    ProfileModes For(string profile) => store.Value.Profiles.GetValueOrDefault(profile) ?? new(false, []);

    public bool IsIncluded(string profile) => For(profile) is { SetResolutions: true, Modes.Count: > 0 };

    public string? Describe(string profile) => this.IsIncluded(profile) ? l.SetsResolutionsFormat(For(profile).Modes.Count) : null;

    /// <summary>A section of its own: each monitor's sizes to pick from, with Leave.</summary>
    public void BuildSettings(PresentationSettings s)
    {
        displays.RefreshIfStale();
        var kit = s.Kit;
        var mine = For(s.ProfileId);
        var section = s.AddSection(l.PresentResolutions, l.PresentResolutionsFooter);
        section.Add(kit.Switch(l.PresentSetResolutions, "display", Ui.Teal, mine.SetResolutions, on => this.Save(s, mine with { SetResolutions = on })));

        var monitors = displays.Monitors.Where(m => m.Info.CanChangeResolution).ToList();
        if (monitors.Count == 0)
            section.Add(kit.Label(displays.IsLoading ? l.PresentReadingMonitors : l.PresentNoMonitor));
        foreach (var monitor in monitors)
        {
            var picked = mine.Modes.FirstOrDefault(m => m.MonitorId == monitor.Info.Id);
            void Pick(DisplayMode? mode)
            {
                var modes = DisplayPlan.WithMode(mine.Modes, monitor.Info.Id, monitor.Name, mode);
                this.Save(s, new ProfileModes(modes.Count > 0, modes));   // a size picked is a size wanted
            }
            var chips = new List<View> { kit.Chip(l.PresentLeave, () => Pick(null), picked == null, Ui.Teal) };
            chips.AddRange(monitor.Modes.Select(mode => kit.Chip(DisplayModes.Describe(mode), () => Pick(mode), picked?.Mode.SameAs(mode) == true, Ui.Teal)));
            section.Add(kit.Captioned(monitor.Name, kit.ChipRows(chips), monitor.Current is { } now ? l.PresentNowSizeFormat(DisplayModes.Describe(now)) : null));
        }
    }

    void Save(PresentationSettings s, ProfileModes modes)
    {
        _ = store.UpdateAsync(d => d with { Profiles = new Dictionary<string, ProfileModes>(d.Profiles) { [s.ProfileId] = modes } });
        s.Rebuild();
    }

    /// <summary>Match the saved modes to what's connected, then set each, recording each before it's set.</summary>
    public async Task StartAsync(string profile, PresentationReport report, CancellationToken ct)
    {
        if (displays.Pending != null)
            displays.RevertMode();
        var match = DisplayPlan.MatchDisplays(For(profile).Modes, Connected(await displays.ReadNowAsync()));
        foreach (var problem in match.Problems)
            report.Problem(l.DisplayProblemFormat(problem));
        foreach (var change in match.Changes)
        {
            await store.UpdateAsync(d => d with { Changed = [.. d.Changed, change] });
            if (await displays.SetSessionModeAsync(change.MonitorId, change.Target))
                report.Done(l.MonitorAtFormat(change.MonitorName, DisplayModes.Describe(change.Target)));
            else
                report.Problem(l.MonitorNotSetFormat(change.MonitorName, DisplayModes.Describe(change.Target)));
        }
    }

    public async Task StopAsync(CancellationToken ct) { /* today's PutBackDisplaysAsync, reading store.Value.Changed, then clearing it */ }
    public void PutBackNow() { /* today's PutBackOnExit, displays part */ }
    public Task PutBackLeftoversAsync(CancellationToken ct) => this.StopAsync(ct);   // the record is the same either way
}
```

#### Example: Keep Awake

Most steps add one row to the shared section. Keep Awake's is about 25 lines:

```csharp
public void BuildSettings(PresentationSettings s)
    => s.WhenItStarts.Add(s.Kit.Switch(l.PresentKeepAwake, "cup.and.saucer.fill", Ui.Yellow, For(s.ProfileId), on => this.Save(s, on)));

public Task StartAsync(string profile, PresentationReport report, CancellationToken ct)
{
    if (awake.IsActive)                 // already the way a presentation wants it: left alone, so Stop leaves it too
        return Task.CompletedTask;
    _ = store.UpdateAsync(d => d with { StartedAwake = true });
    awake.Start(null, keepDisplayOn: true);
    report.Done(l.KeptAwake);
    return Task.CompletedTask;
}
```

#### Settings ▸ Presentation

The page keeps today's three parts, so it looks the same:

1. **Presentation mode**: the switch plus the Done and Couldn't lines, owned by the orchestrator.
2. **When it starts**: each step's row, in `Order` order. That's Remote, appearance, icons, Dock and Focus from the desktop chip, Keep Awake, and slide keys and phone input from Deck.
3. **Sections of their own**: Display's resolutions, after the shared section, which is where it is today.

Rows appear only for running chips whose step can run here (`CanDo`). That replaces today's `if (p.CanHideDock)` and `if (presentation.Displays.IsSupported)` checks.

### The orchestrator

The orchestrator has no steps of its own. It lives in Core, or in a tab-less presentation chip with the Settings page and the `present.mode` key. It:

- reads the profile,
- runs every running chip's steps,
- collects the done and problem lines,
- exposes `IsOn` and `Changed` through `IPresentationMode` in the SDK, so Prompter, Deck and Keep Awake can read it without referencing another chip.

A chip that didn't start contributes no step: its row is missing from Settings ▸ Presentation for that run, and its saved choice is kept.

`PresentationPlan`'s logic splits into one small plan per step, and `PresentationPlanTests` moves with it.

### Profiles

Profile-ready from the start. Every step stores its options keyed by profile id, and the orchestrator stores the list of profiles and which one is current. Today's single profile becomes `"default"`, read from today's keys by each chip's `FromLegacy`. Showing more than one profile (a picker in Settings ▸ Presentation, and a profile parameter on the deck's `present.mode` key) is later work that needs no change to how steps store their options.

## Phases

The panels move together, so phases 1 and 2 happen on one branch and merge once.

### Phase 1: SDK and host

- `Notcho.Sdk`: the contract, the look, `DeckKit`, `Durations`, the chip-facing platform interfaces.
- Split `IPlatformShell`. Add `ShowAlert` to each head (`NSAlert` on macOS, a dialog on Windows and Linux).
- `ChipRegistry` and `ChipStorage` in Core. Tabs, the strip, All tabs, desktop widgets and the deck built from the registry. `NotchTabInfo` and its groups built from the chips' tab options, in registration order unless the user has moved them.
- The extension points: indicators (peek and plate), settings pages and `SettingsKit` (Settings' helpers moved to the SDK, shared by chip settings pages and presentation steps), tray contributions, presentation steps with the orchestrator and `IPresentationMode`.
- Backup format 2 in Settings ▸ Backup, wrapping chip documents alongside anything still in `AppSettings`.
- `Notcho.Chips` (a project of its own): `AddNotchoDefaultChips()`, the one list of chips in strip order, which every head calls. Heads add their own on top (Mirror, AirPlay, Capture).

### Phase 2: every panel a chip

- Libraries first, then the chips that need them:
  - Tray, then Converter, Notes, Mirror, Capture and Drop
  - Speech, then Notes, Dictation, Prompter, Translation and Voice Typing
  - The desktop chip and the presentation orchestrator, then the chips that contribute steps (Keep Awake, Deck, Display) or read `IPresentationMode` (Prompter)
  - Clipboard, then Post and Translation
- Each chip moves its tab, its service, its resx files, its slice of `DeckCatalog`, its Settings section, its peek and plate items and its `AppSettings` properties, with a `FromLegacy` for each setting.
- General, Notch and Plate settings and the global deck actions (open a tab, URLs, hotkeys, scripts) go to a core chip that's always added.

### Phase 3: remove what's left

- `NotchTab`, the static `NotchTabInfo.All` and `Groups`, `PeekItem`, the `TabFactory` switches, and the per-feature `AppSettings` properties.
- `HiddenTabs`, `StripTabs`, `LastTab` and deck `notch.tab` keys move from enum names to chip tab ids. Today's names lower-cased are the ids, so saved values carry over with a lower-case comparison.

### Phase 4: tests

- `Notcho.Core.Tests` splits along with the services. Each chip's tests sit beside it, with storage tests on the pattern of the spike's `ChipTests`.
- Build and run on Windows, which the spike couldn't.

## Risks and open questions

- **One large change.** Every panel moves before anything merges. Keeping `main` releasable meanwhile means either a long-lived branch rebased often, or holding feature work for the length of it.
- **Peek priority.** Whether "priority plus active now" reproduces today's wing choice exactly hasn't been checked. It needs a test per case before `PeekView` changes.
- **Startup.** 77 ms cold for two chips in a test process. The real launch with 30 or so chips should be measured on each head early in phase 1.
- **Chip author notes.** The generator rules from the snags above (namespaces, fully qualified localizers, no multiple constructors on `[Singleton]`s) belong in a short guide next to `src/Chips`.
