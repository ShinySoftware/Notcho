# Plan: Notcho Drop

AirDrop between Notchos. Files in the tray can be sent to another Notcho on the same local network: a Mac to a Windows PC, a Linux box to a Mac, any pair. Pick "Send to…" on the tray, choose a nearby Notcho, and the other side asks to accept in its notch. Accepted files land in Downloads and in that machine's tray.

A machine can be marked as trusted (your own laptop, your desktop), and then its files are accepted without asking, like AirDrop between devices on one Apple ID.

This plan covers:

1. **Identity.** Who a Notcho is to the others: a name, an id, and a key that doesn't change.
2. **Discovery.** Finding the other Notchos nearby with mDNS, and being found.
3. **The protocol.** Offer, accept or decline, then the files, over HTTPS.
4. **Trust.** Asking, trusting a machine, and revoking it.
5. **The notch and Settings.** Sending from the tray, the accept prompt, progress, the Drop settings.

Out of scope: sending outside the local network (tunnels, relays), phones (no Notcho there), resuming a transfer cut off part way (tus could add it later), sending from anywhere but the tray.

## What we know today

- **The tray is a list of paths.** `FileTrayService` keeps references, not copies, files and folders both, saved in `AppSettings.TrayFiles`. `TrayTab` builds per-tile buttons (`Tile`), a right-click menu (`Menu`) and whole-tray chips (Copy, Share, Reveal, Clear). "Send to…" goes in all three.
- **mDNS is already in.** `Shiny.Net.Discovery` (`IMdnsManager`) publishes the AirPlay receiver. Only macOS registers it (`UseNotchAirPlay` calls `AddMdns()`); Windows and Linux need it registered too. On Apple it goes through Bonjour; on Windows and Linux it's a managed responder on UDP 5353 that coexists with Avahi and the Windows DNS client. Nothing browses today: `Browse` (a live stream of Found/Lost, keyed on `FullName`) and `Resolve` are new to us.
- **Bonjour needs the type declared.** `Info.plist` lists `_airplay._tcp` and `_raop._tcp` in `NSBonjourServices`; browsing a type that isn't listed silently finds nothing. The new type goes there. `NSLocalNetworkUsageDescription` needs a line about sending files.
- **Shiny.Net.HttpServer runs two servers already.** The Deck and Share each start their own with `autoStart: false`. Share already takes uploads (tus) and moves them to a free name (`SharePaths.Unique`, `MoveToFree`). Drop gets its own small server rather than sharing Share's: Share serves a folder to browsers behind a code, which is a different job with different routes.
- **The certificate we have moves.** The Deck's self-signed certificate (`DeckCertificate`, used by Share) puts the LAN addresses in its names, so it's made again when an address changes, and its fingerprint changes with it. Trust can't be pinned to that. Drop needs a key of its own that never changes.
- **There's no install identity.** The only per-install id is AirPlay's (`AirPlayIdentity`, Ed25519), made only when AirPlay is used. Drop makes its own.
- **The ask-in-the-notch pattern exists.** `DeckRemote.ApproveAsync`: a `TaskCompletionSource<bool>`, a pending value the notch shows with Allow and Deny, a 60 second timeout that counts as no, and `IsPinned` holding the notch open while it waits. The accept prompt is the same shape.
- **macOS isn't sandboxed.** No network entitlements needed. The first listen raises the firewall prompt where the firewall is on; Windows Defender raises its own on first bind. The Windows installer is Inno Setup (not MSIX), so no capability manifest.

## Decisions

| Decision | Choice | Why |
|---|---|---|
| Name | Notcho Drop; "Send to…" in the tray | Says what it does; doesn't borrow AirDrop's name. |
| Who can send | Anyone nearby can offer, you accept or decline; trusted machines are accepted without asking | Chosen: AirDrop's "Everyone" plus "my devices". |
| Receiving setting | Everyone (ask) / Trusted only / Off | Off stops advertising and listening altogether. |
| Where files go | Downloads (changeable), and added to the tray | Chosen: kept somewhere ordinary, and right there in the notch. |
| Platforms | macOS, Windows and Linux from the first version | Chosen; the wire format is the same everywhere. |
| Discovery | mDNS service `_notchodrop._tcp`, live browse while the picker is open | Already in the app; OS-backed on Apple, managed elsewhere. |
| Identity | An install id (Guid), a name (the computer's, editable), and an ECDSA P-256 key with a self-signed certificate that names no host or address | A certificate that never changes gives a fingerprint trust can be pinned to. |
| Transport | HTTPS on Drop's own Shiny.Net.HttpServer, default port 47950, any free port if taken | Encrypted on the wire; the port is in the mDNS record, so it can move. |
| Proving who's who | The receiver's certificate is checked against the fingerprint in its mDNS record (and pinned once trusted); the sender proves its identity by signing the offer with its key | Both sides know the other's fingerprint; nothing depends on the unauthenticated mDNS record once a machine is trusted. |
| Folders | Sent as a zip stream, unpacked on arrival | One transfer per item; keeps the protocol to files. |
| Received files on macOS | Marked with the quarantine flag, as AirDrop does | Gatekeeper still checks an app that arrived from another machine. |
| Resume | Not in the first version | A LAN transfer rarely breaks; tus can come later without changing the offer. |

## Identity

```
DropIdentity { Id: Guid, Certificate: X509 (ECDSA P-256, self-signed, 20 years), Fingerprint: SHA-256 hex }
```

- Made on first use of Drop, kept in `Secrets` (Notcho's database since 5.1; in a backup only when it's given a password, encrypted with it, and restored only where there's none yet, so a restore never replaces an identity that computers have already paired with).
- The name shown to others is `AppSettings.DropName`, defaulting to the computer's name (`Environment.MachineName`, `.local` removed).

## Discovery

- **Publishing**, while receiving isn't Off: `Publish(new MdnsServiceRegistration(DropName, "_notchodrop._tcp", port) { TxtRecords = { id, fp, v = "1", os } })`. The responder renames on a clash ("Allan's Mac (2)"), so the advertised name is read back. It's republished when the name, port or receiving setting changes, and disposed when Drop is turned off.
- **Browsing**, only while the "Send to…" picker is open: `Browse(new MdnsBrowseConfig("_notchodrop._tcp") { ResolveServices = true })`, upserting on `FullName`, removing on Lost, and leaving out our own `id`. Cancelled when the picker closes.
- A record with no `fp`, or a `v` it doesn't understand, is listed but greyed out ("needs a newer Notcho").

## The protocol

All over HTTPS, JSON bodies through a source-generated `JsonSerializerContext`.

```
POST /drop/v1/offer        { senderId, senderName, senderCert (base64), files: [{ name, size, folder }], signature }
  -> 200 { transferId, uploadToken }        accepted (trusted, or the user said yes)
  -> 403 { reason: "declined" | "off" | "trusted-only" }
  -> 408                                     nobody answered in 60 s
  -> 429                                     too many offers
PUT  /drop/v1/{transferId}/{index}           body = the file's bytes (a zip for a folder), Authorization: Bearer uploadToken
  -> 204 when written and moved into place
DELETE /drop/v1/{transferId}                 sender cancelled
```

- **The signature** covers the offer's fields, the receiver's id and a timestamp, made with the sender's key; the receiver checks it against `senderCert`, and checks the timestamp is within a couple of minutes. The trust list matches on the certificate's fingerprint, so a machine can't claim to be a trusted one by using its name.
- **The sender** connects with certificate validation pinned to the receiver's fingerprint: from the trust list when trusted, else from the mDNS record.
- **Limits**: one offer waiting at a time (a second gets 429 until the first is answered), offers rate limited per address, declared sizes checked against free space before saying yes, and each upload stopped once it passes its declared size.
- **File names** are cleaned on arrival: no folders, no `..`, no control characters, trimmed to a sane length; a clash gets a free name (`SharePaths.Unique`). Bytes go to a `.partial` file in the target folder and are moved into place when complete; a cancelled or failed transfer deletes its partials.
- **The upload token** is per transfer, random, single use, and dies when the transfer finishes, fails or is cancelled.

## Trust

- The accept prompt offers **Accept**, **Decline**, and **Always accept from this machine** (accepts and trusts).
- Trusted machines are kept as `{ fingerprint, name, trustedAt, lastSeen }`: fingerprints in `Secrets`, the list Settings shows in `AppSettings`. Settings lists them with Remove.
- A trusted machine whose name changes is still trusted (the fingerprint is the identity), and the list shows its new name.
- **Trusted only** drops offers from anyone else without asking (403), so nobody can pester the notch.

## The notch and Settings

### Sending

- **Tray**: a "Send to…" chip with the whole-tray chips, and on each tile's menu. It opens a picker in the Tray tab: nearby Notchos as rows (name, OS symbol, trusted badge), live as they come and go, with "Looking for Notchos nearby…" until the first shows up.
- Picking one sends the offer; the row shows "Waiting for Allan's Mac to accept…" and Cancel. Then progress: one transfer row like the Share tab's (bar, speed, time left), and "Sent" or the reason it didn't go.

### Receiving

- An offer opens the notch on the Tray tab with "Allan's Mac wants to send 3 files (24 MB)" and Accept, Decline, Always accept. `IsPinned` holds the notch open while it waits, as the Deck's pairing prompt does.
- Accepted: a progress row in the tray, then the files in the tray and a "Received 3 files from Allan's Mac" notice for a few seconds.
- A trusted machine's files arrive without the prompt: the progress row and the notice only.

### Settings

A **Drop** category:

- Receiving: Everyone (ask) / Trusted only / Off
- Name shown to others (defaults to the computer's name)
- Save to: a folder, Downloads by default
- Trusted machines: name, when trusted, last seen, Remove

## Platform pieces

| | macOS | Windows | Linux |
|---|---|---|---|
| mDNS | Bonjour, through `IMdnsManager` | managed responder, UDP 5353 | managed responder, UDP 5353 |
| Registration | move `AddMdns()` out of `UseNotchAirPlay` into the shared hosting | add | add |
| Declared | `NSBonjourServices` += `_notchodrop._tcp`; `NSLocalNetworkUsageDescription` mentions sending files | — | — |
| Firewall | prompt on first listen, if on | Defender prompt on first bind | ufw may block 47950 and 5353: say so in Settings when nothing's found |
| Quarantine | `com.apple.quarantine` on received files | Mark of the Web (`Zone.Identifier`) | — |
| Downloads | `~/Downloads` | the Downloads known folder | `XDG_DOWNLOAD_DIR`, else `~/Downloads` |

## Phases

**0. Checks.** Two Notchos on one LAN (Mac and Windows) find each other with `_notchodrop._tcp` alongside the AirPlay publication; the managed responder coexists with Avahi on Linux. Shiny.Net.HttpServer serves HTTPS from an ECDSA certificate, and an `HttpClient` can pin it by fingerprint. Firewall prompts on each OS. Decides the port.

**1. Identity and discovery.** `DropIdentity`, `DropName`, the Drop settings category, publishing while receiving is on, the "Send to…" picker listing nearby Notchos live.

**2. Offer and trust.** The server, the offer endpoint with its signature and checks, the accept prompt in the notch, the trust list and its Settings rows.

**3. Transfer.** Uploads with progress on both sides, cancel, partials and free names, files into Downloads and the tray, the received notice, quarantine and Mark of the Web.

**4. Folders and polish.** Folders as zip streams, several files in one offer, free space checks, error wording, Windows and Linux verified end to end, README and website.

## Tests

- **Core**: name cleaning (paths, `..`, control characters, long names, clashes), offer signature checks (wrong key, old timestamp, wrong receiver), trust matching on fingerprint not name, the receiving setting's answers (ask, trusted only, off), size limits.
- **Loopback**: two Drop servers in one test process, each with its own identity on its own port: offer, accept, upload, a declined offer, a trusted offer accepted without asking, a cancel part way, an oversize upload stopped.
- **By hand**: Mac to Mac, Mac to Windows, Windows to Linux; firewall on; a name clash; the receiver going to sleep mid transfer.
