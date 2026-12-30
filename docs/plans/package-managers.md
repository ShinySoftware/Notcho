# Plan: Homebrew, Linux package repositories, winget and the Microsoft Store

Notcho is downloaded from its GitHub releases today. This plan puts it where people look for apps on each system:
Homebrew on a Mac, a package repository on Linux (`apt`, `dnf`, `zypper`), winget and the Microsoft Store on Windows,
each kept up to date by the release workflow on its own.

## Where it stands (December 2026, 7.0.3)

- **macOS**: `Notcho-<version>.zip`, signed with the Developer ID and notarized, Apple Silicon only (`osx-arm64`),
  macOS 14 or later. It updates itself (`MacAppUpdater`).
- **Windows**: Inno Setup installers for x64 and arm64 (`installers/windows/Notcho.iss`), per user, about 190 MB
  each. Not code-signed, so SmartScreen warns about an unknown publisher. No updater.
- **Linux**: a `.deb` and an `.rpm` per architecture from nfpm (`installers/linux/nfpm.yaml`), self-contained, about
  105 MB each. No repository, no updater.
- `release.yml` builds each platform on its own runner, then publishes one GitHub release with everything in it,
  then the website. Every job in this plan runs after `release`, so nothing ever points at a release that isn't
  there yet, and none of them runs for a prerelease unless it says so.

## 1. Homebrew

**Our own tap, not homebrew/cask.** homebrew/cask turns away repositories under its notability bar (about 75
stars, or 30 forks or watchers), and Notcho's is far below it. The tap can be replaced by the official cask once it
qualifies; the cask is the same.

1. A repository `ShinySoftware/homebrew-tap` with `Casks/notcho.rb`. Installed with
   `brew install --cask shinysoftware/tap/notcho`.
2. The cask:

   ```ruby
   cask "notcho" do
     version "7.0.3"
     sha256 "…"

     url "https://github.com/ShinySoftware/Notcho/releases/download/v#{version}/Notcho-#{version}.zip"
     name "Notcho"
     desc "Live panel at the top of the screen"
     homepage "https://github.com/ShinySoftware/Notcho"

     livecheck do
       url :url
       strategy :github_latest
     end

     auto_updates true
     depends_on arch: :arm64
     depends_on macos: ">= :sonoma"

     app "Notcho.app"

     uninstall quit: "net.shiny.notch"

     zap trash: [
       "~/Library/Application Support/Notcho",
       "~/Library/Caches/net.shiny.notch",
       "~/Library/Preferences/net.shiny.notch.plist",
       "~/Library/Preferences/net.shiny.notch.microsoft.maui.essentials.versiontracking.plist",
     ]
   end
   ```

   - `auto_updates true` because the app updates itself: `brew upgrade` leaves it alone unless `--greedy`, so
     Homebrew and the updater never fight over the bundle.
   - `zap` lists every place Notcho keeps data on a Mac. Everything the code writes goes under
     `LocalApplicationData/Notcho` (since .NET 8 that is `~/Library/Application Support` on a Mac: the database, the
     Assistant's conversations, voice notes, episodes, the clipboard, Glint's queue), with the bundle id's caches and
     preferences beside it. Keychain items (`Secrets`) stay: a cask can't remove them, and a reinstall finds them.
     Check the list again on a clean Mac before the cask's first release, and whenever a feature adds a folder outside
     `Notcho`.
   - Notarization already meets Homebrew's rule that a cask passes Gatekeeper.
3. **In `release.yml`**: a `homebrew` job after `release`, skipped for prereleases. It takes the zip's checksum
   from `SHA256SUMS.txt`, writes `version` and `sha256` into the cask, and pushes to the tap with a fine-grained
   token that can write only to that repository (secret `HOMEBREW_TAP_TOKEN`).
4. Later, if wanted: a `notcho@beta` cask the same job updates for prereleases.

## 2. Linux: signed APT and DNF repositories, then an AppImage

**Why not Flatpak or Flathub.** Notcho does what a sandbox is there to stop: X11 window placement and global keys,
In Use reading `/proc`, shelling out to `udisksctl`, `pactl`, ffmpeg and yt-dlp, editing the hosts file, listening on
ports, starting at login. Flathub turns away `flatpak-spawn --host` and broad filesystem access, and wants the app
built from source offline (NuGet packages and all). A Flathub Notcho would be a smaller Notcho for a lot of
packaging work. A strict snap has the same problem.

### 2a. APT and DNF repositories (the main way)

- **Where**: Cloudsmith's free plan for open source. It serves `.deb` and `.rpm`, signs the indexes with its own
  key, keeps old versions, and has a CLI for CI. GitHub Pages won't do: each package is over its 100 MB file limit.
  The fallback is a Cloudflare R2 bucket (no egress fees) with the indexes made in CI by `reprepro` and
  `createrepo_c`, signed with a GPG key of our own kept as a secret.
- **How people install it**:

  ```sh
  # Debian, Ubuntu, Mint, Pop!_OS
  curl -fsSL https://dl.cloudsmith.io/public/shinysoftware/notcho/setup.deb.sh | sudo bash
  sudo apt install notcho

  # Fedora, RHEL
  curl -fsSL https://dl.cloudsmith.io/public/shinysoftware/notcho/setup.rpm.sh | sudo bash
  sudo dnf install notcho
  ```

  and `apt upgrade` / `dnf upgrade` bring new releases from then on.
- **In `release.yml`**: a `linux-repo` job after `release` that uploads the four packages the Linux job already
  built (artifact `linux`). Prereleases go to a separate `preview` distribution (deb) and repository (rpm), so only
  someone who added it gets them, as with **Get previews of new versions** on a Mac.
- **Keep the dependencies current**: `nfpm.yaml` lists `libicu` by soname (`libicu78 | libicu77 | …`), so a new
  Ubuntu or Debian release needs its ICU added. A repository makes a missing one show up as an install error on
  the day that release comes out, so check the list at each Ubuntu release.
- **In the app**: Settings ▸ General ▸ About says "Updates come from your package manager" when `/opt/notcho` belongs
  to a package (`dpkg -S` or `rpm -qf`), in place of saying nothing.

### 2b. AppImage (any distribution, no root)

- One file per architecture, made from the same publish folder by `appimagetool`, with zsync update information,
  uploaded to the release beside the packages.
- Being one file, it's also the easy way to give Linux an `IAppUpdater`: download the new AppImage, check it,
  replace the running one (`$APPIMAGE`) and restart. `UpdateService` then works on Linux as it does on a Mac, but
  only for the AppImage: a copy installed from a package leaves updates to the package manager.

### 2c. Later, if wanted

A snap with classic confinement for Ubuntu users. Classic needs Canonical's manual approval, which an app that
places windows, listens on ports and edits the hosts file should get.

## 3. Windows

### 3a. Code signing first

Everything after this needs it, and it stops SmartScreen's warning on the downloads from the website too.

- Azure Trusted Signing (Artifact Signing), about US$10 a month, rather than buying an EV certificate. It checks
  the identity of the organisation (ShinySoft Technologies), so confirm first that it qualifies.
- The Windows job signs `Notcho.Windows.exe`, our own DLLs and the Inno installer (Inno's `SignTool=` directive),
  with `azure/trusted-signing-action` and an Entra app registration's credentials as secrets.

### 3b. winget

- A first manifest for `ShinySoftware.Notcho` submitted to `microsoft/winget-pkgs`: both architectures,
  `InstallerType: inno`, `Scope: user`.
- A `winget` job after `release`, skipped for prereleases, running
  `wingetcreate update ShinySoftware.Notcho -v <version> -u <x64 setup url> <arm64 setup url> --submit`, which
  opens the pull request on winget-pkgs. It opens it from our account, so turning it on is asked about first.
- Inno's `/VERYSILENT` is what winget runs already.

### 3c. The Microsoft Store

Two ways in:

| | A. The installer we have, as a Win32 app | B. Repackaged as MSIX |
|---|---|---|
| Work | Small: the Inno installer at its GitHub release URL | Large: `WindowsPackageType=MSIX`, a package identity |
| Signing | Our own signature (3a) is required | The Store signs it |
| Updates | The **app updates itself**: a `WindowsAppUpdater` | The Store updates it |
| What changes | Nothing | Open at login moves from the Run key to an MSIX `StartupTask` (Shiny.Core's startup installer would need to know it); writes to AppData are virtualized; editing the hosts file needs elevation a packaged app can't easily get; firewall rules go in the manifest; every heavy feature needs testing again on a PC |

**A first.** B only if the Store's own updates or its listing features come to matter, as a project of its own.

1. **Partner Center**: a company account for ShinySoft Technologies (a one-off fee and a check of the business;
   individual accounts are free but publish under a person's name). The same organisation check as Trusted Signing,
   so start both together.
2. **A privacy policy** page on the website, required by the Store. It says what Notcho sends: Glint usage data
   (only with **Share usage data** on) and crash and error reports, and that nothing else leaves the computer
   except what a feature sends where it's asked to (an AI service, translation, the weather).
3. **The listing** in English, French and Spanish: the description from the website, screenshots from the guide's,
   the age rating questionnaire.
4. **The submission**: the installers' versioned release URLs for x64 and arm64, with the silent switches
   `/VERYSILENT /SUPPRESSMSGBOXES`.
5. **`WindowsAppUpdater`**, which every Windows copy gains from, not only the Store's. Built (with `LinuxAppUpdater`,
   which installs the .deb or .rpm through pkexec, so a package's copy updates itself too and 2a's "updates come from
   your package manager" isn't needed): until the installer is signed it checks the download against the release's
   SHA256SUMS.txt rather than its Authenticode signature. The plan as it was:
   - `AssetName` is `Notcho-<version>-windows-<arch>-setup.exe`, for the running architecture.
   - It downloads the installer and checks its Authenticode signature is ours (the publisher's name), as the Mac
     checks the bundle's team, then runs it with `/VERYSILENT /SUPPRESSMSGBOXES /RELAUNCH` and quits.
   - `Notcho.iss` gets a `/RELAUNCH` switch: `[Run]` starts the app after a silent install only when it's given,
     since `skipifsilent` is there for someone deploying Notcho, who decides when it starts.
   - The README's "Windows and Linux builds don't update themselves yet" changes with it.
6. **A `store` job** after `release`, skipped for prereleases, giving the new installer URLs to the Store
   submission API for MSI and EXE apps and committing the submission. Certification then takes a day or so: the
   Store copy lags the release by that much, and its own updater brings it the release sooner anyway.

The Windows head can't be built on a Mac, so the updater and the installer's changes are untried until they run on
a PC.

## 4. Other channels

Cheap once the above exists, each reusing a file the release already has:

- **Scoop** (Windows): a `notcho.json` manifest in a bucket of our own (`ShinySoftware/scoop-bucket`), pointing at
  the installers with `innosetup: true`, and `checkver`/`autoupdate` from the GitHub release so Scoop's own tooling
  bumps it. A quarter of a day; updated by the same job as the Homebrew tap, with the same kind of token.
- **AUR** (Arch, Manjaro, EndeavourOS): a `notcho-bin` PKGBUILD that unpacks the `.deb` into `/opt/notcho`, with
  Arch's names for the dependencies (`gtk4`, `libpulse`, `icu`). Pushed over SSH to `aur.archlinux.org` by a job
  after `release`, with a key of its own as a secret. Half a day.
- **Chocolatey**: not now. Its community repository moderates every version by hand and wants the installer signed;
  winget and Scoop already cover people who install from a command line.

**Not doing**:

- **The Mac App Store.** It requires the App Sandbox, and Notcho is built on what the sandbox forbids: Accessibility
  and event taps for global keys and Dictation's typing, the hosts file, ports for the Deck and Notcho pairing,
  reading other apps' windows for snapping. The notarized download and Homebrew are the Mac's channels.
- **Flathub and strict snaps**, for the reasons in 2.

## Order

| # | What | Size | Needs |
|---|---|---|---|
| 1 | Homebrew tap and `homebrew` job | half a day | nothing |
| 2 | APT and DNF repositories, `linux-repo` job, README install steps | a day | a Cloudsmith account (or R2 and a GPG key) |
| 3 | Windows code signing | a day, plus the identity check | an Azure subscription |
| 4 | winget manifest and `winget` job | half a day | 3 |
| 5 | `WindowsAppUpdater`, `/RELAUNCH`, the signature check | two days, tried on a PC | 3 |
| 6 | Store listing, privacy policy, `store` job | a day or two, plus certification | 3, 5 |
| 7 | AppImage and a Linux `IAppUpdater` | a day or two | optional |
| 8 | Scoop bucket, AUR `notcho-bin` | under a day | 1 (same kind of job) |

## What else changes

- **README**: an install section per platform (`brew`, `apt`/`dnf`, `winget`, the Store's badge) beside the
  downloads table.
- **The website**: the same in its download section (`index.html`, the closer), with `website-i18n.py extract` and
  the French and Spanish.
- **`release.yml`**: its header comment names the new jobs and their secrets (`HOMEBREW_TAP_TOKEN`, the Cloudsmith
  API key, the Trusted Signing and Store credentials).
- **AGENTS.md ▸ Releasing**: the new jobs run by themselves; the one thing to watch is the Store's certification.

## Decisions

1. Cloudsmith, or R2 with our own signing key, for the Linux repositories.
2. Whether ShinySoft Technologies qualifies for Trusted Signing, or there's a certificate already.
3. Whether the `winget` job may open pull requests on `microsoft/winget-pkgs` from our account at every release.
4. Store route A (the installer, our updater) or B (MSIX).
5. Whether Scoop and the AUR are wanted at all, and who answers the AUR's comments when a dependency's name changes.
