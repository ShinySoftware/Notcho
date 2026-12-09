# Plan: Menu Bar

Menu bar management in Notcho: hide menu bar items behind a divider, keep some always hidden, show them again with a
click, a key or from the notch, and open any item (even a hidden one) from a list in the notch. macOS only: Windows'
tray and Linux's panels are the shell's, and other apps can't rearrange them.

On a MacBook with a notch this matters more than anywhere: the menu bar's right half is only what's right of the notch,
and when the status items don't fit macOS drops them without a word. Notcho already lives in the notch, so the items
that don't fit have somewhere to go.

## What we know today (macOS 27.2)

- **Status items aren't windows any more.** `CGWindowListCopyWindowInfo` shows one `Menubar` window owned by the
  Window Server (layer 24) and a `MenuBarAgent` window; no window per status item. The usual way of finding
  items (status item windows at `kCGStatusWindowLevel`, `CGSGetProcessMenuBarWindowList`) finds nothing.
- **Accessibility still lists them.** Each app's `AXExtrasMenuBar` has a child per item, with its position and size.
  Apps' own items have `AXPress`; the system's (clock, Wi-Fi, battery, Control Center) belong to
  `com.apple.MenuBarAgent` and have no actions, so they're clicked with a posted mouse event at their centre. Titles and
  descriptions are mostly empty: the item's picture is what tells them apart.
- **An item macOS has dropped is gone from Accessibility.** Not moved off screen: no element at all. So a hidden item
  can't be pressed where it is; it's shown, pressed, and hidden again.
- **Stretching a divider no longer pushes items off.** A status item 5000 pt wide is dropped itself, and nothing moves.
  But one sized to fill exactly the room left of it (to the notch, or to the front app's menus on a display without
  one), less a few points, takes that room, and macOS drops every item left of it. That's the hiding.
- **New status items go in on the left**, and `autosaveName` keeps where the user ⌘-drags them, as before.
- **macOS puts in a chevron of its own.** As soon as anything is dropped, `MenuBarAgent` adds a "Show Hidden Menu Bar
  Items" item (18 pt) left of the rest, the only system item with a description. A divider that fills the room exactly
  is then pushed out by it, so the room left free includes it (44 pt in all), and the tab leaves it out.
- **The menu bar can still be captured.** `CGWindowListCreateImage` (deprecated, still there) of the menu bar's strip
  gives each shown item's picture, under Screen Recording, which Capture asks for already.

## Decisions

| Decision | Choice | Why |
|---|---|---|
| Where it lives | A chip of its own, `Notcho.Chips.MenuBar`: `MenuBarService`, a tab, a Settings page, deck keys, a global key | One feature, as the others are. |
| Platform seam | `IMenuBar` in the SDK, `MacMenuBar` in the Mac head; no other head has one, so the tab and page don't show there | Only macOS lets an app hide others' items. |
| The dividers | Two status items of Notcho's, left to right: the **always hidden** divider and the **hidden** divider, which *is* the arrow: it draws the chevron at its own right end (a template image as wide as the divider), so it's still there right of the notch while it fills the room. Created right to left on first run (new items go left), so every item the user had starts out shown; `autosaveName` keeps them where they're dragged | A separate arrow left a gap between it and the divider: items dropped there weren't hidden. The user shows hidden items, ⌘-drags items left of the arrow to hide them, and left of the faint line to keep them hidden, as menu bar managers do. |
| Hiding | Hidden: the hidden divider fills the room left of it. Shown: the hidden divider is a thin line, the always hidden one fills the room. All shown: both thin | The only way that works on macOS 27 (above). Room is measured from the notch's right edge (`auxiliaryTopRightArea`) or the front app's last menu, again when the front app, the displays or the items change. |
| The arrow | Click: show hidden items / hide them; ⌥-click: show all; right-click: a menu (show all, open in the notch, Settings). The click acts on mouse up only (`sendAction(on:)` takes a mask) | The usual menu bar manager's arrow. It can be turned off in Settings (the divider then draws a line, or nothing while it hides), leaving the key, the notch and the deck to show items. |
| Hiding again | After a delay (default 10 s, Settings 5-60 s, or never), but never while a status item's menu is open or the pointer is in the menu bar | A menu that moves while it's open closes. |
| Knowing what's hidden | At launch, and when dividers are first made, everything is shown for a moment and listed; afterwards each item is listed whenever it's on screen, and remembered while its app runs | A hidden item isn't in Accessibility, so it has to be seen once. |
| An item's identity | Bundle id (pid where there isn't one) and its place among that app's items | Nothing else is stable: most items have no title or identifier. |
| Pictures | Each item's picture captured from the menu bar whenever it's shown, kept with it; the app's icon until then, or without Screen Recording | System items are told apart only by their picture. |
| Opening an item from the notch | Shown: pressed. Hidden: everything it needs shown, then pressed, then hidden again on the usual delay | It must be on screen to be pressed. |
| Spacing | Settings sets `NSStatusItemSpacing` and `NSStatusItemSelectionPadding` (-currentHost, global); takes effect for apps opened afterwards (Settings says to log out) | The only place the system reads it. |
| Global key | Menu Bar's own owner of `IGlobalKey`: a tap shows hidden items, or hides them | Capture's and Dictation's pattern. |
| Keys | `menubar.toggle`, `menubar.all` | Ids are saved in layouts: never renamed. |

## Phases

1. **Hide and show** (built, tried on macOS 27.2 on a notched MacBook): the dividers and arrow, hiding again, the tab listing every item by section with its
   picture, opening any of them from the notch, the global key, deck keys, spacing, Settings.
2. **Moving items from Notcho**: drag an item between sections in the tab, done by posting ⌘-drags in the menu bar.
3. **Triggers**: show an item for a while when its picture changes, when the battery's low, on a Wi-Fi network, by
   script.
4. **Quick search**: a key that opens the notch on the tab with its search focused, Return opens the item.
5. **Profiles and groups**: layouts by display or Focus, items gathered into one menu.
6. **Menu bar look** (built, ahead of 2 to 5): see below.

## Known limits

- Showing hidden items when there's no room for them on a notched MacBook drops the leftmost of them anyway: macOS has
  nowhere to put them. Opening one from the notch then can't find it; the tab says so.
- A divider macOS drops (the user dragged it right of the notch's edge, or the room went negative) shows everything
  until there's room again.

## Menu bar look

Measured on macOS 27.2:

- **A window at the menu bar's own level (`NSWindowLevel.MainMenu`, 24) is drawn behind its text and items.** One level
  lower and the menu bar's backdrop covers it; one higher and it covers the text. Notcho's notch (25) stays above it.
- **The text colour doesn't follow it.** macOS picks light or dark text from the wallpaper. A status item's
  `effectiveAppearance` is the menu bar's (`VibrantDark` for light text, even in light mode), so a zero-width status item
  of Notcho's tells Settings which it is, every 3 s.
- **`NSGlassEffectView` is bound** (macOS 26 SDK): Liquid Glass per capsule. Its own tint is faint, so the tint colour is
  also laid inside it at the opacity, for a smoked glass.

| Decision | Choice | Why |
|---|---|---|
| Where it lives | Menu Bar's chip: `MenuBarLookService`, the Look section of its Settings page; `IMenuBarLook` in the SDK, `MacMenuBarLook` in the Mac head | It's the menu bar; it needs no Accessibility, so it works with hiding off. |
| Windows | One borderless, click-through window per display whose menu bar shows, joining every Space but not full-screen ones; 14 pt taller than the menu bar for the shadow. Made again only when the displays change; a look change only draws again | A colour being picked doesn't flicker. |
| Fills | Glass, one colour, or a gradient left to right; an opacity | Glass for the look in the reference; colours and gradients for everything else. |
| Shapes | **Fit**: a capsule round the front app's menus and one round the status items, measured through Accessibility (`MacAx`) when the front app changes and every 2 s, drawn again only when they've moved. **Split**: either side of the notch. **Rounded**: one pill. **Full**: edge to edge | Fit is the look in the reference. Notcho's own hidden divider counts only for its arrow, and macOS's overflow chevron (under the notch) not at all. Without Accessibility, Fit is Split. |
| Readability | Settings says whether the text is light or dark now, orders the presets that suit it first, and warns when the colours are light under light text (luminance over 0.5) or dark under dark text (under 0.35), at 50% opacity or more | Notcho can't change the text colour. |
| Colour picker | The notch's swatches and hex entry, moved from Core's Settings page to `SettingsKit.ColorCell`, with light swatches added for this page | One picker for every surface. |
