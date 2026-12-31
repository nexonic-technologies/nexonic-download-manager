# Nexonic Download Manager 0.45.2

**Click a video, get that video, right away.** "Download this video" now saves only the one you point at, never the whole profile. The quality menu opens at once, the button has a cross to hide it, and YouTube videos come in several pieces at the same time. In Chrome and Edge, Nexonic comes first and the browser's own download list stays closed. New: downloads from the browser start at once; to choose the name and folder first, as before, switch on the download window in Settings, General. Firefox updates its add-on by itself; new users get it from the [Firefox Add-ons page](https://addons.mozilla.org/firefox/addon/nexonic-download-manager/). Coming from 0.43 or older? Chrome asks extension users to accept one new permission ("block content on any page") for the ad blocker before the extension switches back on.

**Follow [Nexonic Technologies on GitHub](https://github.com/nexonic-technologies)** to see new releases first, and ⭐ [star the project](https://github.com/nexonic-technologies/nexonic-download-manager) if it helps you.

**Mac, first launch:** macOS says it *could not verify* the app because it's free and not sold through Apple. Click **Done**, open **System Settings → Privacy & Security**, click **Open Anyway**, then **Open Anyway** again and enter your Mac password. Only once; updates installed with **Update Now** open without a warning. [Pictures of each step](https://github.com/nexonic-technologies/nexonic-download-manager#first-launch-on-mac)

**Windows:** if SmartScreen appears, click **More info → Run anyway**. [Code signing policy](https://github.com/nexonic-technologies/nexonic-download-manager/blob/main/docs/CODE-SIGNING.md)

**Android:** open `NexonicDownloadManager-Android.apk` on your phone and allow installing from your browser or Files app when asked. Older 32-bit phones: `NexonicDownloadManager-Android-32bit.apk`.

**Linux:** `NexonicDownloadManager-Linux-x86_64.AppImage` runs on every distribution (`chmod +x`, then open it); ARM computers: `-aarch64.AppImage`. Ubuntu, Debian, Mint, Pop!_OS: the `.deb`; Fedora, openSUSE, RHEL: the `.rpm` (both use the system's .NET 10, see the guide). Check files with `sha256sum -c --ignore-missing SHA256SUMS-linux-x64.txt`. [Linux guide](https://github.com/nexonic-technologies/nexonic-download-manager/blob/main/docs/LINUX.md)

**Torrents:** torrents use your proxy setting (No proxy, HTTP, SOCKS5 or the system's proxy) and the speed limit for all downloads; DNS over HTTPS is not used for torrents. Peers and trackers can see your IP address (or your proxy's). [Torrent guide](https://github.com/nexonic-technologies/nexonic-download-manager/blob/main/docs/TORRENTS.md)
