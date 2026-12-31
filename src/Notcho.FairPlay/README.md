# notcho-fairplay

The FairPlay steps of AirPlay screen mirroring (`/fp-setup` and unwrapping the stream key), as a small
program of its own. Notcho's AirPlay runs it and talks to it over standard input and output; see the
protocol at the top of `main.c`.

## Licence

This program is **GPL-3.0-or-later**, because it is built from playfair:

- `playfair/` is copied unchanged from [UxPlay](https://github.com/FDH2/UxPlay) (`lib/playfair`, commit in
  `playfair/UPSTREAM`), under the GPL-3.0 in `playfair/LICENSE.md`.
- `replies.h` holds the four canned setup replies from UxPlay's `lib/fairplay_playfair.c`.
- `main.c` is new, and GPL-3.0-or-later like the rest.

It is a separate executable so that Notcho itself isn't a derivative of playfair: the two are only ever
run side by side and exchange a few hundred bytes per connection. That arrangement still needs a lawyer's
look before release (see docs/plans/airplay-receiver.md, How FairPlay ships). The source of this program is
published with every release that includes it.

## Building

`build.sh` builds it for the Mac (Apple silicon) or, elsewhere, with the system's C compiler for the machine it runs
on; the macOS head's build runs it and puts the result in the app bundle, and the Linux head's puts it beside the
program.
