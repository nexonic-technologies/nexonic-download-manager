# Nexonic Download Manager for iPhone and iPad

Native SwiftUI app for iOS and iPadOS 17 or later, with a Share extension and a Shortcuts action. It shares the Mac and
Windows apps' rules for file names, categories, links and batch patterns (`mac/Sources/NexonicCore`).

## Download with one tap

- **Share → Download with Nexonic**: from Safari, Chrome and any app that shares a link or text with links. It works as
  soon as the app is installed; no Shortcut needed. The Nexonic download window shows the file name, size, type, the
  quality choices found on the page (its videos, music and files), and **Download Now** / **Download Later**.
- **Shortcuts and Siri**: the **Download with Nexonic** action appears in the Shortcuts app on its own (App Intents).
  It takes one or more links and can be put in the Share sheet with *Show in Share Sheet*. Say *"Download with Nexonic"*.
- **Set Up Download Shortcut**: a guide in the app (shown at first launch and in Settings) with the steps above.

## In the app

- Downloads list: All / Unfinished / Finished, by type, search, swipe to pause, resume or remove. On iPad the details
  open beside the list.
- Details: progress, size, quality, where it's saved; Open (Quick Look), Share, Show in Files, Login, Copy Link, Remove.
- Built-in browser: files the page can't show open the download window, long-press a link → **Download with Nexonic**,
  and **Found on this page** lists videos, music and files. Ads, cookie banners, pop-ups and trackers are blocked automatically;
  tap the shield to turn the blocker off for one site.
- Safari ad blocking: three Safari content blockers, **Nexonic Ad Block**, **Nexonic Privacy** and **Nexonic Annoyances**
  (cookie banners, pop-ups and social widgets). Turn them on in
  **Settings › Apps › Safari › Extensions**. They use the same rules as the built-in browser, rebuilt weekly from the
  filter lists (see `../adblock`).
- Paste several links at once, or batch patterns like `file[01-50].jpg`.
- Files go to **Files › On My iPhone/iPad › Nexonic**, by type (Video, Music, Documents…) unless you turn that off.
- Settings: Wi-Fi only, folders by type, ad blocker on or off (and whether the Safari blockers are on), clear finished,
  clear browser data.
- Private: no account, ads or tracking. Download logins are kept in the Keychain on this device and sent only to their
  own site (same host and port, never from https to http). Browser cookies go to a download only for its own domain.

## iOS limits

- Downloads run in an iOS **background session**, so they continue when you leave the app or the Share sheet closes, and
  iOS wakes Nexonic when they finish. iOS manages these transfers itself: each file uses one connection (the 32-connection
  engine of the desktop and Android apps can't run in the background on iOS), and iOS may delay downloads on a weak
  network or in Low Power Mode.
- Safari and Chrome on iPhone don't run desktop extensions; the Share extension and the built-in browser replace them.
- Streaming video (HLS `.m3u8`, DASH) and site video extraction (the desktop video engine) are not available on iOS.
  Copy-protected video is never supported.

## Install the release IPA

The release file `NexonicDownloadManager-iOS-unsigned.ipa` is **not signed**, so tapping it or opening it on the iPhone
does nothing. It has to be signed with your own Apple ID first:

1. On a Mac or PC, install a sideloading tool that signs with your Apple ID (for example Sideloadly, AltStore or
   xtool, below), or build from source with Xcode (below).
2. Connect the iPhone or iPad with a cable, trust the computer, and sign and install the IPA with your Apple ID.
3. **Settings › Privacy & Security › Developer Mode**: turn it on and restart (iOS 16 and later).
4. **Settings › General › VPN & Device Management**: tap your Apple ID and **Trust** it.

A free Apple ID signs for 7 days; after that the app stops opening until it is signed again. Apple also allows a free
Apple ID 3 signed apps per device and 10 new App IDs a week (Nexonic uses 5: the app, its Share extension and
the three Safari content blockers).

The IPA carries its App Group, so the Share extension works after any of these tools signs it, even though they give
the group a new name. If the Share extension is missing, sign the app again with the extension included.

### Install with xtool (Linux, Windows or Mac)

xtool is a free command-line tool that signs and installs an IPA with your Apple ID, also from Linux and from
Windows (through WSL). Installing Nexonic needs only the steps below, not the Xcode download that xtool asks for
when you build your own apps.

1. Install xtool with the installation guide on [xtool.sh](https://xtool.sh) (Linux, Windows through WSL, or Mac).
   On Linux and WSL it also needs `usbmuxd` to talk to the iPhone over the cable.
2. Log in once: `xtool auth`. With a free Apple ID, choose **Password**. It uses Apple's private sign-in, so a
   separate Apple ID just for this is a good idea. With a paid Apple Developer Program membership, choose **API Key**.
3. Connect the iPhone or iPad with a cable, unlock it and tap **Trust**. Check that it shows up: `xtool devices`.
4. Download `NexonicDownloadManager-iOS-unsigned.ipa` from the latest release and install it:
   `xtool install NexonicDownloadManager-iOS-unsigned.ipa`
5. On the iPhone: turn on **Developer Mode** and **Trust** your Apple ID, as in steps 3 and 4 above.

Run step 4 again within 7 days to keep the app opening (your downloads and settings stay).

**Still not working?** Please open an issue with your iPhone or iPad model, iOS version, how you installed it, and
the exact message you see (a screenshot helps).

## Build

Needs Xcode 16 and [XcodeGen](https://github.com/yonaskolb/XcodeGen) (`brew install xcodegen`). The Xcode project is
generated from `project.yml`:

```bash
cd ios && NDM_VERSION=$(cat ../VERSION) NDM_TEAM_ID=<your team ID> xcodegen generate && open Nexonic.xcodeproj
```

- **On your iPhone or iPad:** pick your team in Xcode (Signing & Capabilities) and press Run. Xcode creates the App Group
  `group.com.nexonic.downloadmanager` that the app and the Share extension share.
- **Signed .ipa:** `NDM_TEAM_ID=<team ID> bash ios/build-ipa.sh` (development, `ad-hoc` or `app-store-connect`).
- The *iOS* GitHub Actions workflow runs the tests, builds the app for the simulator and an unsigned device build
  (`NexonicDownloadManager-iOS-unsigned.ipa`, which needs signing before it installs), and takes iPhone and iPad screenshots.
