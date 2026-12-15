<p align="center">
  <img src="docs/screenshots/icon.png" width="128" alt="Notcho icon: a nacho hat" />
</p>

# Notcho

<p align="center"><b><i>Notcho Notcho Man! We got all the "fixins".</i></b></p>

A macOS app that turns the MacBook camera notch into a live panel. It's built with .NET MAUI on the AppKit head ([maui-labs](https://github.com/dotnet/maui-labs)) and Shiny Controls' `NotchView` / `INotchWindowService`.

Hover the notch to open it, and move away to let it fold back into the camera. Apple silicon only.

**The user guide** takes each feature in turn, with screenshots: [shinysoftware.github.io/Notcho/docs](https://shinysoftware.github.io/Notcho/docs/) (its pages are in `website/docs`). This README is the full reference.

> **New in 6.2: ask it, say it, leave it.** **Assistant**: chat with the AI of your choice right under the camera, from OpenAI, Claude and GitHub Copilot to Gemini, Grok, Mistral or a model on your own computer, as many as you like with one answering; hand it files, screenshots or a selfie from the Mirror; it looks at your calendar and contacts (and changes them once you allow it), remembers what you ask it to, and your keys follow you to your other computers. **Talk to it**: press a key in any app, ask out loud and hear the reply, alongside Dictation on a key of its own. **Tidy cleans by itself**: automatic cleans of your own, every day, week or month, run once the computer is idle, and the tab measures only when you press Scan. **Set up Notcho**: the first time, Notcho asks what you'll use it for and sets up just that, a page each, or restores a backup; the **Get started** tab keeps what's left to try. Plus the Deck's phone app on **tablets, monitors and foldables**, with split view, and Settings that save typed text only with **Save**. [Assistant](#assistant) · [Tidy](#tidy) · [Set up](#set-up-and-get-started) · [NotchoDeck](#notchodeck) · [Dictation](#dictation).

> **New in 6.1: tidy it, find it, fix it.** **Tidy**: disk space back from what can be made again, without a cleaner app that guesses: projects' build output (.NET bin and obj, node_modules, Rust, Gradle, Xcode), Xcode's DerivedData, device support and simulator caches, developer caches from NuGet to Homebrew, temp files, the Trash, crash reports and old logs. Tick what to clean, and every clean shows you what goes and its size first; folders of your own can be ignored. **In Use**: which programs have a file, a folder or a disk open, with **Quit** and **Eject** right there, from the tab or by dropping it on the notch. **Hosts**: the hosts file in a validated editor, with entries turned on and off, the system's own locked, every address and name checked, and one password prompt to save, the file before kept as a backup. Plus a **ruler** in Draw that measures the screen in pixels and points with its angle, and **Dark mode** and **Lock screen** keys on the Deck. [Tidy](#tidy) · [In Use](#in-use) · [Hosts](#hosts) · [Draw](#draw) · [NotchoDeck](#notchodeck).

> **New in 6.0: sync it, snap it, show it.** **Settings sync**: pair your computers once with a code, and your settings and keys follow you from one to the other; Settings ▸ Computers has a switch for each feature, and what fits only one computer (its displays, windows, ports, pairings and identity) stays put. **Window snapping**: halves, thirds and quarters from the notch, a shortcut of your own, or a drag to an edge with a preview of where it lands, with gaps between windows. **Presenting, upgraded**: **presentation modes** for a talk, a video call or a recording, each with its own steps, your key light among them; the room follows your slides on their phones, with questions and live polls written before the talk, from a QR code over the slides or a big **invite screen**; slides on one screen or several, with the presenter window where you want it; draw from your phone with an air laser by tilting it, and zoom with Draw's magnifier, now a presenter's lens. Plus **Liquid Glass** for the notch on macOS 26, and a soft sound as it opens and folds; **Paired Devices**, every phone in one place with its own permissions; **Clean**, to block the keyboard and black out the screen; **Lights**, Philips Hue, Govee, Elgato Key Light and Logitech Litra on the Deck and on your phone, any colour, any white and your Hue scenes; **live Deck keys** for the weather, a city's time, your next meeting, CPU, the battery and timers; **jog dials** on the Deck for stepping frames, scrolling, the J K L shuttle and the slides, in the notch and on your phone; **frozen area screenshots**; the plate on any edge; slide timers on your phone; switching computers from your phone; a fuller starting deck, and a reset you can undo; sharing files from the file tray; a redesigned **Settings**, bigger, with a sidebar and search, and its open source licenses; and the **user guide** on the website. [Settings sync](#settings-sync) · [Notcho pairing](#notcho-pairing) · [Snap](#snap) · [Presentation](#presentation) · [Audience view](#audience-view) · [Present a deck](#present-a-deck) · [Draw](#draw) · [Clean](#clean) · [Lights](#lights) · [NotchoDeck](#notchodeck) · [Colours](#colours-and-frosted-glass).

> **New in 5.5: draw it, play it, edit it.** **Draw**: point at it while you present. Hold a key of your own and drag to draw an arrow, a freehand line, a circle or a rectangle over everything on the screen, a slide show too, or pick a tool on the new **Draw** tab; Shift keeps arrows straight, circles round and rectangles square. Make as many tools as you like, a red arrow and a blue one, each with its own colour, line and key, and drawings that go when you let go or stay until you clear them, with one **Clear** key. Drawings show in screen shares and the slide show keeps its keys; macOS and Windows. **Music page**: the Deck's phone app shows what the computer is playing, with the artwork, a scrubber, and previous, play/pause and next. **Edit the script** on the Prompter page, right on the phone. [Draw](#draw).

> **New in 5.4: hide it, find it, dress it.** **Menu Bar**: a tidy menu bar, run from the notch. Notcho puts an arrow in the menu bar: ⌘-drag the icons you don't need left of it and they're hidden, past the faint line beyond it and they stay hidden. Click the arrow, tap a key of your own or press a Deck key to see them, and they tuck away again by themselves, never while a menu is open. The **Menu Bar** tab shows every item, hidden or not, as it looks up there, and a click opens it; on a MacBook, that's every icon the notch left no room for. **Menu bar looks**: wrap the menus and the status items in capsules of macOS's own Liquid Glass that follow the menus from app to app, or pick a colour, a gradient, a shape, a border and a shadow, or one of ten presets (Black makes the notch disappear). Plus the space between menu bar items. [Menu Bar](#menu-bar-macos).

> **New in 5.3: present it, prompt it, pocket it.** **Present a deck**: Notcho shows a PowerPoint deck itself, no PowerPoint needed. Drop a .pptx or .ppsx on the notch, press **Start**, and the slides go full screen on one display while a presenter window on the other has the next slide, your notes, a timer and every slide to jump to, or present in a window to share in a call; the Deck's slide keys drive it, on macOS and Windows. **Prompter page**: the Deck's phone app scrolls the teleprompter's script in big type, in step with the notch, and during a show it turns to your slides, notes, timer and controls, with a **Decks** sheet to open a recent deck from your phone, or send one from it if you allow that. **Phone pages**: each feature now brings its own page to the phone app, Settings ▸ Deck ▸ Phone pages hides the ones you don't use, and the whole phone app wears Notcho's colours. Plus a **Share** invitation in every language Notcho speaks and placeholder rows while a shared folder loads, a phone that keeps its pairing when it scans the code again, and updates that install even when macOS runs Notcho from a temporary copy. [Present a deck](#present-a-deck) · [NotchoDeck](#notchodeck) · [Teleprompter](#teleprompter) · [Share](#share).

> **New in 5.2: find it, snap it, slim it.** **Settings search**: type what you're after above Settings' categories, or at the top of All tabs, and every page and tab it fits shows up, by its name or by what it does, so "capture" finds Mirror too. **Screenshot key**: pick a key in Settings ▸ Capture, the way you pick Dictation's, and tap it in any app for an area, a window, the whole screen or a recording. **Lighter on memory**: speech models let go when you're done with them, Phone Sync forgets your address book once a sync is over, dropped files are no longer read in whole just to see what they are, and the tabs' caches have limits. Plus the stable **Shiny Speech 4**, safer AirPlay and Notcho Drop on your network, and a pile of fixes, rumble on Linux among them. [Settings](#and) · [Capture](#capture).
>
> **New in 5.1: light it, play it, sync it.** **Edge light**: a soft glow round the edges of the screen that lights your face on a call or on camera, as a ring light does, lit by presentation mode, with its brightness, warmth and width; it steps aside for a Mac's own Edge Light; macOS, Windows and Linux. **Game controllers**: the Deck's phone app gets a **Gamepad** page, and up to four paired phones become controllers every game sees (an Xbox 360 controller on Windows and Linux, the keys you map on a Mac), with the game's rumble on Android phones. **Phone Sync**: this computer's contacts and calendars in the Contacts and Calendar apps on your phone, over CardDAV and CalDAV on your own network, changes going both ways. **Clipboard sharing**: copy text or a picture on one Notcho and paste it on another. **Tours** show you round the first time, after an update, and the first time you open some tabs. **Backups** can carry your account tokens and keys, encrypted with a password you choose, and a restore never undoes a pairing. And presentation mode moves out of Settings into a **Presentation** tab of its own. [Presentation](#presentation) · [Game controllers](#game-controllers) · [Phone Sync](#phone-sync) · [Clipboard](#clipboard) · [Tours](#tours).
>
> **New in 5.0: say it, plate it, drop it.** **Dictation**: hold right ⌥ (right Ctrl on Windows) in any app, say it, let go, and the words go in where the cursor is, written out on your computer, with a pill over everything on a Mac that writes the words out as you say them. **Notcho Drop**: send files from the tray to another Notcho on your network, Mac, Windows or Linux, accepted in its notch. **Notcho Plate**: a bar of tiles along the bottom of the screen, above the Dock or taskbar, showing what the closed notch shows with room to say more, each tile opening its tab's widget above it. **Parakeet** joins the speech to text engines: offline, and fast enough that half a minute of speech is written out in under a second. And underneath, every tab is now a **chip**: a project of its own that brings its tab, its settings, its keys and its tiles, so new toppings are easier to add and one that fails never takes the notch down. On Windows, **Capture** picks an area too. [Dictation](#dictation) · [Notcho Drop](#notcho-drop) · [Notcho Plate](#notcho-plate) · [Speech to Text](#speech-to-text) · [Chips](#chips).
>
> **New in 4.2: a display that isn't there.** **Virtual displays** in the Display tab: add a monitor at 720p, 1080p, 1440p, 4K or 1080p HiDPI, and macOS treats it like one plugged in. Show it in a window and share that window in a call for a clean desktop at the size you picked, or keep it as extra space. Plus **Discord** and a character count against each network's limit in **Post**, **Focus** in presentation mode, and **AirPlay** that works with the connection code on, plays as a speaker, and keeps your devices when you change a setting. [Display](#display) · [Post](#post) · [Presentation](#presentation) · [AirPlay](#airplay).
>
> **New in 4.1: one post, every network.** A new **Post** tab: write a social media post once, mention people with @ and an alias, and copy it for **X**, **Bluesky**, **LinkedIn** or **Facebook**. Each network gets what it needs (the person's handle on X and Bluesky, their name on LinkedIn and Facebook) and a count of the length the way it measures it. [Post](#post).
>
> **New in 4.0: the works.** Every topping on the menu, and then some. **AirPlay**: mirror an iPhone, iPad or Mac to Notcho from Control Centre's Screen Mirroring, with nothing to install on the device, then keep it on top, take a screenshot or record it. **Presentation**: one key on the Deck hides the desktop icons and the Dock, keeps the screen on and puts it all back afterwards, slide keys move PowerPoint and Keynote along, and the Deck's phone app gains a **Remote** page that's a touchpad and keyboard for the computer. **Speech to Text** with **Whisper**, on your computer, offline and free. New **Translation** and **Display** tabs, our own **Capture** tab, a speed test and drive space in **System**, a **Clipboard** of cards with pictures, metadata in the **Converter**, voice notes written out as you speak, and a panel you can drag taller. [AirPlay](#airplay) · [Presentation](#presentation) · [Translation](#translation) · [Display](#display) · [Speech to Text](#speech-to-text) · [Capture](#capture).
>
> **New in 3.0: a bigger plate.** We piled on so many toppings the strip couldn't hold them, so we got a bigger plate. Your favourite tabs sit on the strip at full size, and **All tabs** puts every other one a click away. Plus **Share**: share a folder with phones and computers on your network, or with anyone through a public link, with an optional access code, uploads and downloads that pick up where they left off, and every transfer's speed in the notch. And **Passwords**, a generator with exact rules. [Favourites and All tabs](#favourites-and-all-tabs) · [Share](#share) · [Passwords](#passwords).
>
> **New in 2.1: Converter and Units.** Drop a picture, a document or a movie on the notch and turn it into another format: PNG to JPEG, Markdown to Word, MOV to MP4, with the progress as it goes. And a unit converter, clicked rather than typed, for lengths, weights, temperatures, data sizes and ten more. [Converter](#converter) · [Units](#units).
>
> **New in 2.0: NotchoDeck.** A Stream Deck-style grid of keys and dials in the notch, and on your phone. Press a key to play/pause, mute, start a timer, open an app or a website, or run a whole sequence of them. Turn on **Remote**, scan the QR code with your phone, and the same deck is in your hand. [More below](#notchodeck).

**[Try it in your browser at shinysoftware.github.io/Notcho](https://shinysoftware.github.io/Notcho/)**: the product website has a working copy of the notch at the top of the page.

The notch itself is shared code (`Notcho.Core`) over a small set of platform interfaces. The macOS app is the main one; Windows and Linux heads build from the same code, ship with each release, and are still being tested.

<p align="center">
  <a href="https://shinysoft.biz">
    <picture>
      <source media="(prefers-color-scheme: dark)" srcset="docs/brand/shinysoft-logo-dark.png" />
      <img src="docs/brand/shinysoft-logo-light.png" width="320" alt="ShinySoft Technologies" />
    </picture>
  </a>
  <br />
  <sub>Designed, built and maintained by <a href="https://shinysoft.biz"><b>ShinySoft Technologies</b></a> · powered by <a href="https://www.shinylib.net"><b>Shiny .NET</b></a> open source</sub>
</p>

<p align="center">
  <a href="https://github.com/ShinySoftware/Notcho/releases/latest"><img src="https://img.shields.io/github/v/release/ShinySoftware/Notcho?style=flat-square&label=download" alt="Latest release" /></a>
  <img src="https://img.shields.io/badge/macOS-14%2B%20·%20Apple%20silicon-000000?style=flat-square&logo=apple" alt="macOS 14+ on Apple silicon" />
  <a href="https://www.shinylib.net"><img src="https://img.shields.io/badge/built%20with-Shiny%20.NET-6f42c1?style=flat-square" alt="Built with Shiny .NET" /></a>
  <a href="LICENSE"><img src="https://img.shields.io/badge/license-MIT-blue?style=flat-square" alt="License: MIT" /></a>
</p>

> **Notcho is open source** under the [MIT license](LICENSE), and so are the Shiny libraries it's built on; see [Built on Shiny open source](#built-on-shiny-open-source).

## Download

Builds are on the [Releases](https://github.com/ShinySoftware/Notcho/releases) page. These are the only official builds. If you got Notcho from anywhere else, it isn't ours.

| Platform | Download | |
|---|---|---|
| macOS 14+, Apple silicon | `Notcho-<version>.zip` | Signed and notarized. Updates itself when a new release is out. |
| Windows 10/11, x64 or Arm64 | `Notcho-<version>-windows-<arch>-setup.exe` | Installs for the current user, no administrator needed. Not code-signed yet, so SmartScreen warns about an unknown publisher. |
| Linux, x64 or arm64 | `Notcho-<version>-linux-<arch>.deb` / `.rpm` | Needs GTK 4. |

`SHA256SUMS.txt` in each release has the checksum of every download. Windows and Linux builds don't update themselves yet: install the new release over the old one.

**Coming from Shiny Notch?** Copies from before the rename (1.3.0 and earlier) update to Notcho on their own, like any other update: each release also carries the Mac zip under the old name, `ShinyNotch-<version>.zip`, which is what their updater looks for. The first time the updated app opens, it renames itself from `ShinyNotch.app` to `Notcho.app` and reopens. Your settings and permissions carry over. A Dock icon pinned to the old name needs pinning again.

<p align="center">
  <img src="docs/screenshots/peek.png" width="388" alt="The collapsed notch: album art and its bars left of the camera, the weather right of it" />
</p>

## Features

### Favourites and All tabs
New in 3.0. Notcho had so many tabs the strip had to shrink them to fit, so the strip now holds just your favourites, at full size: up to fourteen, in the order you choose. **All tabs**, at the end of the strip, opens every other tab as a tile in five groups (Now, Info, Tools, Files, System). Click one to open it, or click its star to put it on the strip. The open tab is picked out in light blue. A tab you open that isn't a favourite joins the end of the strip while it's showing, with a star to keep it there. New in 5.2, a search field at the top finds tabs by name or by what they do ("camera" finds Mirror, "screenshot" finds Capture); Return opens the first. On Windows and Linux, where the notch never takes the keyboard, **Search** opens a small window to type in, and the tiles follow as you type.

In Settings ▸ Tabs, every tab is in one list, either **On the strip** or in **All tabs**, with a switch beside it to put it on the desktop as a widget too. Each widget has a pin on its header, beside the gear and ✕: pinned, it stays over your other windows; unpinned, it goes back behind them. It's kept for each widget on each computer, and isn't synced. Tabs added in later versions arrive in All tabs, so the strip never grows on its own. Coming from 2.x, the tabs you had on stay on the strip (the first fourteen, in their order; any more go to All tabs), and any you'd turned off are in All tabs.

<img src="docs/screenshots/strip.png" width="668" alt="The strip: favourites at full size, then Share, opened from All tabs, in light blue with a star to keep it, then All tabs, the pin and Settings" />

<img src="docs/screenshots/all-tabs.png" width="668" alt="All tabs: every tab as a tile in five groups, Now, Info, Tools, Files and System, with a star on each; favourites starred, 12 of 14 on the strip" />

### Set up and Get started
New in 6.2. The first time Notcho opens, a window asks what you'll use it for: files and the clipboard, an AI assistant, talking instead of typing, presenting and screenshots, your phone as a remote, or a tidy computer. Pick any; each gets a page that sets it up right there (turning Dictation on and letting it type, an AI service and its key, pairing your phone), ticking each thing as Notcho sees it done, and lists what to try once it is. **Restore from a backup** brings your settings from another computer instead. After an update that brings something new to set up, the window opens once on what's new. The **Get started** tab keeps what's left to try, each with a button that takes you there and ticked off as you do it, with anything still to set up at the top; **Change** opens the window again, and once everything's done it offers to leave the strip.

### Tours
New in 5.1. The screen dims, a spotlight picks out one thing at a time (the notch, a tab, a button, a setting) and a card says what it does. **What's new** follows an update, once, with what that release added (skip a release and you see both); the notch's own tour and those of some features, such as the Deck's pairing, Notcho Drop and clipboard sharing, are the **Show me** of their steps on Get started (since 6.2; before, they started on their own). Every tour can be shown again from Settings ▸ General ▸ Tours, where **Show tours by themselves** turns off the ones that start on their own. Tours don't run on Wayland, which won't let a window sit over other apps.

### NotchoDeck

<img src="docs/screenshots/deck.png" width="640" alt="NotchoDeck in the notch: a 5 by 3 grid of keys for media, volume, mute, keep awake, a timer, voice notes, the teleprompter and brightness, with Edit and Remote buttons" />

New in 2.0. The **NotchoDeck** tab is a deck of square keys (3 × 2, 5 × 3 or 8 × 4) with up to four dials under them, in the notch, and on any phone or tablet on the same Wi-Fi.

**Keys.** Each key runs one action:
- **Notcho's own controls:** play/pause, next, previous, volume up and down, mute, brightness, dark mode, lock the screen, keep awake (on/off or for a time), a timer (start, add time, pause, cancel), the teleprompter (play, from the top, faster, slower, follow my voice), record a voice note, and open any tab on the notch.
- **Your own:** open a website, open an app or a file (the key wears the app's icon), run a macOS Shortcut, or run a script (zsh on the Mac, PowerShell or batch on Windows, sh on Linux).
- **Live keys:** a key that shows a value, drawn large where its icon would be: a place's temperature, a World Clock city's time, how long until the next meeting (a press joins it once it's about to start), how busy the CPU is, how full memory is and the battery's charge. The timer's and the focus session's keys count down the same way. Each one opens its tab when pressed. The values update every second while the Deck is on screen or Remote is on.
- **Lights:** Philips Hue, Govee, Elgato and Logitech Litra lights, by light, by room or all of them. Keys turn them on, off or over, brighter or dimmer, to any colour or any white, to a light scene of your own, or to a scene from the Hue app; see [Lights](#lights).
- **Snap:** the window in front to a half, a quarter, a third, maximised, centred, back where it was, or to another display; see [Snap](#snap).
- **Multi action:** one key that runs several of the above in order, with a pause after any step you like. Every step is checked before anything runs, so a step that can't run never leaves the others half done.
- **Dark mode and Lock screen:** the system's own light or dark mode (one key switches between them and is lit while it's dark; another sets whichever it says), the same setting presentation mode changes (on macOS, Windows, and GNOME and desktops built on it), and locking the computer now, as the Apple menu's Lock Screen, Windows+L or the desktop's own Lock does (on Linux through `loginctl lock-session`, or `xdg-screensaver lock` without logind). A phone can lock the computer you've walked away from.
- **Folders:** a key that opens another page of keys. Folders nest, and each one's first key is Back.

**Three faces.** Every key and dial has an **Inactive**, **Active** and **Pressed** look, each with its own icon (from Shiny's animated Motion Icons, or a picture or app icon), icon colour, background colour and label. Active shows while the action is on: playing, muted, keeping awake, a timer running, a script still running. Leave a face unset and it falls back sensibly (Active borrows the action's "on" icon and colour, Pressed lightens whatever it was pressed from), so a deck looks good before you touch a colour. A timer key counts down on its own label.

**Dials.** Volume, brightness, a track's position, a timer's length, how long to keep awake, the teleprompter's speed and text size, and a brightness, a warmth and a colour dial for each light, room and all of your lights. Drag the slider (or swipe across the dial on a phone); press it to mute, play/pause, start the timer, or anything else you pick. A dial follows the computer: change the volume with the keys and the dial moves too.

**Jog dials.** New in 6.0. A dial can be an endless wheel rather than a slider, for video and audio editors, timelines and slides: a ribbed thumb wheel in the notch, dragged across or turned with the mouse wheel or the trackpad while the pointer is over it, and on your phone a wheel you spin with your thumb, a light tick at each notch where the phone can vibrate, and a round jog wheel when the phone is on its side and there's room. Each notch is a step in the app in front: **Jog: frames** presses → or ← (a frame in Final Cut Pro, Premiere Pro, DaVinci Resolve and most editors) and a press plays or pauses (Space); **Jog: scroll** scrolls three lines a notch; **Jog: shuttle** is J, K and L, the way editors take them: clockwise plays forward and each notch more doubles the speed (up to 8×), anticlockwise slows, stops and plays backward, and a press stops (K), with the speed showing on the dial; **Jog: slides** goes to the next or previous slide, in Notcho's own slide show while one runs (no permission needed) or with the slide keys' keystrokes otherwise, shows "4 / 12", and a press starts the show, or blacks the screen while it runs. The dial's **Step** is how many frames, lines or slides a notch takes. A fast spin is sent as one turn of several notches, never one request a notch. They press keys as the keystroke keys do, so on a Mac they need Accessibility.

**Arranging.** Click **Edit** on the Deck tab to drag keys onto other slots (or click one, then where it goes). Hold a key over a folder to drop it inside. Settings ▸ Deck has the full editor: grid size and dial count, every key's action and settings, the icon picker, colours for each face, and Move, ← →, Into folder and Up a level for arranging without dragging.

**The starting deck.** A new deck is 8 × 4 with two dials, the volume and the display's brightness. A row each: previous, play/pause, next, quieter, louder, mute, dimmer and brighter; keep awake, a 5 minute timer and cancel, a focus session, record a voice note, Dictation, the teleprompter and Clean the screen; the live keys (the weather, a city's time, the next meeting, CPU and the battery), lights on or off, the menu bar's hidden items and full size; then window snapping to the left and right halves, and two folders. **Presentation** holds presentation mode and the slide keys (above). **Presentation** also gets a **Jog: slides** dial. **More** holds the next keys along, with the **Jog: frames** and **Jog: scroll** dials: more time and pause for the timer, stop focus, paste the last dictation, the teleprompter's follow-my-voice and restart, Clean's keyboard and everything, thirds and the other window layouts, the edge light, every menu bar item, dark mode and Lock screen. Each comes in colours of its own, and a label too long for its key is drawn a little smaller rather than broken. A key this computer can't use (no lights, no Snap) leaves its place empty. A deck you've already changed gets the new keys and dials once, in the empty slots of its Presentation and More folders: nothing is moved or replaced, and a folder you took away isn't put back. **Reset the deck** in Settings ▸ Deck asks first (**Reset every key to the starting deck** or **Keep my deck**), and **Undo the reset** puts back the deck you had until you change it again.

**On your phone (Remote).** Turn on **Remote** in the Deck tab and scan the QR code with your phone's camera, or open the address on the card and type the 6-digit code. The phone pairs once and remembers; there's nothing to install. The same deck shows on the phone, presses run on the computer, and keys and dials stay in sync both ways. Add it to your home screen for a full-screen deck.
- **Only your keys run.** A phone can press the keys and turn the dials on your deck, by id, and nothing else. What a key does, and everything it runs with, comes from the computer. Scripts and Shortcuts are off until you turn them on in Settings ▸ Deck (a restored backup never turns them on).
- **Pairing:** a new code every time Remote turns on, every five minutes and after each pairing, single use, rate-limited, and **Ask before a new phone pairs** puts an Allow / Deny in the notch. Pairing is in Settings ▸ Paired Devices (Web pairing), one place for every feature's phone page: the QR code and code, each paired phone, what it's allowed, and Remove. Only a SHA-256 of each phone's token is kept, in Notcho's database. A paired phone that scans the QR code again keeps its pairing (new in 5.3) rather than being added a second time.
- **Local network only.** Remote listens on your local network (port 47800 unless you change it), turns itself off after an hour with no phone connected (or whenever you like), and an antenna in the closed notch shows whenever it's on.
- **More than one computer.** While Remote is on, each Notcho lists its Deck on the network, and a phone's bar gets a ⇄ button listing the other computers with Remote on. A tap opens that computer's deck on the same page. Each computer asks for its own code the first time. Settings ▸ Deck ▸ **Switch between computers** keeps a computer off the list, and stops it showing the others.
- **HTTPS (optional).** Settings ▸ Deck ▸ **Use HTTPS** serves the deck over HTTPS with a certificate made for your computer and kept in Notcho's database. Plain HTTP on port 47800 then redirects to HTTPS on 47801. Phones warn about the certificate until you trust it: get it from `http://<your computer>:47800/notcho-deck.cer`, then on an iPhone install it (Settings ▸ Profile Downloaded) and turn on full trust (Settings ▸ General ▸ About ▸ Certificate Trust Settings); on Android, install it as a CA certificate. The computer's `.local` name keeps working when its address changes. Every phone page works before the certificate is trusted, once the browser has been told to visit the site anyway: iOS won't open a WebSocket to a certificate it doesn't trust, so a page that can't open one carries on over plain HTTP instead (the hub pages over Shiny.UniversalHubs' Server-Sent Events fallback, served by the Deck at the module's route + `/sse`; Remote and Gamepad over the Deck's own fallback for page sockets, `POST /api/p/{id}/open`, an event stream down from `/stream` and batched frames up to `/send`), and keeps to it for the rest of the visit. Trusting the certificate is still best: live drawing and the Remote's pointer are smoothest over the WebSocket.

**Web pairing.** Settings ▸ Paired Devices is where phones pair, for every feature that has a phone page. It shows the QR code and the code, **Ask before a new phone pairs**, and each phone paired. Under each phone is a switch for everything a page needs it allowed: **Mouse and keyboard** (off for a new phone) for the Remote page, **Draw on the screen** (on for a new phone) for the Draw page, **Control the lights** (on for a new phone, once you have lights) for the Lights page, and whatever else a feature adds. A phone without one can't open that page, and is turned away at once when it's taken away. Removing a phone signs it out, and what it was allowed goes with it. Phones paired before this keep their pairing, and phones given the mouse and keyboard keep that too.

**Phone pages.** New in 5.3. The phone app is a set of pages, and each feature brings its own: **Keys** (the deck), **Remote** and **Gamepad** from the Deck, **Draw** from Draw, the **Prompter** from the Teleprompter and Presentation, **Music** from Now Playing, **Sound**, and **Lights**. The bar along the bottom shows the pages that are on, with **More** when they don't fit, and the phone opens on the page it was last on. Settings ▸ Deck ▸ Phone pages has a switch to hide each feature's page from phones. The whole phone app is dressed in Notcho's colours too: a toasted-brown base that's easy on a dark room, cheese for the main button, green, orange and salsa for what's on, off or wrong, and the nacho hat on the pairing screen, in portrait and landscape.

**Tablets, monitors and foldables.** Each page lays itself out for the room it has, not just for a phone. On a tablet, an unfolded foldable or a monitor the keys grow (and a wide deck flows into fewer, bigger columns on a tablet held upright), the dials sit beside the keys when there's width to spare, and the pages spread out: the Remote's buttons beside its touchpad, Draw's tools beside its pad, Music's artwork beside its controls, Sound's outputs and inputs side by side, and the Prompter's slides as a presenter view, the slide on screen big with the one before and after beside it and your notes in a column of their own. **Split view**: on a wide screen the button by the connection shows two pages side by side, each with its tabs, say the slides and the Remote, and the phone remembers the pair. On a foldable spanned across its fold, or two screens like the Surface Duo, it starts split by itself, one page to each screen and nothing on the hinge; half shut like a laptop, one page sits above the fold and one below. The fold is known only where the browser says where it is (Chrome and Edge on Android); elsewhere, Safari included, a foldable gets the tablet layout for its size. On a wide screen the bar becomes a rail down the side, so the pages keep the screen's height. With a mouse, what can be pressed lights under the pointer.

**Prompter page.** New in 5.3. Two modes: **Script**, the teleprompter's script in big type scrolling with the notch ([Teleprompter](#teleprompter)), and **Slides**, Notcho's own slide show in your hand, with your notes, the slides, how long you've been talking and how long this slide has been up (both pause together), and the controls, and a **Decks** sheet to open or send a deck ([Present a deck](#present-a-deck)). The switch between them shows when both are on, and the page turns to Slides by itself when a show starts.

**Music page.** New in 5.5. What the computer is playing, on your phone: the artwork, the title, artist and album, a scrubber with the time gone and left, and previous, play/pause and next. It follows whichever player Notcho's Now Playing follows (Apple Music or Spotify on a Mac, any app with media controls on Windows, any MPRIS player on Linux), and keeps up when the song changes, is paused or is moved on the computer.

**Draw page.** Draw on the computer's screen with your finger, using your own Draw tools and colours, point with the laser or spotlight, or magnify a spot. The pad is the computer's display in miniature, so a spot on the pad is the same spot on the screen. While Notcho's slide show fills that display, the slide shows behind your finger. **Hold to point** moves the laser as you tilt the phone, so you can look at the screen rather than the phone. Tilting needs the Deck over HTTPS on an iPhone. **Magnify**, after the tools, puts Draw's magnifier where your finger is on the pad, and it goes when you lift; pinch or the zoom buttons zoom it (1.5× to 6×), the lens buttons make it bigger or smaller, and **Pin** leaves it where it is after you lift. It starts from your magnifier tool's zoom and lens, if you've added one, and the phone keeps its own for next time. On a Mac it needs Screen Recording, as the magnifier key does, and until Notcho has it the page says so. Drawings follow each tool's own setting: one that stays until cleared stays until **Clear**, and one that goes when released stays while that tool is picked on the phone. With more than one display, the phone picks which one to draw on, but a running slide show's display always wins. It draws straight onto Draw's overlay, so it never moves the mouse or presses a key, and needs none of the Remote page's permissions. Settings ▸ Draw ▸ **Drawing from phones** turns it off. macOS and Windows; the Windows side hasn't been tried on a PC yet.

**Sound page.** New in 5.5.2. The computer's sound, from your phone: two big buttons mute the microphone and mute the sound, every speaker and microphone is listed with a slider for its level, and a tap makes one the default. It keeps up while it's open, so plugging in headphones or turning the volume down on the computer shows on the phone straight away. A device with no mute of its own is muted by turning it right down, and back up to where it was. CoreAudio on a Mac, the system's audio devices on Windows and `pactl` on Linux; the Windows and Linux sides haven't been tried on real hardware yet.

**Lights page.** Every light Notcho found, from your phone: **All lights** first, then each room, with a card for the whole room and one for each of its lights. Each card has a big switch and a brightness strip; tap its name for its colour (a hue strip, a saturation strip and eight quick colours, where the light takes colour), its white (a strip across that light's own range, from 2700 K on a Litra to 9000 K on a Govee, and the usual whites) and, on a room's card, the scenes you made for it in the Hue app. Dragging sends as you go, about eight times a second and the last value always, and a light that's slow to answer (a Hue room is a request per light) is only ever sent the latest. It keeps up while it's open, reading the lights every 10 seconds, so a key, a dial, presentation mode or the light's own app shows on the phone too. A Litra can't say what it's doing, so its card shows what Notcho last set. Any paired phone may use it until you turn **Control the lights** off for it in Settings ▸ Paired Devices. See [Lights](#lights).

### Presentation
New in 4.0, on NotchoDeck. Getting the computer ready to present, and driving the talk from your phone. Since 5.1 it has a tab of its own, **Presentation**, with the switch, what it did, and every piece to pick (it was a page in Settings before).

- **Presentation mode.** One switch, made of the pieces you pick on the **Presentation** tab: turn on Remote for your phone, set each monitor's resolution, turn on light or dark mode, hide the desktop's icons and the Dock (the taskbar on Windows, the dock or panel on Linux), turn on Focus (Do Not Disturb on GNOME; new in 4.2), turn on your lights (a key light, a room or every light, at a white and a brightness), keep the computer awake with the screen on, open the slide keys in the notch, and let phones use the mouse and keyboard. Start it from that tab, the Deck tab's **Present** button, the deck's key, the Keep Awake tab's **Present** chip or the Teleprompter's bar. Stop it and everything goes back exactly as it was, and only what Notcho changed: icons you'd already hidden stay hidden, and Remote you'd turned on stays on. Everything it did change goes back to its original setting, even if you changed it again during the talk. A resolution a monitor no longer offers, or a monitor that isn't plugged in, is skipped and said on the tab. macOS only lets Shortcuts set a Focus, so on a Mac it runs two shortcuts you make once in the Shortcuts app, **Notcho Focus On** and **Notcho Focus Off**, each with a Set Focus action (the Presentation tab has a button that opens Shortcuts on each). macOS doesn't let apps see whether a Focus is on, so one you'd turned on before the talk is turned off after it too. Windows has no setting an app can change for Do Not Disturb, so it isn't offered there. A quit puts it all back on the way out, and if Notcho is ever stopped mid-talk, it puts things right the next time it starts (a Mac puts the resolution back by itself). Hide desktop icons and Hide the Dock are keys of their own too.
- **Presentation modes.** Keep several, each with its own pieces: a **Talk** (slides, Remote and the slide keys, a clean desktop, Focus, the key light, awake), a **Video call** (the key light, Focus, awake) and a **Recording** (a clean desktop, Do Not Disturb, the lights, awake) are offered to add with one click, or start a **New** one with nothing on, or **Duplicate** one you have. Pick a mode at the top of the Presentation tab (or Settings ▸ Presentation) and the pieces below are that mode's; the tab's switch starts the one picked, and the deck's **Presentation mode** key has a mode of its own to start. The first mode, **Presentation**, is the one you had before, unchanged; it can be renamed but not deleted. One mode runs at a time: while one is on, another can't be picked or started, and a key for another mode stops the one that's on (everything goes back), so the next press starts it. Each monitor's resolution is the same in every mode (each mode says whether to set them), and so is the edge light's look. Modes and their pieces travel with Settings sync, except what's this computer's own (the resolutions, letting phones use the mouse, the mode picked).
- **Slide keys.** Next, Previous, Black screen, Start and End the slide show press the keys PowerPoint, Keynote, Google Slides and PDF viewers all share (→, ←, B, Esc, and ⌘⇧↩ or F5 to start), in whatever app is in front. Each is a preset of **Press keys**, a key that presses any combination you type (`Cmd+Shift+4`), so any of them can be changed. New decks come with a **Presentation** folder holding them all, with presentation mode, the desktop icons, the Dock, keep awake, and since 6.0 the audience view, the invite screen, the next saved poll and the poll's results; Settings ▸ Deck adds it to an existing deck.
- **Remote page.** The Deck's phone app gets a second page, **Remote**: a touchpad (one finger moves, tap clicks, two-finger tap right-clicks, two fingers scroll, tap and drag or touch and hold drags), big Back and Next buttons with Black, Start and End, and a keyboard with a strip of what phones lack (Esc, Tab, the arrows and sticky ⌘/Ctrl, ⌥/Alt, ⇧). It drives the computer's real pointer and keyboard, so it works in any app.
- **Only when you say so.** A paired phone can press keys, nothing more. To use the mouse and keyboard it takes three things: **Let paired phones use the mouse and keyboard** on in Settings ▸ Deck (off by default, never turned on by a restored backup), that phone's own **Mouse and keyboard** switch in Settings ▸ Paired Devices, and the system's Accessibility permission on a Mac. The notch's Deck tab shows which phone is driving, with **Stop**. Buttons a phone was holding are let go the moment it disconnects.

- **Edge light** (new in 5.1). A soft white glow round the edges of the screen that lights your face on a video call or a talk on camera, the way a ring light does, turned on by presentation mode and off again with it, and by nothing else. Pick its brightness (10 to 100%), its warmth (from a cool to a warm white), its width, and the main display or every display, on the Presentation tab, or with Deck keys (brighter, dimmer) and a dial. On a Mac with an Edge Light of its own (macOS 26.2 and later), Notcho's steps aside while the Mac's is showing and comes back when it stops, and the Presentation tab and the Mirror tab have a button to the Mac's Edge Light in Control Center's Video Effects. Clicks go straight through it. Windows leaves it out of screen shares and recordings; a Mac is asked to, but recent macOS may capture it anyway. macOS, Windows and Linux (X11): Wayland lets no app keep a click-through window over the others.
- **Lights.** Presentation mode turns on the lights you pick from Settings ▸ Lights (every light, a room, or one, such as an Elgato Key Light or a Litra) at a white and a brightness, and when it stops puts each back as it was: off, or on at its own brightness in its white or colour. What each was doing is written down before anything changes, so a Notcho that quits mid-talk puts the lights back the next time it starts. A Litra can't say what it's doing, so one Notcho hadn't lit before goes off again afterwards. The row shows once lights are found or a Hue bridge is paired; see [Lights](#lights).
- **Present a deck** (new in 5.3). Notcho shows a .pptx or .ppsx itself, full screen with a presenter window, driven by the slide keys and the phone; see [Present a deck](#present-a-deck).
- **Audience view.** The room follows your slides on their own phones, asks questions and votes in polls, from a code on the screen; see [Audience view](#audience-view).
- **Draw.** Arrows, freehand lines, circles and rectangles over the slides, from keys of your own or the Draw tab; see [Draw](#draw).
- **A clear desktop.** While presentation mode is on, whichever mode, nothing of Notcho's own sits on the screen: the plate, the desktop widgets, Pixel Pals on the desktop and the decorations go, and come back as they were when it stops. Settings isn't changed.

Mouse and keyboard from a phone work on macOS and Windows; on Linux the rest of Presentation does. The slide keys and Press keys need the Accessibility permission on a Mac, and ask for it the first time.

<img src="docs/screenshots/keepawake.png" width="668" alt="Keep Awake tab: off, with Until I stop, 15 and 30 minutes, 1, 2 and 4 hours, and the Present and Screen stays on chips" />

### Present a deck
New in 5.3, on the Presentation tab. Notcho shows a PowerPoint deck itself, no PowerPoint or Keynote needed.

- **Open it.** Drop a .pptx or .ppsx on the notch and pick **Present**, or use **Open deck…** or one of the five recent decks on the Presentation tab. Its card shows the first slide, how many slides there are, and anything the slide renderer can't draw the way PowerPoint does. Opening isn't starting: nothing goes on screen until you press **Start**.
- **Two screens, or more.** **Start** puts the slides full screen on an external display, over the menu bar and the Dock, and the **presenter window** on the other display: the slide that's showing, the next and previous slides, your notes in large type (A− and A+), slide x of y, a timer you can pause and reset, the clock, Back, Next, Black, White and End, and a strip of every slide to jump to.
- **Screens.** The card's **Slides on** row picks where the slides play: **Automatic** (an external display when there is one), or any of the connected displays, each named as the system names it with its size and the built-in one marked, so the projector and a confidence monitor or a second projector all show the slides. **Presenter window** picks its display: Automatic (the built-in one, or another not showing slides), a display of your own, or **None**. A display shows the slides or the presenter window, not both, and the slides always show somewhere: a display that's unplugged falls back to Automatic for its part alone, and with a single display the slides go there. The same choices are in Settings ▸ Deck and on the phone; they're this computer's own, so they're backed up but never synced. Changed during the show, the windows move, open or close at once, on the same slide. The audience view's code, questions and polls go up on every slides display; Draw from the phone draws on the first one picked (or the one Notcho picked).
- **One screen, or a call.** With one display the slides go full screen. Turn **Full screen** off on the card and they go in an ordinary window instead, to share in a call, on the first slides display, with the presenter window beside it (unless it's **None**). Full screen and the screens can be changed during the show.
- **Every key Notcho's.** The keys a clicker sends work: → or Space for the next click, ← to go back, B for black, W for white, a slide number then Return to go there, Esc to end. While a show runs, the Deck's slide keys drive it directly, with no Accessibility needed, and Next shows "4 / 12"; with no show, they press keystrokes as before, so PowerPoint and Keynote still work. **Start the slide show** among presentation mode's pieces (off by default) starts the open or most recent deck with the mode, and ends it with the mode.
- **From your phone.** The Deck phone app's **Prompter** page turns to **Slides** when a show starts, and back to Script when it ends (unless you picked Slides). It shows slide x of y, the timer and the clock, the previous, current and next slides (pictures drawn on the computer; the phone never gets the deck), the next slide's title and your notes in big type, with big **Back** and **Next**, **Black**, **White** and **End**, a strip of every slide to jump to, and pausing or resetting the timer. **Notes on paired phones** (on) in Settings ▸ Deck keeps the notes and pictures off phones when you turn it off.
- **Decks from the phone.** The Slides page's **Decks** sheet opens one of the computer's recent decks (with its first slide and slide count), closes the open one, and sets **Full screen** and the **Screens** (the slides' displays and the presenter window's), live both ways with the card; the timer's sheet has them too during a show. Loading a deck opens its card on the computer, as dropping one does; Start is still its own press. **Decks from paired phones** in Settings ▸ Deck (off until you turn it on, and never turned on by a restore) lets a phone upload a .pptx or .ppsx of up to 250 MB, resumably, so a phone that locks halfway carries on. An upload is checked like any deck before it opens, kept in Notcho's own folder only while it's one of the recent decks, and deleted when it leaves them, when uploads are turned off, or with **Delete phone decks**. Unfinished uploads go after an hour.
- **Nothing in a deck runs.** Decks with macros (.pptm, .ppsm, or macros inside a .pptx) aren't opened, and every deck is checked for its size, ZIP bombs and damage first.
- **Fonts and fidelity.** Carlito, a free font with Calibri's measurements, comes with Notcho, so Calibri decks keep their line breaks on a Mac without Office. Shiny Controls draws the slides, PowerPoint's default template included since 5.4 (titles and text from the slide master, theme-styled shapes, arrowheads, cropped pictures); still, try your deck before the talk.
- macOS and Windows. The Windows show is built but hasn't been tried on a PC yet. Not on Linux.

### Audience view
On the Presentation tab, with Notcho's own slide show. The people in the room follow along on their own phones: the slide on screen, questions for you, and polls, from a code they scan. Nothing to install, no pairing, and nothing of yours but the slide they can already see.

- **Scan to join.** **Start** on the tab's **Audience view** card and the card shows an address and its code. **Code on the slides** (or the Deck's **Audience code on the slides** key) puts the code full size over the slides, with the address under it in large type for anyone typing it in; a click or Esc takes it away (the next Esc ends the show, as ever). The presenter window has a **Code** button too.
- **Invite screen.** **Show invite** on the card puts the invite up big, full screen on screens of its own, with or without a show: a lobby screen as people come in, or the projector before the talk. A large code, "Scan to follow along, ask questions and vote", the address as a big link (the public link while it's open, changing as it opens or closes) and the open deck's name. **Automatic** picks an external display; or pick one or more on the card or in Settings ▸ Presentation ▸ **Invite screen** (this computer's own: backed up, never synced). On a display showing slides it takes their place until it's put away. Esc puts it away (in the show's windows too, without ending the show), as do the card, the Deck's **Show invite on screens** key and the phone's Slides page; it goes when the audience view stops, and showing it turns the audience view on. macOS and Windows; the Windows side hasn't been tried on a PC yet.
- **The slide on their phone.** Whoever opens the address gets a small page in the Deck app's colours, in their phone's language (English, French or Spanish): the slide that's on screen as it changes, slide x of y, and the deck's name. It only ever gets the slide that's showing, drawn on the computer as it looks with every animation played: never your notes, the next slide or the deck, and nothing while the screen is black or white. Slides change on the phones as they change on screen, without a crowd asking every second.
- **Questions.** People type a question, with their name if they like, and it arrives on the card and in the presenter window, in the notes' place at a press of **Questions**. Put one **On the slides** for the room to read while you answer it, mark it **Answered**, or **Dismiss** it. A phone sends one every 15 seconds and five in ten minutes at most, 280 characters each; **Questions** on the card turns them off.
- **Polls.** **New poll…** takes a question and two to six answers. **Open voting** and every phone gets the answers as buttons; each phone votes once, and the results go up live, on the card, in the presenter window and on everyone's phone. **Close voting** keeps the results, and **Results on the slides** puts them up as bars for the room.
- **Polls written before the talk.** Settings ▸ Polls keeps your polls, in the order you'll ask them: **New poll**, a question and up to six answers, and **Up**, **Down**, **Duplicate** and **Delete** for each. They're kept with your settings, backed up and synced to your other computers. During the talk the card lists them under **Saved polls**: click one to load it, ready to open, or **Next poll** for the one after the last you used (after the last, there's no more; a new audience starts from the first). Each starts with no votes, every time, and what you saved never changes. **Save for later** in the New poll form keeps one you made on the spot. On the Deck, **Open a saved poll** (pick which on the key), **Next poll** and **Poll results on the slides** (it closes voting first) turn the audience view on if it's off.
- **Off this network too.** On a conference network that keeps phones apart, or for people watching from elsewhere, **Public link** opens a tunnel (pinggy, as Share's public link, no account needed) to an HTTPS address, and the code uses it while it's open. The free tunnel lasts an hour and shows its own warning page first.
- **Its own server, and only that.** The audience view runs a small web server of its own (port 47920, or another if that's taken), only while it's on, and never at launch; it goes off at quit. It has nothing to do with NotchoDeck's: no pairing, no keys, nothing a phone can press. It serves the page, the slide on screen, questions and votes, each kept short, held to its pace from each phone and each address, and written as text, never as HTML, under a strict content security policy.
- macOS and Windows, where Notcho shows slides itself. The Windows side is built but hasn't been tried on a PC yet.

### Draw
New in 5.5, on the **Draw** tab. Draw on the screen while you present: arrows, freehand lines, circles and rectangles over everything, a slide show and full screen apps too.

- **Hold a key and drag.** Give a tool a key (right ⌥, right ⌘, right Ctrl, right ⇧, fn, F13 to F19 and so on, as Dictation's and Capture's are picked) in Settings ▸ Draw, hold it in any app and drag: an arrow from where you start to where you let go, a freehand line, or a circle or rectangle stretched out by the drag. Hold Shift for arrows kept to 45°, round circles and square rectangles.
- **Or from the notch.** The Draw tab has a button for each tool that's on, in its colour and with its key. Click one and the notch folds away; drag to draw until you right-click, press Esc or click the tool again.
- **Your own tools.** Draw, Circle, Arrow and Rectangle come first, all off until you turn them on in Settings ▸ Draw. Add as many more as you like, a red arrow and a blue one, each with its own colour, line, key and how long its drawings stay: **until the key is let go**, as a pointer, or **until cleared**. Letting go of one tool takes away only what it drew, so what another tool kept stays. Tools you add can be removed; the first four only turned off. What you turn on stays on.
- **Spotlight, magnifier and laser** (new in 5.5.2). Three more kinds of tool, added in Settings ▸ Draw and held on keys of their own: the **spotlight** dims everything but a circle round the pointer, the **magnifier** enlarges what's under it, and the **laser** is a bright dot with a short trail. They show only while the key is held (or from the tab until Esc), clicks go through them, and nothing they show stays. The magnifier needs Screen Recording on a Mac.
- **A magnifier for presenting.** Scroll over the magnifier to zoom (1.5× to 6×) and hold the left ⌥ (left Ctrl on Windows) while scrolling to make the lens bigger or smaller; a small readout shows the zoom, and both are kept for next time. Any pointer tool's key can be set to **press on, press off** instead of held. Pin the lens where it is, still live, while the pointer moves on: a quick tap of a held key, or a long press of a toggled one; the next press picks it up, and Esc puts it away. Clicks always go through it. On Windows the scroll goes to the magnifier only; on a Mac the app under it may scroll too, as macOS lets Notcho see a scroll but not keep it.
- **Ruler.** Another kind of tool to add in Settings ▸ Draw, on a key of its own (held, or pressed on and off): drag from one point to another to measure it. The line has tick marks every round number of pixels, and a readout past its end says how long it is in the display's pixels (and in points on a Retina or scaled display, effective pixels on Windows), the width × height of the box it spans, and its angle. Hold Shift to keep it level or upright. The measurement stays until your next drag, and nothing is left behind once the key is let go or Esc is pressed.
- **Show keys and clicks** (new in 5.5.2). One setting puts each shortcut you press (⇧ ⌘ 4, Ctrl + C) in a pill at the bottom of the screen, and a ring at each click, in screen shares and recordings too. Typing is never shown, only shortcuts and keys like Return, Esc and the arrows.
- **From your phone.** The Deck's Draw page draws with these same tools from a paired phone, and points with the laser as you tilt it; see [NotchoDeck](#notchodeck).
- **Clear.** One Clear, with one key of its own and a button on the tab, takes away everything every tool drew. Esc does too, once drawing has stopped.
- **Seen by everyone, in nobody's way.** Drawings show in screen shares and recordings, so the people on the call see them. Drawing never takes the keyboard or brings Notcho to the front, so the slide show keeps its clicker and arrow keys, and while you're not drawing every click goes through to the app below.
- macOS and Windows. Keys need Accessibility on a Mac; the tab's buttons work without it. The Windows overlay is built but hasn't been tried on a PC yet. Not on Linux, where Wayland lets no app keep a window over the others.

### Snap
On the **Snap** tab. Put other apps' windows where you want them: halves, quarters and thirds of the screen, maximised, centred, back where they were, or on another display.

- **Layouts.** The left, right, top and bottom halves; the four quarters; the left, centre and right thirds and the left and right two thirds; **Maximise** (all of the display but the menu bar and the Dock, or the taskbar); **Almost maximise**, with a little of the desktop showing round it; **Centre**, keeping the window's size; **Restore**, back to the size and place it had before you first snapped it (each window remembered on its own, and a window you've moved by hand since starts afresh from there); and **Next display** and **Previous display**, keeping its layout there, or its place scaled to the other display's size.
- **From the notch.** The Snap tab draws each layout as a little screen with the window's part filled in. Click one and the window in front before the notch opened snaps to it; the notch stays open to try another. The tab says which window that is and which display it's on, with Restore and the displays either side.
- **Shortcuts.** Turn them on in Settings ▸ Snap and every layout has one: ⌃⌥ (Ctrl+Alt on Windows) with the arrows for the halves, U, I, J and K for the quarters, D, F and G for the thirds with E and T for two of them, Return to maximise, = for almost, C to centre, the delete key (Backspace) to restore, and [ and ] for the displays either side. Pick other modifiers for all of them at once (⌃⌥⌘, ⌃⌥⇧ or ⌥⌘), or another key or none for any one. Settings only offers keys no other layout or feature has, and the app in front never sees them. They're off until you turn them on, so nothing is taken from your apps unasked. On Windows, the right Alt key is AltGr on many keyboards (€, @), so shortcuts are held with the left Ctrl and Alt.
- **Dragging.** Pick a key to drag with in Settings ▸ Snap (⌥ or ⌃⌥, Alt or Ctrl+Alt on Windows), hold it and drag anywhere in a window to move it, not just by its title bar. Let go at a display's edge for that half, in a corner for its quarter, or at the top to maximise; a see-through preview shows where it will land as you go, on whichever display the pointer is on. On a Mac, **Title bars too** does the same for windows dragged by their title bars with no key: turn off macOS's own tiling (System Settings ▸ Desktop & Dock) so the two don't both act.
- **Gaps.** Room between windows and round the display's edges, from none to 24 points (6 to start with), the same on every display whatever its scale.
- **On the Deck.** A **Snap the window** key, with the layout picked in the editor, snaps the window in front.
- Some windows won't be resized (a fixed size, or a smallest one): they're moved into place at their own size. Full screen and minimised windows are left alone.
- macOS and Windows. On a Mac, Snap needs Accessibility to move other apps' windows and to hear its shortcuts and drags; the tab and Settings ▸ Snap say so and ask. Windows has its own Snap (⊞ with the arrows, and dragging by the title bar), which keeps working alongside: Notcho's shortcuts use other keys, and its title bar dragging is left to Windows. On some PCs Ctrl+Alt with an arrow turns the screen round, a graphics driver's shortcut: pick other modifiers if yours does. The Windows side is built but hasn't been tried on a PC yet. Not on Linux, where Wayland lets no app move another's windows.

### Lights
Philips Hue, Govee and Elgato lights on your network and Logitech Litra lights on USB, for the Deck and for presentation mode. Notcho talks to them directly, never through any company's cloud. Set them up in Settings ▸ Lights, which sits with Deck and Paired Devices under NotchoDeck and phones.

- **Philips Hue.** Press the button on top of the bridge, then pick it in Settings ▸ Lights (**Find bridges** looks on your network) or type its address. The bridge's key stays on this computer and never goes into a backup.
- **Govee.** Turn on LAN Control for each light in the Govee Home app. **Find lights** looks on your network, and any light it misses can be added by address. An API key from the Govee app is optional. It only brings the names you gave your lights, and the lights are still controlled on your network.
- **Elgato.** Key Light, Key Light Air, Key Light Mini and the Light Strip, over the HTTP API each light serves on your network (port 9123), as Elgato's Control Center does: no account. **Find lights** looks for them by mDNS, and any light it misses can be added by address (Control Center shows it in the light's settings). They're white lights (on, brightness, and a white from about 2900 K to 7000 K); a Light Strip also takes a colour.
- **Logitech Litra.** Litra Glow, Litra Beam and the front of the Litra Beam LX, plugged in by USB, written to directly as G HUB does (the HID reports the open-source litra-rs documents). Plugged in or out, a Litra shows up or goes within 30 seconds, or at once with **Find lights**. On, brightness and a white from 2700 K to 6500 K; the Beam LX's coloured back isn't controlled. A Litra can't be asked what it's doing, so it shows what Notcho last sent it: changed with its own buttons, it's right again from the next key. On Linux it needs a udev rule to be written to: give your user the hidraw devices of vendor `046d`, products `c900`, `c901`, `b901` and `c903` (litra-rs's [`99-litra.rules`](https://github.com/timrogers/litra-rs/blob/main/99-litra.rules) does, for the `video` group), then plug the light in again. macOS and Windows ask for nothing.
- **On the Deck.** Keys turn a light, a room or all of your lights on, off or over (the key shows when they're on), brighter or dimmer by a step, or to any colour (eight swatches, or any #RRGGBB) or any white (four named ones, or any from 2000 K to 6500 K) at a brightness. A **Light scene** key sets them to a look you save in the key: a colour or a white at a brightness, the brightness alone, or off, faded to over up to a minute. A **Hue scene** key recalls a scene you made in the Hue app. Keys saved before keep what they had. Every light, room and all of your lights also get a brightness dial (pressing it turns them on or off) and, where the lights have colour or a white, a warmth dial, and where they have colour, a colour dial round the wheel. A colour key on a white light (an Elgato Key Light, a Litra, a white Hue bulb) turns it on at the key's brightness and leaves its white as it was, and a white past what a light takes is the nearest it can show.
- **On your phone.** The Deck's **Lights** page sets every light, room or all of them by hand: on and off, brightness, colour, white and the Hue app's scenes; see [NotchoDeck](#notchodeck). Govee's LAN Control has no list of its scenes or effects, so they aren't offered.
- **In presentation mode.** Each presentation mode can turn on every light, a room or one light at a white and a brightness, and puts each back as it was when it stops (on the Presentation tab, under **Turn on lights**); see [Presentation](#presentation).
- What each light is doing is checked every 30 seconds, so keys still show correctly after a light is changed in its own app or by a switch. Each light in Settings has a switch for trying it, and says what kind of light it is.
- The Hue and Govee code comes from ShinyTV's light control. It's plain network code, so it runs on macOS, Windows and Linux, as does Elgato's. Litra's USB writing is each system's own: IOKit on macOS, SetupAPI and hid.dll on Windows, hidraw on Linux. None of it has been tried from Notcho on real lights yet, and the Windows side hasn't been tried on a PC.

### Game controllers
New in 5.1, on NotchoDeck. A paired phone as a game controller: the Deck's phone app gets a **Gamepad** page, an on-screen controller (Shiny Controls' gamepad) with two sticks, a D-pad, A, B, X and Y, bumpers, triggers, Start and Back, and the computer turns it into a controller every game sees.

- **Up to four players.** Each phone that opens the page is the lowest free player, 1 to 4, shown on the phone and in Settings ▸ Deck. A fifth is told the controllers are full and joins when one leaves.
- **Windows:** an Xbox 360 controller on [ViGEmBus](https://github.com/nefarius/ViGEmBus/releases/latest), the driver Steam and most games already know (installed once; Settings links to it). x64 and x86 only.
- **Linux:** an Xbox 360 controller made through uinput, which needs access to `/dev/uinput` (Steam's udev rule gives it; Settings shows the rule when it's missing).
- **macOS:** an app can't make a controller on a Mac, so each player's buttons press keys you map in Settings ▸ Deck (player 1's are RetroArch's, player 2 has the other side of the keyboard), which most emulators take. Needs the Accessibility permission.
- **Rumble.** A game's rumble comes back to the phone and buzzes it, the heavy motor stronger than the light one, three seconds at most (Android; iOS doesn't let a page vibrate).
- **Nothing stuck.** However a phone goes (dropped, locked, the page closed, Remote off), its controller is unplugged with every button let go. The screen stays on while the page shows.
- **Only when you say so.** **Let phones be game controllers** is off until you turn it on in Settings ▸ Deck ▸ Game controllers, and a restored backup never turns it on. A controller can only press its own buttons, or on a Mac its player's keys.

### Peek

While collapsed, the notch shows a "wing" either side of the camera. From the left edge round to the right:
- what's playing: the artwork, and bars in the artwork's colour (flat when paused);
- any music buttons you've turned on (previous, play/pause, next);
- any system readings you've turned on (CPU, GPU, memory, network, disk);
- a game's live score, with both logos: turn on **Score of a picked game** in Settings, then pick the game with **Show on notch** on its page in the Sports tab. It shows while the game is on and comes off when it's over;
- a cup while Keep Awake is on;
- an antenna while NotchoDeck's Remote is on, green once a phone is connected;
- who's on your share (new in 3.0, turn on **Who's on your share**): how many people, and while files are moving, how fast and which way;
- a Whisper model downloading: how far it's got, or that it's paused or being verified. It's always shown while one downloads, and clicking it opens Settings ▸ Dictation (Settings ▸ Speech to Text on Linux, which has no Dictation);
- a badge while a device mirroring over AirPlay is recording, or a connection code is waiting (new in 4.0);
- last, at the right edge: a running timer, a meeting starting in the next 15 minutes, or the weather where you are, in that order.

A new install starts with what's playing, the memory in use and the battery (and the recordings and the teleprompter while they run); one from before 6.0.1 keeps what it showed.

They're split across the camera so the two wings come out as even as they can, so one side never gets crowded while the other sits empty. With nothing to show, the notch disappears into the camera housing.

The music buttons are there when **Click the notch to open it** is on (Settings ▸ Notch). With hovering, the notch would open before you could reach them. Clicking a button never opens the notch, and skipping to the next song doesn't pop Now Playing open.

### Notcho Plate
New in 5.0. A bar of tiles docked along an edge of the screen: the bottom, above the Dock (the taskbar on Windows), unless you move it to the top or a side. Turned on in Settings ▸ Plate. It shows what the closed notch shows, with room to say more: the artwork with the title, artist and buttons; the weather with its high and low and the next few hours; a game's score with the clock; CPU, GPU, memory, network and disk as a value and a sparkline of the last minute; a stock with its day; the battery, the volume, a recording with **Stop**, builds, unread, tasks, the tray and the share. The plate's own tiles are **Keep Awake** (click to turn it on or off), **Timer or meeting** (a running timer, else a meeting in the next hour), a **Clock**, and **Tab shortcuts** (your strip's favourites as icons). Its list is its own, picked and ordered in Settings ▸ Plate, apart from the notch's.

Click a tile and its tab's desktop widget opens above it (below it, or beside it, on another edge); click anywhere else and it's put away, or drag it off by its header to keep it on the desktop, where its pin can keep it over your windows. Tabs that can't be widgets open in the notch.

- **Edge:** the bottom, the top, the left or the right of the screen. At the bottom or the top the tiles run across; on the left or the right they stack down, each as wide as the widest. It's centred along its edge, clear of the menu bar, the Dock and the taskbar.
- **Position:** above the Dock, or at the edge on another side (always there), revealed (comes out when the pointer rests on its edge, with show and hide delays), or floating (drag it by its grip; remembered per display).
- **Windows:** **Keep clear** (the default) reserves the plate's band, as the taskbar does, so windows stop short of it. On Windows it's an app bar on the plate's edge; on a Mac, where apps can't reserve space, Notcho moves other apps' windows out of the band, which needs the Accessibility permission (until it's allowed, the plate is on top). **Always on top** floats over windows; **Behind apps** sits on the desktop under them.
- Small, Medium or Large, any of the notch's colours or frosted glass, tile backgrounds on or off, on the display you pick, and out of the way of full-screen apps.

macOS and Windows; not on Linux.

### Now Playing
Artwork, title, a scrubber and previous/play/next for Apple Music and Spotify, on a card tinted with the artwork's colour. Skipping keeps a playing song playing.

<img src="docs/screenshots/media.png" width="668" alt="Now Playing tab" />

### Weather
Like the iOS widget: the conditions now, the next twelve hours, and the week. Each day's low-to-high bar sits on the week's range, and today's bar has a dot at the current temperature. It works from where you are, or any cities you add in Settings; switch between them with ‹ ›. With more than one place, **Your places** (new in 5.5.2) lists them all under the forecast, each with its conditions, the temperature now and today's high and low, kept up to date; click one to see its forecast. Temperatures are °C or °F, automatic by region: change it in Settings, or tap the temperature to flip it. **Both** (new in 5.5.2) shows your region's unit first and the other beside it, 21°C · 70°F, on the tab, the closed notch and the plate.

<img src="docs/screenshots/weather.png" width="668" alt="Weather tab with hourly and 7-day forecast" />

### Sports
Like Apple Sports. Follow your leagues (NFL, NBA, MLB, NHL, WNBA, MLS, NWSL, the Premier League, LaLiga, Bundesliga, Serie A, Ligue 1, the Champions League and college football and basketball) and pick your teams in Settings, or turn leagues on and off from the edit button after the chips in the tab itself. Each league's chip carries its logo. To add a team in Settings, start typing its name: suggestions from the leagues you follow come up with their logos, and a team is only added by picking one, so it's always a team ESPN knows. Chips across the top switch between **My Teams** and each league; step through the days with ‹ ›. Each game is a card with both logos, the score, and the clock in red while it's on, the final, or the start time and network before.

Click a game for its line score, the team stats side by side on bars split in the teams' colours, and each side's leaders. **Standings** shows a league's table by conference or division, with your teams picked out. Click a team (in the standings or on a game) for its recent results and its next games, and use the star there to add it to My Teams. On a day none of your teams play, My Teams shows when each plays next.

### News
Headlines from the networks you pick: CBC, CTV, Global News, CNN, Fox News, NBC News, CBS News, NPR, BBC News, The Guardian and Al Jazeera. Choose the networks and the categories you want (Top Stories, World, Canada, U.S., U.K., Politics, Business, Technology, Science, Health, Sports, Arts & Entertainment and Opinion) in Settings ▸ News. Each category is a chip across the top of the tab, with that category's stories from every network you picked that covers it, newest first: the network, how long ago, the headline and a line of summary. Click a story to open it on the network's own site in your browser.

CNN stopped updating its own RSS feeds in 2023, so its headlines come through a Google News search of cnn.com, and only for the categories that search keeps current (Top Stories, World, Politics and Sports).

### RSS
Any feeds you follow: a blog, a podcast, a site's news. Add them in Settings ▸ News by pasting the feed's address, or just the site's (`daringfireball.net` works): Notcho finds the feed a site advertises. With more than one feed there's an **All** chip, then a chip per feed. RSS 2.0, RSS 1.0 and Atom feeds all work. Clicking a story opens it in your browser.

### Social
Posts from the Bluesky and X accounts you follow, filed under categories of your own (Tech, Friends, News…). Add accounts in Settings ▸ Social: pick the network, type the handle (`@someone`, `someone.bsky.social`, or the profile's address) and a category. Each category is a chip, after **All**. Every post shows who wrote it, how long ago, the text, and its replies, reposts and likes; a click opens it on the network's site. Bluesky's public API needs no account. X has no free way to read posts, so X accounts need a bearer token from an X developer account on a plan that allows reading, kept in Notcho's database and in a backup only encrypted with a password. LinkedIn has no API for reading feeds, so it isn't offered. Settings links to Bluesky's search and to the X Developer Portal, where the token is made.

### Code
Your repositories on GitHub, GitLab (gitlab.com or your own server), Azure DevOps and Gitea / Forgejo (Codeberg or your own). Add accounts in Settings ▸ Code: a GitHub user or organisation, a GitLab group or project, an Azure DevOps organisation/project, or a Gitea user or organisation. A chip per account (after **All**), and **Issues / PRs / Builds** beside them:
- **Issues** and **PRs**: the open ones, most recently updated first, with the repository and number, the author, comments and labels. Azure DevOps' issues are its open work items.
- **Builds**: CI history, newest first - GitHub Actions, GitLab pipelines, Azure Pipelines and Gitea / Forgejo Actions - each with its status (succeeded, failed, running, queued, cancelled), branch, how long it took and who started it. For a user or organisation, the runs come from its six most recently active repositories. While a run is going it's checked every minute.

Tokens are optional except for Azure DevOps, which reads nothing without one; they're kept in Notcho's database and go in a backup only encrypted with a password. Settings ▸ Code shows each server with its accounts and its token together, and **Add an account** asks for the service, the account and a token in one place (only when the server has none yet), with **Create a token** opening the page where you make one, scopes filled in on GitHub and GitLab.

### Stocks
A row per symbol: today's line against yesterday's close, the price and the day's change in green or red. Add symbols in Settings ▸ Stocks (which links to Yahoo Finance's symbol lookup) by symbol as Yahoo Finance writes it (`AAPL`, `SHOP.TO`, `^GSPC`, `BTC-USD`, `CAD=X`) or by a company's name, and put them in order. The S&P 500, Dow and Nasdaq until you change them. A click opens the symbol on Yahoo Finance.

### Contacts (macOS)
Your contacts, through Shiny.Contacts: favourites and a chip per letter, and a search typed into the popup (by name, company, email or number). A contact opens on its numbers, emails and addresses, each a click from a call, a message, an email, a map or the clipboard. Star the people you reach most. The [Assistant](#assistant) can look people up for you too, and add or change them once you allow it. Shiny.Contacts has no Windows or Linux implementation, so the tab is macOS only.

### Phone Sync
New in 5.1. This computer's contacts and calendars, served to the Contacts and Calendar apps on a phone (or macOS, Thunderbird, or DAVx5 on Android) over CardDAV and CalDAV, on your own network. Turn on **ContactDAV** in Settings ▸ Contacts, **CalendarDAV** in Settings ▸ Calendar, or both, then **Add device**: it gets a user name and a password of its own, shown once with the steps for an iPhone and for Android. Remove a device and only that one stops.

- **One server, one list of devices.** ContactDAV and CalendarDAV share the server, its port and its devices: a device added on either page syncs both, and both pages show the same devices. Contacts and calendar access are asked for at the top of the same pages.

- **Both ways.** A contact or event added, changed or deleted on the phone is changed on the computer, unless you turn **Let devices make changes** off; read-only calendars stay read-only.
- **Calendars** sync from 90 days back to a year ahead, one per calendar on the computer. A repeating event comes through as each of its days, which can be changed one at a time; a new repeating event made on the phone is refused rather than saved as one day.
- **HTTPS only**, with the same certificate as NotchoDeck's Remote, since the password goes with every request. Only a hash of each password is kept, in Notcho's database.
- Contacts on macOS; calendars on macOS and Windows.

### File Tray
Drop files onto the notch to shelve them (or onto **Convert**, beside the tray as you drag, to send them to the Converter). Copy them back out (⌘V in Finder pastes them), AirDrop them, reveal or open them, or clear the tray. Files that move or are deleted drop off on their own. Photos from the mirror and voice notes can be put here too.

- **Select some of them.** **Select** over the files turns a click on a file into picking it (a tick in its corner) rather than opening it, with **All**, **None** and **Done** beside how many are picked. Copy, Send to…, AirDrop, Share link, Reveal and Remove then take only the files picked. Without it they take every file, and each file keeps its own buttons and right-click menu for itself alone (Select is there too, to start picking from that file).
- **Share link.** Shares the files (the ones picked, or all of them, or one from its own button or menu) with a link, through [Share](#share): Share starts if it wasn't on and opens on the address as a QR code, ready to scan.
- **Drag it taller.** Two rows of files show at the tray's own size, and the rest scroll. With more than that, the panel's handle appears: drag it down and the tray shows more rows, a whole row at a time, up to every file.

<img src="docs/screenshots/tray.png" width="668" alt="File Tray tab" />

### Notcho Drop
New in 5.0. AirDrop between Notchos: send files from the tray to another Notcho on the same network, a Mac to a Windows PC, a Linux box to a Mac, any pair. Click **Send to…** on the tray (or on a file's menu) and pick a computer from the ones found nearby; the other side's notch opens with what's coming and **Accept**, **Always accept** or **Decline**. Both sides see the progress (a bar, the amount, the speed and the time left), and the sender can cancel.

- **Trusted computers:** **Always accept** trusts the computer that sent it, and from then on its files come in without asking, like AirDrop between your own devices. Trust is kept by the computer's certificate, never its name, so another machine can't pass itself off as one you trust. Settings ▸ Drop lists them, with Remove. A computer paired in Settings ▸ Computers (see [Notcho pairing](#notcho-pairing)) with **Notcho Drop** on for it counts as trusted too, even with **Receive from** set to Trusted only.
- **Receive from** Everyone (you're asked each time), Trusted only, or Off, which stops listening and leaves this computer out of everyone's list. Other Notchos see it by the name you give it, the computer's own by default.
- **Where files go:** Downloads, or a folder you pick, under a free name if one's taken, and into the tray. Folders are sent whole and unpacked on arrival. A file that came from another computer is marked as downloaded, so macOS still checks an app before it opens (and Windows its Mark of the Web).
- Over HTTPS, found with mDNS (`_notchodrop._tcp`). Notcho has to be open on both computers. macOS, Windows and Linux.

### Notcho pairing
Your computers with Notcho, paired once, for everything they do together. Settings ▸ Computers lists the Notchos on your network: choose **Show a code to pair** on one, and type its six digits beside its name on the other (a code works once, for five minutes, and a few wrong tries replace it). Then each paired computer has a switch for each thing the two do together, and **Remove**, which removes this computer on the other one too.

- **Clipboard** (on for a new computer): what you copy is ready to paste on the other. See [Clipboard](#clipboard).
- **Notcho Drop** (on for a new computer): files it sends from its tray are taken without asking, as from a trusted machine. See [Notcho Drop](#notcho-drop).
- **Settings sync** (off for a new computer, as it changes this one's settings). See [Settings sync](#settings-sync).

One list, whatever the feature: a feature never pairs computers of its own. Phones and browsers pair separately, in Settings ▸ Paired Devices ([Web pairing](#notchodeck)). The two computers talk over HTTPS on the local network, each showing its own certificate (Notcho Drop's, so a computer is one machine to the others), found with mDNS (`_notcholink._tcp`, port 47952 or the next free one). A message for a feature is taken only from a paired computer with that feature on at both ends. **Pair with my other computers** at the top turns it all off: nothing is advertised or listened for. macOS, Windows and Linux.

Computers paired for clipboard sharing before Notcho pairing carry on as paired computers, with the clipboard on. An older Notcho can't share a clipboard with an updated one, or pair with it, until it's updated too.

### Settings sync
Your settings the same on each of your computers: change the weather's places, the strip, a Deck layout or the snippets on one, and the others follow a moment later. Turn **Settings sync** on for a computer in Settings ▸ Computers, at both ends; the chips it covers are listed under **Settings sync** on the same page, each with a switch, all on to start with, so one you'd rather keep to each computer stays put.

- **What travels:** every chip's settings, and your keys and tokens (an API key, an account's token), over the paired computers' own encrypted link.
- **What never does:** what fits only this computer, its displays and windows (the notch's size and place, the panel's height, the plate's edge and size, widgets on the desktop), its ports, devices and folders, what it serves to phones, and its pairings and their secrets. Each computer keeps its own identity and certificates.
- **The last change wins**, setting by setting, by when it was made (a clock that never runs backwards, ties settled the same way on both), so two computers changing different settings both keep their change. A computer that was off or away catches up when it's back on the network.
- If one computer has a newer Notcho whose settings for a chip this one can't read yet, that chip waits, and Settings ▸ Computers says so until this one is updated.
- **Not a backup:** Backup and Restore (Settings ▸ General) is a file, at one moment, that you put back yourself; sync is live, between computers you've paired. Restoring a backup counts as the latest change, so it reaches your other computers too.

### System
CPU, GPU and memory as rings, a chart of the last 24 seconds of CPU, and network and disk rates, updated once a second while the tab is open.

New in 4.0, side by side under them: **Drives**, each with its free space on a bar (up to six; drives coming and going show up straight away), and a **Speed test**. Click **Test speed** and Shiny's gauge revs with the readings as it measures download and upload in megabits a second, then latency and jitter, against Cloudflare's speed test. The last result stays on the gauge with when it was taken.

<img src="docs/screenshots/stats.png" width="668" alt="System tab: CPU, GPU and memory rings, the CPU chart, network and disk rates, then Macintosh HD with 1.2 TB free of 2.0 TB beside a speed test gauge at 440 Mbps download, 185 Mbps upload and 34 ms latency" />

### Processes
The ten busiest of your own processes, sorted by name, CPU, memory, disk or network (click a heading to sort by it, and again to reverse it), updated once a second while the tab is open. The cross at the end of a row force quits it: the first click asks, the second kills it.

<img src="docs/screenshots/processes.png" width="668" alt="Processes tab" />

### Menu Bar (macOS)
New in 5.4. A tidy menu bar, run from the notch. Turn on **Hide menu bar items** (on the Menu Bar tab or in Settings ▸ Menu Bar) and Notcho puts an arrow in the menu bar. Click it to show what's hidden, then ⌘-drag the items you don't need left of it; click it again, or wait, and they're gone. ⌘-drag an item past the faint line beyond the arrow and it stays hidden until you ⌥-click the arrow to show everything. Right-click the arrow for its menu.

The **Menu Bar** tab lists every item, hidden or not, as it looks in the menu bar, in **Hidden**, **Always hidden** and **In the menu bar**. Click one to open it: a hidden item is shown just long enough for its menu, then hidden again. On a MacBook with a notch that's every item macOS has had no room for, one click away.

Hidden items hide again after 10 seconds (5 to 60, or never), but not while one of their menus is open or the pointer is in the menu bar. Settings also offers a key (right ⌥, right ⌘, fn, F13 to F19 and so on) whose tap shows and hides them, and the **Space between items** macOS leaves (apps opened afterwards use it; log out to see it everywhere). NotchoDeck has keys to show hidden items and to show everything.

**Look**: Settings ▸ Menu Bar can also colour the menu bar. **Glass** wraps the app's menus and the status items in a capsule of macOS's own Liquid Glass each, and the capsules follow the menus as you switch apps. **Clear** has no colour at all: your wallpaper is drawn over the menu bar's backdrop, so the menu bar looks see-through (the wallpaper as it is on screen with Screen Recording allowed, its picture file without). There's also one colour or a gradient across the bar, any tint and opacity, four shapes (**Fit** round what's there, **Split** either side of the notch, **Rounded**, **Full**), a border and a shadow, and presets: Clear, Glass, Black (the notch disappears into the menu bar), Midnight, Aurora, Sunset, Nacho, Graphite, Frost, Paper and Peach. macOS picks the menu bar's text colour from your wallpaper, whatever's behind it, so Settings says which it is now, puts the presets that suit it first, and warns when your colours would make the text hard to read. Look needs no permission; Fit measures the menus through Accessibility, and is Split without it.

macOS 27 drew status items into the menu bar itself, so Notcho finds and opens them through Accessibility, and hides them by having its divider take exactly the room left of it, so macOS drops what doesn't fit (its own **«** chevron then lists them too). Quitting Notcho shows everything again.

### Display
New in 4.0. Every connected monitor on a card of its own: its name, resolution and refresh rate, sliders for **brightness** and **contrast**, and its resolutions as chips (a Retina display's "looks like" sizes, as System Settings shows them, with the default starred). External monitors are changed over DDC/CI, the way their own buttons do it; Apple's Studio Display and Pro Display XDR, and the built-in screen, through macOS itself. A monitor that doesn't answer says so where its slider would be.

A new resolution is a trial: a banner asks **Keep 1512 × 982?** and counts down 15 seconds, then goes back by itself unless you press **Keep**, so a mode a monitor can't show never strands you. The panel stays open while it counts down, wherever the pointer goes.

**Virtual displays** (new in 4.2, macOS for now). **Add a Virtual Display** makes a display that isn't there, at 1280 × 720, 1920 × 1080, 2560 × 1440 or 3840 × 2160, or 1920 × 1080 HiDPI (drawn at 3840 × 2160, as a Retina display is). macOS treats it like a monitor plugged in, so arrange it, drag apps onto it, or send it to Sidecar or AirPlay. **Show in Window** shows it live in a window of its own: share that one window in Zoom or Teams and the call sees a clean desktop at the size you picked, whatever your real monitors are (it needs Screen Recording, as Capture does). Its card changes its size, keeps the window on top, or removes it. Virtual displays go when Notcho quits, and come back when it starts while **Bring Back at Start** is on, each size of each one where you last arranged it.

On Windows, external monitors use DDC/CI through the Monitor Configuration API and resolutions through Windows' own display settings API. On Linux, DDC/CI needs `ddcutil` (and access to the I2C buses), and resolutions are changed with `xrandr` on X11; on Wayland the tab points you to the desktop's own settings.

<img src="docs/screenshots/display.png" width="668" alt="Display tab: the built-in Retina display at 1800 × 1169 and 120 Hz, a brightness slider, a note that built-in displays have no contrast control, and its looks-like sizes as chips" />

### Clean
On the **Clean** tab. Wipe the keyboard, the screen or the trackpad without typing into something or clicking on it. Pick one of three big buttons and the notch folds away:

- **Keyboard.** Every key is blocked, the media, volume and brightness keys too, while the screen and the pointer work as usual. A small pill at the top of the screen says the keyboard's off, counts down, and has a **Finish** button.
- **Screen.** Every display goes black, over a slide show and full screen apps too, so smudges and dust show, and the keys are blocked. A faint countdown and "Hold Esc for 3 seconds to finish" sit in the middle, dim enough not to matter.
- **Everything.** Screen, and the mouse and trackpad too: clicks, moving, scrolling and gestures.
- **How long.** 30 seconds, 1, 2 or 5 minutes, on the tab and in Settings ▸ Clean; a minute to start with.
- **Finishing.** It ends by itself when the time's up. To finish early, hold **Esc** on its own for 3 seconds (the overlay fills as you hold; any other key pressed with it starts the hold over, so a cloth across the keyboard never ends it), press **Finish** in Keyboard mode, or press the clean's key on NotchoDeck, as the phone's keys still work. It can never get stuck: 5 minutes is the most it can be set to, and the blocking itself stops a few seconds after the time's up even if Notcho stops answering. Quitting Notcho ends it too.
- **What can't be blocked.** The power button and Touch ID, and anything the system keeps for itself: on a Mac, the login window, and keys while a password field has Secure Input on may get through; on Windows, Ctrl+Alt+Del, keys meant for an app run as administrator, and some precision touchpad and touchscreen gestures the shell handles itself.
- NotchoDeck has a key for each mode: **Clean the keyboard**, **Clean the screen** and **Clean everything**. Pressed again (any of them), it finishes.
- macOS and Windows. On a Mac it needs Accessibility, as Dictation's key does; the tab and Settings ▸ Clean ask for it. The Windows version is built but hasn't been tried on a PC yet. Not on Linux.

### Tidy
On the **Tidy** tab. Disk space back from what can be made again, without a cleaner app that guesses. It measures only when you press **Scan** (then **Scan again**, beside how long ago the last scan was), never by itself, and lists everything it found, grouped, each with its size and a tick. Tick what you want (it's remembered; .NET's build output, DerivedData and temp files to start with), press **Clean**, and a confirmation lists every ticked row with its size and the total: nothing is deleted until you press **Delete** there, every time. It's deleted for good, not put in the Trash, since it's all made again. After a clean the rows cleaned show as emptied, without measuring again; **Scan again** measures afresh.

- **Projects.** Build output beside its project's file, in the folders in Settings ▸ Tidy (until you add or remove one, the usual places for code in your home folder: `~/dev`, `~/Developer`, `~/Projects`, `~/source/repos`, `~/src`, `~/code`, `~/repos`, `~/git`, `~/GitHub`, `~/Documents/GitHub`): .NET's `bin` and `obj` beside a `.csproj`, `.fsproj` or `.vbproj`; `node_modules` beside a `package.json`; Rust's `target` beside a `Cargo.toml`; Gradle and Android's `build` and `.gradle` beside a `build.gradle`; and on a Mac, `build` beside an `.xcodeproj`. A `bin` of scripts or a `build` of sources with no project beside it stays. Projects built in the last week are left alone, as they'd only be built again; Settings makes that a day, a month, or none.
- **Xcode** (Mac). DerivedData; device support (iOS, watchOS, tvOS, visionOS), copied again from a device when it's next plugged in; simulator caches and logs; SwiftUI previews; and simulators whose runtime is gone, deleted by `xcrun simctl delete unavailable` so Xcode's list stays right. Archives are never offered: they hold what reads a release's crash reports.
- **Developer caches.** NuGet's packages and downloads, npm, Yarn, pnpm, Bun, pip, Gradle (and its wrapper downloads), Maven, Cargo, Go's modules and build cache, Homebrew and CocoaPods, each where its tool keeps it on that system (and where `NUGET_PACKAGES`, `npm_config_cache`, `GRADLE_USER_HOME`, `CARGO_HOME`, `GOMODCACHE`, `GOCACHE` or `XDG_CACHE_HOME` move it). Each downloads again when it's next needed, so the next build is slower. Maven's includes what you `mvn install`ed yourself.
- **System.** Temporary files; the Trash (Linux's, Windows' Recycle Bin on every drive; on a Mac, Finder empties it when asked, as the Trash can't be read without Full Disk Access, so its size shows as —); crash reports (Mac and Windows); old logs (Mac); and app caches (Mac and Linux). Temp files, logs and app caches only go once untouched for a week, so nothing an app is using now; every other row's folder inside the caches folder is left to that row.
- **Folders to ignore.** Settings ▸ Tidy ▸ **Folders to ignore**: Tidy never touches them. Nothing in one is searched for projects or offered to clean, nor any folder holding one (cleaning it would take the ignored folder along), whichever row it would be in: a project whose build you keep, a cache or a folder in temp you'd rather keep.
- **Automatic cleaning.** Settings ▸ Tidy ▸ **Automatic cleaning** sets up as many cleans as you like, each with the rows it cleans (the tab's, chosen as chips; it starts from what's ticked) and how often: every day, week or month. A clean that's due runs by itself once the computer is idle: nobody has used the keyboard or mouse for 10 minutes, the processor has been under a quarter busy for the last five minutes, and it isn't on its battery (where the time since input can't be read, on a Linux desktop other than GNOME, the processor alone decides). It measures only its own rows, cleans without asking and keeps every rule the tab's clean does; a Trash that can't be measured (a Mac's, without Full Disk Access) is left, as emptying it through Finder can ask for permission. Each clean shows when it last ran and what it freed, can be turned off, and has **Run now**; the tab says when one ran and what it freed. They're kept on this computer: backed up, never synced.
- **Safe by design.** Only rows that are there and hold something are listed. Links are never followed, not when searching, measuring or deleting: only the link itself goes. Hidden folders and `node_modules` aren't searched for projects, and Notcho's own folder is never offered. Empty files are left in temp, logs and caches, as a live socket or pipe (a tmux session's) looks like one. What ages out is measured again just before it's deleted, so nothing touched since the scan goes, and a project in a folder no longer looked in (or ignored since) is left, however old the scan. A file in use (Windows) or another user's is left, and the tab says how many.
- macOS, Windows and Linux: it's plain file work. The Windows version is built but hasn't been tried on a PC yet.

### In Use
On the **In Use** tab, or drop anything on the notch's **Who has it open?**. It shows which programs have a file, a folder or a disk open. On Windows, that's what stops a file being deleted, renamed or moved ("the file is open in another program"). On a Mac or Linux, a file can be deleted while it's open, so what this mostly finds is what stops a disk being ejected ("the disk wasn't ejected because one or more programs may be using it").

- **Disks.** The tab lists the disks that can be ejected (plugged in, disk images, network shares), each with **Who has it open?** and **Eject**. If an eject fails, the tab says so and lists what has the disk open.
- **Files and folders.** Drop them on the notch, or press **File…** or **Folder…** on the tab. A folder covers everything in it. Dropping a disk's icon checks the whole disk and offers to eject it.
- **What has it.** One row per program: its name (an app's as the Dock or Task Manager shows it), the first thing it has open and how many more, or **Working in it** for a terminal whose current folder is on the disk (quitting what runs in it isn't enough; it has to leave the folder). **Quit** asks the program to quit as its own Quit would, so it can ask to save; the cross force quits it (the first click asks, the second kills it). The list is checked again a moment later, and **Eject** appears once nothing has the disk open.
- **How.** macOS asks `lsof` about the paths themselves (a fraction of a second); Linux reads `/proc`; Windows asks the Restart Manager, which installers and Explorer use, about files only, so a folder is checked through its first 1,000 files. On a Mac or Linux only your own programs can be seen without admin rights; the system's own can hold a disk too, and the tab says so. Ejecting is the Mac's and Linux's (through `udisksctl`); on Windows, eject from Explorer.
- The Windows version is built but hasn't been tried on a PC yet; nor has the Linux one.

### Hosts
On the **Hosts** tab. The hosts file (`/etc/hosts` on macOS and Linux, `%SystemRoot%\System32\drivers\etc\hosts` on Windows) without a text editor run as root. The tab lists every entry, a row each with its names, its address and its comment, ticked when it's on: tap one to turn it off or on again, then **Save**. An entry that's off is commented out in the file, as you'd do by hand, and turning it back on gives back the very line it was. Adding, editing and removing are in Settings ▸ Hosts, which has the room to type an address and names and to show what's wrong with each field; the notch is for flipping entries and saving.

- **Nothing lost.** The file is read and written back byte for byte: comments, blank lines, the order, each line's own ending (Windows' CRLF stays CRLF), its encoding and byte order mark, and lines it doesn't understand all go back exactly as they were. Only the lines you changed are written anew.
- **The system's own entries** (localhost, broadcasthost, `::1` and the IPv6 names, and Debian's `127.0.1.1` line for the computer's name) are shown, locked: they can't be turned off, edited or removed, and can't be added again.
- **Checked before it's written.** Addresses as hosts files take them: IPv4 in four decimal parts (not `127.1`, `0x7f.0.0.1` or `010.0.0.1`, which the system's own parser lets through) and IPv6 (with a zone, as in macOS's `fe80::1%lo0`, but no brackets). Names by RFC 1123: letters, digits and hyphens, each part between dots 1 to 63 characters and not starting or ending with a hyphen, 253 in all. Each problem shows on its row and under its field, and nothing is written while an entry you changed has one. A name that goes to two different addresses (of the same kind, so `localhost` on `127.0.0.1` and `::1` is fine) is warned about, as only the first is used. A line that was already wrong in the file, and you didn't touch, is shown but kept as it was.
- **Saving asks for an administrator.** On a Mac, the system's password prompt (`do shell script … with administrator privileges`); on Windows, UAC's consent prompt for an elevated copy; on Linux, `pkexec`'s. Asked once per save: in the same step the file as it was is kept as `hosts.notcho-backup` beside it, the new one copied over it (keeping its owner and permissions), and the DNS cache flushed (`dscacheutil -flushcache` and `killall -HUP mDNSResponder` on a Mac, `ipconfig /flushdns` on Windows, `resolvectl flush-caches` where Linux has systemd-resolved; Settings can turn that off). Reading needs no rights.
- **Undo.** Settings ▸ Hosts ▸ **Put the backup back** restores the file before the last save, after asking; the file it replaces becomes the backup, so a restore can be undone the same way. **Revert** drops changes not yet saved.
- **Another editor's change is never written over.** The file is watched: changed by another app while nothing waits to be saved here, it's simply read again; with changes waiting, the tab and Settings say so and offer **Reload**, and Save is refused. The privileged step itself checks the file is still what was read before copying, so a change in the last moment is caught too.
- macOS, Windows and Linux. The Windows and Linux versions are built but haven't been tried on a PC or a Linux desktop yet. Windows Defender may flag a hosts file that sends well-known sites elsewhere.

### Assistant
On the **Assistant** tab. Chat with an AI that can use the rest of Notcho: your contacts and your calendar to start with, as each chip offers its tools. The tab lists your conversations, newest first; open one and it's a chat (Shiny's AgentView), where replies stream in, the tools it uses show as cards, and it can draw small screens of its own (A2UI) when a list or a choice says it better than words. The square and pencil starts a new conversation, and the arrow goes back to the list. Conversations are kept on this computer and given a title once they're under way.

- **Several services at once.** Settings ▸ Assistant adds any number: **OpenAI**, **Anthropic Claude**, **GitHub Copilot**, **xAI Grok**, **Meta Muse**, **Google Gemini**, **Mistral**, **OpenRouter**, **Azure OpenAI**, **Ollama** and **LM Studio** (models on this computer), or **Other** for anything that speaks OpenAI's API. Each has its model (with the service's own list to pick from) and its API key; Copilot signs in with GitHub instead (a code to enter on GitHub's page, which Notcho copies for you), and needs a Copilot subscription. One answers at a time: pick it in Settings or with the chips at the top of the tab.
- **Keys sync.** API keys and the GitHub sign-in are secrets: they go to your other computers with Settings sync, encrypted, and into a backup only with its password.
- **Tools.** Each chip's tools are on or off in Settings ▸ Assistant ▸ Tools, and only read until you turn on **Allow changes** for that chip (adding, moving or deleting events or contacts). The Assistant is also told to confirm before it deletes or changes anything. Tools need the chip's own permission (Contacts, Calendars); without it they're left out and Settings says why.
- **Files.** Give it pictures, PDFs and text files (notes, code, data) to look at with your next message: drop them on the notch (straight onto the tab while it's open, or **Ask the Assistant** among the drop targets), or click the paperclip for **Choose files…**, the File Tray's files, your latest screenshots (Notcho's captures and the system's own) or **Take a selfie**, which opens the Mirror and brings the photo back. They wait above the conversation, each with an ✕, until you send; the message shows them, and they're kept with the conversation. HEIC and big photos are made smaller to send (macOS); folders, videos and archives are turned away with a note why. Up to eight at a time, 20 MB each.
- **Memory.** The Assistant can note things you tell it, to remember them in later conversations. Settings ▸ Assistant ▸ Memory lists every note, to forget one or all of them.
- **Talk to it** (Settings ▸ Assistant ▸ Voice). Press a key anywhere (right ⌥, ⌘, ⌃ or ⇧, fn, F13 to F19): the notch opens on the Assistant and listens, what you say goes into the open conversation (or a new one), and the reply is read aloud as it shows. Pressing the key again while it's reading, or saying "stop", stops it; Esc too. It hears with the engine in Settings ▸ Speech, as Dictation does. **It can be on with Dictation**, each on its own key: the key pressed last has the microphone, so pressing Dictation's quiets the Assistant (the reply still shows) until its key is pressed again, and pressing the Assistant's while dictating types what was said first. On a Mac the key needs Accessibility, as Dictation's does.
- macOS, Windows and Linux; talking to it is macOS and Windows (Linux has no key to watch). The Windows and Linux versions are built but haven't been tried on a PC or a Linux desktop yet.

### Capture
Screenshots and screen recordings, without another app. New in 4.0, it's Notcho's own, replacing the shortcuts into macshot. Pick **Screenshot** or **Record** (and for a recording, a **Movie** or a **GIF**), then click **Area**, **Window** or **Screen**: for an area the screen dims and you drag out a rectangle, its size beside it; for a window, the one under the pointer lights up and a click takes it, as ⇧⌘4 then Space does. Esc calls either off. A pick stays highlighted, everything around it dimmed, until you click it to take it (click outside it to pick again). An area screenshot freezes the screen as it starts, as ⇧⌘4 and the Snipping Tool can: every display is pictured at that moment and you drag out the area on the picture, so a video, a menu or a tooltip stays put, and the shot is cut from it at the display's full resolution. Text from an area does the same. A recording, or a screenshot with a delay, always picks on the live screen, and Settings ▸ Capture ▸ **Freeze the screen** turns it off for screenshots too. The notch folds away first, and Notcho's own windows are left out of the capture altogether, so nothing of the notch is ever in the shot.

Options sit under the tiles: the pointer in or out, the computer's sound and the microphone for a movie (the microphone from macOS 15), a 3, 5 or 10 second delay, and which display when there's more than one. A recording gets small floating controls beside what it's recording, which stays outlined: **Record** and **Cancel**, then **Stop** and the time. They float over everything and never take the focus, so you can keep working while it records, and like the outline they're left out of the recording. The closed notch shows a red dot and the time too; click the dot, the floating **Stop**, or **Stop** on the tab, to finish. A GIF is recorded as a movie and made into a GIF when it stops, at 15 frames a second and no wider than 960 pixels, with fewer frames and a smaller size for a longer clip, so the file stays a sensible size.

**Screenshot key** (new in 5.2). Settings ▸ Capture picks a key that takes a screenshot from any app, the way Dictation's key works: right ⌥, ⌘, ⌃ or ⇧, fn, or F13 to F19 (right Alt, Windows, Ctrl or Shift, or F13 to F19 on Windows). Tap it for an area screenshot, or choose a window, the whole screen, or a recording of an area that the next tap stops. Holding it with another key (right ⌘ C) is a shortcut and takes nothing, and Dictation's key isn't offered. Off until you pick one; on a Mac it needs Accessibility, as Dictation does. macOS and Windows.

**Text and Colour** (new in 5.5.2). Beside Screenshot and Record: **Text** reads the words in an area you drag out, in reading order (columns side by side become one line), copies them, and offers to **Translate** them on the Translation tab. **Colour** turns the pointer into a picker: click any pixel on any display and its colour is copied as hex, RGB or HSL (Settings ▸ Capture picks which), and kept with the last few as swatches on the tab, a click copying one again. Both need Screen Recording on a Mac, as screenshots do.

Captures are saved where macOS saves its own screenshots (`defaults read com.apple.screencapture location`, else the Desktop), or a folder you choose on the tab, named as macOS names its own. The latest are listed with thumbnails: copy one (a screenshot as a picture, ready to paste), show it in Finder, open it, put it in the File Tray, or **Convert** it, which hands it to the Converter to shrink or turn into another format. The first capture asks for Screen Recording permission; until it's on, the tab says where to turn it on.

<img src="docs/screenshots/capture.png" width="668" alt="Capture tab: Screenshot or Record, no delay, then Area, Window and Screen tiles, the Pointer option, Desktop as where captures go, and the recent captures" />

On Windows an area is dragged out the same way, on any monitor, frozen too, but windows are picked from a list, and recordings have no sound (Windows.Graphics.Capture records pictures only). It also records only whole displays, so an area's recording takes a moment after Stop to be cropped. On Linux the desktop's own dialog picks the screen, window or area, and freezes the screen or not as it does; recording needs xdg-desktop-portal with GStreamer's PipeWire plugin, or ffmpeg on X11. GIFs need ffmpeg on both.

### AirPlay
New in 4.0, macOS only for now. Mirror the screen of an iPhone, iPad or Mac to Notcho, with no app on the device: on the device, open Control Centre, choose **Screen Mirroring**, then pick Notcho. Each device gets its own window outside the notch, sized to the picture's shape. It follows the device as it rotates, and several devices can mirror at once.

- **Keep on top** floats the window over other windows, full-screen apps included, on every Space. Size it with **Fit Screen**, **Half** or **Actual Pixels**, or drag it to any size.
- **Screenshot** saves the device's screen as a PNG at the device's full resolution, in one click, into the Capture folder beside Notcho's own captures.
- **Record**, with sound, two ways. **Original** writes the device's own video untouched: full quality, almost no CPU, and a new file when the device rotates. **Canvas** fits every picture onto a fixed size (16:9, 9:16, 1:1 or 720p) in the colour you pick (black, white, grey, or green for keying), so it's one file however the device turns.
- **Sound.** The device's sound plays on the Mac, following the device's volume.
- **Connection code** (optional). A device has to type the 4-digit code Notcho shows in the notch before it can mirror. It's asked once: a device that has typed it connects straight away after that. Since 4.2 this works with iPhones and iPads, which pair with the code the way they do with an Apple TV.
- **Speaker** (new in 4.2). Pick Notcho as a Mac's sound output and its sound plays on this Mac, with no window.
- **Turn Off** on the AirPlay tab stops the receiver and lets every device go, without a trip to Settings (new in 4.2).
- **Resolution** offered to devices: 720p, 1080p, 1440p, or 4K (H.265).

The AirPlay tab lists the devices, with screenshot, record, keep on top, size and disconnect. Changing the name, resolution or code in Settings doesn't drop the devices already connected, and a device that sleeps or leaves the network is let go after half a minute, so it gets its window back when it reconnects rather than a second one. The closed notch shows a badge while a device records or a code is waiting, Deck keys take a screenshot, record, or keep on top for the latest device, and Settings ▸ AirPlay has the rest.

Video from apps that use Apple's DRM (the TV app, Netflix and the like) shows black, as it does on every third-party receiver.

### Mirror
Your camera as a mirror, flipped the way a mirror is. Step through looks (Mono, Noir, Sepia, Vivid, Chrome and more), pick the camera when you have more than one, and take a photo: it's saved to `Pictures/Notcho` with the look applied, and dropped in the File Tray. When the [Assistant](#assistant) asks for a selfie, a banner says so, and the photo goes back to it instead. Brightness works on the camera itself for a USB webcam, so Teams and browsers see it too; on the built-in camera it brightens the mirror only, and the slider says which. The camera only runs while the tab is open.

<img src="docs/screenshots/mirror.png" width="668" alt="Mirror tab (the camera picture is blurred here)" />

### Voice Notes
Record a note with one click, with the time and a level meter while it runs, from whichever microphone you pick. A slider sets the microphone's input level (the system's own, the same as in its sound settings). The latest notes are listed to play, put in the tray, reveal or delete; the bin asks first, turning into **Delete** and **Keep**. The panel stays open while you record.

New in 4.0, notes are transcribed as you speak: the words appear under the timer while you record, and are saved beside the note as a text file of the same name, which goes wherever the note goes. Each note shows its transcript, with Copy. The **Transcribe** chip turns it off.

Transcription uses the speech to text picked in Settings ▸ Dictation (Settings ▸ Speech to Text on Linux, which has no Dictation): the computer's own recognizer, or Whisper. With Whisper, the words appear a phrase at a time while you record, and the finished note is then transcribed from its file, which reads it best. Whisper transcribes notes on every platform, Windows and Linux included, and notes recorded before can be transcribed from the file too (on a Mac, Apple's recognizer can do that as well). With Whisper picked but its model not downloaded yet, the tab says so, with the download's progress while there is one, and a button to Settings. With Apple's recognizer picked and Dictation off on a Mac, the tab says that too, with a shortcut to Settings ▸ Speech to Text.

<img src="docs/screenshots/notes.png" width="668" alt="Voice Notes tab: the record button, the MacBook Pro Microphone, its input level slider, and the Transcribe chip" />

### Tasks
A to-do list. Check a task off and it's struck through, then cleared away a day later on its own. New tasks are typed into a quick entry popup over whatever app you're in (the notch never takes the keyboard): Return adds one and clears the box for the next.

<img src="docs/screenshots/tasks.png" width="668" alt="Tasks tab" />

### Clipboard
What you've copied lately, newest first, as a carousel of cards that scrolls sideways a page at a time (new in 4.0). Text shows a few lines; links, colours and file paths get a look of their own, and pictures you copy are kept too, each card showing a thumbnail. Chips across the top show **All**, or only **Images**, **Files** or **Text**. Click a card to put it back on the clipboard, ready to paste. Pin the ones you reuse to keep them first and out of reach of Clear; up to 50 others are kept. Pictures are kept as files of their own, the same picture copied twice once. Copies a password manager marks as concealed are never recorded (nor passwords copied from the Passwords tab).

**Clipboard sharing** (new in 5.1): text and pictures you copy go to your other computers, and theirs come here, ready to paste, in the history with the name of the computer they came from. Pair the computers in Settings ▸ Computers ([Notcho pairing](#notcho-pairing)), where each has a **Clipboard** switch, on for a new one. Both need Notcho open and the same network; files aren't shared. Computers paired for clipboard sharing before carry on, with the clipboard on; an older Notcho can't share with an updated one until it's updated too.

**Snippets** (new in 5.5.2). Text you paste often (a signature, an address, a canned reply), under **Snippets** on the Clipboard tab: click one to copy it, or paste it straight into the app in front. Write them in Settings ▸ Snippets, with placeholders filled in as they go in: `{date}` and `{time}` (or `{date:yyyy-MM-dd}`), `{clipboard}`, and `{cursor}` for where the caret ends up. Give one an abbreviation and turn on **text expansion**, and typing the abbreviation in any app swaps it for the snippet, straight away or after a space or punctuation. To spot one, Notcho keeps only the last few characters you type, in memory, never saved, logged or sent; on a Mac password fields are skipped, on Windows only classic password boxes are. Expansion needs Accessibility on a Mac. The Deck has a key to paste a snippet.

<img src="docs/screenshots/clipboard.png" width="668" alt="Clipboard tab" />

### Calendar
The rest of today and tomorrow, from every calendar you have.

**Join** (new in 5.5.2). A meeting with a Zoom, Microsoft Teams, Google Meet, Webex, Slack huddle, Chime, GoTo, Jitsi, Whereby or Around link in its invite gets a **Join** button: on the Calendar tab's events, on the meeting about to start at the closed notch (where the notch opens on a click) and on the plate. The meeting stays there with its Join for five minutes after it starts, for whoever's late. Zoom meetings open straight in the Zoom app when it's installed. Turn it off in Settings ▸ Calendar.

**Focus during meetings** (new in 5.5.2). Settings ▸ Calendar can turn Focus on while a meeting with a meeting link is on, and off when it ends. On a Mac it runs two shortcuts you make once in the Shortcuts app, "Notcho Focus On" and "Notcho Focus Off", the same two presentation mode and the Timer use; Settings has a button to make each. On Linux it's GNOME's Do Not Disturb. Whoever still needs Focus (a talk, a work session) keeps it on.

**Ask the Assistant.** The [Assistant](#assistant) can read your calendars ("what's on Thursday?", "when am I free this week?"), and add, move or delete events once you turn on **Allow changes** for Calendar in Settings ▸ Assistant.

<img src="docs/screenshots/calendar.png" width="668" alt="Calendar tab" />

### Timer
A ring that drains as the countdown runs, presets from 1 to 45 minutes, plus +1 min, pause and cancel. The countdown shows in the peek, and the notch chimes and opens for a few seconds when it ends.

**Focus sessions** (new in 5.5.2). Switch the tab from **Countdown** to **Focus** for work and breaks in turn: 25 minutes of work, a 5 minute break, and a 15 minute break after every 4, all changeable in Settings ▸ Timer, along with whether the next phase starts on its own. Focus (Do Not Disturb) can come on while you work, and the tab keeps today's sessions and minutes. The Deck has keys to start, skip and stop a session.

<img src="docs/screenshots/timer.png" width="668" alt="Timer tab" />

### World Clock
New in 5.5.2, on the **World Clock** tab. Your own time first, then the cities you pick, each with its time, how far it is from yours, whether it's another day there, and the sun or the moon for whether it's day. Drag the slider to plan a meeting: every city's clock follows, green in working hours and orange outside them. The first cities are on the plate's World clock tile. Settings ▸ World Clock finds any of 335 cities, or any time zone by name, and moves them up and down the list; nothing is fetched, it's all the computer's own time zones.

**Hear the time.** Click the speaker beside a city in Settings ▸ World Clock and its time is spoken aloud ("It's 9:00 PM in Tokyo"), on the hour, every half hour or every quarter hour, on that city's own clock, so a city half an hour off yours is announced on its own hour. One city at a time, as several would mostly talk over each other. Quiet at night (10 PM to 7 AM your time) unless you turn that off, and never over something already being read aloud. Mac and Windows, in the system's voice.

### Keep Awake
Stops the computer going to sleep, or the screen going dark, while you're away from the keyboard, the way Amphetamine and Caffeine do. Keep it awake until you stop it, or for 15 minutes to 4 hours, with +15 min to stretch a session that's running. Click the ring to switch it on or off. The screen stays on too unless you turn that off, and changing it applies straight away. A cup shows on the closed notch while it's on. Settings can start it whenever Notcho opens. Closing the lid or choosing Sleep still sleeps the computer: only sleep from sitting idle is held off.

### Pixel Pals
A little 8-bit scene to glance at, there to take your mind off things. Its characters get on with their day by your computer's clock. Pick the scene in Settings ▸ Pixel Pals or on its tab:
- **Notcho:** Notcho's own party. A Day of the Dead skeleton in the nacho sombrero dances, presses keys on a NotchoDeck, spins records on the decks with the speaker thumping, draws on an easel with Draw's pen (a squiggle and an arrow, kept until the next drawing) and plays bat and ball on the TV, then takes a siesta in the small hours. A nacho chip wanders about, dances, follows the skeleton and dips itself in the salsa. The wall is the icon's teal sunburst under papel picado, with a cactus and a marigold, and the Shiny logo in neon is the clock on the wall: its ring the face, hands that tell the real time, its yellow ball going round with the seconds and its sparkle twinkling, a tube flickering now and then. Marigold petals drift down, and confetti bursts now and then, more often while it dances.
- **Room:** someone works at the desk by day, reads in the evening, waters the plant in the morning and sleeps at night, the lamp going off when they do. A cat naps on the rug, sits on the window sill and goes after the odd mouse. The window shows the sky by the hour, and the clock on the wall shows the real time.
- **Town:** someone walks their dog, a neighbour sits on the bench and waters the planter, and pigeons peck at the pavement. Buses and cars go by, birds fly overhead, and now and then there's a shower or a balloon someone let go of. The windows and street lamps light up after dark.
- **Campsite:** a camper fishes in the pond by day, sits by the fire and toasts marshmallows in the evening, and sleeps in the tent at night. A frog croaks on the bank. Fish leap, ducks paddle across, and there are butterflies by day and fireflies and shooting stars at night.
- **Christmas:** offered only in December, the Notcho room decked out. The cactus is a Christmas tree with a star, blinking lights and presents, the papel picado a string of blinking lights, the skeleton's sombrero red and white and the nacho chip in a Santa hat. It snows, and Santa's sleigh crosses the top of the room now and then. Picked in December, it goes back to the Notcho scene once December's over and comes back the next December.

Click a character and it hops with a heart; click anywhere else and the nearest one comes to look. Besides its tab, Settings can put it on the desktop in one of three ways:
- **Widget:** a card behind your windows, wherever you drag it.
- **Strip:** a band along the bottom of the main display, behind your windows.
- **Panel:** a card that floats over your windows, wherever you drag it.

The pin on the card's header switches between the two: pinned, it's the floating panel, over your windows; unpinned, the widget, behind them.

The scene is drawn small or large (each pixel two, three or four points), and only while it shows. Where it sits and how big it is stay with each computer; the scene you picked syncs.

### Decorations
The screen dressed up for the time of year, or all year if you like, from the **Decorations** tab or Settings ▸ Decorations. The tab shows a still of the theme on a small screen, what's up and why, and puts them up, picks the theme, the lights' motion and throws confetti; the gear opens the rest in Settings. Off to start with. **Through the year** puts up the right one on its own and takes it down again: Holiday lights in December, New Year's on the 31st and the 1st, Winter's icicles in January and February, Hearts for the week to Valentine's Day, Spooky in October, Notcho's own on 6 November, and Party on a birthday you give it. Leave any out. **All year** keeps one up.
- **Holiday:** a string of coloured bulbs on a green wire, holly in the corners, snow falling on the desktop. Classic, warm white or candy cane bulbs.
- **Notcho:** melted cheese dripping down the edge, jalapeño slices in it, nacho chips piled in the corners and the odd chip falling.
- **New Year:** gold and silver lights, confetti falling, and a burst of it at midnight.
- **Spooky:** orange, purple and green bulbs, cobwebs with their spiders in the corners, leaves falling.
- **Winter:** icicles that glisten and a ridge of snow, and snow falling.
- **Hearts:** a string of hanging hearts, and hearts falling.
- **Party:** bunting, party poppers in the corners, confetti.

Lights twinkle, chase or stay lit, and the look is smooth or 8-bit. The notch dresses up too (fur and a bobble, cheese, tinsel, candy corn, a cap of snow, hearts, sprinkles), and confetti bursts when a timer ends or the year turns (**Try it** shows you). Along the top, the bottom, both, or all round; on the desktop behind your windows, or **Always on top** over them; on the main display or every one; small, medium or large. They're left out of screen shares and recordings unless you say otherwise, step aside for presentation mode and full-screen apps, and hold still with Reduce Motion, Low Power Mode or Battery Saver, and on battery if you like.

They're made to cost nothing you'd notice: each picture is drawn once, the edges are windows only as deep as what hangs in them, never the whole screen, and only what changes is drawn again. The bulbs change only as often as they blink (eight times a second for a twinkle, never when they're steady) and what falls moves twenty times a second (fifteen on Windows), never at the display's full rate; nothing that can't be seen is touched, so it all stops while windows cover it, the screen's locked or the display's asleep. On a Mac, twinkling lights and snow together cost Notcho about half a percent of one core. Deck keys turn them on or off, change the theme and throw confetti. macOS, Windows and Linux (X11, without falling pieces); the Windows side is built but hasn't been tried on a PC yet. Under Wayland only the notch dresses up: Wayland lets no app keep a click-through window over the others. Where they hang, how big and over or behind your windows stay with each computer; the rest syncs.

### Calculator
A pocket calculator, clicked rather than typed: × and ÷ go before + and −, and it works in decimals, so 0.1 + 0.2 is 0.3. Recent sums are kept beside the keypad; click one to bring its answer back. The copy button puts the number on the clipboard without thousands separators, so it pastes anywhere. Settings can turn off digit grouping or the history, or copy every answer as you press =.

<img src="docs/screenshots/calculator.png" width="668" alt="Calculator tab" />

### Units
New in 2.1. Unit conversion, with [UnitsNet](https://github.com/angularsen/UnitsNet) doing the arithmetic: length, mass, temperature, volume, area, speed, time, data, energy, power, pressure, angle, fuel economy and frequency, each with its everyday units rather than all of UnitsNet's thousands. Type a number on the keypad (the notch never takes the keyboard) and it shows in every other unit at once. Click a result to carry on from there in that unit, and copy any of them with its abbreviation. The quantity, unit and number are remembered.

<img src="docs/screenshots/units.png" width="668" alt="Units tab: Length chosen, 50 meters typed, shown as millimeters, centimeters, kilometers, inches and feet beside a keypad" />

### Converter
New in 2.1. Drop files on the notch and pick **Convert** (or drop them on the Converter tab while it's open). Notcho works out what each file really is from its contents, not just its name, and offers every format this computer can turn it into:

- **Pictures:** JPEG, PNG, WebP, GIF, BMP, ICO, HEIC and AVIF, with a size to scale down to (2048, 1280 or 640 px). HEIC and AVIF use macOS's own ImageIO.
- **Documents:** Word, Excel, CSV, HTML, PDF, Markdown and plain text, each into the others it makes sense as.
- **Movies:** MP4, MOV, M4V, MKV, AVI and WebM, at the original size, 1080p, 720p or 480p, or as a smaller copy in the same format. macOS converts MP4, MOV and M4V with AVFoundation; MKV, AVI and WebM need [ffmpeg](https://ffmpeg.org) installed (`brew install ffmpeg`).
- **GIFs:** a movie can become an animated GIF, and an animated GIF a smaller GIF or an MP4 a fraction of its size. The quality sets a GIF's frame rate (15, 12 or 10 a second, fewer for a long clip). macOS does it with ImageIO; elsewhere it needs ffmpeg.

New in 4.0, under the formats:

- **Size:** a chip that steps through the sizes that make it smaller: 2048, 1280 or 640 px, or 75%, 50% or 25% of the original for a picture; 1080p, 720p or 480p, or a share of the original, for a movie.
- **Quality:** High, Medium or Low, for the formats that give up detail to be smaller (JPEG, WebP, HEIC, AVIF and movies). Done, the file says how big it came out against the original: "1.2 MB, 73% smaller".
- **Metadata:** what a file carries, and whether it records where it was taken (in orange when it does). Keep it, **Remove location**, **Remove all** (camera, dates, location, author, comments; a picture keeps its orientation and colour profile), or **Edit** the title, author, description, copyright and date. Pick **(same)** as the format to change only the metadata: the file is rewritten in its own format without being re-encoded, so nothing is lost.

Screenshots and recordings from the Capture tab land here with its **Convert** button.

The converted file is saved beside the original (or in Downloads, if that folder can't be written to), and never over anything: a name that's taken becomes `name (2)`. Movies show how far along they are and roughly how long is left. Done, a file can be opened, revealed in Finder or put in the File Tray.

<img src="docs/screenshots/converter.png" width="668" alt="Converter tab: Team offsite.png ready to become JPEG, WebP, BMP, ICO, HEIC, a resized PNG or PNG (same), with Original size, High quality, and Keep, Remove all or Edit for its metadata" />

### Share
New in 3.0. Share a folder with the phones and computers on your network, or with anyone, anywhere, through a public link. Pick the folder, choose **Read only** or **Read & write**, and press **Start sharing**. Before sharing, the tab is a short form (Share, Access, Code) with one button; while sharing, it's what to give someone: what's shared and how with **Stop sharing**, **This network** or **Public link**, that address with its copy button, the code, and **Copy invitation**.

- **A page of its own.** Whoever opens the address gets a page to browse the folder, download files and, when you allow it, upload, make folders and delete. Drop files anywhere on the page to upload them. New in 5.2 it's dressed as Notcho, crema by day and a dark plate at night to match their device, with the nacho hat, a string of papel picado, and links along the bottom to Notcho's website, the download, the source, Shiny and ShinySoft. Nothing to install, and nothing loaded from anywhere else. New in 5.3, placeholder rows hold the folder's place while it loads, so a big folder shows its shape straight away.
- **An access code, not a password.** The code is on by default: eight letters and digits, like `K7QM-3XPA`, typed once into the entry page. It's checked in constant time, tried at most five times a minute from one address, and a new code signs everyone out. Turn it off and anyone with the address can open the folder.
- **Resumes both ways.** Downloads support ranges, so a browser can resume one that stopped. Uploads go over [tus](https://tus.io) in chunks: a dropped connection, a pause, even reloading the page and picking the same file again, and it carries on from the last byte that arrived. Unfinished uploads wait outside the shared folder until they're whole, and an upload never replaces a file: a name that's taken becomes `name (2)`.
- **Your network, or a public link.** On your network it's served over HTTPS with the same certificate as NotchoDeck's Remote. **Public link** opens a tunnel (pinggy, no account needed) to an HTTPS address anyone can reach, for up to 60 minutes while you're sharing (the free tunnel's limit): choose **Public link** over **This network** and it opens, choose **This network** again and it closes. Visitors see the tunnel service's own warning page before your share, so the invitation tells them to continue past it, and while the link is open the tab's activity says how many minutes it has left.
- **See who's there.** The tab shows every transfer with its progress, speed and time left, and every request since sharing started: who opened it, browsed where, downloaded or uploaded what, and who was turned away, each with the address it came from (through the public link, the address the tunnel saw). New in 5.2 the log keeps up to 10,000 requests and draws only the rows in view, **Clear** empties it, and dragging the panel taller gives it more room. Turn on **Who's on your share** in Settings ▸ Notch and the closed notch shows it too.
- **Or just a few files.** **Files**, beside **Folder**, shares a set of files instead: the ones picked in the [File Tray](#file-tray) with **Share link**, files dropped on the notch's **Share** target, or files added on the tab with **Add files…**. They're served from where they are, nothing copied, read only, with the same address, code, HTTPS and public link as the folder. The page lists them with their sizes, each to download (a folder among them comes as a zip of what's in it), and **Download all** gets every one as a single zip, written as it downloads rather than built first. The tab lists them over the activity, each with a button to take it off the share; a file that's moved or deleted just drops off the page. One is shared at a time, the folder or the files, and switching is one click that applies at once: the folder can be open for writing while a set never is, and handing someone a few files shouldn't also hand them the folder you shared last week. The set is kept for next time (it's this computer's paths, so it's never backed up or synced), but sharing still never starts on its own. Only the files in the set can be reached: the page asks for each by a random id, never a path, and nothing in the folder answers while the files are shared.
- **A QR code.** The QR button beside **Copy invitation** shows the address (the public link while it's open) as a QR code in the activity's place, for a phone to scan.
- **Copy a ready-made invitation.** **Copy invitation** puts a message on the clipboard, in every language Notcho speaks (new in 5.3) (yours first, then English, French or Spanish, each under its name, for whoever receives it), with the address, the code (if there is one), what they can do and, on your network, a word about the certificate warning their browser may show the first time. The copy button in the address's field copies that address alone, and the key beside **Copy invitation** (while the code is on) copies the code alone.

<img src="docs/screenshots/share.png" width="668" alt="Share tab: sharing Holiday Photos read and write over HTTPS with an access code, a movie uploading at 2.6 MB/s with 10 seconds left, a photo downloaded, and the requests so far" />

<img src="docs/screenshots/share-web-entry.png" width="240" alt="The share's entry page asking for the access code" /> <img src="docs/screenshots/share-web.png" width="420" alt="The share's page in a browser: the Day 1 folder of Holiday Photos with download and delete buttons, New folder and Upload" />

<img src="docs/screenshots/share-peek.png" width="632" alt="The closed notch showing a download from the share at 2.7 MB/s" />

### Passwords
New in 3.0. A random password from the system's secure generator, made to your rules: a length from 4 to 128, and for uppercase, lowercase, digits and symbols, each on or off with **at least** or **exactly** so many. Set every kind to exactly and the length follows (exactly 6 digits and nothing else is a PIN). Leave out look-alikes (I l 1 O 0), or click **Exclude…** and click the characters you never want. Digits and symbols are coloured so the password reads back easily, and a strength meter shows how many bits it's worth. **Copy** marks it concealed, so clipboard managers, Notcho's own Clipboard tab included, leave it out. Your rules are remembered; passwords never are.

<img src="docs/screenshots/passwords.png" width="668" alt="Passwords tab: a 21-character password, very strong at 136 bits, with the length and at-least rules for each kind of character" />

### Translation
New in 4.0. Type or paste text in one language and read it in another. On a Mac you type right in the notch, in the text's own card, with the translation appearing beside it as you pause (the one place the notch takes the keyboard). On Windows and Linux, **Type…** opens a small window to type or paste into instead. **Paste** takes whatever's on the clipboard and translates it straight away. Pick the languages from a grid of 32 (the source can be **Detect language**), and swap them with the arrows, which also turns the translation into the text to translate back. **Copy** puts the translation on the clipboard. On macOS and Windows each side has a speaker button that reads it aloud in a voice for its language (Linux has no speech engine, so there are no speaker buttons there). **Speak** lets you say the text instead of typing it, with the speech to text picked in Settings ▸ Speech to Text, on Linux too with Whisper. With Dictation off on a Mac, the tab offers Whisper instead, which doesn't need it. The pair of languages is remembered; the text isn't.

Without any setup it translates with [MyMemory](https://mymemory.translated.net), which needs no account and gives each network a free allowance of about 5,000 characters a day. Save a [DeepL API](https://www.deepl.com/pro-api) key in Settings ▸ Translation (the free plan is 500,000 characters a month) and DeepL translates instead, except for the few languages it doesn't have, which still go to MyMemory. Either way the text you translate is sent to that service, and the tab says which; nothing else is sent, and nothing is kept. It translates when you pause, not on every key, and the same text isn't sent twice.

<img src="docs/screenshots/translation.png" width="668" alt="Translation tab: English (detected) to Spanish, a sentence about the quarterly review and its Spanish translation, with Paste, Speak, Copy and Listen, sent to MyMemory" />

### Post
New in 4.1. Write a social media post once and copy it for each network. Chips along the top pick **X**, **Bluesky**, **LinkedIn**, **Facebook** or **Discord**, each showing the post's length as that network counts it out of the most it takes: X weighs every link at 23 characters and most characters outside Latin scripts (CJK, emoji) at 2, out of 280; Bluesky counts what reads as one character, out of 300; LinkedIn (3,000), Facebook (63,206) and Discord (2,000, the limit without Nitro) count code points. A chip goes red with how far over the post is.

The post is written on the left, and on the right is the post as the chosen network needs it, with **Copy** to paste it there. On a Mac you type right in the notch, as in Translation; on Windows and Linux, **Type…** opens a small window with a chip per person that adds them where the cursor is. **Paste** makes the newest text on the clipboard the post, and **Mention** swaps the cards for your people, a click adding one. The post is kept until you clear it, even when Notcho restarts.

To mention someone, type @ and their alias (`@Jon`). On X and Bluesky that becomes their handle (a bare Bluesky username is taken as theirs on bsky.social). On Discord it's their username, or `<@id>` when you give their user ID, which links wherever it's sent. LinkedIn and Facebook only tag someone picked from their own list as you type, so there it becomes the name they go by, and the tab reminds you to type @ before each one once it's pasted. Where nothing is set for a network, it's their name. An @ that isn't one of your people, or is inside an email address, is left as typed.

People are kept in Settings ▸ Post: a name, an alias (taken from the first name unless you give one), and for each network their handle or the name they use there. For X and Bluesky you can paste their profile link and the handle is taken from it; for Discord, a discord.com/users link gives the user ID. People go into a backup with the rest of your settings.

Nothing is posted from Notcho, and it needs no account or key on any network: it writes the text, and you paste it.

### Speech to Text
New in 4.0. Everything that listens (voice notes, Translation's **Speak**, the Teleprompter following your voice) uses one engine, picked in Settings ▸ Dictation (Settings ▸ Speech to Text on Linux, which has no Dictation) and switched straight away, no restart:

- **Apple** on a Mac, or **Windows** on Windows: the computer's own recognizer. Words appear as you say them. On a Mac it only runs while Dictation is on in System Settings ▸ Keyboard, and each place that listens says so, with **Use Whisper instead**.
- **Whisper**: OpenAI's speech recognition, run on your computer by [whisper.cpp](https://github.com/ggerganov/whisper.cpp). It's free and MIT licensed, works offline once its model is downloaded, and your audio never leaves the computer. It hears a phrase at a time, once you pause. Linux has no recognizer of its own, so there it's Whisper or Parakeet.
- **Parakeet** (new in 5.0): NVIDIA's Parakeet TDT, run on your computer through [sherpa-onnx](https://github.com/k2-fsa/sherpa-onnx) by [Shiny.Speech.Parakeet](https://www.shinylib.net/speech/parakeet). Offline, and much faster than Whisper at the same accuracy: half a minute of speech is written out in under a second. Two models, about 670 MB each: v3 for 25 European languages, or v2 for English only (recommended on an English system). Settings has **Download**, **Cancel** and **Delete** for each; the weights are NVIDIA's, under CC-BY-4.0.

Whisper needs a model, and nothing downloads until you ask. Settings lists the models that suit a desktop, from Tiny (78 MB) to Large v3 Turbo (1.6 GB), each with its size, whether it's English only or multilingual, and what it's good for; the one recommended for your computer (Base, or Base English on an English system) is marked. Each has **Download**, then **Pause**, **Resume** and **Cancel** while it comes down, with a progress bar, the amount, the speed and the time left, and **Delete** once it's there. A download carries on where it left off after a dropped connection, and after quitting Notcho (a paused one stays paused). Once it's finished it's checked against its exact size and SHA-256 before it's used, and a damaged one is deleted and reported. **Download models only on Wi-Fi** waits for Wi-Fi on any other connection. Models are kept in `~/Library/Application Support/shiny.speech/whisper` on a Mac, `%LOCALAPPDATA%\shiny.speech\whisper` on Windows and `~/.local/share/shiny.speech/whisper` on Linux.

### Dictation
New in 5.0. Hold a key in any app, say what you want typed, and let go: the words go in where the cursor is, in a mail, a chat, a terminal or a form, written out on your computer. Turn it on in Settings ▸ Dictation.

- **The key:** right ⌥ on a Mac or right Ctrl on Windows, unless you pick another (right ⌘, right ⇧, fn, or F13 to F19). A press shorter than a quarter of a second is ignored, and pressing another key while holding it (⌥E, Ctrl+C) is a shortcut, not dictation.
- **Hands free:** double tap the key and it listens until you press it again. **Esc** calls it off.
- **Over everything (macOS):** while it listens, a frosted pill near the bottom of the screen the pointer is on shows a red mic, a level meter and the words so far, written out as you say them (about once a second with Parakeet, word by word with the computer's own recognizer, the meter alone with Whisper); then a waveform while it works, and a tick with what went in. It sits over full-screen apps too, never takes the focus and lets clicks through, so the words still go where the cursor is. **Show words as you speak** in Settings ▸ Dictation turns it off.
- **In the notch:** while it listens, the closed notch shows a red mic, a level meter that moves with your voice and the length so far; then a waveform while it works the words out, and a tick when they've gone in (or what went wrong). The plate shows the same as a tile.
- **The engine** is the one picked in Speech to Text. **Parakeet** is the one to use: the text appears as you let go. Whisper and the computer's own work too.
- **Typing it in:** pasted by default (the clipboard put back afterwards, and the pasted text kept out of clipboard managers, the Clipboard tab included), or typed key by key for apps that won't take a paste. Where nothing can type (a password field, a terminal with Secure Keyboard Entry), the text is left on the clipboard and the notch says so.
- **Tidying:** "um", "uh" and the like are taken out, a space goes after, and your **replacements** are made ("nacho" → "Notcho"), all of which can be turned off.
- **Recent dictations:** the last twenty, with **Copy**, kept on this computer and never backed up. The Deck has **Dictate** (press to start, press again to type it) and **Paste last dictation** keys.
- **With the Assistant.** Talking to the [Assistant](#assistant) can be on too, on a key of its own, and the key pressed last has the microphone: pressing the Assistant's while you dictate types what you've said so far first, and pressing Dictation's while the Assistant listens or reads a reply quiets it until its key is pressed again.
- It needs the Accessibility permission on a Mac (the one the slide keys use) and the microphone. macOS and Windows; not on Linux.

### Teleprompter
Your script scrolls right under the camera, so you read while looking at the lens. There's play/pause, nudge, speed and text size, and the notch stays open while it runs. Edit the script in Settings, and make the teleprompter wider or taller there too. Turn on **Follow my voice** and it scrolls with you as you read, marking the word you're on, with the speech to text picked in Settings ▸ Speech to Text (Whisper moves a phrase at a time). That works on Linux too, with Whisper.

**On your phone** (new in 5.3). The NotchoDeck phone app's **Prompter** page, in **Script** mode, shows the same script in big type and scrolls it in step with the notch, with the word you're on marked as the notch marks it. Drive it from the phone: play and pause, from the top, nudge back and forward, speed, the notch's text size and **Follow my voice**; drag the phone's script to move the notch there. The phone's own text size and **Mirror** (flipped for teleprompter glass) change only the phone, and its screen stays on while the script rolls. New in 5.5, **Edit** (shown while the teleprompter is still) turns the phone's script into a text box with **Save** and **Cancel**: what you save is the script on the notch and every phone at once. It can't be saved while the script rolls or follows your voice, and your draft stays if it's refused or the connection drops.

<img src="docs/screenshots/teleprompter.png" width="668" alt="Teleprompter tab" />

### Chips
New in 5.0. Every tab, and the features with no tab (Dictation, Speech to Text, Presentation), is now a **chip**: a project of its own that brings its tab, its page in Settings, its Deck keys, its closed-notch items and plate tiles, and whatever it does in the background. The notch, the plate, the Deck and Settings ask the chips what there is rather than knowing each feature by name. Nothing looks different: the tabs, their order, names and icons are the same, and so are your strip, your Deck layout and your plate.

- **Settings** are kept per chip in one file, `chips.db` (in `~/Library/Application Support/Notcho` on a Mac), copied over from your old settings the first time 5.0 opens. Backups now group settings by chip; a backup from 4.x still restores.
- **A chip that fails** to start is left out and named in one alert, and the rest of the notch carries on. Its place on the strip and the plate is kept for when it comes back.

### The panel
New in 4.0. Drag the panel's bottom edge to make it taller: every tab gets that height, and the room goes to the tab (the System tab's drives and speed test, the Clipboard's cards) while the controls and the strip stay put. It's never shorter than the tab needs, each display remembers its own height, and a double-click on the edge goes back to fitting each tab. The Teleprompter keeps its own size, so dragging changes that instead.

The tab strip runs along the bottom of the panel, or along the top: **Strip Along the Bottom** in Settings ▸ Tabs. The open panel is frosted glass unless you pick another style.

The notch makes a soft sound as it opens and folds away (not when it pops open by itself for a new song): **Sound when it opens and folds** in Settings ▸ Notch turns it off. On macOS and Windows; Linux stays quiet.

### Controls on every tab
Play/pause, volume and display brightness sit under every tab, and follow the keys and Control Centre. The sliders are Shiny's: their colour warms as the level rises. Either slider can be turned off in Settings ▸ Notch, and the other then takes the whole width.

### Volume and brightness HUD
Changes from the keys or Control Centre flash in the notch.

<img src="docs/screenshots/hud.png" width="484" alt="Volume HUD in the notch" />

### Colours and frosted glass
The closed notch and the open panel each get their own style in Settings: **black** (the closed notch's default before macOS 26, like the camera it grows out of), **one colour**, a **gradient** from top to bottom, or **frosted glass** (the open panel's default). Pick from the swatches (Guacamole, Nacho Cheese, Salsa and friends) or type any hex colour. The notch repaints as you pick.

On a Mac, frosted glass blurs whatever is behind the notch (the menu bar, your wallpaper, the window under the panel) under a light tint you choose. The panel, the closed notch it hangs from and the curves between them blur as one piece. Windows and Linux can't blur what's behind a window, so they don't offer frosted glass.

On macOS 26 and later the notch can also be **Liquid Glass**, the system's own glass, bending and lighting what's behind it under an optional tint, closed and open alike. It's the closed notch's style until you pick another in Settings ▸ Notch, and a style for the open panel there too; a style you've already chosen is kept. Settings synced to an older Mac or another system show it black there.

On a MacBook the camera's own cut-out always stays black, so a colour shows either side of it; a gradient that starts from black at the top blends into it.

### More than one display
With two or more displays, Settings ▸ Notch lists them all: switch on each one you want a notch on (the primary display is the default, and at least one stays on). Each notch opens and closes by itself, but they all show the same things: a song change, a finished timer or a volume flash appears on every one. Unplug a display and its notch goes with it; plug it back in and the notch returns.

A display without a camera notch (an external monitor, or a MacBook's own screen behind a dock) gets a notch with no gap in the middle: the wings sit side by side rather than either side of a camera that isn't there. A MacBook's built-in screen keeps its gap for the camera.

On a display without a camera notch you can move the notch along the top edge. Turn off **Lock position** in Settings ▸ Notch, then drag the closed notch where you want it. Each display remembers its own spot, and **Move Back to the Middle** centres them all again. While it's unlocked, the notch opens on a click rather than on hover, so a drag doesn't pop it open. A notch on a built-in camera notch always stays put.

### And
- **Pin** (⦿) keeps the panel open.
- **Open at login** is turned on the first time the app runs, and after that it's yours to change in Settings. If macOS asks you to approve it in System Settings ▸ General ▸ Login Items, Settings says so and opens that page. If you turn it off there later, Settings shows that too, rather than a switch that's lying.
- **Settings** (⚙ in the panel) is a window of its own, as big as you make it (it remembers its size), with a **sidebar** of pages down its left and the page you pick beside it, under its icon, its name and a line on what it's for. Settings' own pages (General, Notch, Tabs and the Plate) come first; every feature's page follows under the user guide's groups (Presenting, NotchoDeck and phones, Your computers, Screen and windows, Voice, At a glance, Tools), each with its icon on a tile of its group's colour, by name, and the page showing picked out in cheese. Each page's settings are rounded cards of rows. **Search** (new in 5.2) sits at the top of the sidebar: type a word and the list gives way to every page and tab it fits, by its name or by what it does, so "capture" finds Capture and Mirror, "camera" finds Mirror, "dock" finds the Plate and "carddav" finds Contacts; case and accents don't matter, Return opens the first result, and the words stay while you look through the others. The pages: **General** (open at login, backup and restore, any update waiting, and at the end the version, links and credits that were About), **Notch** (its size, its colours and Liquid Glass, the sound as it opens and folds, how long to hover before it opens, which displays it's on, which sliders sit under every tab, and where it sits on a display without a camera notch), **Tabs** (one list of every tab: on the strip or in All tabs, the strip's order, which are desktop widgets, and whether the strip runs along the bottom or the top), **Plate** (on or off, its tiles and their order, which edge it's on and where it sits, how it shares the screen with windows, its size and look), **Deck** (NotchoDeck's editor, Remote, HTTPS, the paired phones and their pages, the mouse and keyboard, and the slide show: which display it goes on, notes on phones and decks from phones), **Teleprompter** (the script, its size, speed and following your voice), **Presentation** (its modes and what each does when it starts: light or dark, the desktop icons and the Dock, Focus, the edge light, the lights, keeping awake, the displays' resolution and the rest, as on the Presentation tab, and the invite screen's displays), **Polls** (the audience view's polls, written before the talk), **Calendar** (calendar access, the Join button, Focus during meetings and CalendarDAV), **Contacts** (contacts access and ContactDAV), **Calculator**, **Keep Awake**, **Weather** (places and units), **Sports** (leagues and teams), **News** (networks, categories and RSS feeds), **Social** (accounts, categories and an X token), **Code** (accounts and tokens), **Stocks** (symbols), **Translation** (an optional DeepL key), **Post** (the people to mention), **Menu Bar** (hiding items, the arrow, its key, the look and the spacing), **Dictation** (Speech to Text's engine and models first, the computer's own recognizer, Whisper or Parakeet, and their models; then the key, pasting or typing, tidying, replacements, the words over everything and recent dictations), **Drop** (who to receive from, the name shown, where files go and the trusted computers), and **AirPlay**. Put your favourite tabs on the strip; everything else is a click away under All tabs.
- **Backup & Restore** (Settings ▸ General): **Back Up to File…** saves your settings to a JSON file wherever you choose, and **Restore from File…** puts them back from one, on this computer or another. A backup carries a SHA-256 checksum of its settings, and a restore checks the whole file before changing anything: that it's a Notcho backup, in a format this version reads, that the checksum matches, and that every setting holds the kind of value it should. A file that fails any of that is turned away with the reason, and nothing changes. Settings from a newer version of Notcho are left out and counted. Your account tokens, keys and identities (the HTTPS certificate, Drop's and AirPlay's identities) go in only when you type a password: they're encrypted with it (AES-256-GCM, with a key drawn from the password by PBKDF2), and a restore puts them back only with the same password. Without one, a backup leaves them out and a restore passes them over. A restore never undoes a pairing made on this computer: the pairings themselves (paired phones, ContactDAV's and CalendarDAV's devices, AirPlay's devices, Drop's and clipboard sharing's computers) are never backed up or restored, and an identity this computer already has is kept rather than replaced by the backup's. On a new computer, pair them again. Tasks, clipboard history, the calculator's tape and the tray's files aren't included.
- **Updates.** On a Mac, Notcho checks for a new release and installs it with your say-so, showing the notes of every release you missed. New in 5.3, it installs even when macOS is running it from a temporary, read-only copy (App Translocation, which happens to an app opened straight from Downloads) by updating the real copy in Applications, and if an install fails for any reason, **Download in Browser** opens the release's page. **Get previews of new versions** (Settings ▸ General ▸ About, off unless turned on) offers betas of the next Notcho as updates too; turned off, a Notcho on a beta is offered the next release. Notcho looks at launch and every half hour, and stops looking once it has found one. **Install updates automatically** (same place, off unless turned on) installs a new release without asking and restarts, but only once nothing is going on that a restart would cut short: a phone connected to the Deck, presentation mode, a device on AirPlay, a timer or focus session, or Keep Awake. Until then Settings says what it's waiting for.
- **Open source licenses** (Settings ▸ General, at the end): Shiny, which Notcho is built on, then every library Notcho ships, grouped, with its license and version; click one to open its source. The list is generated from the packages the app references (`scripts/licenses.py`).
- It's an agent app (`LSUIElement`) with no Dock or menu-bar icon. To get back to Settings when the notch isn't handy, open Notcho again (from Finder, Spotlight or Launchpad) while it's running. Quit it from Settings ▸ General.

## Release history

What came in each version, newest first. Downloads for every one are on the [releases page](https://github.com/ShinySoftware/Notcho/releases).

### 6.2: Ask it, say it, leave it
- **Assistant**: chat with the AI of your choice in its own tab (OpenAI, Anthropic Claude, GitHub Copilot, xAI Grok, Meta Muse, Google Gemini, Mistral, OpenRouter, Azure OpenAI, Ollama or LM Studio), as many services as you like with one answering; conversations kept and listed, memory of what you ask it to remember, small screens of its own drawn in the chat, and the keys and GitHub sign-in synced to your other computers
- **Files for the Assistant**: drop them on the notch, or choose them, the File Tray's or a screenshot from the paperclip, or take a selfie with the Mirror; pictures, PDFs and text files
- **Calendar and contacts** for the Assistant: it looks up your events and people, and adds or changes them only once you allow it in Settings
- **Talk to the Assistant**: a key of your own in any app, a spoken question and the reply read aloud, cut short by "stop" or the key; on alongside Dictation, each on its own key; macOS and Windows
- **Automatic cleaning** in Tidy: cleans of your own, each with its rows and how often, run by themselves once due and the computer is idle (no input for 10 minutes, the processor quiet, on power), with when each last ran, what it freed, and Run now; the tab measures only when you press **Scan**
- **Tablets, monitors and foldables** on the Deck's phone app: pages laid out by the room they have, split view with two pages side by side (one on each screen of a foldable), and the bar as a rail down the side on a wide screen
- **Set up Notcho**: a window that asks what you'll use Notcho for and sets up just that, a page each, or restores a backup; the first time, and once after an update with something new to set up
- **Get started**: a tab with what's left to try for what you picked, each ticked off as you do it
- **Settings** saves typed text only with **Save** or Return, with Unsaved changes and Revert under the boxes
- Fixed: the Assistant's Send button answers a click

### 6.1: Tidy it, find it, fix it
- **Tidy**: disk space back from what can be made again: projects' build output in the folders you choose (.NET bin and obj, node_modules, Rust's target, Gradle and Android's build, Xcode projects' build), those built lately left alone; Xcode's DerivedData, device support, simulator caches and logs, SwiftUI previews and unavailable simulators; developer caches (NuGet, npm, Yarn, pnpm, Bun, pip, Gradle, Maven, Cargo, Go, Homebrew, CocoaPods); temp files, the Trash, crash reports, old logs and app caches. Each row ticked to clean, every clean confirmed with what goes and its size, links never followed, and folders of your own never touched
- **In Use**: which programs have a file, a folder or a disk open, with **Quit** (as the program's own, so it can save), a two-click force quit and **Eject**; the disks that can be ejected listed with Who has it open?, and anything dropped on the notch checked
- **Hosts**: the hosts file in a tab and a Settings page, written back byte for byte; entries turned on and off, added, edited and removed, the system's own locked, addresses and names checked before anything is written; saved with one administrator prompt, the file before kept as a backup to put back, and the DNS cache flushed
- **Ruler** in Draw: a tool of its own on a key, that measures what you drag across in the display's pixels and points, with the box it spans, its angle and tick marks; Shift keeps it level or upright
- **Dark mode** and **Lock screen** on the Deck: switch between light and dark (lit while dark), or set one; and lock the computer, in the More folder of a deck you've changed too
- Fixed: build warnings across the macOS head, Apple's newer calls used where the old ones are going

### 6.0: Sync it, snap it, show it
- **Settings sync**: your settings, and your keys and tokens, the same on each of your computers; change one and the others follow a moment later, the latest change winning setting by setting, with a switch for each feature; what fits only one computer (its displays, windows, ports, pairings and identity) stays put
- **Notcho pairing**: Settings ▸ Computers pairs your computers once with a six-digit code, with a switch on each for settings sync, clipboard sharing and Notcho Drop
- **Paired Devices**: one place in Settings for every phone and browser, with the QR code, asking before a new one pairs if you like, and what each one may do; Mouse and keyboard and Draw on the screen the first two
- **Snap**: halves, quarters, thirds and two thirds, maximise, centre, restore and the next display, from the Snap tab, shortcuts of your own, a Deck key, or dragging a window to an edge with a preview of where it lands, with gaps between windows; macOS and Windows
- **Presentation modes**: several named modes, each with its own steps, with a **Talk**, a **Video call** and a **Recording** to start from; one runs at a time, the deck's Presentation mode key picks which, and the mode you had stays the first
- **Lights for presenting**: a mode turns on your key light, a room or every light at a white and a brightness, and puts each back as it was afterwards
- **Audience view**: a QR code over your slides, and the room follows the slide on screen on their own phones, sends questions and answers live polls, with a public link for people off your Wi-Fi
- **Saved polls** written before the talk in Settings ▸ Polls, loaded from the audience card or the Deck's Open a saved poll, Next poll and Poll results on the slides keys, and **Save for later** for one made on the spot
- **Invite screen**: the code and a big link full screen on the displays you pick, for the lobby or the projector before the talk, from the card, a Deck key or the phone
- **Slides on one screen or several**, and the presenter window on the display you pick, or none, from the slide show's card, Settings ▸ Deck or the phone's Slides page
- **Draw page** on the Deck: draw on the screen from your phone with your own tools, the slide behind it, an air laser by tilting the phone, and the magnifier from the phone; Draw's **magnifier** becomes a presenter's lens that zooms, grows, toggles and pins
- **Clean**: block the keyboard and black out every display to wipe them, the trackpad and mouse too if you like
- **Lights**: Philips Hue, Govee, Elgato Key Light and Logitech Litra lights on the Deck, by light, by room or all of them: any colour, any white, light scenes of your own and the Hue app's scenes, with brightness, warmth and colour dials; and the Deck's **Lights page** on your phone, every room and light with its switch, brightness, colour, white and scenes
- **Live keys** on the Deck: a place's temperature, a city's time, the next meeting with Join, CPU, memory, the battery and the timer's countdown, drawn large where the icon would be; **jog dials**, endless wheels for frames, scrolling, the shuttle and the slides, in the notch and on your phone; the Slides page's talk and slide **timers**; and phones that **switch between computers**
- **Frozen area screenshots**, the **plate on any edge** of the desktop, and a redesigned **Settings**: bigger and resizable, with a sidebar grouped like the user guide and search
- **Liquid Glass** for the closed notch and the open panel on macOS 26 and later, the closed notch's style there; and a soft **sound** as the notch opens and folds (Settings ▸ Notch), on macOS and Windows
- **A fuller starting deck**: a More folder with the live keys, Dictation, focus, lights, Clean, the menu bar and window snapping, and the Presentation folder gains the audience view, the invite screen, the next poll and its results; a changed deck gets them once in its empty slots; **Reset the deck** asks first, and can be undone
- **Share files from the file tray**, and Settings ▸ General's **Open source licenses**
- **Clear** for the menu bar: your wallpaper over its backdrop, so the menu bar looks see-through
- **Code accounts** in Settings: each server with its accounts and its token together, and a new account added in one form, token included
- **Get previews of new versions** in Settings ▸ General, and the closed notch's icons redrawn in one style
- **The user guide** on the website, a page per feature with screenshots
- Fixed: Settings and file pickers stay in front of a notch kept open on macOS; the Teleprompter's script follows the panel's handle as it's dragged; the phone's tab bar scrolls; Draw on the phone no longer sticks on Connecting, and every phone page works before the computer's certificate is trusted; Hold to point says why when it can't; the Presentation tab fits the panel; a crash in Deck folders
- 6.0.1: Notcho pairing works on Windows and Linux networks that pass its messages back changed; Settings ▸ Computers shows each pairing's result; clipboard sharing is one switch per computer; crash and error reports; a new install's closed notch shows what's playing, memory and the battery; the battery shows how it's powered; Use my location says how it's getting on, and works on Linux; fixes for Windows' plate and widgets, Linux's notch and a Mac's Accessibility
- 6.0.2: Install updates automatically, once nothing is going on (no phone on the Deck, no presentation, nothing on AirPlay, no timer, no Keep Awake); Notcho looks for updates every half hour

### 5.5: Draw it, play it, edit it
- **Draw**: arrows, freehand lines, circles and rectangles over everything on the screen, a slide show too, while you hold a tool's key or from the new **Draw** tab's buttons; Shift keeps arrows to 45°, circles round and rectangles square; right-click or Esc stops; drawings show in screen shares and never take the slide show's keys; macOS and Windows
- **Your own tools**: Draw, Circle, Arrow and Rectangle to start with, off until you turn them on, and as many more as you like, each with its own colour, line, key and whether its drawings go when you let go or stay until cleared; one **Clear** with a key of its own
- **Music page**: the Deck's phone app shows what the computer is playing, with the artwork, the title, artist and album, a scrubber, and previous, play/pause and next, from whichever player Now Playing follows
- **Edit the script** on the Prompter page: the teleprompter's script changes right on the phone while it's still
- 5.5.1: Settings' own pages (General, Notch, Tabs, the Plate and About) are always the first row of Settings' categories, and every feature's page is in a compact Features grid under them, with its icon, by name
- 5.5.2: **World Clock**, with one city's time spoken aloud; **Join** for meetings with a link and Focus while they're on; the Timer's **focus sessions**; the Deck's **Sound page**; Capture's **Text** and **Colour**; Clipboard **snippets** and text expansion; Draw's **spotlight**, **magnifier**, **laser** and keys and clicks on screen; every weather place listed, and °C and °F together; CalendarDAV and ContactDAV in Settings ▸ Calendar and Contacts; Speech to Text in Settings ▸ Dictation; About in General

### 5.4: Hide it, find it, dress it
- **Menu Bar**: an arrow in the menu bar hides the items ⌘-dragged left of it, and the items past a faint line beyond it stay hidden until everything is shown; click the arrow to show them, ⌥-click for everything, right-click for its menu; they hide again after a few seconds (5 to 60, or never), never while a menu is open
- **Menu Bar tab**: every item, hidden or not, as it looks in the menu bar, in Hidden, Always hidden and In the menu bar; a click opens it, showing it first if it's hidden
- **Menu bar looks**: glass capsules round the menus and the status items in macOS's Liquid Glass, following the menus from app to app, or a colour or gradient, four shapes, a border, a shadow and ten presets; Settings says whether macOS draws the text light or dark over your wallpaper and warns when the colours won't read
- **Menu Bar's key** shows and hides the items from any app, the Deck has keys to show them, and Settings sets the **space between menu bar items**
- **Settings ▸ Presentation** is presentation mode again (light or dark, the desktop icons and the Dock, Focus, the edge light, keeping awake, the displays' resolution and the rest), and **the slide show's settings** move to Settings ▸ Deck, with the paired phones that drive it
- **Slides** draw PowerPoint's default template: titles and text from the slide master, theme-styled shapes, arrowheads, cropped pictures, overflowing text and italic faces
- **The Prompter page** talks to the computer over hubs, picking up where it was after the phone sleeps or the connection drops

### 5.3: Present it, prompt it, pocket it
- **Present a deck**: Notcho opens a .pptx or .ppsx itself (drop it on the notch, **Open deck…** or a recent deck) onto a card, and **Start** puts the slides full screen on the display you pick with a presenter window on the other (the previous, current and next slides, your notes, a timer and a strip of every slide), or presents in a window to share in a call; every key a clicker sends is Notcho's, the Deck's slide keys drive it, and decks with macros are refused; macOS and Windows
- **Prompter page**: the Deck's phone app gets a **Prompter** page with **Script** (the teleprompter's script scrolling in step with the notch, driven from the phone, with Mirror) and **Slides** (slide x of y, your notes, the previous, current and next slides, the timer, the controls and a slide strip)
- **Decks from your phone**: open one of the computer's recent decks, close it, and set full screen and the display from the phone; sending a deck from the phone is off until you turn it on, resumes after a dropped connection, and is checked like any deck
- **Phone pages**: each feature brings its own page to the phone app, with a switch for each in Settings ▸ Deck ▸ Phone pages; the whole phone app wears Notcho's colours, in portrait and landscape; and a paired phone that scans the QR code again keeps its pairing
- **Share**: the invitation comes in every language Notcho speaks, and the visitors' page shows placeholder rows while a folder loads
- **Updates** install even when macOS runs Notcho from a temporary copy (App Translocation), and **Download in Browser** follows any failed install

### 5.2: Find it, snap it, slim it
- **Settings search**: a search field over Settings' categories finds every page and tab by its name or by what it does ("capture" finds Mirror too), ignoring case and accents, in English, French and Spanish; All tabs has one too
- **Screenshot key**: a key of your own in Settings ▸ Capture, picked the way Dictation's is, takes an area, a window, the screen or a recording from any app; pressed as part of a shortcut it does nothing; macOS and Windows
- **Lighter on memory**: Whisper models unload when you change model or engine and after ten idle minutes; Phone Sync lets go of your address book and calendars once a sync is done; dropped files are recognised from their first few kilobytes rather than read in whole; big copied pictures are shrunk as they're read; AirPlay reuses its frame buffers; and the tabs' caches have limits
- **Shiny Speech 4**: Whisper, Parakeet and the audio libraries move to their stable 4.0 release
- **Share**: copy the whole message, an address alone or the code alone; the public link says it needs sharing started first; the log shows each visitor's address (public link visitors too), keeps thousands of requests, can be cleared, and grows when the panel is dragged taller; and the page visitors see is dressed as Notcho, with links to Notcho and Shiny
- **Safer on your network**: AirPlay limits connections and how much it reads before a device is allowed, and Notcho Drop checks a folder's real size as it unpacks
- Fixed: a game's rumble never reached the phone on Linux; the clipboard Dictation put back was saved again and sent to paired Notchos; a leap-day birthday with no year was lost when a phone edited the contact; a restored backup could be overwritten by the Units and Share tabs; starting Keep Awake during a presentation ended with it; the edge light showed in Windows screen shares after a screenshot

### 5.1: Light it, play it, sync it
- **Edge light**: a soft glow round the edges of the screen, a ring light for calls and talks on camera, lit by presentation mode and by nothing else, with its brightness, warmth, width and displays on the Presentation tab and as Deck keys and a dial; it steps aside while a Mac's own Edge Light is showing; macOS, Windows and Linux (X11)
- **Game controllers**: a **Gamepad** page in the Deck's phone app makes up to four paired phones into controllers, an Xbox 360 controller on Windows (ViGEmBus) and Linux (uinput) and mapped keys on a Mac, with the game's rumble on Android phones; off until turned on in Settings ▸ Deck
- **Phone Sync**: contacts and calendars served over CardDAV and CalDAV to the Contacts and Calendar apps on phones and computers on your network, changes going both ways, with a password per device, over HTTPS; contacts on macOS, calendars on macOS and Windows
- **Clipboard sharing**: text and pictures copied on one Notcho are ready to paste on the others it's paired with, paired with a one-time code
- **Tours**: a spotlight and a card at a time, for getting started, what's new after an update, and some tabs the first time they open; shown again from Settings ▸ General ▸ Tours
- **Presentation** is a tab of its own, with the switch, what it did and every piece to pick, instead of a page in Settings
- **Backups with your secrets**: your account tokens, keys and device identities move from the Keychain into Notcho's database, and a backup carries them, encrypted with a password you choose

### 5.0: Say it, plate it, drop it
- **Dictation**: hold right ⌥ (right Ctrl on Windows) in any app, speak, let go, and the words are pasted or typed where the cursor is; double tap for hands free, Esc to call it off, fillers taken out, your replacements made, the last twenty kept, a live level meter in the notch and on the plate, and Deck keys; macOS and Windows
- **Words as you speak**: on a Mac, a pill over everything near the bottom of the screen shows Dictation listening, its level and the words so far, then what went in; it never takes the focus
- **Notcho Drop**: send files and folders from the tray to another Notcho on the network (Mac, Windows or Linux), accepted in its notch, with progress on both sides, trusted computers that skip the question, and Settings ▸ Drop for who to receive from and where files go
- **Notcho Plate**: a bar of tiles along the bottom of the screen, above the Dock or taskbar, for each closed-notch item with more room, plus Keep Awake, a timer or meeting, a clock and tab shortcuts; click a tile for its tab's widget above it; above the Dock, revealed at the bottom or floating, and keeping windows clear, always on top or behind apps; macOS and Windows
- **Parakeet**: NVIDIA's Parakeet TDT as a third speech to text engine, on every platform, offline and much faster than Whisper, with English and 25-language models in Settings ▸ Speech to Text
- **Capture** on Windows picks an area: drag it out on any monitor, then click it to take it; an area's recording is cropped when it stops
- Fixed: no symbols drew anywhere on Windows; they're drawn sharp at the screen's scale now
- **Chips**: every tab and feature is a project of its own, with its settings in its own document; the notch looks the same, your settings carry over, and a chip that fails to start is left out with an alert rather than taking the notch down
- **Notcho Plate** follows events alone: a tile changes when what it shows changes (the battery from macOS's own power notifications), with no checking every second
- Fixed: on a computer with no camera, the Mirror tab said "Failed to start camera" over "No camera found", and when a camera won't start it now says why
- Fixed: **Add accounts** and the like on a tab opened Settings wherever it was last left, rather than on that tab's own page
- 5.0.1: Settings Tab Fixes

### 4.2: A display that isn't there
- **Virtual displays** in the Display tab: add a monitor at 1280 × 720, 1920 × 1080, 2560 × 1440, 3840 × 2160 or 1920 × 1080 HiDPI, which macOS treats like one plugged in; change its size, show it live in a window to share in a call, and bring it back when Notcho starts, where you last arranged it; macOS only for now
- **Post**: **Discord** joins X, Bluesky, LinkedIn and Facebook (a username, or a user ID mentioned as `<@id>`), and each network's chip shows the length against its limit, orange near it and red over
- **Presentation mode** turns on **Focus** on a Mac (through two shortcuts you make once, with a button for each) and Do Not Disturb on GNOME, and turns it off afterwards
- **AirPlay**: the connection code works with iPhones and iPads, which pair with it and aren't asked again; Notcho plays as a Mac's speaker; changing the name, resolution or code keeps the devices connected; a device that sleeps or leaves the network is let go and gets its window back when it returns; and the AirPlay tab can turn the receiver off

### 4.1: One post, every network
- **Post**: write a social media post once and copy it for X, Bluesky, LinkedIn or Facebook, each chip showing the length as that network counts it (X weighs links at 23 and emoji at 2)
- **Mentions**: @ and an alias becomes the person's handle on X and Bluesky, and their name on LinkedIn and Facebook, with a reminder to type @ before it there; Mention adds anyone with a click
- **People** in Settings ▸ Post: a name, an alias, and a handle or name for each network; paste an X or Bluesky profile link and the handle is taken from it
- Typed right in the notch on a Mac, in a popup on Windows and Linux; the post is kept until you clear it, and nothing is posted for you

### 4.0: The works
- **AirPlay**: screen mirroring from an iPhone, iPad or Mac (Control Centre ▸ Screen Mirroring ▸ Notcho), each device in its own window that can float on top, with full-resolution screenshots, recordings with sound (the device's original video, or one file on a fixed canvas), its sound on the Mac, an optional connection code and Deck keys; macOS only for now
- **Presentation**: one key gets the computer ready to present (desktop icons hidden, the Dock or taskbar hidden, the screen kept on) and puts it all back afterwards, with slide keys (Next, Previous, Black, Start, End) and a Press keys action on the Deck
- **Remote page** in the Deck's phone app: a touchpad, a keyboard and slide buttons driving the computer's real mouse and keyboard, for the paired phones you allow
- **Translation**: type or dictate text, translated by MyMemory or, with your own key, DeepL, and either side read aloud
- **Display**: brightness, contrast and resolution for each monitor (DDC/CI for external ones), with a keep-or-revert countdown
- **Speech to Text**: the computer's own recognizer or **Whisper**, on your computer, offline and free, with a model you pick and downloads that resume
- **Capture**, now our own: screenshots, movies and GIFs of an area, a window or a screen; a pick stays highlighted until you click it, and floating Record and Stop controls let you keep working while it records
- **System**: drive space and a network speed test with a revving gauge, side by side
- **Clipboard**: a carousel of cards, pictures included, filtered by All, Images, Files or Text
- **Converter**: size presets, quality, metadata (remove all, remove the location, edit the fields, lossless rewrites in the same format), and animated GIFs in and out
- **Voice notes** transcribed as you record and saved as text beside the note, with a microphone level slider and a delete that asks first
- The panel: drag its bottom edge to make it taller, the tab strip along the bottom or the top, frosted glass by default, and typing right in the notch (Translation, on a Mac)

### 3.0: A bigger plate
- **Favourites + All tabs**: too many toppings, so we got a bigger plate. Your favourite tabs sit on the strip at full size, up to fourteen
- **All tabs**: every other tab one click away, as tiles in five groups (Now, Info, Tools, Files, System), with a star to put any of them on the strip
- A tab opened from All tabs joins the end of the strip while it's showing
- Settings ▸ Tabs: each tab on the strip, in All tabs, or off, with favourites in the order you choose
- **Share**: share a folder with your network (over HTTPS) or with anyone through a public link, read only or read & write, with an optional access code, a ready-made invitation to copy, and uploads and downloads that pick up where they left off
- **Passwords**: random passwords made to your rules, with at least or exactly so many of each kind, characters to leave out, and a copy that clipboard histories skip
- Who's on your share, on the closed notch
- Volume and brightness sliders you can turn off, the other taking the whole bar
- 3.0.1: with click to open, click an icon on the closed notch to open its tab (a reading opens System, the weather opens Weather); anywhere else opens the last tab
- 3.0.1: the closed notch's readings and badges no longer cut their text short
- 3.0.2: Settings ▸ Tabs is one list, each tab on the strip or in All tabs (tabs can't be turned off any more), with its desktop widget switch beside it; changes show in place, without the window flickering
- 3.0.2: Teleprompter, Calculator and Keep Awake have their own Settings categories, and the Settings window is wider

### 2.1: Converter and Units
- **Converter**: drop a picture, a document or a movie on the notch and turn it into another format, with progress as it goes
- A Convert target beside the File Tray while you drag
- **Units**: fourteen kinds of quantity on a keypad, shown in every unit at once

### 2.0: NotchoDeck
- **NotchoDeck**: a Stream Deck-style deck of keys and dials in the notch, with faces, folders and multi actions
- **Remote**: the same deck on your phone over Wi-Fi, paired with a QR code, live in both directions, with optional HTTPS
- Desktop widgets sized to their cards, and your battery on the closed notch

### 1.10: Social, Code, Stocks and Contacts
- **Social**, **Code** (pull requests, issues and CI builds), **Stocks** and **Contacts** tabs
- Notches on every display you connect

### 1.9: More than one display
- The notch on more than one display
- A notch you can drag along the top of a display without a camera

### 1.8: News, RSS and a tidier Settings
- **News** and **RSS** tabs
- Settings split into categories
- Backup and restore of your settings
- 1.8.1: Quit moved to Settings ▸ General

### 1.7: Sports
- **Sports** tab, with a picked game's live score on the closed notch

### 1.6: Weather where you are, everywhere
- Your location for the weather through Shiny.Gps on every platform

### 1.5: .NET 11
- Built on .NET 11
- A new social preview card for the website

### 1.4: Notcho!
- Shiny Notch becomes **Notcho**, with the nacho fiesta look
- Colours and gradients for the closed notch and the open panel
- **Keep Awake** tab
- 1.4.1: frosted glass for the notch
- 1.4.2: steadier system readings

### 1.3: Music on the closed notch
- Optional music buttons on the closed notch
- Skipping a song keeps it playing, and the closed notch balances its two sides across the camera

### 1.2: Calendar events and a calmer hover
- Create calendar events
- A hover delay before the notch opens, and an even close onto uneven sides
- The closed notch stays above open panels

### 1.1: Processes, Windows and Linux
- **Processes** tab
- Windows installers and Linux packages alongside the notarized Mac build

### 1.0: The first release
- **The peek**: what's playing, system readings and the weather beside the camera, disappearing into it when there's nothing to show
- **Now Playing** for Apple Music and Spotify, with scrubbing
- **Weather**, **Calendar**, **Tasks**, **Timer** and **Calculator**
- **File Tray** for files dropped on the notch, which can also clear an app's quarantine flag
- **System** stats, **Clipboard** history, **Voice Notes**, **Mirror** and **Capture**
- **Teleprompter** under the camera that follows your voice, sized how you like
- Play/pause, volume and brightness under every tab, and a HUD for the volume and brightness keys
- Notch size settings, a stand-in notch on displays without a camera, and automatic updates

## Website

The product website lives in [`website/`](website/): plain HTML, CSS and JavaScript with no build step, including a browser copy of the notch (`website/app.js`). [`.github/workflows/pages.yml`](.github/workflows/pages.yml) publishes it to [GitHub Pages](https://shinysoftware.github.io/Notcho/) whenever `website/` changes on `main`. To preview it locally, open `website/index.html`, or serve the folder:

```bash
python3 -m http.server -d website 8000
```

The screenshots in its gallery are copies of the ones in `docs/screenshots`, in `website/assets/screens`.

The site is in English, French and Spanish: **EN · FR · ES** in its menu bar, or `?lang=fr`, otherwise the language last picked or the browser's. English is the pages themselves (`index.html`, `features.html`, `deck.html` and `releases.html`); `website/i18n/fr.js` and `es.js` map each block's English text (a heading, a paragraph, a list item, a button) to its HTML in that language, and [`website/i18n.js`](website/i18n.js) swaps them in before `app.js` runs, then translates what the notch copy draws as it appears (from `website/i18n/app-strings.json`, the text `app.js` draws itself). The pages carry no keys: a block whose English changes shows English until it's translated again, never an old translation. After editing a page, list what needs translating and check the translations:

```bash
scripts/website-i18n.py extract     # website/i18n/strings.json: every block's English text and HTML
scripts/website-i18n.py check fr es # what each language is missing, and translations whose tags differ
```

## Build and run

```bash
dotnet build
open src/Notcho/bin/Debug/net11.0-macos/osx-arm64/Notcho.app
```

For a release build:

```bash
dotnet build -c Release
open src/Notcho/bin/Release/net11.0-macos/osx-arm64/Notcho.app
```

Debug builds accept `--open <Media|Deck|Weather|Sports|Stocks|News|Rss|Social|Code|Tray|Stats|Capture|Mirror|Notes|Tasks|Clipboard|Calendar|Contacts|Timer|Awake|Calculator|Units|Converter|Passwords|Share|Prompter|Translation|Post|Display|Presentation|AllTabs>` to start with the panel pinned open on a tab, which makes the UI drivable without a mouse. They skip the update check when given it: a debug build is always behind the latest release, and the update window opening would fold the panel away.

```bash
src/Notcho/bin/Debug/net11.0-macos/osx-arm64/Notcho.app/Contents/MacOS/Notcho --open Weather
```

NotchoDeck's phone app is a Blazor WebAssembly project (`src/Notcho.Deck.Web`). `Notcho.Deck.Server` publishes it, zips it and embeds it whenever its sources change, so an ordinary `dotnet build` includes it; no wasm-tools workload is needed. Its tests (the layout editor, the face rule, pairing, the HTTP API, HTTPS and the event stream) run with:

```bash
dotnet test tests/Notcho.Deck.Tests
```

The Prompter page's hubs come from [Shiny.UniversalHubs](https://github.com/shinyorg/hubs). With a checkout of it beside this repo (`../../shinyorg/hubs`), local builds use its projects instead of the packages, as they do a `shinyorg/speech` checkout (turn it off with `-p:UseLocalShinyHubs=false`). CI and release builds always use the packages, at `ShinyHubsVersion` in `Directory.Packages.props`, so a change Notcho needs in the hubs has to be released before Notcho is. Notcho needs 3.2.0 or later, the first with `HttpHostTransport.AcceptAsync`, `HttpTransportOptions.ExternalServer`, `IHubContext.Disconnect(predicate)` and the browser-safe HTTP client.

The icon's source is `src/Notcho/Resources/AppIcon/appicon.svg`. After editing it, re-render the PNG the build uses:

```bash
rsvg-convert -w 1024 -h 1024 src/Notcho/Resources/AppIcon/appicon.svg -o src/Notcho/Resources/AppIcon/appicon.png
```

## Libraries

| Package | Version | Used for |
|---|---|---|
| [Microsoft.Maui.Controls](https://www.nuget.org/packages/Microsoft.Maui.Controls) | 11.0.20 | The UI framework |
| [Microsoft.Maui.Platforms.MacOS](https://github.com/dotnet/maui-labs) | 0.1.0-preview.17 | .NET MAUI on native AppKit (`net11.0-macos`), not Mac Catalyst |
| [Microsoft.Maui.Platforms.MacOS.Essentials](https://github.com/dotnet/maui-labs) | 0.1.0-preview.17 | MAUI Essentials for the AppKit head |
| [Shiny.Core](https://www.nuget.org/packages/Shiny.Core) | 7.3.1 | `IAppStartupInstaller`: open at login (an `SMAppService` login item), with the approval and turned-off states |
| [Shiny.Calendar](https://www.nuget.org/packages/Shiny.Calendar) | 7.3.1 | The Calendar tab and the meeting peek: calendars and today's and tomorrow's events, with permissions through Shiny.Core |
| [Shiny.Contacts](https://www.nuget.org/packages/Shiny.Contacts) | 7.3.1 | The Contacts tab on macOS: contacts, thumbnails and change notifications from the Contacts framework, with permissions through Shiny.Core |
| [Shiny.Maui.Controls](https://www.nuget.org/packages/Shiny.Maui.Controls) | 3.1.5 | `NotchView`, the surface that morphs to fit its content; `MotionIconView` for the music bars; `TableView` for Settings |
| [Shiny.Maui.Controls.Desktop](https://www.nuget.org/packages/Shiny.Maui.Controls.Desktop) | 3.1.5 | `INotchWindowService` (the notch window, hover tracking, camera cut-out size, one per display, dragging), window-level file drop, and the quick entry window tasks are typed into |
| [Shiny.Maui.Controls.Camera](https://www.nuget.org/packages/Shiny.Maui.Controls.Camera) | 3.1.5 | `CameraView` for the mirror: preview, looks, camera choice and photos |
| [Shiny.Maui.Controls.Analysis.Barcode](https://www.nuget.org/packages/Shiny.Maui.Controls.Analysis.Barcode) | 3.1.5 | The mirror's QR reader: spots a web link in view and offers to open it |
| [Shiny.Audio](https://www.nuget.org/packages/Shiny.Audio) | 4.0.0 | Voice notes: recording from a chosen microphone, and playback; the microphone Whisper, Parakeet and Dictation listen to |
| [Shiny.Gps](https://www.nuget.org/packages/Shiny.Gps) | 7.3.1 | The weather's "where I am": `IGpsManager` for the fix (CoreLocation on macOS) and `IGeocoder` to name it (MapKit on macOS 26+, OpenStreetMap Nominatim on Windows and Linux) |
| [Shiny.Gps.Linux](https://www.nuget.org/packages/Shiny.Gps.Linux) | 7.3.1 | Meant as the GTK head's `IGpsManager`, over GeoClue; the head has its own (`LinuxGps`) until its D-Bus calls with arguments are fixed |
| [Shiny.Hosting.Maui](https://www.nuget.org/packages/Shiny.Hosting.Maui) | 7.3.1 | `UseShiny()`: Shiny's host, stores and startup tasks |
| [Shiny.Extensions.Stores](https://www.nuget.org/packages/Shiny.Extensions.Stores) | 6.0.3 | The settings from before 5.0, and the access tokens and identities from before 5.1 (the Keychain on macOS, DPAPI on Windows), each read once when they move to Notcho's database |
| [Shiny.DocumentDb.Sqlite](https://www.nuget.org/packages/Shiny.DocumentDb.Sqlite) | 15.1.0 | Settings: each chip's document in `chips.db`, a SQLite file |
| [Shiny.Net.Discovery](https://www.nuget.org/packages/Shiny.Net.Discovery) | 7.3.1 | mDNS: Notcho Drop and Notcho pairing finding the Notchos nearby and being found, the Deck's phones finding the other computers' decks, Elgato's lights being found, and the AirPlay receiver being seen (Bonjour on macOS, a managed responder on Windows and Linux) |
| [Shiny.Net.HttpServer](https://www.nuget.org/packages/Shiny.Net.HttpServer) | 3.3.0 | NotchoDeck's Remote: serving the phone app and its API on the local network, the live event stream (SSE), host filtering, security headers and HTTPS. Share: its page, ranged downloads and HTTPS |
| [Shiny.UniversalHubs](https://www.nuget.org/packages/Shiny.UniversalHubs) / [.Http](https://www.nuget.org/packages/Shiny.UniversalHubs.Http) | 3.2.0 | The Prompter and Music pages' hubs between the Deck's server and the phone (Script and Slides modes, Music), HTTP only, mounted on the Deck's own server, and their generated client in the phone app |
| [Shiny.Net.HttpServer.Tus](https://www.nuget.org/packages/Shiny.Net.HttpServer.Tus) | 3.3.0 | Share's resumable uploads, and decks sent from a paired phone to the Deck's server (tus 1.0.0) |
| [Shiny.Net.HttpServer.Ssh](https://www.nuget.org/packages/Shiny.Net.HttpServer.Ssh) | 3.3.0 | Share's public link: a quick tunnel to a public HTTPS address, no account needed |
| [Shiny.Blazor.Controls](https://www.nuget.org/packages/Shiny.Blazor.Controls) | 3.1.5 | NotchoDeck's phone app: Motion Icons, the dials' `Slider`, the pairing `SecurityPin`, the splash screen, dialogs and toasts |
| [Shiny.Maui.Controls.Office](https://www.nuget.org/packages/Shiny.Maui.Controls.Office) | 3.1.5 | Present a deck: `SlideShowController` and the slide views for the show, the presenter window and the deck card (`UseShinyOffice`) |
| [Shiny.Controls.Office.Shared](https://www.nuget.org/packages/Shiny.Controls.Office.Shared) | 3.1.5 | Reading a .pptx or .ppsx into slides, notes and what the renderer can't draw |
| [Shiny.Controls.Office.Skia](https://www.nuget.org/packages/Shiny.Controls.Office.Skia) | 3.1.5 | Drawing slides with SkiaSharp, and the slide pictures sent to the phone's Slides page |
| [SkiaSharp.Views.Maui.Controls](https://www.nuget.org/packages/SkiaSharp.Views.Maui.Controls) | 4.159.0 | The SkiaSharp views the slides are drawn in |
| [Shiny.Maui.Controls.Barcodes](https://www.nuget.org/packages/Shiny.Maui.Controls.Barcodes) | 3.1.5 | The pairing QR code in the Deck tab |
| [Microsoft.AspNetCore.Components.WebAssembly](https://www.nuget.org/packages/Microsoft.AspNetCore.Components.WebAssembly) | 11.0.1 | NotchoDeck's phone app runs as Blazor WebAssembly in the phone's browser |
| [UnitsNet](https://www.nuget.org/packages/UnitsNet) | 5.75.1 | The Units tab's conversions and unit abbreviations |
| [Shiny.ScreenRecorder](https://www.nuget.org/packages/Shiny.ScreenRecorder) | 7.3.1 | The Capture tab's recordings on Windows (Windows.Graphics.Capture) and, with Shiny.ScreenRecorder.Linux, on Linux (the desktop portal's ScreenCast) |
| [Shiny.Speech](https://www.nuget.org/packages/Shiny.Speech) | 4.0.0 | Speech to text with the computer's own recognizer (voice notes, Dictation, Translation's Speak, the teleprompter following your voice), and the Translation tab reading each side aloud (text to speech), on macOS and Windows |
| [Shiny.Speech.Whisper](https://www.nuget.org/packages/Shiny.Speech.Whisper) | 4.0.0 | Speech to text with Whisper on every platform, live and from a recorded note's file, through [Whisper.net](https://github.com/sandrohanea/whisper.net) and whisper.cpp (MIT); its model catalog and checks |
| [Shiny.Speech.Parakeet](https://www.nuget.org/packages/Shiny.Speech.Parakeet) | 4.0.0 | Speech to text with NVIDIA's Parakeet TDT on every platform, through [sherpa-onnx](https://github.com/k2-fsa/sherpa-onnx) (Apache 2.0); the engine Dictation is best with, and its two models |
| [Shiny.Net.Http](https://www.nuget.org/packages/Shiny.Net.Http) | 7.3.1 | Downloading Whisper's models: resumable, retried when the connection comes back, and carried on after a restart |
| Shiny.ImageConvert, Shiny.DocumentConvert, Shiny.MovieConvert | in `src/` | The Converter tab. Copied in from Shiny's conversion libraries (MIT) and built with Notcho; see below |
| [SkiaSharp](https://www.nuget.org/packages/SkiaSharp) | 4.159.0 | Shiny.ImageConvert's decoding, resizing and encoding |
| [MetadataExtractor](https://www.nuget.org/packages/MetadataExtractor) | 2.10.0 | Shiny.ImageConvert's EXIF reading, so pictures come out the right way up |
| [DocumentFormat.OpenXml](https://www.nuget.org/packages/DocumentFormat.OpenXml) | 3.5.1 | Shiny.DocumentConvert's Word and Excel files |
| [PdfPig](https://www.nuget.org/packages/PdfPig) | 0.1.16 | Shiny.DocumentConvert reading PDFs |
| [PeachPDF](https://www.nuget.org/packages/PeachPDF) | 0.10.1 | Shiny.DocumentConvert writing PDFs |
| [AngleSharp](https://www.nuget.org/packages/AngleSharp) | 1.11.1 | Shiny.DocumentConvert's HTML |
| [Shiny.Extensions.DependencyInjection](https://www.nuget.org/packages/Shiny.Extensions.DependencyInjection) | 6.0.3 | `[Singleton]`-attributed services, registered by a source generator |
| [Microsoft.Maui.DevFlow.Agent](https://github.com/dotnet/maui-labs) | 0.1.0-preview.17 | Debug builds only: UI inspection and automation |

| Apple framework / service | Used for |
|---|---|
| AppKit (`NSAppleScript`, `NSWorkspace`, `NSPasteboard`, `NSSharingService`) | Now Playing in Music and Spotify; the file tray's copy, reveal, open and AirDrop |
| AVFoundation | The mirror's camera and voice notes' microphone; converting movies; reading translations aloud (`AVSpeechSynthesizer`, through Shiny.Speech) |
| ImageIO | Converting HEIC and AVIF pictures; making and shrinking GIFs |
| ScreenCaptureKit (`SCScreenshotManager`, `SCStream`) | The Capture tab: screenshots, and recordings written by AVFoundation, with Notcho's own windows filtered out |
| [ffmpeg](https://ffmpeg.org) (if installed) | Converting MKV, AVI and WebM movies; on Windows and Linux, every movie and GIF |
| IOKit USB (UVC) | A USB webcam's own brightness |
| IOKit power management (`IOPMAssertionCreateWithName`) | Keep Awake: the same "prevent idle sleep" assertions `caffeinate` takes, listed in `pmset -g assertions` |
| CoreAudio / AudioToolbox | Output volume and mute |
| DisplayServices (private) | Built-in display brightness; there is no public API on Apple silicon |
| IOKit, mach `host_statistics`, `sysctl`, `getifaddrs` | GPU utilisation, disk bytes, CPU and memory, network bytes |
| EventKit | Calendar events |
| Contacts (`CNContactStore`, through Shiny.Contacts) | The Contacts tab |
| [Open-Meteo](https://open-meteo.com) | Forecasts and city search: free, no API key |
| [ESPN](https://www.espn.com) | Scores, schedules, box scores, standings and team logos, from its public site API: free, no key |
| [Yahoo Finance](https://finance.yahoo.com) | Stock, fund, index, currency and crypto prices and symbol search, from its chart data: free, no key |
| [Bluesky](https://bsky.app) | Posts and profiles from its public AppView API: free, no account |
| [X API v2](https://developer.x.com) | X posts, with your own bearer token on a plan that allows reading |
| GitHub, GitLab, Azure DevOps, Gitea / Forgejo REST APIs | Open issues, pull requests and CI runs (GitHub Actions, GitLab pipelines, Azure Pipelines, Gitea Actions) |
| [MyMemory](https://mymemory.translated.net) | The Translation tab, by default: free, no account or key, a daily allowance per network |
| [DeepL API](https://www.deepl.com/pro-api) | The Translation tab, with your own key (free or paid plan), when one is saved |
| [Hugging Face](https://huggingface.co/ggerganov/whisper.cpp) | Whisper's models, from the whisper.cpp repository, only when you download one |
| [OpenStreetMap Nominatim](https://nominatim.org) | The name of where you are on Windows and Linux, through Shiny.Gps's geocoder. © OpenStreetMap contributors |

## Permissions

| Feature | Asks for | Notes |
|---|---|---|
| Now Playing | Automation (Music, Spotify) | Asked once per player, the first time it's running. A player that isn't running is never contacted, because asking it would launch it. |
| Weather | Location | Only when "Show the weather where I am" is on. Cities you add need nothing. On Linux it's GeoClue's to give; if it stops answering, `sudo systemctl restart geoclue` ([more in the guide](https://shinysoftware.github.io/Notcho/docs/weather.html#linux-location)). |
| Calendar | Calendars, full access | From the Calendar tab or Settings ▸ Calendar. |
| Mirror | Camera | The first time the Mirror tab opens. |
| Voice Notes | Microphone | The first time you record. |
| Speech to text with Apple's recognizer | Microphone and Speech Recognition, and Dictation turned on | The first time something listens. Whisper needs only the microphone. |
| Contacts | Contacts | From the Contacts tab or Settings ▸ Contacts. macOS only. |
| NotchoDeck Remote | Incoming network connections | Only with the macOS firewall on, the first time Remote turns on. Remote is off until you turn it on. |
| Notcho Drop | Incoming network connections, and Local Network on macOS | Only with the firewall on, the first time receiving starts (Windows Defender asks on its own). Turn receiving off in Settings ▸ Drop and nothing listens. |
| Notcho pairing (clipboard sharing, settings sync) | Incoming network connections, and Local Network on macOS | Only with the firewall on, the first time Notcho opens (Windows Defender asks on its own). Turn off **Pair with my other computers** in Settings ▸ Computers and nothing listens. |
| Share | Incoming network connections | Only with the macOS firewall on, the first time sharing starts. Sharing is off until you start it, and stops when Notcho quits. |
| Presentation's slide keys, Press keys, and a phone's mouse and keyboard | Accessibility (macOS) | The first time one is used. A phone also needs **Let paired phones use the mouse and keyboard** on, and its own permission, in Settings ▸ Deck. A new build of Notcho may need allowing again. |
| Menu Bar | Accessibility (macOS), and Screen Recording for the items' pictures | Asked from the Menu Bar tab or Settings ▸ Menu Bar. Without Screen Recording each item shows its app's icon instead. |
| Draw's keys | Accessibility (macOS), and Screen Recording for the magnifier | Asked from Settings ▸ Draw. The Draw tab's buttons, and drawing itself, need nothing; showing keys needs Accessibility, clicks don't. |
| Clean | Accessibility (macOS) | Asked from the Clean tab or Settings ▸ Clean. Nothing can be blocked without it. |
| Snap | Accessibility (macOS) | Asked from the Snap tab or Settings ▸ Snap. Moving windows, the shortcuts and dragging all need it; Windows asks for nothing. |
| Capture's Text and Colour | Screen Recording (macOS) | As screenshots do. |
| Snippets' text expansion | Accessibility (macOS) | Asked from Settings ▸ Snippets. Clicking a snippet on the tab needs nothing. |
| Logitech Litra lights | nothing on macOS and Windows; a udev rule on Linux | Writing to a Litra over USB needs no permission on a Mac (Input Monitoring is only for reading keyboards) or on Windows. Linux keeps hidraw devices for root unless a udev rule gives them to you; see [Lights](#lights). |
| Presentation mode | nothing | Hiding the desktop's icons relaunches Finder, and hiding the Dock relaunches the Dock, as changing them by hand does. Light or dark mode needs no permission on current macOS; where it falls back to System Events, it asks for Automation the first time. Focus runs your own two shortcuts with the `shortcuts` tool. |
| NotchoDeck keys that run Shortcuts or scripts | nothing, but off by default | Turn on **Allow scripts and Shortcuts** in Settings ▸ Deck first. |
| Everything else | nothing | |

## How it works

- **Low power.** Nothing polls while nothing changes. Music and Spotify announce every play, pause and track change in a distributed notification; CoreAudio listeners report volume, mute and output-device changes; DisplayServices reports brightness. The notch's clock ticks once a second only while something on screen counts seconds (a running timer, a playing track's position, the System tab) and once a minute otherwise. A countdown is a single timer set for its end.
- **The look** is Apple's dark system palette, SF Symbols (drawn once into cached images, so no icon assets ship), and Maui.Graphics drawing for the rings, bars and charts, which repaint in place without rebuilding anything.

- `NotchController` runs the notch in one of three modes (peek, panel, HUD). It rebuilds the content when its structure changes and updates text in place otherwise. The AppKit head never creates native views for children added to an on-screen layout, so a content swap is a fresh page, and so is a change to the Settings page's lists.
- **Keep Awake** takes a power assertion on macOS, `SetThreadExecutionState` on Windows, and a logind sleep inhibitor plus the desktop's idle inhibitor (freedesktop ScreenSaver, or GNOME's session manager) on Linux. Each is released by the system when the app quits, however it quits, so a crash never leaves the computer unable to sleep. A timed session is one timer set for its end, like the countdown.
- **Now Playing** uses AppleScript, not MediaRemote. Since macOS 15.4 the system-wide now-playing API returns nothing to apps without an Apple entitlement, so only Music and Spotify are seen.
- **Weather** comes from Open-Meteo, which converts units server-side, so switching °C/°F refetches. Forecasts are cached for 20 minutes per place.
- **News and RSS** read each feed with `System.Xml.Linq`, matching elements by local name so RSS 2.0, RSS 1.0 and Atom all parse the same way, and strip the feeds' HTML down to plain lines. A feed is cached for ten minutes (a minute after a failure); only the chosen chip's feeds are fetched, when the tab opens and on the minute while it shows. A feed's first answer shows as soon as it arrives rather than waiting on the slowest network; after that, the tab rebuilds once per refresh, and only when a feed actually brought new stories.
- **Sports** comes from ESPN's public site API. Each kind of data is cached for as long as it can go stale: a game that's on is fetched again every 20 seconds (while the tab shows it, or it's the game picked for the closed notch), a finished day once an hour, standings every half hour. A refresh rebuilds the tab only when a score or a status actually changed, so a quiet minute doesn't lose your scroll position. Logos are fetched at 96 px through ESPN's image service, kept on disk, and set on their images in place as they arrive.
- **Social, Code and Stocks** fetch only the chosen chip's accounts, when the tab opens and on the minute while it shows, each once its answer has gone stale: Bluesky posts after five minutes and X posts after fifteen (every X read counts against your plan); issues and pull requests after five minutes; CI runs after two with a token, every minute while one is running, and ten for GitHub without a token, since that's 60 calls an hour and runs take one per repository; a stock after a minute while its market is open and fifteen while it's closed. A failure keeps what was showing and says why under the list. Each provider is a `CodeSource` over its REST API; GitHub's issues come from its search API, the others' from their group, project or owner endpoints, and an Azure DevOps project's issues are its open work items, found with a WIQL query.
- **Tokens** (GitHub, GitLab, Azure DevOps, Gitea and X) are kept in Notcho's database, apart from the settings, go into a backup only encrypted with the password you give it (Settings ▸ General ▸ Backup & Restore), and are never shown again once saved. One is kept per server, and for Azure DevOps per organisation, since that's what its tokens belong to.
- **Contacts** are read once through Shiny.Contacts, thumbnails only, and kept until the Contacts framework says they changed. The search is typed into the quick entry popup, like tasks, since the notch can't take the keyboard.
- **Colours and glass** are painted by each head's own Border handler (`NotchSurfaceHandler`). The AppKit and GTK backends paint a Border's solid colour but leave a gradient clear, so the Mac draws gradients as a `CAGradientLayer` and Linux as a CSS `linear-gradient`. On the Mac, frosted glass is an `NSVisualEffectView` behind the Border's content, blurring behind the window, cut to the notch's shape with a mask image.
- **Settings shows and hides rows in place.** A switch or choice that brings rows with it (the two width sliders, the hover delay, the colour pickers) changes them without rebuilding the page, so the window doesn't flash or lose its place. Every such row is drawn when the page opens and hidden right after if it isn't wanted, since the AppKit head won't draw a row first shown on a page already on screen.
- **Text entry** lives in Settings, an ordinary window, and in the quick entry popup for tasks, events and the contacts search. The notch window is borderless and doesn't take keyboard focus; the exceptions are the Translation and Post tabs on a Mac, whose text boxes the panel lets take the keyboard while you type in them.
- **NotchoDeck** is four projects. `Notcho.Deck.Contracts` holds the layout model, the one rule that turns a key's three faces into what's drawn (`KeyFaces.Resolve`, used for the notch and the phone alike), layout editing (move, swap, folders, resizing without losing a key) and the wire format. `Notcho.Deck.Server` serves it with Shiny.Net.HttpServer, knows nothing of MAUI, and talks to the deck through `IDeckHost`: the API, pairing, device tokens, the event stream, coalescing a dial drag into a few changes, and the embedded phone app. `Notcho.Deck.Web` is the Blazor WebAssembly phone app. In Core, `DeckCatalog` turns Notcho's services into key and dial actions, and `DeckService` owns the layout, runs presses on the main thread and tells the notch and the phones what changed. The phone app's files are served with `no-cache` and ETags, so an updated Notcho never leaves a phone running old files; and since browsers only give `crypto.subtle` to secure pages, which .NET's WebAssembly runtime insists on, the page supplies the one SHA-256 it needs over plain HTTP. Each phone page's part of the server is a module at `/api/p/{id}`, behind the server's one set of checks: Remote and Gamepad keep their own tuned WebSockets, while the Prompter page's two modules (`teleprompter` for Script mode, `presenter` for Slides mode) and the Music page's (`music`, in the Media chip) are Shiny.UniversalHubs hubs, HTTP only, mounted on the Deck's own server: it checks the page's Origin, hands the upgrade to the hub, and checks the phone's token from the hub handshake before the hub hears of it, so revoking a phone or hiding its page closes its hub connections as it does its sockets. The phone talks to them through the hubs' generated client in C#; slide pictures, the Music page's artwork and deck uploads stay plain HTTP beside them.
- **The Converter** is built on three of Shiny's conversion libraries, copied into `src/` (`Shiny.ImageConvert`, `Shiny.DocumentConvert`, `Shiny.MovieConvert`, MIT licensed) and built for Notcho by `src/Shiny.Convert.props`: `net11.0` for every head, plus `net11.0-macos` on a Mac so their Apple code (ImageIO, AVFoundation) compiles in. `ConverterService` sniffs each file (pictures by their header, documents by their contents, movies by their container) and asks each library what it can write on this computer, so a format is only offered when it'll work. Conversions run one at a time, off the main thread, into memory or a temporary file first, so a failed conversion leaves nothing half-written behind.
- **Units** keeps the number as typed, digits and all, so a trailing point or zero survives, and converts with `UnitConverter`. Typing redraws the numbers in place; only a new quantity or unit rebuilds the tab.
- **Share** is its own project, `Notcho.Share.Server`, which like the deck's server knows nothing of MAUI. One middleware sits in front of everything: it sends the network to HTTPS, serves the page's own files, checks the session, and requires the page's `X-Notcho-Share` header on anything that changes the folder, which a page on another site can't add without asking first (and it's never allowed). Sessions are a random token in an HttpOnly, Secure, SameSite=Strict cookie, kept only in memory. Every path a browser names goes through one resolver that refuses `..`, hidden files and symbolic links that lead outside the folder. Uploads are counted as they're written by wrapping the tus store, downloads by wrapping the file stream the ranged download reads, and speeds are smoothed once a second for the notch.
- **The strip** holds `StripTabs` (the favourites, in order, at most 14); everything else is in All tabs, which is a pseudo-tab (`NotchTab.AllTabs`) the controller opens like any other but never keeps as the last tab. The strip's buttons share the room left after what has a fixed width (the open tab's pill, a visiting tab and its star, All tabs with its name): All tabs gives up its name before the favourites give up any room, and only past that do the symbols come down.
- **Passwords** draws every character with `RandomNumberGenerator.GetInt32`: each kind's count first, from its own characters, then the rest of the length from the kinds set to "at least", then a shuffle so the required characters aren't bunched at the front. Strength is the bits each character carries, summed over the password.
- **Capture** is `CaptureService` over each head's `IScreenCapture`. On macOS it's ScreenCaptureKit directly rather than Shiny.ScreenRecorder, which can't crop to an area or leave the app out: a content filter that excludes Notcho's own app, the stream's source rectangle for an area, `SCScreenshotManager` for stills, and an `SCStream` whose frames (and system audio and microphone) AVAssetWriter writes as they arrive. Area and window picking are see-through windows over each display above everything, which then hold the pick lit until it's clicked; a recording's Record and Stop bar is a non-activating panel, so the app you're working in keeps the focus; windows come from the window server front to back, and only ordinary windows of other apps can be picked. On Windows, stills are GDI copies of the screen and recordings are Shiny.ScreenRecorder; an area is picked on per-monitor layered Win32 windows drawn with SkiaSharp (per-monitor DPI aware, left out of captures), and since Windows.Graphics.Capture can't crop, an area's recording is of its display, cropped by `MediaComposition` when it stops. A GIF goes through Shiny.MovieConvert, which treats GIF as one more container: ImageIO on macOS, ffmpeg's palette filters elsewhere.
- **Presentation** is a profile run by `PresentationService` over each head's `IPresentationDesktop`, the deck's Remote and the display service: Finder's `CreateDesktop`, the Dock's `autohide` and SkyLight's appearance calls on a Mac, Explorer's Hide icons, the taskbar's auto-hide and the Personalize registry values on Windows, GNOME's or XFCE's settings on Linux. What to change and put back is decided by `PresentationPlan`, which is tested on its own. What it changed is written down as settings, so a crash is put right at the next start; a resolution on a Mac is set for Notcho only, so macOS puts it back itself. A phone's mouse and keyboard is a WebSocket on the Deck's port (`/api/p/remote`, the Remote page's module), refused unless its `Origin` names the host and its first frame is a paired phone's token; moves, clicks, scrolls, keys and text become `CGEvent`s posted to the HID tap on a Mac and `SendInput` on Windows. On the phone a plain script owns the socket and every touch, so a pointer move never goes through Blazor.
- **Draw** is `DrawService` over each head's `IScreenDrawing`: a see-through window over every display, above the screen saver's level so it's over a slide show, that never takes the keyboard (a non-activating panel on macOS, a `WS_EX_NOACTIVATE` layered window on Windows) and lets every click through until a tool starts. While a tool draws it's washed with a colour too faint to see, as both systems send clicks on fully clear pixels to the window below. Shapes are kept in points per display and drawn with Core Graphics on macOS and SkiaSharp on Windows, from one set of arithmetic in the SDK (`DrawGeometry`: Shift's 45° and squares, the arrowhead). Each tool's key is an owner of its own with `IGlobalKey`, so tools never share a key with each other or with Dictation, Capture and the Menu Bar. A stop takes away only what was drawn since that tool started, so tools kept until cleared and tools kept until released can be mixed.
- **Snap** is `SnapService` over each head's `IWindowSnapper`. Where a layout puts a window is one set of arithmetic in the SDK (`SnapGeometry`: each layout's frame in a display's usable area with whole gaps between windows and round the edges, which edge or corner a drag is at, which display a window or the pointer is on, moving between displays, AppKit's flipped frames and Windows' invisible borders), in each display's own units, the gap scaled to them. On a Mac, windows come from the window server's list front to back (the first ordinary window of another app is the one in front, so the notch never counts) and move through Accessibility, matched to their element by their frame; NSScreen's visible frames are flipped to Accessibility's top-left points against the primary display's height. On Windows, the foreground window (or the next one down the stack when it's Notcho's) moves with `SetWindowPos` in physical pixels, its rectangle grown by the invisible resize borders DWM's extended frame shows, a maximised window restored first, and moved to a display of another scale before it's sized. Each layout's shortcut is an owner of its own with `IGlobalKey` (`Snap.<layout>`): the one tap or hook now watches shortcuts (a key pressed with exactly its modifiers, kept from the app) as well as keys held on their own. Drags are followed by an event tap on the left button on a Mac and a low-level mouse hook on Windows, each only while dragging is on; the preview is a see-through, click-through window per display that never activates.
- **Display** is `DisplayService` over each head's `IDisplayControls`, every call off the main thread, since DDC/CI blocks for tens of milliseconds at least. On Apple silicon DDC/CI goes through `IOAVService`, matched to each display by its EDID, writing only brightness (VCP 0x10) and contrast (0x12) within the maximum the monitor reported. A trial resolution is set with `kCGConfigureForAppOnly`, which macOS undoes itself if Notcho quits, and kept with `kCGConfigurePermanently`.
- **The speed test** downloads and uploads growing chunks over several connections at once from `speed.cloudflare.com`, stepping up until a step takes long enough to measure, and leaves out steps short enough to be mostly connection start-up.
- **Chips.** Each feature is a project under `src/Chips/` (shared services, such as the tray's file list and speech to text, under `src/Libraries/`), built on `Notcho.Sdk`. A chip's `Configure` registers its tab, Settings page, Deck actions, items, drop targets, presentation steps and background work through a `ChipBuilder`; `Notcho.Core` references only the SDK, and the heads register the chips (`AddNotchoDefaultChips`, then Mirror and AirPlay where they can show them). A chip's settings are one `ChipSettings` class, kept as a JSON document in a DocumentDb SQLite file and read from the old settings by key the first time. Chips never reference each other: one that needs another's service says `chip.Requires(id)`, and is left out with a reason if that one didn't start. Tab ids are the names they had before, so the strip, the last tab, Deck keys and debug builds' `--open` carry on unchanged.
- **Notcho Drop** has its own HTTPS server and a certificate made for it once, which names no host or address, so its fingerprint never changes and trust is pinned to it. An offer is signed with the sender's key and checked by the receiver, and the sender checks the receiver's certificate against the fingerprint in its mDNS record (or the trusted one). Only one offer waits at a time, offers are rate limited, sizes are checked against free space before yes, an upload is stopped once it passes its declared size, names are cleaned (no folders, no `..`) and written to a `.partial` file that's moved into place when complete.
- **Notcho pairing** is one HTTPS server (`Notcho.Link`) with a certificate on both ends: Notcho Drop's identity, so a computer's fingerprint is the same for both. Pairing is SRP-6a (RFC 5054's 2048-bit group, SHA-256) with the six-digit code as the password, so the code never crosses the wire and a wrong guess teaches nothing; the SRP user name is both certificates' fingerprints, so a computer relaying between two others pairs with neither. After that a feature's message (`POST /link/v1/c/<channel>`) is taken only from a paired fingerprint, with the channel's feature on for it, under the channel's size limit and a rate limit. The client pins each computer's fingerprint, keeps one connection pool per computer, and tries each address mDNS gave.
- **Settings sync** stamps every setting written (through a chip's settings class, its own bookkeeping, a restore) and every secret set with a hybrid logical clock: the wall clock in milliseconds, a counter, and the computer's id for ties, kept in `chips.db` beside the settings. A change is pushed a couple of seconds later, in batches; on connecting (and every ten minutes) two computers compare a digest of each chip's stamps, and the one asked answers with its settings of each chip that differs, the other sends its own back, and each takes what's newer. What arrives goes in as a restore would (migrated, checked against the kind each setting holds, `LocalKeys` and `MachineKeys` left alone, each chip told), keeping the stamp it came with, so it isn't sent back.
- **One codebase, three desktops.** `Notcho.Core` holds the views, the controller, Settings and the services; each head (`Notcho` for macOS, `Notcho.Windows`, `Notcho.Linux`) implements a handful of `Platform` interfaces (volume, brightness, system counters, now playing, files, location, icons) and registers them with Shiny's DI source generator. The Contacts tab (Shiny.Contacts has no Windows or Linux implementation) is the one feature only the Mac has; the Capture tab is on all three, through each head's `IScreenCapture`.

## Known limits

- Now Playing only sees Apple Music and Spotify (see above).
- Frosted glass is macOS only: Windows and Linux can't blur what's behind a window, so Settings doesn't offer it there.
- The brightness slider under every tab is the built-in display's. The Display tab reaches external monitors over DDC/CI, which most support but some turn off in their own menus, and a few (and many docks and adapters) don't pass on. Resolution can't be changed on Linux under Wayland.
- A phone's mouse and keyboard aren't available on Linux yet, and on Windows they can't reach a window running as administrator.
- The mirror can only change the camera's own brightness on a USB (UVC) webcam. A MacBook's built-in camera has no setting an app can change, so there the slider brightens the mirror alone.
- Menu Bar can't make room that isn't there: on a MacBook with a notch, showing more hidden items than fit right of it still leaves the leftmost hidden, and opening one of those from the tab says **No room**. Moving items between sections is done by ⌘-dragging in the menu bar for now, not from the tab. Most of the system's own items don't say what they are, so the tab names them "macOS" under their picture.
- Open at login registers the app wherever it is when you switch it on. Move it to `/Applications` first, or the login item points at the old location.
- The Processes tab lists only your own processes: other users' and the system's can't be read (or quit) without elevation. Network per process is macOS only (through `nettop`); Windows and Linux keep no per-process network counters an app can read. On Windows the disk column is all of a process's I/O, as Task Manager counts it.
- News headlines come from each network's public RSS feeds, which they can move or stop at any time (CNN's stopped in 2023; CTV moved its in 2025). A feed that stops answering shows as couldn't-load rather than going quietly empty.
- Stock prices come from Yahoo Finance's chart data, which Yahoo doesn't document and which may be delayed. Bluesky posts come from its public AppView API; X posts need your own API token and plan. LinkedIn has no API for reading feeds, so it isn't offered.
- CI runs for a user or organisation come from its six most recently active repositories, not all of them. Gitea's Actions API is newer than the rest (1.22 and up, and Forgejo's own), so older servers show issues and pull requests but no builds.
- Sports data comes from ESPN's public site API, which ESPN doesn't document or promise to keep as it is. If it changes, the Sports tab shows that it couldn't load rather than wrong scores.
- Files can't be dragged *out* of the tray yet (the AppKit head has no drag source). Use Copy, then paste in Finder.
- NotchoDeck on the notch shows a key's Pressed face while it runs rather than while it's held (the AppKit head reports no press-down), and a key marked "ask before running" arms on the first click and runs on the second, since the notch can't show a dialog. The phone does both properly.
- The Converter turns one file into one file: it doesn't merge, split or batch-rename, and a document's look (fonts, columns, page layout) is simplified on the way between formats. Movies other than MP4, MOV and M4V need ffmpeg installed, and so do all movies on Windows and Linux.
- The Capture tab doesn't record a scrolling page or read text off the screen. Sound in a recording is macOS only (the microphone from macOS 15); on Linux an area is picked in the desktop's own dialog, and the closed notch can be in a screenshot of the whole screen, since the portal can't leave it out. macOS applies a new Screen Recording permission only once Notcho is opened again.
- Share's public link uses pinggy's free tunnels: the address includes your public IP address, changes if the tunnel reconnects, and lasts 60 minutes before it has to be opened again. On your network, browsers warn about the certificate the first time, since it's this computer's own.
- Share serves one folder at a time. Deleting a folder from the page removes everything in it (after the browser asks). A download's progress in the notch runs a little ahead of what's arrived, because bytes are counted as they're handed to the network.
- Translation without a DeepL key relies on MyMemory's free allowance (about 5,000 characters a day per network) and takes text 500 bytes at a time, so long text goes in pieces split at sentences. At most 2,000 characters are translated at once. Apple's on-device Translation framework is Swift-only, with no Objective-C interface .NET can bind to, so it isn't used. Reading aloud uses the voices installed on the computer; a language with no voice installed is read by the default voice.
- Notcho pairing, clipboard sharing and settings sync work on the local network only, between computers with Notcho open; settings changed on a computer that's away go when it's back. An older Notcho (before Notcho pairing) can't pair or share a clipboard with an updated one.
- Notcho Drop works on the local network only, between computers with Notcho open, and a transfer cut off part way starts again rather than picking up where it stopped. A firewall that blocks mDNS (UDP 5353) or Drop's port keeps computers from finding each other.
- Dictation's pill over everything is macOS only; Windows shows Dictation in the notch and on the plate.
- NotchoDeck's sliders don't follow the scroll wheel yet (the jog dials do, on macOS and Windows; on Linux they're dragged). Remote announces itself to other Notchos over mDNS, for switching between computers, but a phone still opens it by its address or the computer's own `.local` name, as a browser has no mDNS of its own.
- With HTTPS on, a new certificate (made when the computer is renamed, near expiry, or by hand) has to be trusted on each phone again.

## Built on Shiny open source

Notcho is a showcase for **[Shiny .NET](https://www.shinylib.net)**, the free, MIT-licensed family of libraries for .NET MAUI, Blazor, ASP.NET Core and native apps that ShinySoft Technologies maintains. They supply the device, background, data and UI layers so an app can concentrate on what it does. The notch itself, the music bars, the settings page, open at login and the calendar all come from Shiny packages anyone can use in their own apps.

| Shiny library | What Notcho uses it for | Docs | Source |
|---|---|---|---|
| **Shiny.Maui.Controls** | The System tab's speed gauge, and `NotchView`: the black surface that grows out of the camera housing and morphs to fit the peek, the panel and the HUD | [shinylib.net/controls](https://www.shinylib.net/controls/) | [shinyorg/controls](https://github.com/shinyorg/controls) |
| **Shiny.Maui.Controls.Desktop** | `INotchWindowService` (the borderless notch window, hover tracking and the camera cut-out's size), and file drop onto the tray | [Desktop controls](https://www.shinylib.net/controls/) | [shinyorg/controls](https://github.com/shinyorg/controls) |
| **Shiny.Core** | Hosting and DI, platform permissions, and `IAppStartupInstaller` for open at login | [Core](https://www.shinylib.net/client/core/) | [shinyorg/shiny](https://github.com/shinyorg/shiny) |
| **Shiny.Calendar** | Every calendar you have, and the events in the Calendar tab and the "meeting soon" peek | [Calendar](https://www.shinylib.net/client/calendarstore/) | [shinyorg/shiny](https://github.com/shinyorg/shiny) |
| **Shiny.Contacts** | Your contacts in the Contacts tab, kept current as they change | [Contacts](https://www.shinylib.net/client/contactstore/) | [shinyorg/shiny](https://github.com/shinyorg/shiny) |

Notcho also runs on **[.NET MAUI for macOS (AppKit)](https://github.com/dotnet/maui-labs)**, the native AppKit backend for .NET MAUI (not Mac Catalyst). Shiny also maintains community MAUI backends for macOS and Apple TV in [mauiplatforms](https://github.com/shinyorg/mauiplatforms).

### More from Shiny

If you're building with .NET, the rest of the Shiny ecosystem is free to use:

- **Foundation:** [Mediator](https://www.shinylib.net/mediator/), [Actors](https://www.shinylib.net/actors/), [Dependency Injection](https://www.shinylib.net/di/), [Reflector](https://www.shinylib.net/reflector/), [Localization Generator](https://www.shinylib.net/localizegen/)
- **Hardware and connectivity:** [BluetoothLE](https://www.shinylib.net/client/ble/), [BLE Hosting](https://www.shinylib.net/client/blehosting/), [Beacons](https://www.shinylib.net/client/beacons/), [Locations](https://www.shinylib.net/client/locations/gps), [OBD](https://www.shinylib.net/obd/), [Network Discovery](https://www.shinylib.net/client/discovery/), [Wi-Fi](https://www.shinylib.net/client/wifi/)
- **Device data:** [Music](https://www.shinylib.net/music/), [Health](https://www.shinylib.net/health/), [Contacts](https://www.shinylib.net/client/contactstore/), [Calendar](https://www.shinylib.net/client/calendarstore/), [App Store](https://www.shinylib.net/client/appstore/)
- **AI:** [AI Conversations](https://www.shinylib.net/aiconversation/), [Speech](https://www.shinylib.net/speech/)
- **Background:** [Jobs](https://www.shinylib.net/client/jobs/), [Local Notifications](https://www.shinylib.net/client/notifications/), [Push](https://www.shinylib.net/client/push/), [HTTP Transfers](https://www.shinylib.net/client/httptransfers/)
- **UI:** [80+ MAUI and Blazor controls](https://www.shinylib.net/controls/), [MAUI Shell](https://www.shinylib.net/mauishell/)
- **Data and server:** [DocumentDb](https://www.shinylib.net/documentdb/), [Data Sync](https://www.shinylib.net/client/datasync/), [Stores](https://www.shinylib.net/stores/), [HTTP Server](https://www.shinylib.net/httpserver/), [ASP.NET Extensions](https://www.shinylib.net/aspnet/)

Browse everything at **[shinylib.net](https://www.shinylib.net)** or on GitHub at **[github.com/shinyorg](https://github.com/shinyorg)**. Packages are on [NuGet](https://www.nuget.org/profiles/aritchie).

## About ShinySoft Technologies

<p align="center">
  <a href="https://shinysoft.biz">
    <picture>
      <source media="(prefers-color-scheme: dark)" srcset="docs/brand/shinysoft-logo-dark.png" />
      <img src="docs/brand/shinysoft-logo-light.png" width="380" alt="ShinySoft Technologies" />
    </picture>
  </a>
</p>

Notcho was designed and built by **[ShinySoft Technologies](https://shinysoft.biz)**, the company behind Shiny .NET. We've spent 25+ years shipping software for people who work away from a desk: fleets, warehouses, job sites, hospitals and connected hardware. We build apps like this one for clients, and we maintain the open-source libraries that make them possible.

| Engagement | What you get |
|---|---|
| **[Fractional CTO](https://shinysoft.biz/services/)** | Senior technical leadership without a full-time hire: architecture, roadmap, build-vs-buy, hiring and code review |
| **[Team Augmentation](https://shinysoft.biz/services/)** | Senior engineers who ship from day one, unblock stalled or inherited codebases, and leave standards that last |
| **[Idea to Product](https://shinysoft.biz/services/)** | Discovery and analysis that turn a rough concept into a scoped, costed, buildable plan |

What we build:

- **Mobile and desktop with .NET MAUI:** iOS, Android, Windows and macOS, including native AppKit apps like this one
- **IoT and Bluetooth:** BLE central and peripheral, device fleets and hardware integration
- **Fleet and field operations:** location tracking, geofencing and telematics where connectivity isn't guaranteed
- **Cloud and web:** the ASP.NET Core services behind the device
- **Modernization:** legacy .NET Framework and Xamarin apps moved onto current platforms
- **AI:** practical, measured, and your data stays yours

Want something like Notcho for your product or team? **[shinysoft.biz](https://shinysoft.biz)** · **[allan@shinysoft.biz](mailto:allan@shinysoft.biz)** · [LinkedIn](https://www.linkedin.com/company/shiny-soft) · [BlueSky](https://bsky.app/profile/shinylib.net) · [YouTube](https://www.youtube.com/@GoneDotnet)

## License

Notcho is released under the [MIT license](LICENSE). Copyright © 2026 Allan Ritchie.

"Notcho", "ShinySoft Technologies" and the ShinySoft and Notcho logos are trademarks of ShinySoft Technologies; the MIT license covers the code, not the names or logos.

The AirPlay helper, `notcho-fairplay` in [`src/Notcho.FairPlay`](src/Notcho.FairPlay), is a separate program built from UxPlay's playfair and stays under the **GPL-3.0-or-later**; see its README. The **Shiny .NET libraries** Notcho depends on are separate projects, also under the [MIT license](https://github.com/shinyorg/shiny/blob/v5/LICENSE.md). Other third-party components keep their own licenses.

<p align="center">
  <sub>Made with ✨ by <a href="https://shinysoft.biz">ShinySoft Technologies</a> · Ontario, Canada</sub>
</p>
