# Plan: Dictation, push to talk anywhere

Hold a key in any app, say what you want typed, let go, and the words appear where the cursor is: in a mail, a chat, a
terminal, a code editor, a form on a web page. Notcho already turns speech into text (voice notes, Translation's
Speak, the Teleprompter following your voice). Dictation points that at whatever app is in front, the way FluidVoice,
Superwhisper and Wispr Flow do, on your computer and offline.

It's off until turned on in Settings ▸ Dictation.

The model is FluidVoice (github.com/altic-dev/FluidVoice, GPLv3): a global hotkey, local models, "direct insertion
into any app via accessibility APIs". Notcho takes the idea, not the code (GPLv3 wouldn't fit Notcho's MIT licence).
What it adds that FluidVoice doesn't have is the notch: the closed notch is where you see that it's listening.

## Status (December 2026)

Built for macOS and Windows: Phases 0 to 5, and the README part of Phase 6. Built for Linux too (decision 4 changed to
both X11 and Wayland), but not tried on a Linux machine yet.

- **Phase 0 (measured on an M5 Pro, from .NET):** Parakeet v3 int8 through sherpa-onnx 2.0.3 loads in about a second
  and decodes 34 s of speech in 0.9 s on 4 CPU threads (8 threads was slower). onnxruntime's CoreML provider was
  slower (2.9 s) and used 11 GB, so it's CPU. Memory is about 2 GB while loaded. Inside Notcho.app, the same clip took
  786 ms, and a 5 s one with the model loading 837 ms. English and French were transcribed with punctuation; "Notcho"
  is heard as "nacho" (what replacements are for).
- **The library:** `Shiny.Speech.Parakeet` in shinyorg/speech (catalog with sizes and SHA-256s, a store that keeps
  finished files, a recognizer cache that lets the model go when idle, a transcriber for files, samples and PCM, a
  live provider, tests including real end-to-end ones). Notcho uses it as `4.0.0-beta.2`, packed locally until the
  speech repo's next tag publishes it.
- **Notcho:** Parakeet as a third engine everywhere speech is used (`ParakeetDownloads`, Settings ▸ Speech to Text);
  `KeyBinding`, `PushToTalkGesture` and `VoiceTypingText` (tested); `VoiceTypingService`; `MacGlobalKey` (event tap),
  `MacTextInserter` (pasteboard marked transient, ⌘V through `IRemoteInput`, the old contents put back, Secure Keyboard
  Entry respected); `WindowsGlobalKey` (low-level hook on its own thread) and `WindowsTextInserter` (clipboard with
  the monitor and history exclusions, Ctrl+V); the notch badge with a live level meter and the plate's tile; Settings
  ▸ Dictation; the Deck's **Dictate** and **Paste last dictation**; DevFlow actions `dictation-state`,
  `dictation-toggle` and `dictation-transcribe-file`.
- **Linux:** `LinuxGlobalKey` picks the way as the app starts, from the session (`LinuxKeys.Backend`, tested): on X11,
  `X11GlobalKeys` reads XRecord's record of every key on a thread of its own with two display connections of its own
  (any key, a modifier on its own included, as on the other heads; F keys and shortcuts grabbed on the root window so
  the app in front never gets them; Esc, other keys and Draw's showing keys too), and `X11Typing` presses Ctrl+V or
  types through XTest. Under Wayland, `PortalGlobalKeys` binds each owner as a shortcut through the portal's
  GlobalShortcuts (Activated and Deactivated are push to talk), and `PortalTyping` sends Ctrl+V or the text's keysyms
  through a RemoteDesktop session with only the keyboard, its restore token kept so the desktop asks once. Under
  Wayland the desktop keeps the key (Notcho's choice is only the trigger it suggests, F13 to F19 or a shortcut; a
  modifier on its own can't be bound), Esc and other keys aren't seen, and every key can't be watched; Settings ▸
  Dictation says so and shows the key the desktop bound. Where neither way is there (wlroots desktops, GNOME before 48,
  X11 without XRecord) nothing is registered and Dictation hides as before. Parakeet's linux-x64 and linux-arm64
  natives come with sherpa-onnx's package and land in the Linux build; the Speech library registers it on every head.
- **Tried on Linux under Wayland** (GNOME 50 in a VM, Notcho on XWayland): the desktop binds the key once (its dialog,
  then kept), holding it listens and letting go transcribes and pastes or types through the RemoteDesktop portal. What
  it found: F13's key carries XF86Tools in today's keymaps, which GNOME opens Settings with, so the portal's keys start at
  F14 and each is named by the keysym the layout puts on it (XF86Launch5); the portal types only keysyms on a key, so text
  with one that isn't is pasted; and Whisper writes words for silence, so audio whose loudest 50 ms is under about
  −50 dBFS is nothing heard (`VoiceTypingText.IsSilent`). Not tried with a real voice (the VM has no microphone), nor
  under X11.
- **Tried on Windows** (Windows 11 on ARM in a VM): right Ctrl held through the VM's keyboard (the hook passes over
  injected keys, so a script's key presses can't try it) listens with Windows' recognizer, and letting go ends it;
  pasting and typing (an é and a Ç too) reach Notepad. Once, Windows' continuous recognition never finished its stop,
  which held the shared listening and left Dictation working for good: a recognizer is now waited on for at most
  `SpeechListeners.StopLongest` (3 s) and then taken as stopped (tested). Not tried with a real voice, nor with
  Parakeet or Whisper there.
- **The pill on Windows** (`WindowsDictationOverlay`): a topmost layered window, click-through and never activated,
  drawn with SkiaSharp on a thread of its own, low in the work area of the monitor the pointer is on, as wide as the
  pill gets so the words growing never move a window. Tried in the VM through a real press: listening with the meter,
  working, and what went in or went wrong, then gone.
- **Not tried yet:** holding the key for real on a Mac (a debug build needs Accessibility allowed again after every
  rebuild).
- **Differences from the plan:** a space goes *after* the text (a setting) rather than *before* it when the cursor
  follows a word, which would need reading the focused field through Accessibility; Windows restores only the text
  that was on the clipboard, not pictures or files; the key is picked from a list, not by pressing it; in French the
  feature is "Saisie vocale", as "Dictée" is already the Speech to Text category there.

## What it looks like

- **Hold to talk.** Hold the dictation key (right ⌥ on a Mac, right Ctrl on Windows, unless changed) and speak. Let go
  and the text goes in. A press shorter than a quarter of a second is ignored, so the key still works for anything
  else it does.
- **Tap to start, tap to stop.** A double tap of the key starts listening hands-free, until the key is tapped again.
  For anything longer than a sentence or two.
- **Esc** while listening calls it off: nothing is typed.
- **In the notch.** While listening, the closed notch shows a red mic, a level meter that moves with your voice and the
  length so far, whatever's turned on (like a recording's badge). While the words are being worked out, a small
  spinner; then a tick for a moment, or what went wrong ("Couldn't type into this app: copied instead"). On the plate,
  the same as a tile.
- **Sounds.** A soft tick when it starts listening and another when it's done, which can be turned off.
- **The text that goes in** is as heard, with punctuation and capitals (Parakeet and Whisper add them themselves),
  then tidied: "um", "uh" and the like taken out (on unless turned off), and your own **replacements** applied
  ("notcho" becomes "Notcho", "shiny lib" becomes "shinylib.net"). If the cursor sits right after a word, a space goes
  first, so sentences don't run together.
- **Recent dictations.** The last twenty, in Settings ▸ Dictation and on the Deck as a **Paste last dictation** key,
  with Copy beside each, for text that went into the wrong window. Kept on this computer only, never backed up, and
  cleared with one button.

## Engines

Dictation uses the speech engine picked in Settings ▸ Speech to Text, which every speech feature shares. One more is
added beside the two there now:

| | Computer's own (Apple / Windows) | Whisper (whisper.cpp, today) | Parakeet (new, sherpa-onnx) |
|---|---|---|---|
| Speed after you let go | Instant: it follows along as you speak | A noticeable moment, longer for long dictation (Large v3 Turbo) | Near instant: sherpa's own figures are 0.03 × real time on CPU |
| Accuracy | Good; needs Dictation on in macOS's settings | Very good on the larger models | Very good: among the best open models on the Open ASR Leaderboard |
| Languages | The system's | 99 | v3: 25 European languages; v2: English only, slightly better at it |
| Download | None | 75 MB to 1.6 GB | About 640 MB (int8) |
| Runs on | The system | Metal on a Mac, CPU elsewhere | CPU (onnxruntime) on macOS, Windows and Linux |
| Licence | | MIT | sherpa-onnx Apache-2.0; Parakeet weights CC-BY-4.0 (credit NVIDIA in About) |

Parakeet comes through sherpa-onnx's NuGet package (`org.k2fsa.sherpa.onnx`, with native runtimes for osx-arm64,
win-x64, win-arm64, linux-x64 and linux-arm64): an `OfflineRecognizer` with `ModelType = "nemo_transducer"` and the
model's encoder, decoder, joiner and tokens. It reads a whole stretch of speech at once, which is exactly push to
talk: the audio is kept while the key is held and read when it's let go. It becomes a third `SpeechEngine`, so voice
notes, Translation and the Teleprompter get it too.

FluidAudio (Swift, Apache-2.0) runs Parakeet on the Neural Engine and claims about 190 × real time on an M4 Pro, but it
has no C API, so using it from .NET means a native wrapper. That's a later step, if CPU speed turns out not to be
enough (see Phase 0).

## Typing it in

- **Paste** (default): the text goes on the clipboard, ⌘V (Ctrl+V) is pressed, and what was on the clipboard before is
  put back half a second later. Fast for long text, and right in every keyboard layout. The clipboard item is marked
  transient (`org.nspasteboard.TransientType` on a Mac, `ExcludeClipboardContentFromMonitorProcessing` on Windows), so
  clipboard managers, Notcho's own Clipboard tab included, don't keep it.
- **Type**: keystrokes, through `IRemoteInput.Text` (what the Deck's phone keyboard uses). Slower, but works where
  paste is blocked. Settings picks; Paste falls back to Type in apps known to refuse it.
- Where neither can reach (a password field, or a terminal with Secure Keyboard Entry on, where macOS blocks every
  app's events): nothing is typed, the text is left on the clipboard, and the notch says so.

## What each platform offers

| | macOS | Windows | Linux |
|---|---|---|---|
| The key, anywhere | A `CGEventTap` on key and modifier events (`flagsChanged` for a modifier alone, as right ⌥ is), from the main run loop | A low-level keyboard hook (`WH_KEYBOARD_LL`), no administrator rights | X11: XRecord on its own thread. Wayland: the portal's GlobalShortcuts, a shortcut the desktop binds and confirms in its own dialog (no modifier on its own) |
| Permission | Accessibility (the same one the slide keys and the phone's keyboard use) and the Microphone | Microphone (Settings ▸ Privacy) | X11: none. Wayland: the desktop's own dialogs, for the key and for typing (once, with a restore token) |
| Pasting | `NSPasteboard`, then ⌘V posted with `CGEvent` | `SetClipboardData`, then Ctrl+V with `SendInput` | GTK's clipboard, then Ctrl+V with XTest (X11) or the RemoteDesktop portal's `NotifyKeyboardKeysym` (Wayland) |
| Blocked by | Secure Keyboard Entry and password fields | Windows run as administrator (a normal Notcho can't send input to them) | Wayland desktops without the GlobalShortcuts and RemoteDesktop portals (wlroots, GNOME before 48) |

## Decided

All five as recommended at first: Parakeet in the first version, right ⌥ / right Ctrl, fillers and replacements (no
language model yet), not on Linux, and "Dictation". Linux was then changed to both: XRecord and XTest on X11, and the
desktop portal's GlobalShortcuts and RemoteDesktop under Wayland.

## The choices that were offered

### 1. The engine Dictation starts on

- **Recommended:** add Parakeet now (Phase 3) and make it the one Settings ▸ Dictation suggests downloading: speed is
  what makes push to talk feel right. Whisper and the computer's own stay as choices.
- Start with the engines there now and add Parakeet later. Dictation works sooner, but feels slow on Whisper.

### 2. The default key

- **Recommended:** right ⌥ held on a Mac and right Ctrl on Windows: keys few people use alone, and a modifier alone
  never types anything into the app if the tap misses. Changeable to right ⌘, F13 to F19, fn (Mac, where it isn't
  already macOS's own Dictation or emoji key), or any key with modifiers.
- fn / Globe on a Mac, as Apple's own Dictation does. Familiar, but macOS uses it too and the two would fight.

### 3. Tidying the text

- **Recommended:** filler words and your replacements now, both on the computer and instant. Rewriting the text with a
  language model (FluidVoice's "cleanup", fixing grammar or turning a ramble into a list) later, if wanted: it needs
  another download and a few seconds a dictation.
- Add a local language model in the first version.

### 4. Linux

- **Recommended:** not offered, as with the plate. Wayland has no way to see a key pressed in another app, and X11
  desktops are going away.
- X11 only, through XRecord and XTest.

### 5. The name

- **Recommended:** "Dictation" in Settings and the README. (In the code, `VoiceTyping`, since `Views.Dictation` is
  already the class that checks macOS's own Dictation setting.)
- A Notcho name, as the Plate has, such as "Notcho Talk".

## Where it goes in the code

| Piece | Where | What it does |
|---|---|---|
| `IGlobalKey` | `Notcho.Core/Platform` | One per head: watch for a key binding anywhere (`Watch(binding)`), `Pressed` / `Released` events with timestamps, Esc while watching, `IsTrusted` and `RequestTrust` (Accessibility on a Mac) |
| `ITextInserter` | `Notcho.Core/Platform` | Paste (clipboard written as transient, the shortcut pressed, the old clipboard put back) or type; says whether it got through |
| `KeyBinding` | `Notcho.Core/Services` | A key and its modifiers, left or right for modifiers alone, stored as text ("RightOption", "Ctrl+Shift+Space"), with names to show per platform |
| `VoiceTypingText` | `Notcho.Core/Services` | Tested on its own: filler words per language, replacements (whole words, any case), the space before, trimming |
| `VoiceTypingService` | `Notcho.Core/Services`, `[Singleton]` | Hold and double-tap, the short-press guard, Esc, the longest dictation (5 minutes), the audio while listening, the engine, tidying, inserting, the recent list, sounds, and what the notch shows |
| `ParakeetSpeechToText` | `Notcho.Core/Services` | sherpa-onnx's `OfflineRecognizer` over Shiny.Audio's microphone at 16 kHz: an `ISpeechToTextService` (live use: a phrase at a time, as Whisper is) and a file transcriber for voice notes. Loaded on first use, let go after ten idle minutes (it takes about a gigabyte of memory while loaded) |
| `SpeechModels` | `Notcho.Core/Services` | Gains Parakeet v2 and v3: four files each, from sherpa-onnx's Hugging Face copies (no `.tar.bz2` to unpack), through the same resumable downloads and checks as Whisper's |
| `SpeechToText` | `Notcho.Core/Services` | A third engine, `SpeechEngine.Parakeet` |
| Notch and plate | `PeekStatus`, `PeekView`, `PlateView` | The listening badge (mic, level, length), the working spinner, the tick or the problem |
| Settings ▸ Dictation | `Notcho.Core/SettingsPage.Dictation.cs` | On, the key (press the key you want to use), hold / double tap, the engine (and its download), Paste or Type, restore the clipboard, filler words, replacements, sounds, recent dictations, the permissions it needs |
| Deck | `DeckActions` | **Dictate** (hold the key on the deck or the phone to talk) and **Paste last dictation** |
| macOS | `Notcho/Platform/MacGlobalKey.cs`, `MacTextInserter.cs` | The event tap (re-enabled when macOS turns it off for being slow), the pasteboard and ⌘V |
| Windows | `Notcho.Windows/Platform/WindowsGlobalKey.cs`, `WindowsTextInserter.cs` | The low-level hook on its own thread with a message loop, the clipboard and `SendInput` |
| Settings keys | `AppSettings` | `VoiceTypingOn`, `VoiceTypingKey`, `VoiceTypingMode`, `VoiceTypingInsert`, `VoiceTypingRestoreClipboard`, `VoiceTypingFillers`, `VoiceTypingReplacements`, `VoiceTypingSounds`; the recent list kept out of backups |
| DevFlow | `src/Notcho/DevFlowActions.cs` | `dictation-start`, `dictation-stop` (as the key would), `dictation-state`, `dictation-transcribe-file` (a WAV through the engine and the tidying, for tests) |
| Strings | `.resx` beside each, English, French and Spanish | |

## Phases

0. **Spikes**, each a throwaway:
   - sherpa-onnx from .NET 11 in Notcho.app on Apple silicon: Parakeet v3 int8 on 5, 30 and 120 seconds of speech,
     how long it takes, how much memory, how long it takes to load, and whether its CoreML provider helps or breaks.
     The same on a Windows x64 laptop.
   - An event tap for right ⌥ alone in a signed, hardened Notcho.app: allowed with Accessibility only (not Input
     Monitoring too), and left working after sleep and a screen lock.
   - Paste into TextEdit, Mail, Safari and Chrome text fields, Slack, VS Code, Terminal, iTerm and Warp, Word, and a
     password field; and the clipboard put back each time.
1. **Core**: `KeyBinding`, `VoiceTypingText` with tests, `VoiceTypingService` against fake `IGlobalKey` and
   `ITextInserter`, settings, Settings ▸ Dictation, DevFlow actions.
2. **macOS**: the key, pasting and typing, the notch and plate badges, sounds, with the engines there today.
3. **Parakeet**: `ParakeetSpeechToText`, its models in `SpeechModels`, the third engine everywhere speech is used.
4. **Windows**: the hook, the clipboard and `SendInput`; Parakeet's Windows runtime.
5. **Deck keys**, recent dictations, replacements editor.
6. **Words**: README (a Dictation section, Speech to Text's engines, the permissions table), About's credit for
   Parakeet, the website's card, release notes.

## Risks

- **A key that's also used for something else.** Right ⌥ types special characters when held with a letter. Holding it
  alone and then pressing a letter calls the dictation off and lets the letter through, so ⌥-letter still works.
- **macOS turning the tap off.** An event tap that's slow to answer is disabled by the system
  (`kCGEventTapDisabledByTimeout`). The tap does no work itself, only hands the press to the main thread, and turns
  itself back on when told it was disabled.
- **Accessibility on a debug build** has to be allowed again after every rebuild (it's tied to the signature), as with
  the slide keys.
- **Clipboard managers** may still keep the pasted text if they ignore the transient marker; the clipboard's old
  contents are put back either way.
- **Memory.** Parakeet takes about a gigabyte while loaded, which is why it's loaded on first use and let go when idle;
  the first dictation after that waits for it to load (a second or two, to be measured in Phase 0).
- **Microphone indicator.** macOS's orange dot shows only while listening; the microphone is never kept open between
  dictations.
- **Languages.** Parakeet v3 covers 25 European languages. Someone dictating in another language is pointed at Whisper
  in Settings.

## Testing

- `VoiceTypingTextTests`: fillers in English, French and Spanish without eating real words ("umbrella"), replacements
  by whole word and any case, the space before, empty speech.
- `KeyBindingTests`: parsing, names on each platform, left and right modifiers.
- `VoiceTypingService` with fakes: a short press ignored, hold, double tap, Esc, the longest dictation, a failed paste
  falling back to the clipboard, the recent list capped at twenty.
- Parakeet against a few WAVs checked into the tests (a sentence in English and in French), if the model is on the
  machine; skipped otherwise, as the speed test is.
- By hand: the Phase 0 app list on a Mac, then the same on Windows.
