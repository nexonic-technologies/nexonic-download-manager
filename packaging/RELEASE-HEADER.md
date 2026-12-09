# Nexonic Download Manager 0.42.0

The Converter gets a **Cut** editor (see the video, set start and end, keep or take out parts), **Split into pieces**, PDF **delete pages**, **insert pages** and split by ranges, and **Combine** PDFs, pictures, text and Office files into one PDF or Word document, on every platform. In Chrome and Firefox, right-click → **Convert with Nexonic** to get just the MP4, MP3, JPG, PNG or PDF; the original is not kept.

**Mac, first launch:** macOS says it *could not verify* the app because it's free and not sold through Apple. Click **Done**, open **System Settings → Privacy & Security**, click **Open Anyway**, then **Open Anyway** again and enter your Mac password. Only once; updates installed with **Update Now** open without a warning. [Pictures of each step](https://github.com/nexonic-technologies/nexonic-download-manager#first-launch-on-mac)

**Windows:** if SmartScreen appears, click **More info → Run anyway**. [Code signing policy](https://github.com/nexonic-technologies/nexonic-download-manager/blob/main/docs/CODE-SIGNING.md)

**Android:** open `NexonicDownloadManager-Android.apk` on your phone and allow installing from your browser or Files app when asked. Older 32-bit phones: `NexonicDownloadManager-Android-32bit.apk`.

**Linux:** `NexonicDownloadManager-Linux-x86_64.AppImage` runs on every distribution (`chmod +x`, then open it); ARM computers: `-aarch64.AppImage`. Ubuntu, Debian, Mint, Pop!_OS: the `.deb`; Fedora, openSUSE, RHEL: the `.rpm` (both use the system's .NET 10, see the guide). Check files with `sha256sum -c --ignore-missing SHA256SUMS-linux-x64.txt`. [Linux guide](https://github.com/nexonic-technologies/nexonic-download-manager/blob/main/docs/LINUX.md)

**Torrents:** torrents use your proxy setting (No proxy, HTTP, SOCKS5 or the system's proxy) and the speed limit for all downloads; DNS over HTTPS is not used for torrents. Peers and trackers can see your IP address (or your proxy's). [Torrent guide](https://github.com/nexonic-technologies/nexonic-download-manager/blob/main/docs/TORRENTS.md)
