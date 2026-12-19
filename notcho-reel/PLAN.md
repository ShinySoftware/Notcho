# Notcho product video: plan

How these product videos get made, then the storyboard for this one.

## How the movie is made

The video is a web page played one frame at a time. Nothing is filmed or edited by hand.

| File | What it does |
|---|---|
| `scene.html` | The whole video as one 1920×1080 page. `window.render(t)` draws the frame at `t` seconds, and `window.DURATION` is the length. |
| `music.js` | Writes `music.wav`, a soundtrack synthesised in code (no samples, no licences). |
| `render.js` | Opens the page in headless Chrome (Playwright), calls `render(t)` for every frame, screenshots it, and pipes the frames with the music into ffmpeg to make the H.264 MP4. |
| `assets/` | Screenshots, logos and fonts copied in, so the page needs no network while it renders. |

### Steps

1. **Gather the source material.** Read the product's README and website for its claims and its own words. Take screenshots from the repo (`docs/screenshots`, `website/assets/docs`) and brand colours and fonts from the website's CSS. Every line on screen must come from the product's own copy: no invented features or numbers.
2. **Storyboard.** Cut the story into 6-second scenes. 120 BPM gives 3 bars per scene, so every cut lands on a beat. Each scene makes one point: a kicker, a headline, one sentence and one visual.
3. **Build the scenes.** Each scene is `scene(start, end, build, render)`. `build` makes the DOM once, and `render(lt)` sets every property from the scene's local time `lt`, so any frame can be drawn on its own, in any order. There is no CSS animation and no state carried between frames. Shared easing helpers (`eo`, `eio`, `back`) and `enter()` give every entrance the same feel. The master `render` handles the background, the zoom-and-blur between scenes, the flash on cuts and the fades in and out.
4. **Check stills.** `node render.js stills 3,9.5,…` writes PNGs of chosen moments into `stills/`. Look at each scene at its busiest moment and fix overlaps and clipping before rendering the whole video.
5. **Music.** `node music.js` writes a track whose sections are timed to the scene list: drums come in on the first cut, there's a riser into each drop, and the music drops out for the outro.
6. **Render.** `node render.js video 30` renders every frame at 30 fps and muxes in the music. That's about 2,200 frames for 74 seconds, and takes a few minutes.
7. **Verify.** `ffprobe` checks that the video and audio streams are the same length. Watch it through once before it goes anywhere.

### Rules for the look

- Use the product's own brand: Notcho's nacho palette (brown-black `#140a05`, cheese `#ffc93c`, salsa `#ff5a4e`, guac `#8ac926`, turquoise `#2ec4b6`), Lilita One for display type, Pacifico for the script tagline and the system font for body text.
- Show real screenshots, never mock-ups of the app's UI. Simple drawn props (a laptop outline, a phone, a slide) are fine around them.
- Leave out any screenshot with a person or personal data in it (`mirror.png` is out).
- Text big enough to read at a glance: headlines 72px or more, body copy 34px.

## Storyboard (74 s, 120 BPM)

The thread through it: a MacBook's notch sits at the top of the screen, and it keeps opening into a real Notcho panel.

| # | Time | Scene | On screen | Assets |
|---|---|---|---|---|
| 0 | 0–6 | Intro | A dark desktop with the notch at the top. The pointer hovers it, the notch wobbles, the nacho-hat icon drops in, then "Notcho" and "Notcho Notcho Man! We got all the "fixins"." | `icon.svg` |
| 1 | 6–12 | The notch, put to work | The pointer hovers the notch, which opens into the Calendar panel. "Hover over it and it opens into a panel… Move away and it tucks back behind the camera." | `calendar-agenda.png` |
| 2 | 12–18 | Forty-five fixins | A count up to 45 beside All tabs. "Forty-five fixins, one bigger plate. Everything you glance at, piled under the camera." | `all-tabs.png` |
| 3 | 18–24 | New in 8.0: Keyboard and Mouse | A Mac and a PC side by side; the pointer crosses the edge from one to the other and types. "One keyboard and mouse for all your computers." | drawn |
| 4 | 24–30 | Meeting minutes | The Minutes panel; a recording dot and timer, then a summary card whose action items fly onto Tasks. | `minutes-tab.png` |
| 5 | 30–36 | Live captions | A slide with captions writing themselves across it as you speak. | `presentation-captions.png` |
| 6 | 36–42 | NotchoDeck | The Deck panel with keys lighting as they're pressed, and a phone showing the same deck (Remote). | `deck-tab.png` |
| 7 | 42–48 | Everything you glance at | Panels cascade in: Weather, Sports, Stocks, System, Ports, Tidy, Translation, Timer. | `*-tab.png` |
| 8 | 48–54 | Present it | Teleprompter and Draw, with an arrow drawn over a slide. | `teleprompter-tab.png`, `draw-tab.png` |
| 9 | 54–60 | Extra cheese | Pixel Pals, then a celebration of nachos and confetti over everything. | `pixels-tab.png` |
| 10 | 60–66 | Built on Shiny | "Built with .NET MAUI and Shiny open source", the Shiny Platform logo, MIT licensed. | `shiny-platform-dark.svg` |
| 11 | 66–74 | Outro | The icon, "Notcho", shinysoftware.github.io/Notcho, "Free · Signed and notarized · Updates itself", macOS 14+ on Apple silicon, the ShinySoft Technologies logo. | `icon.svg`, `shinysoft-logo-dark.png` |

## Music

A cumbia, the Mexican dance beat, at 120 BPM in G major (G–D–Em–C, two bars each) so every 6-second cut stays on the beat. It's all synthesised in `music.js`.

| Part | Pattern |
|---|---|
| Güiro | Never stops from 6 s: a long scrape on each beat, two short ones after it |
| Kick | Beats 1 and 3 (not four on the floor) |
| Congas | Slaps on 2 and 4, open tones on the "and" of 3 and 4 |
| Bass | Root on 1, fifth on 3, an octave pickup on the "and" of 4 |
| Accordion | Off-beat chord stabs, and an 8-bar melody from 12 s (two reeds a few cents apart, with bellows tremolo) |
| Timbal | A four-note fill into every scene cut |

The intro is a held accordion chord with a quick run up as the hat drops out of the notch (about 2 s). The band drops out for 40–42 s, leaving only the güiro with a riser into the montage. At 66 s it stops for the outro, with one final hit and a held G chord.

## Render

```sh
npm install          # playwright-core, once
node music.js        # music.wav
node render.js stills 3,9,15,21,27,33,39,45,51,57,63,70
node render.js video 30   # notcho-reel.mp4
```
