# Plan: Phone Sync (ContactDAV and CalendarDAV)

This computer's contacts (CardDAV) and calendars (CalDAV) served to the Contacts and Calendar apps on a phone, macOS,
Thunderbird or DAVx5, over HTTPS on the local network. A chip of its own (`Notcho.Chips.Dav`), with a page in Settings.

Out of scope: reaching it from outside the local network, reminders (VTODO), writing repeat rules, a .mobileconfig
profile, a contact's relationships over vCard.

## What we know today

- **Shiny.Net.HttpServer.CalDav** (3.2.0, matching our HttpServer) mounts both protocols in one call, `MapCalDav`, with
  discovery, `/.well-known`, sync tokens, ctags, ETag preconditions and UID checks done for any store. A store is
  collections of text objects with strong ETags, behind `ICalendarStore` and `IAddressBookStore`.
- **Shiny.Contacts and Shiny.Calendar** read and write the device's contacts and calendars, raise `Changed`, and are
  registered by the heads: contacts on macOS only; calendars on macOS and Windows; nothing on Linux.
- **Shiny.Calendar hands out occurrences, not series.** Each occurrence of a repeating event has an id of its own
  (`{eventId}|{start}`) that `UpdateEvent` and `DeleteEvent` reach, and repeat rules are read-only.
- **DAV clients sign in with Basic authentication**, a user name and password on every request, and HttpServer refuses
  Basic over plain HTTP off loopback. A pairing code doesn't fit a client that only asks for a password.
- **The computer has one certificate** for everything it serves (Remote, Share), from the Deck chip.

## Decisions

| Decision | Choice | Why |
|---|---|---|
| Where it lives | A chip, `Notcho.Chips.Dav`, with its own HTTPS server on port 47830 | DAV must be on whenever a phone syncs, unlike Remote; its own switch and port keep it apart. |
| When it runs | From launch, whenever contacts or calendars are switched on | A phone syncs in the background, whenever it likes. |
| Sign-in | A user name and a 16-character password per device, made in Settings and shown once; only its SHA-256 kept, in the secure store; removable | A DAV client can't pair; a password per device can be taken back without touching the others. |
| Transport | HTTPS only, with the computer's certificate; without one, it doesn't serve and Settings says why | The password goes with every request. |
| Principals | One, `notcho`: every device sees this computer's contacts and calendars | It's one person's computer. |
| Changes | Allowed by default, switchable off (collections then say read-only and writes are 403); read-only calendars stay read-only | What the user asked for, with an off switch. |
| Contacts | One address book; vCard 3.0 written from each contact; a phone's vCard mapped onto the device's contact, keeping its relationships and other dates | iOS and macOS write 3.0; a phone's edit mustn't lose what vCard can't carry. |
| Calendars | One collection per device calendar; events from 90 days back to a year ahead; each occurrence of a repeating event its own object, no RRULE; a new repeating event from a phone is refused (403) | What Shiny.Calendar can actually change; refusing beats silently saving one day. |
| ETags | A hash of the text written from the device's copy; a PUT returns none (RFC 4791 §5.3.4), so the phone reads it again | The text isn't kept byte for byte. |
| Names | Device objects named by their id, base64url, so the name gives the id back; what a phone creates keeps its own name and UID, written down in settings | A phone has to go on finding what it made by the name it gave it. |
| Caching | Listings kept until the store says it changed, or 30 seconds | Not every platform says when it changes. |
