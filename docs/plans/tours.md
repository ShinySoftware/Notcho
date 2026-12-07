# Plan: Tours

**Status:** built. How to add a tour to a chip, the release checklist for what's new, and turning tours off: [docs/tours.md](../tours.md).

Guided tours of Notcho, built on the controls repo's `DesktopWalkthrough` (see
`shinyorg/controls/docs/desktop-walkthrough-plan.md`): the screen dims, a spotlight cuts around one thing at
a time (the notch, a tab, a chip, a setting) and a card says what it does.

Three kinds:

1. **First run.** The first time Notcho launches: the notch, opening it, tabs, chips, the plate, Settings.
2. **What's new.** After an update, a short tour of what the release added, once per release.
3. **Chip tours.** A chip declares its own, shown the first time its tab opens (Drop, Deck pairing,
   clipboard sharing).

All three can be replayed from Settings.

Out of scope: tours in the Deck web app or the Share web page (those are browsers; Shiny's Blazor
walkthrough already covers them if wanted).

## What we know today

- **The notch is a borderless window that never takes focus** (`INotchWindowService`). One per display
  (`Notches` holds a `NotchController` each). The panel morphs open and closed, so a target in it moves.
- **Tabs are rebuilt** when their service changes (`TabOptions.RebuildOn`), so a reference to a view in
  a tab goes stale. Targets have to be found when the step starts, by name.
- **The notch can be driven from code**: `INotch.Open(tab)`, `IsOpen`, `Tab`, `IsShowing(tab)`,
  `CloseSoon`. Behaviours already hold the panel open while something's pending (`DropNotch`'s `held`).
  A tour needs the same hold, or the panel closes under it when the pointer leaves for the card.
- **Settings is an ordinary window** with pages (`ChipSettingsPage`, `SettingsPageHost.ShowPage`), so a
  tour can open a page and point into it.
- **The running version** is `UpdateService.CurrentVersion`; releases are `ReleaseVersion`-comparable, and
  `release-notes/` has one file per release.
- **Controls are on 3.0.1 from NuGet.** The tour needs the release that ships `DesktopWalkthrough`.

## Decisions

| Decision | Choice | Why |
|---|---|---|
| Control | `DesktopWalkthrough` in `Shiny.Maui.Controls.Desktop` | The notch can't host the in-page `Walkthrough`; see the controls plan. |
| Platforms | macOS first, then Linux and Windows as the control gets them | Follows the control's phases; the tours are the same everywhere. |
| Targets | By name: views tag themselves with an attached `Tour.Name="tray.send-to"`; steps ask for a name | Survives tab rebuilds, and a chip's tour doesn't reach into another assembly's views. |
| Remembering | A Notcho `IWalkthroughStore` over app settings, local (not backed up) | Keeps tour state with the rest of the settings and out of `Preferences`. |
| One at a time | A queue in `TourService`; a tour never starts over another, or while the notch is busy (an offer, a recording) | Two overlays on top of each other, or a tour over an accept prompt, would be confusing. |
| Strings | resx per tour, en/es/fr, like everything else | `LocalizationTests` already check every table. |

## The SDK: how a chip declares a tour

```csharp
chip.Tour("drop", version: 1, t =>
{
    t.Trigger = TourTrigger.FirstTabOpen("Tray");   // or TourTrigger.Manual
    t.Step("tray.send-to", s => s.Text(l => l.SendToExplained));
    t.Step("tray.trust", s => s.Text(l => l.TrustExplained).Placement(TooltipPlacement.Bottom));
    t.Step(null, s => s.Title(l => l.DropTitle).Text(l => l.DropSettingsExplained)
                       .Prepare(ctx => ctx.OpenSettings("Drop")));
});
```

- `Step(name, ...)` targets the view tagged with that name, wherever it is; `null` is a centred card.
- `ctx` (`ITourContext`) is what a step can do to get ready: `OpenPanel(tab)`, `OpenSettings(pageId)`,
  `WaitFor(Func<bool>, event)`. It wraps `INotch` and the Settings window so chips don't touch either.
- A tour's run key is `chip:<chipId>:<tourId>:v<version>`. Bumping the version shows it again.
- `Tour.Name` is an attached property in the SDK, so any view can be tagged:
  `button.Tour("tray.send-to")`.

Core's own tours (first run, what's new) use the same builder from `Notcho.Core`.

## Core: `TourService`

- **Finds targets.** Walks the visual trees of the notch windows and the Settings window for the
  `Tour.Name` asked for; picks the notch the tour is on (the one whose display the pointer is on, else
  the primary).
- **Holds the panel.** While a step's target is in the panel, the panel doesn't close on pointer exit or
  `CloseSoon` (a `NotchBehaviour` hold, as `DropNotch` does).
- **Queues and gates.** Runs one tour at a time. Waits while something else holds the notch (a Drop
  offer, a Deck approval, a recording); the exact list comes from the behaviours that hold it today.
- **Triggers:**
  - *First run:* after the first notch is shown, a moment after launch, if the run key isn't set.
  - *What's new:* on launch when `CurrentVersion` is newer than `LastTouredVersion` (a local setting).
    Steps carry `Since = "5.1"`; the tour is every step from versions after `LastTouredVersion` up to
    `CurrentVersion`, so someone who skipped 5.1 and lands on 5.2 sees both. No steps, no tour. A fresh
    install sets `LastTouredVersion` to the current one, so first run isn't followed by "what's new".
  - *Chip tours:* the first time the chip's trigger tab is shown.
- **Replay.** Settings ▸ General gets "Take the tour again". Each chip page with a tour gets
  "Show me around".

## The first-run tour (draft)

1. Centred: welcome, what Notcho is.
2. The closed notch (`ScreenTarget`: the notch window's frame): "Move the pointer here, or click, to
   open it." Advances when the panel opens (`AdvanceWhen`).
3. The tab strip: tabs, and how to reorder or hide them.
4. The plate/widgets (if shown).
5. The gear: Settings, chips you can turn on and off.
6. The menu-bar icon (`ScreenTarget`: tray icon bounds): quit, Settings, update.
7. Centred: done, and where to replay the tour.

## What's new in 5.1 (example, if this ships in 5.1)

1. Clipboard history card with "· from Mac Studio": copies from paired Notchos land here.
2. Settings ▸ Clipboard Sharing: turn it on and pair with a code.

This and the release sign/history get updated together each release.

## Phases

1. **Controls phase 1 and 2** (core refactor, macOS desktop walkthrough). In the controls repo.
2. **Upgrade** `Shiny.Maui.Controls` and `Shiny.Maui.Controls.Desktop` to that release. Build and test
   everything at that version; nothing pinned back.
3. **SDK:** `Tour.Name`, `ChipBuilder.Tour`, `ITourContext`, triggers.
4. **Core:** `TourService`, the store, the panel hold, gates, Settings replay.
5. **Tours:** first run, what's new for the release it ships in, chip tours for Drop, Deck pairing and
   clipboard sharing. Strings in en/es/fr.
6. **Linux, then Windows**, as the control's phases 3 and 4 land; Notcho needs no changes beyond the
   upgrade.

## Open questions

- **Focus for "what's new".** First run can take focus; a what's-new tour appearing on its own probably
  shouldn't. The controls plan proposes mouse-only until the card is clicked.
- **Hover-to-open.** Step 2 asks the user to open the notch. If they never do, `AdvanceWhen` never
  completes; Next on the card still works, opening the panel from code.
- **Tours when the notch isn't on screen** (another app full screen): wait for it to come back rather
  than force it.
