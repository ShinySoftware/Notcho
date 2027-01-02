# Plan: One list of actions, many ways to press them

Today a feature that wants a key watches it itself: fourteen features each keep a key setting, a picker on their own
Settings page and an `IGlobalKey` owner (Dictation, the Assistant, Capture, the menu bar, Minutes, the notch's menu,
live captions, On air's two cards, every Snap layout, every Draw tool and Draw's Clear, the KVM's two). Quick tools are
a second, smaller list of buttons, each chip offering its own (`IQuickToolSource`). And the Deck has a third: every
action Notcho can do, pressed from a phone, a game controller, a presenter remote or a jog dial.

This plan makes the Deck's actions the only list, and everything else a way to press one:

- a **key** held on its own or a **shortcut**, as today's features watch;
- a **quick button** on the bar under every tab or on the closed notch: any Deck action, not only the tools chips offer;
- a **trackpad gesture**: a slide along an edge, a double tap in a corner;
- a **Magic Mouse** gesture, the same edges and corners;
- a **Deck key** on a phone, a controller's button, a jog dial, as now.

Dictation's key and the Assistant's push to talk become Deck actions like any other, so they can be on the trackpad, a
quick button or a phone's key as well as the keyboard.

This plan covers:

1. **Words.**
2. **What we have today.**
3. **Presses that are held**: what an action needs before a key or a gesture can be one.
4. **Bindings**: one store for every way to press.
5. **Quick buttons**: any Deck action on the bar or the notch.
6. **Keys** moved off the features' own pages.
7. **The trackpad and the Magic Mouse.**
8. **Settings** ▸ Keys and gestures.
9. **Carrying people's settings over.**
10. **Rules that still hold.**
11. **Phases.**

Out of scope for the first version: per-app bindings (a gesture doing one thing in one app and another elsewhere),
drawn shapes and letters, pinches and rotations, force clicks, and touchpads on Linux (libinput is the compositor's
under Wayland).

## Words

- **Action**: a `DeckAction` (or `DeckDialAction`), by its id: `dictation.talk`, `media.volume`, `snap.left`.
- **Trigger**: what the person does: a key, a shortcut, a quick button, an edge slide, a corner tap, a Deck key.
- **Binding**: a trigger and the action it presses, with the action's parameters (a `DeckKey`'s, so a binding can say
  anything a Deck key can).
- **Press**: what reaches the action: a tap, or a hold from down to up, or for a dial a value or some steps.

## What we have today

| Piece | Where | What it gives |
|---|---|---|
| Every action | `DeckAction`, `DeckDialAction` (`Notcho.Sdk/Services/Deck/DeckActions.cs`), `IActionCatalog` | 66 ids, parameters with kinds and choices, a live `State` (lit, a label, a value), `NeedsPicking`, run by `DeckService.RunActionAsync` with `Usage` `deck/<id>`. |
| Dials | `DeckDialAction` | Absolute (a value in a range: volume, brightness) and relative (`Turn` by steps: frames, lines, slides). Exactly what an edge slide needs. |
| Watched keys | `IGlobalKey` (`MacGlobalKey`, Windows', Linux's portal), `KeyBinding`, `KeyShortcuts` | Keys held on their own and shortcuts, per owner, down and up, Esc to every owner, `Watched` so Settings offers only free keys. |
| Held or toggled | `PointerKey` (Draw) | The rule for a key that's held, or pressed on and off, or tapped to pin: decided on the key's way up. |
| Taking turns | `VoiceInputs.TakeAsync`, `IVoiceInput` | Push to talk between Dictation and the Assistant, and the phone's remote start and stop. |
| Quick tools | `IQuickToolSource`, `QuickToolsService`, `QuickToolsBar`, `QuickToolsNotch` | Buttons under every tab and on the closed notch, lit while going. Most already share a Deck action's id and call the same service method (AGENTS.md says they must). |
| Phone keys | the Deck's hub, `DeckService.PressAsync` | A press only: no down and up. |
| The trackpad | nothing | No touches read anywhere yet. |

## 1. Presses that are held

A Deck action is one press today. A key that's held (Dictation listening while it's down, a Draw tool drawing) needs
the action to hear both ends. So `DeckAction` gains, beside `Run`:

- `Hold`, optional: `Func<DeckKey, CancellationToken, Task<IAsyncDisposable>>`, started on the way down, disposed on
  the way up. An action with a `Hold` is a held action.
- `PressStyle`, how its trigger's down and up are read (`DeckPressStyle`):
  - `Tap`: only `Run`, on the way down (a key) or on lift (a gesture). Everything today.
  - `Hold`: `Hold` while down; a tap shorter than `PressRules.TapTime` runs `Run` instead (Dictation: held is push to
    talk, a tap is hands free, as its key is now).
  - `HoldOrToggle`: held while down, or a tap turns it on and the next tap off (a pointer tool's `Toggles`).
  - `TapOnUp`: plays on a tap of the key, down and up with nothing pressed between (Locate, the celebrations), so a
    modifier used in a shortcut plays nothing.
- `Escape`, optional: what Esc does to it while it's going (Draw stops, and only a later press clears).

`PressRules` (SDK, no clock, tested) turns downs, ups and other keys pressed between into what the action is given. It
is `PointerKey`'s rules moved out of Draw, so the magnifier's pin (a tap pins, the next press picks it up) is a style
of its own, `HoldTapPins`, used only by the magnifier.

**Done (phase 1), and what the code settled** (AGENTS.md's **Held presses** has the rules):

- `PressStyle` is asked with the key (`Func<DeckKey, DeckPressStyle>`), as `draw.tool`'s follows its tool. `Toggles` is
  the same kind of question beside it: held or toggled is the tool's setting, not decided per press. `Pin` (for
  `HoldTapPins`) and `DeckActionState.IsPinned` are added, so the rules know a lens is pinned whoever pinned it.
- One more style than the plan had: **`Held`**, held and nothing else (a short press is a short hold), for Draw's drawing
  tools, whose keys never had a tap of their own. `Hold` is push to talk: a tap calls the hold off and runs `Run`,
  another key while held calls it off, and a press while it's going from a tap ends it (`Run` on the way up).
- The hold's token says how it ended: cancelled before it's disposed when called off (Esc, another key, a lost trigger,
  or a `Hold` style's tap), not cancelled when let go. `DeckHold` makes one from a plain action.
- The times are the ones people have: `TapTime` 250 ms (Dictation's, which `PushToTalkGesture.TapLength` now is),
  `PinTap` 300 ms and `LongPress` 500 ms (Draw's pointer keys'), `LostHold` 2 s (for phase 4).
- **`DeckPress`** (SDK) drives one trigger's key of one action: it keeps the hold, does each event's steps in order (an
  up that comes while a hold is still starting waits for it), lets a stale hold go before beginning again, and ends what
  something else started (the tab's button) by the action's own `Run`, its toggle. `Presses` in phase 2 is a set of these.
  An action with no `Hold` is tapped whatever style it says. `Escape` is called once per action by whoever hears Esc;
  `DeckPress.CallOffAsync` only calls its own hold off.
- **`dictation.talk`**: held as the plan says, but its tap is the key's tap as it really is, not hands free: a double tap
  (where Settings offers it) listens hands free, a single tap does nothing, and a tap while it listens hands free types.
  So a phone's key bound to it needs a double tap; `dictation.toggle` stays the one-press hands free.
- **`assistant.talk`**: the Assistant's key only ever had a press (listening until a pause). Held, the way up now ends the
  phrase by leaving the voice's listening (`AssistantSpeechToText.Stop`, as the voice's own pause would); a tap carries
  on with the listening the hold began. Untried with a person's key until phase 2 binds one.
- Both push to talk actions are in `DeckAiRules.StartsOnlyByPerson`: the Assistant never opens the microphone.
- **`draw.tool`** and **`draw.clear`** are new (Draw had no Deck actions). Draw's own keys press them already, through a
  `DeckPress` per key owner (`DrawActions`), so the tools' keys behave exactly as before and the rules are only
  `PressRules`'. `draw.tool`'s `Run` (a Deck key) plays, asks or toggles as the tool's kind does. Dictation's and the
  Assistant's keys still watch for themselves: moving them is phase 2's.

Every trigger gives a down and an up: a key, a quick button (pressed and let go, or a tap), a corner tap (a tap), an
edge slide (a dial, or a tap of a direction), a phone's key (see below). A trigger that can't hold (a corner tap) only
offers actions whose style allows a tap.

**Phones**: the Deck's hub gains two one-way calls, `KeyDown(id)` and `KeyUp(id)`, `CallsInOrder()`, beside `Press`.
A newer page sends them for a held action's key; an older page's `Press` is a tap. A key held when the link drops is let
go after `PressRules.LostHold` (two seconds without a frame), as the KVM lets go of keys.

**Done (phase 4), and what the code settled** (AGENTS.md's **Held presses** has the rules):

- `KeyDown(id, press)` is one-way and `KeyUp(id, press)` answers (the page flashes what the press came to, as a press
  does). Each carries the page's number for the press, in place of `CallsInOrder()`: the keys hub runs a press's action
  before it answers, so calls in order would hold a phone's other keys and its dials up behind a script. The number puts
  a down and its up together whichever comes first (an up first is a tap; a late down or keep-alive of a press that's
  over is passed over; a newer press lets an older one still down go first).
- "Without a frame" is the page saying `KeyDown` again for the same press every half second (`KeysRoutes.HeldEvery`);
  `PhoneHolds` calls a hold off after `LostHold` without one, and at once when the connection ends. Called off means the
  hold's token cancelled, as Esc does (a lost trigger), not a let go.
- The deck says which keys are held (`KeyView.Held`, a new field at the end, false for a page from before): an action
  with a `Hold` whose style for that key isn't `Tap`, unless the key asks first (a confirmation before a hold would be a
  hold without the finger). Only `dictation.talk`, `assistant.talk` and `draw.tool` so far.
- A finger sliding off a held key lets it go; whether a press is held is settled as it goes down.
- `DeckService`'s part (a `DeckPress` per connection and key) isn't tested on its own: nothing in the tests builds a
  `DeckService`. The rules under it are `DeckPress`'s and `PressRules`' (tested), and the phone's side `PhoneHolds`'
  (tested, and over the real hub with and without Server-Sent Events). Untried with a phone in a hand.

## 2. Bindings

One store for every trigger that isn't a Deck key: `Bindings` in `AppSettings`, a JSON line each through a
source-generated context, a `MachineKey` (keys and gestures fit this computer's keyboard and trackpad; never synced,
always backed up). A binding is:

- `id`: stored, never changing (`b-<n>`), what Usage and the `IGlobalKey` owner are made from;
- `trigger`: its kind (`key`, `shortcut`, `button-bar`, `button-notch`, `edge`, `corner`, `mouse-edge`, `mouse-corner`)
  and its place (`Right Option`, `Control+Option+Left`, `left`, `top-right`), by those names, never renamed;
- `action` and `parameters`: a `DeckKey`'s;
- `on`: off keeps it in Settings but unwatched, as a Draw tool that's off does now.

`Presses` (Core, `[Singleton]`) is the one thing that watches: it reads the store, watches each key binding through
`IGlobalKey` with owner `Press.<binding id>`, listens to the touch source for gestures, and hands every down and up to
`PressRules` and on to the action through `DeckService` (so `Usage` is `deck/<id>` with `from`: `key`, `trackpad`,
`mouse`, `bar`, `notch`, `phone`). Core knows no chip: it knows actions by id from `IActionCatalog`.

A chip no longer watches a key. It declares its actions, and, where it wants a key to start with, a **suggested
binding** (`chip.SuggestBinding("dictation.talk", "Right Option")`), offered in Get started and on its own page,
never bound by itself.

**What was settled in phase 2** (built, tested in `PressesTests`, `DrawTests`, `SnapTests`):

- The store is `AppSettings.Bindings` (in `NotSynced`, so backed up and never synced) and `PressesMoved`; the SDK's
  `IPressBindings` and `PressBinding` are what chips see, Core's `Presses` the only watcher.
- **No `SuggestBinding`**: what a chip offered to start with (Dictation's Right Option, the KVM's two, Snap's arrows)
  is bound by its migration the first time, as its key was watched before without asking. A new chip's key starts
  unbound and its page offers it (`KeysRow`).
- **`Pressable`** on an action says whether a key may press it now (Dictation on, the menu bar's hiding on, Snap's keys
  on, a Draw tool on): the binding stays, unwatched, as a switched-off feature's key did. **`CatchesOwnKeys`** (the KVM's
  `kvm.next` and `kvm.lock`) keeps a binding out of `Presses`: `KvmService` reads the bindings and watches them itself,
  as the capture's handler must catch them.
- **A binding's own style**: `press=<DeckPressStyle>` in its parameters. The Assistant's carried-over key is `press=Tap`
  (it was a press that listens until a pause); a key added after is held to talk.
- The Assistant's default key is carried over only while its voice was on, as only then was it watched.
- Actions added to be bound: `notch.menu` (Core's own `CoreDeckActions`), `capture.record`, `capture.text`,
  `capture.colour` (Capture's key actions; `capture.record` only by a person, in `DeckAiRules.StartsOnlyByPerson`).
  Capture's six are `TapOnUp`, as its key always took a press on the way up.
- Left as they were: `Draw.ShowInput`, `Assistant.Screen`'s Esc, Decorations' celebration keys (already handed to
  Draw's tools), Snap's drag key (a modifier held while dragging, not a press) and the side notches' two (another piece
  of work, to be moved the same way).
- The `IGlobalKey` owners a binding is watched as mean nothing to a person, so a head that shows them (the desktop's
  dialog under Wayland) is told what each does (`IGlobalKey.Describe`).

## 3. Quick buttons: any Deck action

The bar under every tab and the closed notch's left wing show bindings of the `button-bar` and `button-notch` kinds:
any action, with its parameters, so a button can open a particular tab, run a script, set a light to a colour, start a
five-minute timer or switch to a scene. What a button looks like:

- the action's `Look` (its symbol and tint), or a key's own picture where the action gives one (`Image`);
- lit while `State.IsActive`, as Deck keys and today's quick tools are; restyled in place by `ILiveView.Tick`, never
  rebuilt for it;
- its `State.Value` small under the symbol where there's room (the timer's time left), on the bar only;
- the action's `Describe` as its hint.

Pressing one is a down and an up like any trigger, so a held action can be a button (hold the Dictation button to
talk). An action that `NeedsPicking` is set up in the same editor a Deck key uses (`DeckKeyEditor`, shared, laid out at
the panel's width), so nothing new is written for parameters.

`IQuickToolSource` goes: each tool is already, or becomes, a Deck action with its id (`capture.area`, `draw.pen`,
`mirror.bubble`, `timer.toggle`). `QuickToolsService` becomes the buttons' view of the store. Picking a button
(Settings ▸ Notch, its section renamed **Buttons**) is the action list with the search, grouped as the Deck editor
groups them, and each picked one can be dragged into order.

The notch's wing keeps its rules: only with `ClickToOpen`, first of the parts, widening by whole steps (`SteadyWings`).
More than fit fold under a `…` that opens the panel's bar.

**What was settled in phase 3** (built, tested in `QuickButtonsTests`, `FocusTests`, `PresentationCaptionsTests`,
`CaptureAiToolsTests`):

- A button's place is `bar` or `notch` (its trigger's end) and its order the store's; Earlier and Later move it among its
  own. No drag: a Settings row has no drag to reorder anywhere else either.
- **How a button looks** is the action's new `Button` (an SF Symbol and a tint, following the key) where it gives one, so
  every old tool keeps its picture; any other action draws its Deck icon (`MotionIconView`) in its accent. The value
  under the symbol is left out: the bar's buttons are one size, and a label would widen them.
- **Folding the panel** is the action's `FoldsPanel`, and only when the press starts something: what the old tools did
  with the `fold` they were handed.
- **Buttons are taps**, not holds: MAUI gives these buttons no down and up on every head (no pointer press and release is
  used anywhere in Notcho, and the AppKit and GTK heads are untried with them), so a held action's button is its tap. The
  plan's hold the Dictation button to talk waits for that.
- **No shared key editor**: an action that `NeedsPicking` (a script, a file, an address) isn't offered as a button, as it
  isn't as a key. Both pick with `ActionPicker` (a group, an action, one choice). A Deck key is still where the rest is set.
- `timer.toggle` is new (the timer's button had no action); the others' tools were already their actions.
- The old ids are left in `QuickToolsBar` and `QuickToolsNotch` (they sync), read once (`ButtonsMoved`).

## 4. Keys, off the features' pages

Each feature's Settings page keeps a **Keys** row for its own actions: the bindings that press them, each shown with
its trigger, and **Add a key** opening the same picker Settings ▸ Keys and gestures has, already on that action. One
store, two views, so a key is never set in two places that disagree, and a feature's page still says how to reach it.

What moves out of each chip:

| Today | Becomes |
|---|---|
| `DictationKey` and its watch | `dictation.talk` (`Hold`: listening while held, typing on the way up; a tap is hands free) and `dictation.toggle` |
| The Assistant's key (`"Assistant"`) | `assistant.talk` (`Hold`: push to talk on the open conversation) |
| `CaptureKey` | `capture.area` and the rest, already actions |
| `MenuBarKey` | `menubar.show` |
| Minutes' shortcut | `minutes.record` (still only a person's press, see **Rules**) |
| `NotchMenuKey` | `notch.menu` |
| Captions' shortcut | `presentation.captions` |
| On air's two shortcuts | `onair.lowerthird`, `onair.brb` |
| Snap's per layout | `snap.<layout>`, one action with a layout parameter |
| Draw's per tool (`DrawToolEntry.Key`, `Toggles`) and `DrawClearKey` | `draw.tool` with a `tool` parameter, its style from the tool's kind; `draw.clear` |
| The KVM's `Kvm.Next`, `Kvm.Lock` | `kvm.next`, `kvm.lock`: caught in the capture's handler as now, so they work while driving another computer (see **Rules**) |

`Draw.ShowInput` (`WatchAll`, every key for Show keys and clicks) and Esc stay as they are: they aren't bindings.

## 5. The trackpad and the Magic Mouse

### What it reads

The head's `ITouchSource` (SDK): every finger on a built-in trackpad, a Magic Trackpad or a Magic Mouse, as frames of
touches in the pad's own unit square (0 to 1 each way), with a finger id, a state (touching, lifted) and a time,
handed over on a thread of its own. `TouchGestures` (SDK, no clock, tested with recorded frames) turns frames into
gestures; the head only reads.

- **macOS**: `MultitouchSupport.framework` (private, as `CoreDisplay` and `SkyLight` are elsewhere in Notcho), its
  device list and contact callback through `LibraryImport` and an `UnmanagedCallersOnly` callback, devices found again
  when one is plugged in. It asks for no permission to read. Holding the pointer still needs Accessibility (an event
  tap), which Notcho asks for already for keys.
- **Windows**: precision touchpads through Raw Input (the HID digitizer, usage page `0x0D`, usage `0x05`, with
  `RIDEV_INPUTSINK`), contacts read from the report with the device's own descriptor (`HidP_GetUsageValue`), on the
  same kind of message-loop thread as the KVM's Raw Input. Untried until it's on a PC with one; none for mice.
- **Linux**: none. `IsSupported` false, the section hidden.

### Gestures

- **Edge slides**, one finger starting within `TouchGestures.EdgeBand` of an edge (left, right, top, bottom). Nothing
  happens until it's moved `SlideStart` (10% of the pad) along the edge, so a brush is nothing. Bound to:
  - an **absolute dial** (volume, brightness, the keyboard's light, a light's brightness), moved by how far the
    finger slides, up or right raising it;
  - a **relative dial** (frames, lines, slides), stepped as the finger passes each `SlideStep`;
  - **two actions**, one each way (next and previous, Snap left and right, copy and paste).
- **Corner taps**: two taps within `CornerTapTime` in a corner (`CornerSize`, 8% in from it, scaled by the pad's
  shape), bound to any action that takes a tap.
- **The feel**, Settings ▸ Keys and gestures:
  - a **fine** modifier (held ⇧⌥ or Shift Alt) for quarter steps;
  - each side edge active **anywhere** or only its lower or upper part (half or three quarters);
  - **only while Fn or Control is held**, off to start with, for slides only;
  - a **second finger** cancels a slide, and nothing starts again until every finger is lifted;
  - **holding the pointer still** while sliding, on to start with (a Mac: an event tap swallowing moves while a
    slide is under way; Windows: the cursor put back, never `ClipCursor`, as the KVM does).

### Feedback

The system's own volume and brightness bezels show where the action uses the system's level. Anything else shows the
**slide pill** (`ISlidePill`: Notcho's own small pill by the notch with the action's symbol and its value, a
`DeckActionState.Value` or the dial's `Format`), gone half a second after lift. Corner taps show the same pill briefly
with the action's name. Never a window that takes the mouse.

### Conflicts

- **Tap to click**: a corner's double tap is also a double click where the pointer is. A Mac's event tap drops the
  clicks that land within the corner tap's time (Accessibility); without it, corners are offered only with tap to
  click off, and Settings says why. Windows' hook does the same. To be tried first, before anything else in this part:
  it decides whether corners can be offered at all.
- **The system's own gestures** are two fingers and more (Notification Centre from the right edge, Spaces): one finger
  at an edge is free. A pad's edge is also where palms rest: `TouchGestures` ignores a touch larger than
  `PalmSize`.
- **Presentation mode** and **the KVM driving another computer** pause gestures: a slide meant for the other computer
  mustn't change this one's volume.

**Done (phase 5), and what the code settled** (AGENTS.md's **Trackpad gestures** has the rules):

- **Tap to click, answered by reading rather than trying** (Notcho never posts clicks on the screen it's built on): a
  tap's click comes from the system's own tap recognition, and by the time the first tap of a corner's double tap has
  lifted it has already clicked where the pointer is. Dropping it in an event tap would mean holding back every click
  whose finger was in a corner for `CornerTapTime` and posting the lone ones again (so ordinary clicks elsewhere are never
  late, but a corner's are, and replayed clicks lose their click count). That's too much to do to a person's clicks for a
  corner, so **corners are offered only while Tap to click is off** (`ITouchSource.TapsClick`, read from the trackpad's
  defaults), and Settings says why. Edges don't click: a one-finger slide is a pointer move, held still meanwhile.
- MultitouchSupport still lists the devices, their families and sizes on macOS 27.3 and takes a contact callback; a
  finger on a pad was never tried here. Holding the pointer is `CGAssociateMouseAndMouseCursorPosition` (as the KVM's
  capture), which needs no event tap, so it asks for nothing more than reading does.
- **The slide pill** is the notch's volume flash showing the slide (`HudView.ShowSlide`) for every slide, the volume's
  too: Notcho's dials set the system's level without the system's own bezel.
- An edge binding is a dial's (`slide=dial`, its id in `ActionId`) or up to two actions' (`slide=more`, `slide=less`);
  setting one way keeps the other, a dial replaces both.
- Left as the plan said: edges' parts only for the side edges; a second finger cancels; gestures pause while presenting
  and while the KVM captures.

## 6. Settings ▸ Keys and gestures

A page of Notcho settings' own (a row under More, as it's for everything rather than one feature), `ShowsInPanel`:

- **Keys**: every key and shortcut binding, its action and on switch, Add a key (the action list and search, then the
  key, offering only free ones through `Watched`);
- **Trackpad**: a drawing of the pad with its four edges and four corners, each pressed to pick its action (or none),
  and the feel's settings;
- **Magic Mouse**: off to start with; its switch, then the same drawing;
- **Buttons**: the bar's and the notch's, as Settings ▸ Notch shows them (one store, the same picker).

## 7. Carrying people's settings over

`PressesMigration` runs once (`AppSettings.PressesMoved`), at the first start of the version that brings it, before
any chip watches a key:

- every chip's key setting is read by its name and written as a binding, its own setting then emptied (built
  otherwise: left as it was, since some of them sync and an emptied one would reach another computer before it had carried
  its own over; nothing reads them again; never
  renamed or deleted, so an older Notcho reading a backup still finds a value; it finds it empty);
- each Draw tool's key and `Toggles`, each Snap layout's shortcut;
- `QuickToolsBar` and `QuickToolsNotch`, each id mapped to its action and parameters (`draw.<tool id>` to `draw.tool`
  with that tool);
- a key that two would now share (it can't happen today, `Watched` forbids it) keeps the first, by chip id.

`PressesMigrationTests` pins every one of today's settings by name with the binding it becomes, and fails when a chip
adds a key setting without a mapping. Settings sync carries none of it: keys are `MachineKeys` on both sides.

## 8. Rules that still hold

- **Minutes starts only from a person's press.** A key, a button or a gesture the person bound is their press. The
  Assistant still can't (`DeckAiRules.PersonOnly`), and nothing binds `minutes.record` for them: it's never suggested.
- **Push to talk takes turns** through `VoiceInputs.TakeAsync`, whatever pressed it.
- **The KVM's keys** stay caught in the capture's handler while driving, before anything is sent: `Presses` hands
  `kvm.next` and `kvm.lock` bindings to the KVM's capture (`IInputCapture`'s own list) instead of watching them, so they
  work whatever the other computer is doing.
- **Esc** still goes to every held action that's going (`Escape`), and to features that watch it for themselves.
- **Usage and breadcrumbs** carry the action's id and the trigger's kind, never a parameter's value (a script, an
  address, typed text), never the key.
- **Names**: binding ids, trigger kinds and places, and `Press.<id>` owners are added to **Names that share one space**.

## Phases

1. **Held presses.** Done. `DeckPressStyle`, `Hold`, `Escape`, `PressRules` (Draw's `PointerKey` moved over, tested),
   `DeckPress`, and the held actions: `dictation.talk`, `assistant.talk`, `draw.tool` (with `draw.clear`). Nothing
   changes for the person but four new actions in the Deck's list (see **1. Presses that are held** for what was settled).
2. **Bindings and keys.** Done (see **What was settled in phase 2**). The store, `Presses`, `PressesMigration` and its tests, each chip's watch taken out, the Keys
   row on each feature's page, Settings ▸ Keys and gestures with Keys only. One release on its own: everyone's keys
   must work the morning after.
3. **Quick buttons.** Done (see **What was settled in phase 3**). Any action on the bar and the notch, `IQuickToolSource` folded into actions, the shared key
   editor, the Buttons section.
4. **Phones hold.** Done (see **Done (phase 4)**). `KeyDown` and `KeyUp` on the Deck's hub, the lost-hold rule, the Deck page sending them for held
   actions.
5. **The Mac's trackpad.** Done (see **Done (phase 5)**). First the tap-to-click question (see **Conflicts**). Then `MacTouchSource`,
   `TouchGestures`, edges, corners, the feel, the slide pill and the Trackpad section.
6. **The Magic Mouse.** Done, untried: none was attached here. Its edges and corners (`mouse-edge`, `mouse-corner`),
   off to start with (`TouchMagicMouse`), set in the same Trackpad section with a Set up switch between the two. Its
   back scrolls rather than moving the pointer, so a slide there holds the scrolls (`ITouchSource.HoldScroll`:
   `MacScrollHold`, an active tap on scroll events alone while the slide is under way, never past 15 s, Accessibility
   as the keys need) and not the pointer; and it never taps a click, so its corners don't wait for Tap to click off.
7. **Windows' precision touchpads.** Done, untried on a PC. `WindowsTouchSource`: Raw Input's touch pad collection
   with `RIDEV_INPUTSINK` on a thread of its own, each report read with the HID parser by the device's own description
   (every link collection with an X and a Y a finger; contact id, tip switch, confidence; the contact count putting a
   hybrid pad's several reports together into one frame), a contact the pad isn't confident of handed on palm sized.
   Tap to click is Windows' `PrecisionTouchPad\TapsEnabled`; the fine modifier Shift Alt, the gate Control (Windows
   keeps Fn to the keyboard); the pointer held by putting it back each report, never `ClipCursor`.
8. **New actions** that make gestures worth having. Done (AGENTS.md's **Actions for gestures** has the rules):
   `translation.rewrite` (concise or professional, the selection read through accessibility and pasted over, in the
   Translation chip, as Quick edits is built on the side notches' windows), `media.keylight` (the Mac's and Linux's),
   `display.nightshift` (the Mac's), `snap.lastapp` (the Mac's), and the next display, which Snap already had
   (`snap.layout` with `NextDisplay`). Windows has none of the first four but the rewrite's writing half: each is a line
   in **Where a head goes without**. CoreBrightness's classes were read on macOS 27.3 (one keyboard light, Night Shift
   supported); nothing was set, and none of them was pressed on a screen.

## Open questions

- Can a Mac drop the click a corner tap makes without being late for ordinary clicks? Answered in phase 5: only by
  holding a corner's clicks back and replaying the lone ones, so corners wait for Tap to click off.
- Does `MultitouchSupport` still hand over contacts for a Magic Mouse on the current macOS? Its device list and
  callback work on macOS 27.3 (the built-in trackpad listed, family 109); no Magic Mouse was attached to see one's
  family (112 or 113) or frames, so phase 6 is untried.
- Should a slide over a quick button's place (the bar) be possible? Leave it out unless asked.
