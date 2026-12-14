# Tours: adding one to a chip

A tour is a short guided walk through what a chip adds. The screen dims, a spotlight cuts around one view at a time, and a card says what it does. Tours are drawn by the controls' `DesktopWalkthrough` (a window above everything, so a step can point into the notch, a tab or Settings), and run by `TourService` in Core.

A chip declares its tours in `Configure`. Nothing else in Core needs to change to add one.

## Four steps

**1. Name the views the tour points at.** A tab is rebuilt whenever its data changes, so a tour never holds on to a view; it finds it by name when the step starts.

```csharp
var send = Ui.Chip(l.SendTo, () => drop.Pick(tray.Files), symbol: "paperplane.fill").Tour("tray.send-to");
```

On a view you construct yourself, in its constructor: `Tours.SetName(this, "deck.tab");`. Name it `<chip>.<thing>`, lowercase, so names never clash between chips.

**2. Add the strings** to the chip's own resx (`Chips/<Chip>Chip.resx`, `.es.resx`, `.fr.resx`): the tour's name for Settings, and each card's title and text. `LocalizationTests` fails if a language is missing one.

**3. Declare the tour** in the chip's `Configure`:

```csharp
chip.Tour("tray", 1, t =>
{
    t.Trigger = TourTrigger.FirstTabOpen("Tray");
    t.Named<TrayChipLocalized>(l => l.TourName);
    t.Step("tray.tab", s => s
        .Title<TrayChipLocalized>(l => l.Tray)
        .Text<TrayChipLocalized>(l => l.TourTray)
        .Placement(TooltipPlacement.Bottom));
    t.Step("tray.send-to", s => s
        .Title<TrayChipLocalized>(l => l.TourDropTitle)
        .Text<TrayChipLocalized>(l => l.TourDrop));
});
```

**4. Try it** in a debug build with DevFlow: `tour-run` with the tour's id, and `tour-state` to see every tour, its steps' targets, and every tour-named view on screen.

That's all. It appears in Settings ▸ General ▸ Tours with a Show button, and runs by itself when its trigger says.

## Choosing what a step does

| On the step | What it does |
|---|---|
| `Step("name", …)` | Points at the view with that tour name. A name that isn't on screen when the step starts (an empty tray has no Send to button) shows the card centred instead, so a tour never stops. |
| `Step(null, …)` | A centred card: a welcome, a closing note. |
| `.Placement(...)` | Which side of the target the card prefers; it flips when there's no room. |
| `.Highlight(WalkthroughHighlight.Circle)` | The spotlight's shape: Circle suits an icon button. |
| `.Interactive()` | Clicks reach the target through the spotlight, so the user can try it. |
| `.Prepare((tour, ct) => …)` | Gets the app ready before the target is looked for: `tour.OpenPanelAsync("Tray", ct)`, `tour.OpenSettingsAsync("Drop", ct)`, `tour.ClosePanelAsync(ct)`. It runs again when the user goes Back, so say what to show, don't toggle. |
| `.AdvanceWhen((tour, ct) => …)` | Moves on by itself once this completes, e.g. `tour.WaitForAsync(() => tour.IsPanelOpen, ct)`. Next still works. |
| `.Since("5.2")` | Marks the step as new in a release, for what's-new tours (below). |

A panel the tour opened is folded away when it ends; one the user opened is left as it was.

## Triggers

| Trigger | When it runs by itself |
|---|---|
| `TourTrigger.FirstTabOpen("Tab")` | The first time that tab opens. Most chips want this. |
| `TourTrigger.Manual` | Never: only from Settings. |
| `TourTrigger.FirstRun` | On a first launch. Core's "Getting started" uses it. |
| `TourTrigger.WhatsNew` | After an update (see below). Not listed in Settings. |

Each tour runs by itself once. To show a changed tour again to everyone who has seen it, bump its version: `chip.Tour("tray", 2, …)`.

## What's new, each release

What's new is built from every chip's `WhatsNew` tour: the steps marked `.Since(...)` a version newer than the one last toured, up to the running version, in chip order, shown as one tour titled "What's new in X.Y". Someone who skipped a release sees both releases' steps.

For a release with something worth showing:

```csharp
chip.Tour("whats-new", 1, t =>
{
    t.Trigger = TourTrigger.WhatsNew;
    t.Step(ComputersLibrary.OnTour, s => s
        .Since("5.1")
        .Title<ClipboardChipLocalized>(l => l.TourSharingTitle)
        .Text<ClipboardChipLocalized>(l => l.TourSharing)
        .Prepare((tour, ct) => tour.OpenSettingsAsync(ComputersLibrary.PageId, ct)));
});
```

A release with no `Since` steps for its version shows no what's-new tour. Old `Since` steps can stay: nobody newer than them sees them again.

**Release checklist:** decide whether the release gets what's-new steps; add them with `.Since("<version>")`; run `tour-run whats-new` in a debug build to see them together.

## Turning tours off

- **Users:** Settings ▸ General ▸ Tours ▸ "Show tours by themselves" (`AppSettings.ToursAutomatic`). Off, nothing starts by itself (no what's new after updates, no first-open tours); Show still runs any of them.
- **A release:** don't add `Since` steps for it, and no what's-new tour appears.
- **Wayland:** the desktop walkthrough can't place a window over other apps there, so tours don't run and the Settings section is hidden.

## How it fits together

- `Notcho.Sdk/Chips/Tours.cs`: `Tours.Name` (the view tag), `TourTrigger`, `TourBuilder`, `TourStepBuilder`, `ITourContext`, `TourDefinition`.
- `ChipBuilder.Tour(id, version, configure)`: collected into `ChipDescriptor.Tours`.
- `Notcho.Core/Services/TourService.cs`: finds named views across the app's windows, builds a `DesktopWalkthrough` per run, queues runs one at a time, holds the panel open (`TourNotch`), keeps which tours have been seen in `AppSettings.ToursSeen` (local, not backed up), and decides the launch tours from `AppSettings.ToursVersion`.
- Someone upgrading from before tours existed isn't shown "Getting started"; they get what's new, and the rest is in Settings.
