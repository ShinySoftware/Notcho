# Plan: the Teleprompter, a full teleprompter

Notcho's Prompter tab already rolls a script right under the camera, at a size of its own, and follows the reader's
voice. This plan makes it a full teleprompter while you read: three ways to move, keys, tapping a word, pages,
PowerPoint's notes, a mirrored copy for teleprompter glass, and hiding itself from a screen share.

## Status (December 2026)

Built for macOS, with Windows following the same pattern (type-checked only, untried on a PC) and Linux where it was
cheap. See **The gap list** for each feature, and **Left out** for what wasn't taken and why.

- Done: the three guidance modes, keys while reading, tap a word to jump, the wheel, pages and `---`, PowerPoint notes,
  opening and saving script files, fonts and highlight colours, the teleprompter screen (any display, flipped for
  glass), hiding from screen shares, the end of the script stopping it, the microphone taken through `VoiceInputs`,
  and DevFlow actions to check it all without a microphone.
- Checked on a Mac through DevFlow: the tab with pages and a highlight, keys and heard words moving the place, the
  screen on a second display (serif, green, mirrored), scrolling on its own with no tab showing, and folding away at
  the end. Not yet with a real microphone or a real click on the script.
- Windows: the screen's keys and hiding from shares are there; keys on the notch itself aren't (`TrackKeys` isn't
  implemented on Windows), so there the notch is driven by its buttons, the Deck and the phone.
- Next, if wanted: words a second as the speed's unit, a page list (⌘J), counting down to the next page, the notch's
  keys on Windows.

## What was there

- **Where:** the Prompter tab in the notch's panel, sized on its own (`TeleprompterWidth` 640 to 1000,
  `TeleprompterHeight` 80 to 400, or dragged by the panel's edge), above every app. Rolling, the panel stays open and
  the closed notch and the plate show it.
- **Moving:** a timer at a speed in points a second (5 to 200), or, with **Follow my voice** on, speech recognition
  marking each word as it's said (`ScriptFollower`, which aligns what's heard a few words ahead and finds the reader
  again when they jump).
- **The phone:** the Deck's Prompter page, Script mode: the script in step with the notch, play, speed, size, follow
  the voice, its own text size and a mirror switch (for glass), and **Edit** to rewrite the script while it's still.
  Paired phones only, over the teleprompter hub: viewing from a phone, and editing the script from it.
- **Deck keys:** play, from the top, faster, slower, follow my voice; dials for the speed and the text size.

## The gap list

| Feature | Notcho before | Now |
|---|---|---|
| Pinned under the notch, above all apps | The Prompter tab is exactly that | Kept: the reading view is the notch's panel, not a second overlay (see Decisions) |
| Follow mouse / fixed display | The notch is on every display; Settings ▸ Notch picks them | Already there |
| Floating window, glass effect | None | Left out |
| Fullscreen on any display, Esc stops | None | **Built:** the teleprompter screen, full screen on a display picked in Settings, Esc puts it away |
| Another display as a mirror, flipped | The phone could mirror; the computer couldn't | **Built:** the screen flipped left to right, upside down, or both |
| Width 280–500, height 100–400 | 640–1000 wide, 80–400 high | Already there, at the notch's sizes |
| Fonts Sans / Serif / Mono / OpenDyslexic | System bold only | **Built:** Sans, Serif, Mono. OpenDyslexic left out |
| Sizes 14–24 | 12–48 | Already there |
| Highlight colour | Yellow | **Built:** Yellow, White, Green, Blue, Pink, Orange |
| Word tracking | Follow my voice | Already there; now one of three modes |
| Classic (constant speed) | The timer | Already there; now one of three modes |
| Voice-activated: scrolls while you speak | None | **Built** |
| Speed 0.5–8 words/s | 5–200 pt/s | Kept in points a second |
| Speech language | The speech engine's (Settings ▸ Speech) | Already there, shared with Dictation |
| Wheel scrolls ahead or back, resumes from there | The timer put it back | **Built** |
| Tap a word to jump | None | **Built** |
| Mic waveform, mute | The mic button | **Built:** a dot that lights while a voice is heard; pausing is the mute |
| Closes at the end | Stopped at the end in Scroll only | **Built:** every mode stops at the end, and the panel folds away as before |
| Space, ←/→ sentence, ⇧←/⇧→ word, ↑/↓ screen, ⌘↑ start, ⌘←/⌘→ page, Esc | None | **Built** (⌘ is Ctrl on Windows); ⌘J's page list left out |
| Multi-page scripts | None | **Built:** a line of `---` starts a page |
| Pages advance after a countdown | None | Left out: Notcho's script is one roll |
| PowerPoint presenter notes | The slide show reads them | **Built:** Import notes from PowerPoint, a page a slide |
| Save and open script files | None | **Built:** Open script… and Save script… in Settings |
| URL scheme, Services menu | None | Left out |
| Hide from screen share | None | **Built**, where the system allows |
| Remote view in a browser with a QR code | The Deck's Prompter page, paired with a code | Already there |
| Editing and pushing the script live from a phone | Edit on the phone while it's still | Already there, while still (see Decisions) |

## Decisions

| Decision | Choice | Why |
|---|---|---|
| Where it reads | The notch's own panel, as before | It already sits under the camera above every app and on every display; a second overlay in the same place would be two of one thing. What a separate overlay would add (keys, tapping, hiding) is added to the tab. |
| The bigger copy | A teleprompter screen: a show window (`IShowWindows`, a new `Prompter` role) full screen on a picked display, black, with the script large | The slide show's windows already cover a display above the menu bar on a Mac and Windows; Linux has no show windows, so no screen. |
| Which view leads | The tab measures the script, the screen follows the share of it (as phones do) | Speed is in the tab's points. While no tab is showing, the screen measures instead, and the place is rescaled when the leader changes, so it never jumps. |
| Flip | `PrompterScreenFlip`: none, left to right, upside down, both | Teleprompter glass shows the screen mirrored. `IPlatformUi.Flip`: MAUI's scale on Windows, a sublayer transform on a Mac. |
| Guidance | `TeleprompterGuidance`: Scroll, Words, Voice; play starts the one chosen | One mode at a time. Until picked, it's Words when **Follow my voice** was on before, so nobody's setting changes. Where there's no recognizer, Scroll. |
| Voice-activated | Scrolls at the speed while words were heard in the last 1.2 s (`VoicePacer`) | The recognizers send partial results many times a second while someone speaks, and nothing while they don't; there's no level to read. |
| Keys | A click on the script lets the panel take the keyboard (`IPlatformUi.AllowTyping`), until another app is clicked; the screen has them while it's in front. `PrompterKeys` turns a key into a move | The notch never takes the keyboard on its own, so it never takes it from the app in front by surprise. Keys are named `Shift+Left`, `Primary+Up` (⌘ on a Mac, Ctrl on Windows). |
| Tap a word | The tap's place on the line's label, as a share of its wrapped rows, finds the nearest word (`ScriptFollower.WordAt`); the tracker goes there and expects it next | A label can't say which character was tapped; the line wraps evenly enough for a word's share of its text to be its share of the rows. |
| Pages | A line of only `---` starts a page; drawn as a rule, never spoken; ⌘←/⌘→ go to the page's first word; the bar says which page | Typed in the same box, kept in the same setting, and read back by phones as an ordinary line. |
| PowerPoint | `ISlideShows.ReadNotesAsync` (the Presentation chip's own deck reader), a page a slide, hidden slides left out, put in the Settings box for Save | The slide show already opens .pptx; nothing is read twice. Into the box, not saved, so the person sees it first (`SettingsForm`). |
| Hide from screen share | `TeleprompterHideFromShare`, on by default: the notch's window while the Prompter tab shows, and the screen (`IPlatformUi.HideFromCapture`: `NSWindowSharingType.None`, `WDA_EXCLUDEFROMCAPTURE`) | A teleprompter in a recording gives the game away. As the Edge Light's plan says, recent macOS lets ScreenCaptureKit capture such windows anyway, so Settings promises it only where the system allows. |
| The microphone | `TeleprompterService` is an `IVoiceInput` (`prompter`), taking the microphone through `VoiceInputs.TakeAsync`, and letting go (pausing) when another takes it | AGENTS.md's one listener at a time. |
| The phone | Unchanged: Script mode already reads along, drives, mirrors and edits while still. Editing while it rolls stays refused | Words changing under the reader mid-sentence lose their place; pausing first is one tap. |

## Left out

- **A floating window and its glass**: Notcho's teleprompter is the notch; a window that can be dragged anywhere is a
  different app.
- **OpenDyslexic**: a font Notcho would have to ship on every head for one menu entry.
- **Words a second**: the existing speed is points a second, which phones and the Deck's dial already use.
- **A page list (⌘J) and countdowns between pages**: pages are places in one roll, not separate screens.
- **A URL scheme and a Services menu entry**: the phone's Edit and the Settings box cover getting text in.
- **A live waveform**: the recognizers give words, not levels; the dot shows a voice is heard.

## Where it lives

- `Services/ScriptFollower.cs`: words, sentences, pages, jumps and finding a tapped word (tested).
- `Services/PrompterMoves.cs`: the modes, fonts, highlight colours and flips; `PrompterKeys`; `VoicePacer` (tested).
- `Services/TeleprompterService.cs`: the modes, the voice, moves and the end.
- `Views/PrompterScriptView.cs`: the script as both the tab and the screen draw it. `Views/PrompterTab.cs`.
- `Services/PrompterScreens.cs` and `Views/PrompterScreenPage.cs`: the screen.
- `Pages/PrompterPage.cs`: the settings, Open, Save and Import.
- SDK: `IShowWindows` (`Prompter` role, `BeginPrompter`), `IPlatformUi` (`TrackKeys`, `HideFromCapture`, `Flip`: an
  AppKit view doesn't scale about its middle, so the Mac turns the layer over instead),
  `ISlideShows.ReadNotesAsync`. Heads: `MacShowWindows`, `MacPlatformUi`, `WindowsShowWindows`, `WindowsPlatformUi`.
- DevFlow: `prompter-script`, `prompter-play`, `prompter-mode`, `prompter-move`, `prompter-screen`, `prompter-state`.
