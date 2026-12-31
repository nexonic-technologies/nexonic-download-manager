## 0.45.2

- **"Download this video" saves only that video.** On profiles and feeds of Instagram, Facebook, TikTok, X, YouTube and
  others, the button could take the whole profile, or the wrong video. Now it takes the one you point at. When a page
  doesn't say which video that is, it asks you to open the video on its own page and downloads nothing.
- **Account and channel links never start by themselves.** Pasted, dropped or shared, a link to a profile, channel or
  playlist opens Profile Batch, where you choose the videos.
- **No more waiting for the qualities.** The menu opens at once, "Video, best quality" first. YouTube's real sizes are there
  from the start; on other sites they fill in when they are known.
- **A cross on the button** hides it on that video. A second click on the button closes its menu.
- **One click and it downloads.** A download from the browser starts right away and shows its progress window. To choose the
  name and folder first, as before, switch on Settings, General, "Show the download window when a link is clicked in the
  browser".
- **Nexonic first, not the browser.** The browser's own download list no longer opens before Nexonic's window (Chrome, Edge
  and similar). It opens only for downloads the browser keeps. When the app needed longer than 8 seconds to answer, both
  downloaded the same file; that is fixed too.
- **Faster videos.** YouTube videos come in several pieces at once instead of over one connection, and other video sites
  use twice as many. A YouTube video with a missing piece is no longer called finished.
- **Cleans up after itself.** Windows kept the installer of every update in the temporary folder. It and the leftovers of
  cut-off conversions, video lookups and torrent previews are now deleted at the next start after a day.
- **Browser extension.** After an update, the button in open pages says "Reload this page" instead of doing nothing, and
  "Show them again" also brings back what was hidden on the site's main address.
- **Fresh ad-block rules**, from the filter lists of 31 December.

## 0.45.1

- **One window instead of two (Chrome, Edge and similar browsers).** With "Ask where to save each file" switched on, the
  browser's own Save As window opened next to Nexonic's. Now it opens only when the browser keeps the download. Thanks to
  @Axmgill.
- **Phishing sites are blocked again (browser extension).** The public list the extension uses had moved, so new
  installations blocked no phishing sites and older ones kept an old list. The extension loads it from its new place, and
  a weekly check tells us if it moves again. Thanks to @slavaolesik for the report.
- **Install with one line.** Linux and Windows now have a one-line installer like the Mac; it is in the README. Thanks to
  @9M2PJU.
- **Vietnamese:** the ad blocker's texts are translated. Thanks to @dung997tb.
- **Fresh ad-block rules**, with the dangerous-sites list of 28 December.

## 0.45.0

- **Smaller downloads, with every feature kept.** The Mac, Windows, Linux and Android apps are all smaller. On Windows
  and Linux the app is now compiled ahead of time to open faster, and converting a video takes much less time.
- **Resized videos look right again (Windows, Linux).** A video or thumbnail made smaller could come out as stripes.
- **Download with Nexonic, one right-click away.** Right-click any link, picture, video, download button or selected
  address in Chrome, Edge or Firefox: the option is in the menu itself, no longer inside a submenu. Convert, all links
  and hide an element come back with "More right-click options" in the extension's settings.
- **In other apps too.** Mac: select text with a link in any app, right-click, Download with Nexonic. Android: the same
  in the menu with Copy and Share.
- **Speed limits hold.** A low limit with many connections was exceeded. A changed limit now takes effect at once.
- **Streams.** Videos whose pieces all lie in one file are saved correctly, and slow lines no longer stop a piece after
  a minute (Windows, Linux).
- **Converter.** It reads Flash, ProRes, DV, DTS, TrueHD, AMR and WMA Pro, and a part of a TS, MPG or AAC file can be
  saved. A part cut from a recording keeps its first seconds, and subtitles work in MKV files and stay in step after a
  cut. AV1 or Opus videos can be made into MOV.
- **Browser extension.** "Allow ads on this site" covers its sub-sites, sending many links at once is quick, and one
  dangerous-sites list that can't be downloaded no longer removes the other one.
- **Extension updates take effect.** After an app update, Chrome kept running the old extension code until you pressed
  Reload; the extension now does that itself.
- **Firefox add-on.** Nothing changes if you have it: Firefox keeps it up to date by itself. For new users, a button in
  the Windows, Linux and Mac apps opens the Firefox Add-ons page.
- **Android:** the whole app turns right to left when Urdu, Arabic or another such language is chosen in the app.
- **Mac:** when a link redirects, the browser helper keeps cookies with the site they came from and checks each step
  against the dangerous-sites list.

## 0.44.1

- **The Firefox add-on works again.** In 0.44.0 its background script was missing the ad blocker part and stopped at
  start-up. It now needs Firefox 128 or newer, and every build is loaded in a test before it ships.
- **Safer backups.** An imported backup can no longer set the virus-scan command, turn on torrents or point at work
  files from another computer. Saved passwords stay only with the same proxy or site login. Windows, Linux and Mac.
- **Links that redirect.** When the browser hands a download to the Windows or Linux app, its cookies stay with the
  site they came from and every redirect is checked against the dangerous-sites list. The iPhone app checks redirects
  when it looks up a link, and where a finished file came from. On Android, a refreshed link from another site no
  longer gets the old login and cookies.
- **Torrents behind an HTTP proxy** no longer use DHT and uTP, which can't go through it and could show your real
  address. Changing a speed limit no longer turns DHT back on, and the IP filter covers more special address ranges.
- **PDF and Office files (Windows, Linux).** A damaged PDF whose length points to itself no longer closes the app, and
  Office conversions never run macros.
- **Mac:** the After Download settings show all their sections again, a huge batch pattern is refused before it can use
  up the memory, and the `ndm` command installer works with any app folder name. The one-line installer checks the
  download's checksum before installing.
- **Android:** the Converter cleans file names that come from other apps, and Vietnamese is included.
- **Browser extension:** it takes messages only from its own pages and scripts, a page can ask only about its own
  videos, and "hide element" saves only from a picker you opened. The YouTube part no longer runs on YouTube Studio.
- **Ad blocker:** exceptions for a site are no longer dropped when a list reaches the browser's rule limit, and the
  Safari rules can't be avoided with a user name in the link.
- Tools connected to the Windows and Linux apps over MCP can choose only folders inside your own Downloads, Desktop,
  Documents, Music, Pictures and Videos.
- Problem reports leave out logins inside links and the details of magnet links.
- Docker: the address the port listens on can be set with `NDM_BIND`.

## 0.44.0

- **Built-in ad blocker, on by default everywhere.** Ads, trackers, tracking tags in links (utm_*, fbclid, gclid and
  more), cookie banners, pop-ups, social widgets and "turn off your ad blocker" walls are blocked, with no "acceptable
  ads" exceptions. Leftover ad boxes are hidden. Sites in German, French, Dutch, Italian, Spanish, Portuguese, Chinese
  and Russian/Ukrainian get their own list when your browser or phone uses that language.
  - **Browser extension (Chrome, Edge):** the popup shows how many ads and trackers were blocked on the page, can allow
    ads on a site, and has switches for each part. Chrome asks existing users to accept one new permission ("block
    content on any page") before the extension switches back on.
  - **Android and iPhone/iPad browser:** the same blocking, with a shield (iPhone) or the bookmarks menu (Android) to
    allow ads on a site.
  - **Safari on iPhone and iPad:** three content blockers, Nexonic Ad Block, Nexonic Privacy and Nexonic Annoyances.
    Turn them on in Settings → Apps → Safari → Extensions.
- **YouTube without video ads.** In the extension (with its own switch) and in the Android and iPhone browsers, the
  ad entries are removed from YouTube's player data before the video starts.
- **Hide anything on a page.** Hide an element (extension popup or right-click menu, Android bookmarks menu, iPhone
  shield menu): tap the part, make it bigger or smaller, Hide. It stays hidden on that site; Show them again undoes it.
- **Dangerous sites and downloads are stopped.** Pages and downloads from sites known to spread malware are blocked in
  the extension and the Windows, Mac, Android and iPhone apps (also from the Share sheet), with a switch in each.
  The extension also blocks about 390,000 active phishing sites.
- **New rules without an update.** The apps check once a day for newer rules and take them only when they arrive
  complete and unchanged; the Safari blockers use them too. The extension refreshes its dangerous-site and phishing
  lists daily. Nothing about you is sent.
- The rules are built by our own rule builder (`adblock/`) from the EasyList family of lists, the URLhaus dangerous-
  sites list and Phishing.Database, and rebuilt every week. Credits are in each app's licence files.

## 0.43.7

- **File names can't hide what a file really is.** A server could add an invisible right-to-left character to a name,
  so a program like `invoice<RLO>fdp.exe` showed as `invoiceexe.pdf`. These characters are now removed from every
  downloaded name, as browsers do. Windows, Linux and Android (the Mac already removed them).
- **A power cut no longer empties your download list.** Lists and settings are now written to the disk before they
  replace the old file, and the version before is kept. If a file is found empty or damaged at start, the kept copy
  is loaded instead of starting with an empty list. Windows, Linux and Android.
- **Batch download:** typing a range with a very long number, or with digits of another script, no longer shows an
  error on every keystroke (Windows), closes the app (Linux) or closes the add-download sheet (Android). Two big
  ranges together on Android are also listed at once instead of after a long wait.
- **RSS feeds:** a title with Arabic-Indic or other non-English digits stopped the feed check after its new items were
  marked as seen, so those episodes were never downloaded. Fixed.
- **Profile Batch:** one video with an impossible date from the site stopped the whole scan. It is now listed without
  a date.
- Pasted lists with a broken character are read as plain links, and a new file no longer takes the name of a folder
  that is already there.
- Behind the scenes: every change is now tested with thousands of damaged inputs and with misbehaving servers
  (expired links, dropped connections, a big file over 8 connections) on Windows, Linux, Mac and Android, plus a
  nightly run with new inputs. The translation tools moved to patched package versions.

## 0.43.6

- **Expired download links keep what you downloaded.** When a link from a site like MediaFire runs out, the site sends
  its web page instead of the file. Nexonic stopped with "The server answered HTTP 200", and pressing Resume deleted
  the downloaded part, started over and could save the web page as your file. Now the progress is kept, the link is
  tried again a few times, and then it waits for Refresh Link (or the same download clicked again in the browser) and
  continues from where it stopped. Windows, Linux, Mac and Android.
- **No more downloads stuck at 100%.** On Windows and Linux a server that accepted a connection and never answered
  left the last pieces waiting forever. They now give up after the time limit and are tried again.
- **Busy servers keep downloading.** Servers that allow only a few connections and refuse the rest with 403 (mail.ru
  and others) were taken for an expired link; now the download continues on fewer connections. Refused pieces are
  picked up at once instead of after 30 seconds (about 10 times faster on such servers), and a server that sends the
  whole file instead of the part asked for no longer makes the download start over.
- **Mac: no more damaged files after server errors.** After an error, two connections could download the same piece,
  so a file could finish at the right size with wrong contents. Each piece now has one connection only.
- **Windows: opening a file never closes the app.** Double-clicking a file Windows has no app for (a .dmg, say) closed
  Nexonic. Now Windows' "Open with" list appears, a moved file gets a message, and no click can close the app.
- **The browser keeps downloads Nexonic can't fetch.** Before the browser lets go of a download, Nexonic checks that it
  can fetch the file itself; links that work only once or only in the browser stay with the browser instead of being
  lost.
- **Magnet links:** a magnet whose peers are slow to send the file list can be added anyway and starts when the list
  arrives, instead of failing with "A task was canceled". The Trackers tab shows what your main connection got instead
  of "skipping tracker announce (unreachable)" from the computer's other connections.
- **Converter:** two files with the same name converted at once (song.mp4 and song.webm to MP3) no longer overwrite
  each other; a trim that starts after the end explains why.
- **Profile Batch:** a list the site stopped part-way (rate limit) is kept and continued, not shown as the whole profile.
- Refresh Link starts the download even when its queue is stopped. Pausing at the moment a download finishes no longer
  downloads it twice. Windows saves the list when you log off. Mac: the bar above the details drags up and down.

## 0.43.5

- **iPhone and iPad: the Share extension works after you sign the app yourself.** The App Group that the app and its
  Share extension use to pass links was missing from every iPhone build, so after signing the release IPA with your
  Apple ID (Sideloadly, AltStore or xtool), links shared from Safari or other apps never reached Nexonic. The App Group
  is now in the app, and Nexonic also finds it under the new name these tools give it.
- **iPhone and iPad: install with xtool.** The iOS guide explains how to sign and install the IPA from Linux, Windows
  or a Mac with xtool, and Apple's limits for a free Apple ID (7 days, 3 apps per device).
- **Make smaller is safe with damaged or hostile files.** A small PDF or Office file built to unpack to gigabytes could
  fill the memory (and close the app on Android). Such a part is now left as it is, or the file is refused with a
  message, and very large files are not loaded.
- Hausa, Kinyarwanda and Sesotho: a few broken texts that could close the Mac and iPhone apps now show in English.

## 0.43.4

- Windows, Linux, Mac and Android restart a partial HTTP download when the server cannot confirm the saved file version, and accept empty files from servers that reject a byte-range probe.
- The browser extension waits for Nexonic to accept a handoff before canceling the browser download. A failed handoff lets the browser continue.
- Windows and Linux preserve file names containing both Unicode characters and percent escapes.
- Android closes transfer files on pause, retry and error.
- Release verification checks the full platform inventory before publication, and winget submission starts after the verified release is public.

## 0.43.3

- **File names in other languages come out right.** Some sites send a file's name in a way the app misread, so names
  in Arabic, Persian, Russian, Chinese and other scripts were saved as garbled letters ("Ã˜Â§...") or as codes
  ("%D8%A7..."), and on Windows a name with such letters could be dropped for the link's own name. The app now reads
  these names correctly on Windows, Mac, iPhone, iPad and Android, and Add URL shows the right name too.

## 0.43.2

- **Windows: the tray menu really stays open now.** On some PCs the menu from the Nexonic icon in the notification
  area still closed the moment it opened. It is now a standard Windows menu, run by Windows itself, so it stays open
  until you pick something or click elsewhere. It follows the app's light or dark look.

## 0.43.1

- **Windows: the tray menu stays open.** Right-clicking the Nexonic icon in the notification area could open the menu
  (Settings, Exit …) and close it again at once. It now stays open until you pick something or click elsewhere.
- **Browser extension: choose the quality.** On YouTube and the other video sites, the video button and the extension
  menu now list the sizes the video really has (for example 2160p, 1080p, 720p, 360p), with each file's size, besides
  best quality and sound only. The app looks them up in a few seconds; until then, or if it can't tell, common sizes
  are offered and the app takes the closest one the video has. Streamed videos that come in several sizes list each
  size too.
- **Browser extension: the video button on more sites.** It now also shows over players that hide the video from the
  pointer or keep it inside their own page parts (web components), and in players loaded in blank or inline frames.

## 0.43.0

- **Make smaller now works on PDFs and Office files (all platforms).** Choose **Make smaller (same format)** for a PDF,
  or a Word, Excel or PowerPoint file (DOCX, XLSX, PPTX) or an OpenDocument file (ODT, ODS, ODP). The pictures inside
  are saved again at a lower size and quality; text, fonts, links, bookmarks, forms and the layout stay exactly as they
  were. A PDF full of photos or scans often becomes 5 to 20 times smaller. Files that are already small say so instead
  of making a copy that isn't smaller.
- **Choose how much smaller (all platforms).** For every kind of file, **Make smaller** now asks **How much smaller**:
  **Light** (best quality), **Medium** (as before) or **Strong** (smallest file). Videos: at most 1920, 1280 or 854
  pixels wide; pictures: 2560, 1920 or 1280; sounds: Strong also uses a lower bit rate. A size in MB still works for
  videos and sounds.

## 0.42.2

- **Video names right away (Windows, Linux, Mac).** A video from YouTube or another site now shows its title in the
  list and the download window as soon as the download starts, instead of "Video from www.youtube.com" until it finished.
- **Magnet links in Add Download (Windows, Android, iPhone and iPad).** Pasting a magnet link, a torrent link or a
  .torrent file into Add Download opens Add Torrent, as on Mac and Linux, instead of "Paste at least one http or https link".
- About and Help on Mac, Windows, Linux, Android, iPhone and iPad: a new **Follow on GitHub** link to the Nexonic Technologies page, where new releases show up in your GitHub feed.
- Release notes and the README now invite you to follow Nexonic on GitHub.

## 0.42.1

- **Remote only on your own network (Windows, Linux, Mac).** The remote now answers only devices on this computer's
  network (home, office or VPN addresses). Connections from anywhere else are closed without an answer, so a computer
  with a public address no longer offers the remote to the whole internet.
- **Mac: Unpack when finished stops before the disk fills up.** Unpacking stops after 64 GB of unpacked data (as on
  Windows and Linux) or before the disk is almost full, and the half-unpacked folder is removed. Single .gz, .bz2 and
  .xz files (not .tar.gz and the like) are no longer offered for unpacking, because macOS can't open them.
- **File names with ";" are kept whole (all platforms).** A name like `Report; final.pdf` sent by a website is no
  longer cut at the ";", and names sent in the ISO-8859-1 character set keep their accents.
- **Browser extension:** sending many links, Download all, and the page's link and media lists are accepted only from
  the extension's own pop-up, and one send takes at most 1,000 links.
- **Windows update:** the new version's setup is downloaded into a new folder with a name no one can guess before it is
  checked and run.
- **Profile Batch:** only instagram.com itself counts as Instagram (not look-alike addresses).
- **Homebrew, Scoop and winget** files point to the current version again.
- **Windows code signing:** the release workflow can now sign the Windows app and installer through the SignPath
  Foundation. It is switched on once the project's certificate is issued; until then Windows files stay unsigned.

## 0.42.0

- **Cut videos and sounds where you want (all platforms).** The new **Cut** task shows the video at the slider's spot
  (a player on the Mac), with **Set start** and **Set end**: add as many parts as you like, then keep only those parts
  or take them out; the rest is joined. **Split into pieces** cuts a video or sound every few minutes or at the times
  you type (like 1:30, 5:00).
- **PDF pages:** delete pages, insert other files after any page (or before the first), split every few pages or by
  ranges (like 1-3, 4-6, 7-), not only one page per file.
- **Combine different files into one:** PDFs, pictures, text files and (on computers) Word, Excel and PowerPoint files,
  in the order you set with ↑ ↓, into one PDF, or one Word document. On computers the Word document keeps the layout and
  pictures when LibreOffice (or Microsoft Word on Windows) is installed; otherwise, and on Android, it has the text.
- **Text files** convert to PDF.
- **Browser extension (Chrome and Firefox): Convert with Nexonic.** Right-click a link, picture, video or sound (or a
  page with a video) → **Convert with Nexonic** → MP4, MP3, JPG, PNG or PDF. The app downloads the file into a
  temporary folder of its own, converts it, and saves only the result in your download folder; the original is deleted.
  If converting fails, the original is saved instead. MP3 from a video website downloads only the sound. Needs the
  0.42.0 app on Mac, Windows or Linux.
- **Browser extension: the "Download this video" button hides in full screen**, so it no longer sits over the video
  you're watching. To keep it, turn on **Show the button in full screen** in the extension's Settings. (#274)

## 0.41.0

- **Converter on Android.** A new **Converter** tab, and **Convert** in a finished download's details. Videos become
  MP4 (H.264, or H.265 on phones that have it) with the phone's own fast hardware encoder, MKV without re-encoding, an
  animated GIF or sound only; sounds become MP3, M4A, WAV, FLAC, OGG, Opus, WMA, AIFF, AC3 or an iPhone ringtone;
  pictures become JPG, PNG, WebP, BMP or PDF; PDFs become text, Word or Excel, and can be merged, split, cut down to
  some pages or saved as pictures. Edit while converting: cut a part, speed, size, crop, turn, flip, black and white,
  frame rate, volume, mono, no sound, a text or logo, subtitles drawn in (.srt, .vtt, .ass), or a size in MB. Join
  videos or sounds, replace a video's sound, save pictures from a video. Results go to Download/Nexonic/Converted; the
  originals are kept. Everything runs on the phone.
- **Fix (Android):** Sound-only downloads set to MP3, Opus or FLAC in Settings are converted again. The app's ffmpeg
  now includes MP3 (LAME) and Opus (libopus) encoders.
- The Android app adds AndroidX Media3 and PdfBox for Android (both Apache-2.0); see Settings → Open-source licenses.

## 0.40.0

- **Converter on the Mac.** The same converter as on Windows and Linux: right-click finished downloads → **Convert**,
  or open **Converter** in the sidebar, the toolbar or Tasks → Converter… (⇧⌘E). Video, sound and picture formats,
  editing (resize, crop, turn, speed, fades, volume, watermark, subtitles, target size), join, replace the sound,
  pictures from a video, and PDF merge, split, pick pages, to text, Word or Excel, pictures to PDF and each page as a
  picture. H.264 and H.265 come from the Mac's own encoder; text and subtitles are drawn by the Mac. The old Video
  Tools menu is replaced by Convert.
- **About, on every platform:** the Nexonic logo comes alive: it floats, catches a light sweep, leans towards the
  pointer (or your finger on Android) and spins with a ripple when clicked. It stays still when Reduce Motion (Mac),
  Windows animations or Android animations are turned off.
- **CI storage:** build artifacts are kept for 3 days instead of 90 (release downloads are unaffected).

## 0.39.0

- **Converter (Windows and Linux).** Right-click a finished download → **Convert** and pick a format, or open the new
  **Converter** tab (sidebar → Tools → Converter, Tasks → Converter…, Ctrl+Shift+V, or the toolbar button) and drop
  files on it. Everything runs on your computer, offline; the original is never changed or replaced.
  - **Video:** MP4 (H.264), MP4 (H.265, about half the size), MKV, WebM, MOV, AVI, WMV, FLV, 3GP or an animated GIF;
    or the sound only.
  - **Sound:** MP3, M4A, WAV, FLAC, OGG, Opus, WMA, AIFF, AC3 and iPhone ringtones (M4R).
  - **Pictures:** JPG, PNG, WebP, BMP, TIFF, ICO, GIF or PDF.
  - **PDF:** to text, to Word (the text, page by page) or to Excel (tables, one sheet per page); merge, split into
    pages, keep only some pages, save the pictures inside, and put pictures into one PDF.
  - **Office files to PDF** (Word, Excel, PowerPoint, OpenDocument), with LibreOffice or Microsoft Office when installed.
- **Edit while converting:** resize (4K to 320), crop, rotate, flip, black and white, fix interlaced lines; cut a part,
  change the speed (0.25× to 4×, sound keeps its pitch), fade in and out, change the frame rate; change the volume,
  even out loudness, mono, or remove the sound; add a text or logo watermark in a corner; add subtitles (.srt, .vtt,
  .ass) as a track or drawn into the picture; make a file about a chosen size (e.g. 10 MB for Discord, 25 MB for email).
- **More tasks:** make smaller, join videos or sounds, replace a video's sound with another file's, and save pictures
  from a video every few seconds. Several conversions run at a time, each with progress, Cancel and Open.
- Streams that already fit the new format are copied without re-encoding. Results get a free name
  (`name (2).mp3`), are written under a temporary name first and are removed if cancelled or failed.
- **H.264 and H.265:** made by the computer's own encoder (Windows, Mac). On Linux, a system ffmpeg is used for these
  formats when one is installed; otherwise MP4 uses MPEG-4 Part 2. If the computer's encoder fails, the next one is used.
- The bundled ffmpeg (Windows, Mac, Linux) now includes encoders for these formats (LAME for MP3, libvpx for WebM,
  libwebp for WebP, and ffmpeg's own AAC, FLAC, Opus, Vorbis, AC3, WMA, WMV, FLV, PNG, JPG, BMP, TIFF and GIF encoders),
  plus dav1d to read AV1 videos and FreeType and HarfBuzz for text on videos (Windows, Linux). All are LGPL-compatible;
  their notices travel with ffmpeg. PDFs are handled by PdfPig (Apache License 2.0).

## 0.38.2

- **Start with the computer.** Windows: Options → General → **Start with Windows**; Linux: **Start with the computer**.
  The app opens in the tray without a window, so downloads and scheduled queues carry on after a restart. It follows
  the app after updates (and the AppImage if you move it); the Microsoft Store edition starts through its own alias.
  Linux without a tray icon opens the window instead. Mac: Settings → General → **Open at login** adds Nexonic to
  System Settings → Login Items. Suggested by @Gfldkdkf (#268), thank you.

## 0.38.1

- **Remote control can't choose the folder (Windows, Linux).** A download added from a phone or another computer
  (Options → Remote, `nexonic-server`) always goes to the app's own folder, as on the Mac; a `folder` from another
  device is refused. Scripts on the same computer can still choose one. With the shared key, a folder such as Startup
  could otherwise have been chosen.
- **Torrent engine checks every task name.** Restoring a torrent now accepts only letters, digits, `-` and `_` as its
  name, like adding one, so a name with `../` can't read files outside the engine's folder. File lists are read with
  bounds checks, peer ports must be 1–65535, new torrents accept web or UDP trackers only, and saving the engine state
  retries after interruptions and removes its temporary file when it fails.
- **Unpacking counts what it really writes.** The 64 GB limit now counts the bytes actually unpacked, not the sizes an
  archive claims, and the size total can't overflow. A ZIP with the same name twice keeps the first file instead of
  stopping, an odd split-RAR name no longer stops the check, and a .tar file is always closed.
- **Fixes:** the MCP server answers fields of the wrong type with an error instead of stopping; a malformed
  redirect on Android is a normal network error; the browser button keeps working on pages with a broken link, and
  "Download all links" on a browser page extensions can't read finds none instead of failing; a Facebook title cut
  in the middle of an escape no longer stops the list; the local API refuses a Content-Length that isn't a number; the
  iPhone's speed is never negative after a retry; the video engine's private options file (cookies, login) is
  readable only by you from the moment it's created (Linux).

## 0.38.0

- **"Can this resume?" before you start (Windows, Linux).** The Add window shows the size with **can resume** or
  **can't resume if stopped**, so you know before a big download whether a dropped connection would start it over.
- **Temporary folder (Windows, Linux).** Options → General → Temporary folder: unfinished downloads are written there
  (for example a fast internal drive) and moved to their folder when complete, which suits slow USB or network drives.
  Free space is checked in both places, and a finished file waits in the temporary folder if its folder is full.
- **Copy Problem Report (Windows, Linux, Mac).** Right-click a download: copies what a bug report needs (app version,
  system, status, error, sizes, whether it can resume) without the link, cookies, passwords or folders.
- **Drag finished files out on iPad.** Drop them into Files, Mail, Notes or another app next to Nexonic.
- **Android: Settings → Wait for a silent connection.** 10 to 300 seconds (60 by default); raise it on slow mobile
  networks.
- **Smoother with a long history (Windows, Linux).** The list is saved in the background every 2 seconds instead of on
  the window's thread; a newer save can never be overwritten by an older one.
- **Faster writing.** Each connection now writes at least 64 KB at a time.

## 0.37.0

- **Big downloads keep going by themselves.** A dropped connection, sleep, a VPN reconnect or a busy server used to
  turn a download into an error after about 30 seconds, although Resume carried on fine. Such downloads now show
  **Retrying in 30 s** and try again from where they stopped: after 30 seconds, then 1, 2, 4 and every 5 minutes, and
  at once when the network comes back or the computer wakes. Pause stops the retries. Final problems (the file is gone,
  a wrong login, a full disk) still stop with an error. On every platform.
- **An expired link waits for a fresh one.** A signed link that runs out part-way (cloud drives, file hosts, CDNs)
  showed "HTTP 403" after six pointless retries. The download now keeps what arrived and shows **Waiting for link**:
  click the download again in your browser, or use Refresh Link, and it continues.
- **Safer resume after a power cut.** The desktop apps now save as done only the bytes known to be on the disk (one
  background flush of the file every 5 seconds, so fast downloads never wait for it), so a power cut or crash can no
  longer leave a resumed file with empty holes. Android saves its progress the same way, and its connections no longer
  wait for each other while writing.
- **Free space counts every running download.** Several big downloads on one drive each passed the space check and
  then filled the disk. Each check now counts what the other running downloads still need, and a full disk no longer
  burns retries.
- **Android checks free space before starting.** A finished download is copied into Downloads, so it needs room twice
  for a moment; a download that can't fit now says so at the start instead of failing at 100%. Slow mobile networks
  get 60 seconds before a silent connection is retried, like the desktop apps.
- **Drag finished files out of the list (Windows and Linux).** Drop them in Explorer or the file manager, a chat or an
  email; Explorer copies by default. Rows still drop onto queues in the sidebar. The Mac app already did this.
- **Every download checked against the server's own hash.** When a server states the file's hash (`Repr-Digest`,
  `Digest`, Google Cloud's `x-goog-hash`), the finished file is checked against it and shows "SHA-256 matches", or a
  warning if it doesn't (Windows, Linux, Mac).
- **Warned before a big download that can't be resumed.** For files over 200 MB from servers that can't continue a
  stopped download, the app says so once at the start (Windows, Linux, Mac).
- **Servers that stamp every answer with a new date now resume.** Some servers send the current time as the file's
  date on every request, so a stopped download always started over. The app now notices and resumes by size alone.
- **Android continues an expired download when you open it again.** Starting the same file again from the page
  carries on with the fresh link instead of adding a new download.
- **Clearer messages.** "No network connection", "The server did not answer", "The disk is full" and similar replace
  the system's own error text. FTP links say they aren't supported yet instead of a technical error.
- **Fixes:** finishing a download now waits for a virus scanner that holds the new file for a moment (Windows, Mac);
  the download list is saved from a consistent copy, so a save can no longer be skipped while downloads change their
  parts (Windows, Linux).

## 0.36.6

- **Android: torrents work again.** Opening a .torrent file or magnet link stopped with "Storage locations cannot
  contain symbolic links", because Android reaches its storage through system links (/data/user/0, /sdcard). The
  torrent engine now follows links on the way to the folder you chose, and still refuses links that a torrent tries
  to create inside it. The same applies on iPhone, iPad and Mac (/var), and on Linux with a linked home or Downloads
  folder. Reported by @cyromaida (#259), thank you.
- **Torrents no longer change your download folder's permissions.** The engine made the folder readable only by you;
  now only its own private state folder is locked down, and a shared Downloads folder keeps its permissions.

## 0.36.5

- **Long file names in other scripts now save.** Names were shortened to 200 characters, but Linux, macOS, Android,
  iPhone and iPad allow 255 bytes per name, and Chinese, Arabic, Urdu or emoji characters take 2 to 4 bytes each.
  Titles longer than about 85 such characters failed with "File name too long". Names are now shortened by bytes,
  keep their extension and never cut a character in half, on every platform.
- **Windows: all reserved device names are avoided.** Names such as "nul.tar.gz" or "COM9.log" could not be created
  on Windows; they are now saved with a leading underscore, like "CON.txt" already was.
- **Automation API:** a request whose headers are longer than 16 KB is now refused cleanly instead of failing inside
  the reader.

## 0.36.4

- **Android: works as an external download manager.** Browsers that let you choose a download manager (Vivaldi,
  Quetta and others) now list Nexonic, and their downloads open straight in the download window, keeping the cookies,
  user agent and referrer the browser passes on. Web links opened with Nexonic still open in the built-in browser.
- **Android in-app browser:** long-pressing a linked image now offers the link it opens, not just the picture;
  Clear Browser Data now wipes the back history completely; and "Open in app" links follow the web page they name
  for browsers instead of doing nothing.
- **iPhone and iPad:** a step-by-step guide for signing and installing the release IPA, with troubleshooting.

## 0.36.3

- **Android: in-app browser & activity reliability.** Keeps browser navigation history and screen state across
  app recreations (such as language or font changes), refreshes detected media across single-page app route
  changes without leaking results between pages, preserves page cookies/referrer/user-agent when grabbing videos,
  routes `magnet:`, `nexonic://`, and `.torrent` links to their matching sheets, clears active pages cleanly
  on Clear Browser Data, and fixes multi-stream video progress tracking, pause races, and notification permission checks.
- **iPhone and iPad: in-app browser probing & torrents.** Keeps same-site cookies and headers when probing downloads
  from the built-in browser while stripping credentials on cross-origin redirects, routes `magnet:` and `.torrent`
  links to the torrent window, updates detected media on single-page navigations, and clears active pages on reset.
- **Windows:** sweeps stale temporary browser folders on startup and retries cleanup after WebView2 closes; fixes
  cross-folder data-location caching when paths are checked concurrently.

## 0.36.2

- **Now published by Nexonic Technologies.** The project has moved to
  [github.com/nexonic-technologies](https://github.com/nexonic-technologies) and its official website is
  [nexonictechnologies.com/project/ndm](https://nexonictechnologies.com/project/ndm/). The About window, installers,
  package details, licence, terms and help now name Nexonic Technologies, and every link points to the new home.
- **About window:** "Made by Nexonic Technologies" opens nexonictechnologies.com, and Website opens the app's own page.
- **winget:** the package ID stays `Shahrukhalid.NexonicDownloadManager`, so existing winget installs keep updating;
  the publisher shown is now Nexonic Technologies.

## 0.36.1

- **Mac: no more About window popping up.** It used to open by itself after downloads from the browser and after an
  update.
- **Mac: drag finished downloads as files.** Drag a finished download from the list into a Finder folder or another app
  to move or copy the file (it used to drop a text clipping).
- **Firefox:** the add-on is now updated on its addons.mozilla.org page with every release, after Mozilla's review.

## 0.36.0

- **Android: a pop-up for shared links.** Share a link to Nexonic from YouTube, Instagram, Chrome or any other app and
  the download window opens right over that app: pick the quality, tap Download and carry on where you were. Torrents
  and playlists still open the full app. Turn it off in Settings → Pop-up for shared links.

## 0.35.0

- **Faster automatic connections** (Mac, Windows and Linux): Nexonic tries more connections sooner, reads a server that
  turns several away at once as one answer instead of backing off again and again, and opens no extra connections while
  the server asks it to wait. In the speed test that runs with every Windows and Linux engine change, a file from a server that limits
  each connection to 1 MB/s downloaded 17% faster than in 0.34.0 (4.13 s → 3.44 s); the other tests were unchanged.
- **Mac: manage downloads from your phone** (Options → Remote, off by default): scan the code with a phone on the same
  Wi-Fi to see, add, stop, resume and remove downloads, as on Windows and Linux. Unpair All Phones makes a new code.
  Use it only on networks you trust.
- **Mac: quiet hours for sounds** (Options → After Download): no sound during the hours you choose, such as 22:00-07:00.
- **Windows: whole Facebook pages.** Download all on a Facebook page now reads the full page with the sign-in of the
  browser you used, scrolling it in the background until no more videos appear (before, only the latest posts).

## 0.34.0

- **Keep in Sync** (Mac, Windows and Linux; right-click a finished download): Nexonic checks the file on the server every
  hour, 6 hours, day or week and downloads it again only when it changed. Each check is one tiny request that asks the
  server whether the file is new (by its version tag, date or size), so unchanged files cost almost nothing. The update
  downloads at full speed, and the old copy stays until the new one is complete, then is replaced under the same name.
  Check for Changes Now checks at once. Cookies and logins are only sent to the file's own site. Torrents, site videos
  and streams are not synced.

## 0.33.0

- **Import Download List** (Mac, Windows and Linux; Tasks menu): bring your downloads from another download manager. Nexonic
  reads its saved list (including the common angle-bracket export format and input files with mirrors and options), JSON
  lists, bookmark and web page files, and plain lists of links. Each download keeps its referrer, cookies, browser name,
  login, mirrors and SHA-256 checksum. The downloads wait in the current queue without starting; ones already in your list
  are skipped. Only web links are taken, file names never carry a folder, and the other computer's folders are not used.

## 0.32.2

- Everything in 0.32.1 below (it was not published: the Windows build finished before the Windows Arm64 build and the
  release could not be completed).
- Releases wait longer for the Windows Arm64 build and can be re-run without stopping on files that were already added.

## 0.32.1

- **Mac: resize the download list's columns** by dragging their edges (Size, Progress, Speed, Time Left and the rest
  had fixed widths). The app remembers the widths you choose.
- **Homebrew:** this repository is now the tap. New installs: `brew tap nexonic-technologies/nexonic
  https://github.com/nexonic-technologies/nexonic-download-manager`, then `brew install --cask nexonic-download-manager`.

## 0.32.0

**New on Mac, Windows and Linux**
- **Drop target:** a small round window that stays above other windows (Settings → After Download, or the menu bar /
  tray menu on Mac). Drop a link, text with links or a .torrent file on it and the Download File Info window opens.
  Drag it anywhere; double-click it to show the downloads.
- **Rename finished files** by a pattern such as `{site} {date} {name}` ({name}, {ext}, {site}, {date}, {time},
  {category}). Torrents keep their names.
- **Play while downloading:** right-click a video or song that is still downloading and choose Play While Downloading
  once its first few MB are there. It opens in your usual player. (Some .mp4 files can only play once they are complete.)
- **Video tools:** right-click a finished video → Video Tools → Save as MP4 or Save Sound Only. The video and sound are
  copied as they are, so nothing loses quality. Settings can also save each video's picture beside it and cut sponsor
  segments from videos (using a community list of marked segments).
- **Notify my phone:** give a web address (a push notification service or your own server) and Nexonic tells it
  when a download finishes or fails. Only the file name is sent.
- **Mac: Quick Look** (right-click → Quick Look, or ⌘Y) previews a finished file, or the part already downloaded.

**New on Android**
- **Only while charging** and **Pause when the battery is low** (below 15%) in Settings. Downloads pause and continue
  by themselves.
- **Home-screen widget:** what is downloading and its speed, Pause all, and Add the copied link.

## 0.31.2

**Mac: works in the background, like a classic download manager**
- A download from the browser now shows only the Download File Info window over the browser. The main window no
  longer comes up with it, whether Nexonic was running or the download started it.
- Nexonic stays in the menu bar (next to the clock) and leaves the Dock while none of its windows are open. Turn this
  off under Settings → General if you prefer the Dock icon. Show Downloads in the menu bar opens the main window.
- Windows already worked this way (notification area, next to the clock); nothing changes there.

## 0.31.1

**Privacy and security**
- Android: Profile Batch's visitor view of an Instagram or Facebook profile now runs in a web profile of its own,
  emptied after every scan. Before, it shared the Browser tab's cookies, so a "visitor" scan could use your sign-in.
  Where the phone's WebView can't keep profiles apart, Profile Batch uses the cookie-free listing instead. The
  Browser tab and signed-in video downloads work as before.
- Android: the browser cookies a video download uses are written to a file of its own that only the app can read and
  that is deleted when the download ends (it used to stay in the cache, shared by every download).

**Profile Batch**
- Android: a photo or video whose address the site signs anew each time is now recognised as the same file, as on
  the desktop apps, so it is not listed or downloaded twice. Shared test cases now check this on Mac, Windows, Linux
  and Android alike.
- The live check of real public profiles runs weekly and reports a site's refusal (sign-in, rate limit, region) apart
  from a failure of the app; it also stops and continues each listing and downloads a sample twice.

**Translations**
- 2,227 machine-translated texts that were broken or in another language were replaced with English: Uzbek and
  Kurdish texts written in the wrong alphabet, Lao texts in Khmer, and texts with damaged placeholders such as
  `%. 1f`. One Simplified Chinese help text was corrected. A new check in CI stops such texts from coming back.

**Releases**
- A release is now published only after its checksums, signed checksum list, build attestations and SBOM are made,
  attached and checked, and after `latest.json` is confirmed to match the files. If anything fails, it stays a draft.

## 0.31.0

**Profile Batch**
- Instagram and Facebook profiles: Instagram stopped answering the request Nexonic used to read profiles, and both
  sites show visitors who are not signed in only a profile's latest posts.
  - Profile Batch takes what visitors see as soon as you paste the link (a hidden private web view on Windows, Mac
    and Android): on a Mac with a home connection, a Facebook profile's reels showed 19 (the old way found 1) and an
    Instagram profile its latest 12 posts. It then says how to get the rest.
- Profile Batch on the Mac: paste a link to an Instagram, TikTok, X, Threads, Pinterest, Reddit or similar profile and
  it finds every video and photo with your default browser's sign-in (Chrome, Edge, Brave, Firefox, Opera, Vivaldi or
  Safari); macOS asks once to let Nexonic use it. Nexonic never sees your password.
- Browser extension: **Download all** on a profile (Instagram, TikTok, X, Threads, Pinterest, Reddit, Tumblr, Bluesky
  and more) opens it in Profile Batch, which lists every photo and video with your browser's sign-in for that site (the
  extension hands over its cookies; Nexonic never sees your password); then choose **Download Now** or **Add to Queue**,
  or preview and pick. On the Mac the search is a row in the downloads list ("Photos and videos of …", with the count
  so far): close the window, run searches on several profiles at once, and double-click a row to come back. When the
  signed-in search can't read a site, Profile Batch says why and takes what visitors see. Facebook pages can't be
  listed this way; Profile Batch takes what visitors see there, and single Facebook videos download as before.
  - It stays polite, so it never looks or acts like a bot: it only reads (never likes, follows, comments, messages or
    posts) and waits 1–2 seconds between its requests to the site, like a person. All galleries keep that pace.
- Browser extension: one **Download all** button on Instagram, Facebook, TikTok, YouTube, X and other video sites:
  Nexonic's Profile Batch window opens with every video and post the page shows (Instagram posts with their photos)
  to choose the folder and quality, then Download Now or Add to Queue. On a profile Nexonic meanwhile finds the rest in
  the background with your browser's sign-in, and what it finds joins that choice (a row in the list shows the count).
  Facebook: the videos the page shows. The popup remembers what it sent for a page.
- The progress window has Speed limiter and Options on completion tabs (open the file, show it in Finder, quit, sleep or
  shut down when this download is done). Torrents show their size, progress, seeds and peers, pieces and upload there.
- Instagram profiles are searched for their posts and then their reels; when Instagram stops answering partway, the
  search waits and continues from where it got to (a few times, longer each time) instead of ending there.
- Profile Batch on the Mac: **Close** only hides the window; what it was doing keeps going, and Profile Batch in the
  toolbar (or double-clicking a search's row) brings it back.
- Instagram posts from the extension (the video button and "This page's video") open the download window and are saved
  by the gallery engine with your browser's sign-in, photos included; the video engine couldn't read them.
- The **Download this video** button now also appears on players covered by see-through layers (Instagram, Facebook,
  TikTok and others), not only on YouTube.
- Pasting a link in Profile Batch starts Find Videos straight away.
- Snapchat profiles (all apps): the Spotlight videos a public profile shows visitors (snapchat.com/@name).
- Nothing starts by itself any more: after Find Videos, choose **Download Now** or **Add to Queue** (added, waiting
  until you start them). This replaces the "Start downloading straight away" switch.
- Downloads in a chosen quality (Best, 8K…480p) are always saved as MP4; only "Original quality" may still give MKV
  for formats MP4 can't hold.
- Instagram, Facebook, X, Snapchat and Threads videos are named after their caption plus the video's id. Before, they
  were all named "Video by <name>", so the engine skipped every video after the first as "already downloaded".

## 0.30.1

Fixes for 0.30.0:
- Archives that need a password can now be unpacked: add the passwords under Downloads → Archive Passwords (Windows,
  Linux); each is tried in turn, and a wrong one leaves nothing behind. In 0.30.0 nothing could pass a password.
- Checksum tool (Windows): typing a path no longer starts a calculation for every key; only the latest file's result
  is shown, and closing the window stops the reading.
- Queue countdown (Windows): "Quit" now says that Nexonic quits, not the computer.
- Browser extension: Alt+click lets only the clicked link download in the browser (0.30.0 let every download from
  any tab through for 6 seconds), and it still works when the browser restarts the extension's background script.
- Profile Batch on X uses only X's own public timeline again; the 0.30.0 fallback sent the profile name to an outside
  service.
- Profile Batch on Instagram: Instagram no longer answers the request Nexonic uses to read a profile without signing
  in (checked on a home connection: 404 for every profile, while its own page still shows 12 posts to visitors).
  Nexonic now says so, instead of "This Instagram profile does not exist", and points to the browser extension:
  right-click the open profile page and choose "Download all links with Nexonic".

## 0.30.0

**Checksum verification and file integrity** (Windows)
- Dedicated Checksum verification tool (Tasks → Verify Checksum or right-click any download): calculate MD5, SHA-1,
  SHA-256 and SHA-512 hashes in parallel on any file.
- Automatic algorithm detection from clipboard input (32, 40, 64 or 128 hex digits) with real-time match/mismatch status indicators.
- One-click copy buttons for every computed hash algorithm.

**Queue completion safety alert** (Windows)
- Safety countdown window (30 seconds) before automatic shutdown, sleep or app exit when a scheduled queue finishes.
- Prominent Cancel button to prevent loss of unsaved work when at the computer, with optional immediate action button.

**Browser controls** (Chrome, Edge, Brave, Opera, Firefox)
- Modifier key bypass: hold Alt while clicking any link to bypass Nexonic and download directly in the browser.

**Appearance and archive extraction**
- OLED Black theme: true pitch-black theme (#000000) for OLED/HDR displays and high-contrast environments.
- Password-protected archive extraction (Windows, Linux; reachable from 0.30.1, see there).

## 0.29.0

**Profile Batch** (Windows, Linux, Mac, Android): paste a public profile, channel or playlist link and the app lists its
videos, then downloads them in the quality you choose (Best, 8K to 480p, Original or sound only).
- No login, account, cookies or passwords. A site that only shows its videos to signed-in visitors is reported as such;
  nothing is bypassed, and not every profile on every site can be listed.
- All, New Only (skips what you already downloaded) or Preview first; filters by date, length, keywords, type and
  number; export the list as TXT, CSV or JSON.
- Each profile gets its own folder and queue. An interrupted scan continues where it stopped instead of starting over.
- Save a profile and the app checks it for new videos on a schedule.
- Checked on real public profiles without signing in: YouTube, Vimeo, SoundCloud, Dailymotion and TikTok each listed 40
  videos with none inaccessible, and a scan stopped after 5 continued without repeating them. Archive.org failed in the
  video engine, Reddit refused the request (403) and Instagram needs a login; the app says so instead of failing
  silently.

**Your choice of units, dates and types** (all apps)
- Sizes in binary, IEC (MiB) or decimal units, speeds in bytes or bits, and relative dates ("5 min ago").
- New file types: AI models (GGUF, safetensors), CAD (DWG, STEP), camera RAW (CR3, DNG), LZ4, AppImage and M2TS.
- Sound downloads can be converted to MP3, Opus or FLAC.
- Batch lists (`p[1-20].{jpg,png}`) with a link filter (`*.jpg !*thumb*`) before anything is added.

**Also new**
- Move the data folder (settings, history, unfinished parts) to another drive: it is copied and checked, and moved at the
  next start (Windows, Linux, Mac).
- Find downloads whose file was deleted or moved, and clear them from the list.
- Resumed downloads get their own slots, so they don't wait behind new ones.
- Your own colour scheme with a contrast check (Mac, Android); RSS feeds with rules, debrid accounts (your own key, off
  by default) on Mac and Android; AllDebrid for torrents.
- Mac: graphical category editor, app font and text size, your own yt-dlp and FFmpeg, share ratio and uploaded columns.
- Android: notification sounds, vibration and quiet hours, font and text size, graphical categories.
- Linux: list columns can be moved.

**Fixes from your reports** (#199)
- Mac: toolbar buttons take clicks on their whole area, not only on the icon.
- Mac: option to keep Nexonic in the menu bar without a Dock icon when its window is closed.
- Mac: the browser helper is registered for Arc, Opera, Opera GX, Thorium and the Beta and Dev channels of Edge and
  Brave.
- Browser extension: choose the video button's corner, size, colour, and text or arrow only.

## 0.28.0

What this release was measured on: faster verified downloads, lower resource use, a more reliable app and smaller
installs. Every number below compares 0.27.0 with 0.28.0 on the same machine.

**Faster downloads, every file checked**
- Automatic connections (on by default, all apps): each download starts with 4 connections and doubles them every
  second while the speed keeps rising, up to your setting (now up to 256). A server that answers "too busy" (429/503)
  is given the time it asks for, and the app never climbs back to the number it refused. A refused part waits; nothing
  is lost or written twice.
  On a local test server, every file checked against its SHA-256: 120 MB from a server sending 1 MB/s per connection
  took 15.1 s with 0.27.0 and 6.0 s now; from a server that refuses more than 6 connections, 16.3 s and 15.2 s. Without
  a speed limit (1 GB) speed, CPU time and memory are the same as before.
- Several sources for one file: extra mirror addresses or a Metalink (.meta4) file. Each part comes from the source
  measured fastest so far; a mirror that sends a different file is dropped before it can damage yours.
- Mac: downloads really use more than 32 connections now (the setting offered 256, the engine stopped at 32).

**Smaller installs** (release files of 0.27.0, CI builds of 0.28.0)
- Android: 60.3 MB to 30.0 MB (32-bit: 53.0 MB to 27.4 MB). The video engine's FFmpeg is now a small build made from
  source that only re-packs video; phones that update also get back the 78 MB the old one took after unpacking.
- Linux AppImage: 50.9 MB to 46.1 MB (Arm: 48.5 MB to 43.7 MB). Updates of the AppImage download only the parts that
  changed (a .zsync file comes with every release); anything unexpected falls back to the full file, always checked.
- Windows installer: 55.8 MB to about 47 MB. Windows Forms and the .NET debugger files are no longer installed.
- New: Windows on Arm (its own installer and portable zip, built and tested on an Arm machine).

**More reliable**
- Chapters and subtitles go into saved videos again: the bundled FFmpeg (Windows, Linux, Mac) could not read them, so
  the video engine stopped with an error after downloading. Checked with the real engine on every build.

**Also new**
- Encrypted DNS over TLS as well as HTTPS, with a strict mode that never falls back to unencrypted lookups.
- Server panel: the server's country (from a database on your computer; addresses are never sent anywhere), its HTTP
  version and a measured speed.
- Speed schedule by time of day (Windows, Linux, Mac, Android): "Mon-Fri 09:00-17:00 300".
- cURL: paste a browser's "Copy as cURL" into Add URL (address, referrer, cookies, login), and Copy as cURL on any
  download (all apps).
- A link that is already in the list (or downloaded, with the file still there) is pointed out before it is added.
- RSS rules: size limits, one download per episode in the quality you prefer, and a preview of what a rule takes.
- Torrents through your own debrid account (Real-Debrid, Premiumize; off until you add a key).
- Colour schemes (contrast-checked, import and export), your choice of font, sounds for finished, failed and queue
  done with quiet hours, a saved column layout, and a category list you can reorder (Windows and Linux).
- Wake the computer to start a queue on Linux (where the system allows it) and Mac; Android can be the default app for
  web links.
- Your own yt-dlp and FFmpeg can be chosen in Options (Windows and Linux).

## 0.27.0

- **Remote management is back** (Windows, Linux, server): manage downloads from a phone or another device on your
  network. Off until you turn it on in Options → Remote; a phone pairs by scanning a QR code, and every request needs the
  pairing key (wrong keys are slowed down, other sites' pages are refused). Use it on trusted networks only.
- **Headless server and Docker:** `nexonic-server` runs the download manager without a window, for a NAS or a home
  server; the Docker image wraps it. See docs/SERVER.md.
- **Custom categories on every app** (Windows, Linux, Mac, Android): give a category an icon and sites
  (`📚 Books: epub pdf > Books`, `Releases: zip @ github.com/*/releases > Releases`). Sites include their subdomains and
  `*` matches anything; a category with sites and no types takes every file from those sites. Categories are checked in
  your order, so reordering and renaming is editing the lines. On Windows and Linux they also appear in the sidebar with
  their counts.

## 0.26.0

- **Smaller downloads:** the video engine is no longer in the installers. The app downloads its official release the
  first time you save a video (checked against its published SHA-256 list) and keeps it current. The Linux download went
  from 204 MB to 78 MB.
- **Download limit** (all apps): at most N MB every H hours. When it is reached, downloads stop and continue by
  themselves when the next period starts (useful on mobile data or capped connections).
- **Proxy scripts (PAC)** on Windows, Linux and Mac: a script from a web address or a file decides the proxy for each
  address. On Windows and Linux it runs in the bundled script engine with no file, program or module access.
- **Link Grabber** (Windows, Linux and Mac): paste text with links or a web page address; links are grouped into
  packages (the parts of a split archive together), each in its own folder, and unpacked when all of it is done. On
  Android and iPhone, Add finds the links in any pasted text.
- **Whole galleries** (Windows, Linux and Mac): save every picture of a gallery or profile on sites like Reddit, Pixiv,
  DeviantArt and Imgur. The gallery engine is downloaded the first time it is used.
  Galleries that need you signed in work too: the site's cookies and your login are passed to it privately, never on
  the command line.
- **List columns:** Finished, Folder and Can Resume, shown or hidden from View → Columns (on Mac, right-click a column
  title). The Add windows start in the folder you used last time.
- **Appearance:** Light, Dark or the same as the system, now also on Windows, Mac, Android and iPhone.
- **Unpacking:** split archives wait until every part is downloaded; on Mac, .7z, .rar and .tar unpack too.
- **Queues:** drag downloads onto a queue in the sidebar to move them; Start/Stop All Queues and Open Downloads Folder
  in the tray and menu bar; Windows can wake the computer from sleep to start a queue.
- **Command line:** `ndm` accepts Windows-style switches (`/d`, `/p`, `/f`, `/a`), and `ndm list --json` prints the list
  for scripts (no cookies or passwords).
- **Crash reports** are saved on your device (never sent anywhere); Help → Crash Reports opens them.
- **Check Server…** in a download's menu checks the link step by step; **several QR codes** when the selected links
  don't fit in one; **portable mode** with a `portable.txt` file next to the app.
- **110 languages** on every app. 15 are reviewed; the others are machine translations, marked as such.
- Dates in the list follow your region. The browser helper's server mode, phone pairing and Docker image were removed.

## 0.25.0

- **Remote management (Windows and Linux, off by default):** Options → Remote, then Pair a Phone. The phone's camera opens
  a page that lists, adds, stops, resumes and removes downloads. Only paired devices get in (the key travels in the
  code, never in a request line), wrong keys are slowed down, and Unpair All Devices makes a new key.
- **Server for NAS and Docker:** `nexonic-server` runs without a window and prints the pairing code; `docker/` has the
  image and a compose file (docs/SERVER.md).
- **Download Images from Page** (Tasks menu, Ctrl+Shift+I): the pictures of one page, full-size where it links to them,
  saved in a folder named after the page; the page is sent as the referrer.
- **Your own categories** (Options → Categories): one per line, `Name: types > folder`; they come before the built-in
  types.
- **Check Torrent Files Again** in a torrent's menu: every piece on disk is checked and damaged ones are downloaded again.
- **Network Diagnostics** (Help menu): name lookup, connection, secure connection and the server's answer for one link,
  with your settings. **Internet addresses** (Options → Connection): IPv4 and IPv6, IPv4 only or IPv6 only.
- **Interface size** (Options → General, 75 % to 200 %), and names for screen readers on the toolbar, search box, lists
  and new windows.
- **Smaller downloads:** the Mac disk image uses LZMA and the Linux .rpm xz; the Linux app leaves out unused language
  files, the Android app keeps only its own 15 languages of the libraries' texts, and the Mac app is compiled for size.
- **Browser stores:** `scripts/build-extensions.py` also makes the Chrome Web Store, Edge Add-ons and addons.mozilla.org
  uploads (build/store/), and `npm test` checks the stores' rules (docs/STORES.md).

## 0.24.0

- **RSS feeds with download rules** (Windows and Linux, Tasks → RSS Feeds): add an RSS or Atom feed, the words its
  titles must have (or a /regular expression/) and the words to skip. New matching items are downloaded by themselves:
  files and videos, and torrents (magnet or .torrent) when torrents are on. Each feed has its own folder and check
  interval; items already in the feed when you add it are skipped unless you choose otherwise.
- **More archives unpack when finished:** .7z, .rar (also split .part1.rar sets) and .tar, .tar.gz, .tar.bz2 and .tar.xz,
  besides .zip (Downloads → Unpack Finished Archives). Password-protected archives are left alone, files never land
  outside the new folder and nothing is overwritten.
- **Debrid account (optional, off by default):** Options → Connection. Choose Real-Debrid, AllDebrid or Premiumize, enter
  your own API key and the sites whose links should go through it; only those links are sent to the service, and a fresh
  link is asked for on every resume. The key is saved encrypted and never in backups.
- **Limit downloads while you use the computer:** Options → Connection. Full speed after a minute without keyboard or
  mouse input (Linux: X11 and XWayland desktops).
- **Open With…** (Windows) in the download's menu.
- **MCP server for assistant apps:** `ndm --mcp` (see docs/API.md). Adding downloads always works; listing, pausing,
  resuming and removing use the local automation API and its key.

## 0.23.0

- **Android: Scan QR code** on the Downloads screen. Scan the QR code the Mac, Windows or Linux app shows for a
  download (or any QR code with a web link or magnet link) and it opens in the Add window. The camera is asked for
  the first time you use it; phones without a camera can still install the app.
- **Android: torrent blocklist** (Settings): an https:// address with a P2P, DAT or CIDR list (also `.gz`), downloaded
  again once a day. Torrents never connect to those peers or trackers.

## 0.22.0

- **Mac: network adapter and torrent blocklist** (Settings → Connection). Torrents and videos use only the chosen
  adapter's address; regular downloads stop within a second when it disconnects instead of continuing on another
  connection. The blocklist takes a file or an https:// address (P2P, DAT or CIDR, also `.gz`).
- **Android: VPN only** (Settings). Downloads, videos and torrents go only through the VPN, bound to it, and stop when
  it disconnects; they continue by themselves when it is back. A note on the Downloads screen says when they wait.

## 0.21.0

- **Keep downloads on your VPN (Windows and Linux):** Options → Connection → Network adapter. Downloads, videos and
  torrents then use only that adapter, and if it disconnects they stop instead of using another connection (a kill
  switch). DNS over HTTPS lookups go through the same adapter. Check the Connection shows whether it is connected.
- **Torrent blocklist (Windows and Linux):** Options → Connection → Torrent blocklist takes a file or an https://
  address with P2P, DAT or CIDR lines (also `.gz`). Torrents never connect to those peers or trackers; a list from an
  address is downloaded again once a day, and the last copy is used when the server can't be reached.
- **Share links download the file itself** on every app: Google Drive file links, Google Docs, Sheets and Slides (as Word, Excel and PowerPoint files), Dropbox share links and GitHub
  file pages.

## 0.20.2

- **The language changes at once:** picking a language in Settings (Options on Windows and Linux) switches every
  open window and menu right away, with no restart. Arabic and Urdu switch the layout to right-to-left as well.
- **Mac: about 90 more texts translated** into all 15 languages (Settings, torrents, playlists, the Media Library, the
  toolbar menus and the QR window), so these screens no longer show English.

## 0.20.1

- **Support the project:** a "Support the Project" item in the Help menu (Mac, Windows, Linux), in the About window,
  and in Settings → About on Android, iPhone and iPad. It opens the Patreon page; every app stays free.

## 0.20.0

- **Seven more languages:** Chinese (Simplified and Traditional), Japanese, Korean, Russian, Indonesian and Turkish,
  on Windows, Linux, Mac, iPhone, iPad and Android. English stays the default.
- **All 15 languages reviewed:** every translation was checked and corrected (for example Pause and Stop, and Resume
  and Restart, are now different words in Hindi and Urdu), and the "machine translation" labels are gone
  ([docs/TRANSLATIONS.md](docs/TRANSLATIONS.md)).
- **Pick the language in every app:** Mac Settings → General → Language (with Restart Now), iPhone and iPad
  Settings → Language, Android Settings → Language (applies right away). Windows and Linux keep Options → General →
  Language.
- **The browser extension is translated** into all 15 languages: its menu, right-click items and the "Download this
  video" button. Choose a language in the extension's Settings, or keep the browser's.
- Android now follows the system's language for every translated language (it was English only on some phones).
- Chinese follows the region: Traditional for Taiwan, Hong Kong and Macau, Simplified elsewhere.

## 0.19.2

- **iPhone and iPad app for sideloading:** every release now includes `NexonicDownloadManager-iOS-unsigned.ipa`.
  Install it with AltStore or Sideloadly; a free Apple ID re-signs it every 7 days. The App Store version needs a
  paid Apple developer account and is not available yet.
- **Website:** Mac and Windows screenshots are shown large with a row of thumbnails; dialog thumbnails are zoomed so
  they are readable.
- Build tools updated (.NET and Java setup, SBOM action, the extension's fuzz-test library).

## 0.19.1

- **Add Torrent works the same everywhere (Windows and Linux, like the Mac).** The torrent's name, size and files load
  by themselves as soon as it is opened, dropped, chosen or pasted; there is no Load metadata button. If torrents are
  off, a "Turn on torrents" box at the top loads the torrent when ticked. Problems are shown right under the link
  instead of at the bottom of the window.
- **Start Download is always on screen:** speed limits, connections, seeding and trackers are folded into More
  options.
- **Drop a `.torrent` file onto the main window** to open it in Add Torrent (Windows, Linux and Mac).
- Windows: the About window shows a sharp icon. About lists every platform the app runs on.

## 0.19.0

- **Big downloads finish instantly (Mac, Windows, Linux).** Every connection now writes its part straight into one
  file in the save folder, shown as `name.nxpart` while it downloads. When the last byte arrives the file is only
  renamed, so there is no slow "joining" step at the end, and a 5 GB download no longer needs 10 GB of free space.
- **Checks before a big download starts:** if the drive doesn't have enough free space, or is formatted as FAT32 and
  can't hold a file over 4 GB, the download stops at once with a clear message instead of failing at the end.
- **Downloads started with an older version** still finish: their pieces are joined with a "Joining parts… %"
  message, and if that fails the half-written file is removed and the pieces are kept so Resume can try again.
- Canceling or removing an unfinished download also deletes its `.nxpart` file.
- Browser extension: suggested file names no longer turn `%2F` into "/", drop control characters, and never use "."
  or ".." as a name.
- New code signing policy and privacy policy ([docs/CODE-SIGNING.md](docs/CODE-SIGNING.md)).

## 0.18.1

- **The video engine runs under the app's own name** (`nexonic-video-engine`) on Mac, Windows and Linux, so that is
  what Activity Monitor, Task Manager and the app's folder show. The engine's messages use plain wording, and the
  third-party notices list it as "the video engine", with every licence of its bundled parts kept in full.
  Nothing else changes: the engine moves to its new folder by itself the first time the app opens.
- The torrent engine builds without compiler warnings on every platform.

## 0.18.0

- **Windows: videos start sooner.** The video engine now ships unpacked. Before, it unpacked itself before every
  video and Windows scanned it each time. It still keeps itself up to date once a day, checked against the official
  fingerprints. Sites and qualities are unchanged.
- **Windows and Linux: Add Download finds the qualities.** Paste one video link and the window looks it up while it
  is open: pick Best, a lower quality (1080p, 720p…) or Sound only and see the size. Start then begins at once.
- **Windows and Linux: Cancel keeps the download in the list** as Canceled instead of removing it. What was
  downloaded is deleted; Resume starts it again. (Torrents are still removed; their files stay on disk.)
- **Browser extension finds more streamed videos (#108).** Players that load their stream from an address without a
  file extension, or from a background worker (common on streaming sites), are now detected while the video plays,
  and the browser hands the video over with your session. Sites that check for a real browser now get a clear
  message instead of a raw error when the app is asked to open the page by itself.
- **Windows: double-click a download that isn't finished** to open its progress window; a finished one still opens
  its file (as on Linux and Mac).

## 0.17.5

- **Mac: smaller download again, same fast video start.** The video engine is packed small inside the app (about
  26 MB instead of 52) and unpacked once the first time the app opens after installing or updating. Sites,
  qualities, speed and updates are unchanged.

## 0.17.4

- **Mac: videos start much sooner.** The video engine now ships unpacked. Before, it unpacked itself on every run and
  macOS checked it each time, which added about 18 seconds before every video and before the quality list appeared.
  Now it starts in a fraction of a second (macOS checks it once, right after installing or updating). It still keeps
  itself up to date once a day, checked against the official fingerprints. Sites and qualities are unchanged.

## 0.17.3

- **Mac: Cancel keeps the download in the list** as Canceled instead of removing it. What was downloaded
  is deleted; Resume starts it again from the beginning.
- **Mac: double-click a download that isn't finished** to open its progress window; a finished one still opens its
  file.
- **Mac: video links start faster and show their qualities.** Paste one video link in Add Download and the app looks
  it up while the window is open: pick Best, a lower quality (1080p, 720p…) or Sound only, and see the size. Start
  then begins downloading at once instead of looking the video up again.

## 0.17.2

- **Mac: a smaller download.** The app and its browser helper ship without build-time symbol tables, as apps built
  with Xcode do. Nothing else changes: settings, downloads, torrents and updates work as before.

## 0.17.1

- **Smaller downloads, same features.** The Android apps no longer carry the torrent engine's build-time debugging
  information, and on Windows the browser helper and `ndm` command now share the app's .NET runtime instead of
  bundling a second copy (as on Linux). The Linux torrent engine is smaller too. Nothing else changes: settings,
  downloads, torrents and their progress stay where they are, and updating works as before.

## 0.17.0

- **Android: playlists and channels.** Tap the playlist button on the Downloads screen, or share or paste a YouTube
  playlist or channel, Vimeo showcase, SoundCloud set or Bandcamp album link. Nexonic lists its videos (up to 500);
  tick the ones you want and they open in the Add window.
- **Android: subtitles** (Settings › Save subtitles with videos, off by default): videos keep the subtitles the site
  offers in your phone's language and in English, inside the file. A missing subtitle never stops the video.
- **Media Library on Android, iPhone and iPad:** your finished videos and music with preview pictures; tap one to play
  it. Android: the library button on the Downloads screen. iPhone and iPad: Downloads › More › Media Library, with
  search, Share and Show in Files.

## 0.16.0

- **Playlists and channels** (Mac, Windows and Linux): Tasks › Add Playlist or Channel… (Ctrl+Shift+L, ⇧⌘L on Mac)
  lists the videos of a YouTube playlist or channel, a Vimeo showcase, a SoundCloud set, a Bandcamp album and more (up
  to 500). Tick the ones you want and they open in the Add window. On Windows and Linux, a playlist or channel link
  pasted into Add URL opens this window by itself.
- **Subtitles** (Mac, Windows and Linux; Downloads › Save Subtitles With Videos, off by default): videos keep the
  subtitles the site offers in your computer's language and in English, inside the file. A missing subtitle never
  stops the video.
- **Media Library** (Downloads › Media Library…, Ctrl+L, ⌘L on Mac): your finished videos and music in one window,
  with preview pictures, search, Videos/Music filter, Play and Show in Folder.

## 0.15.0

- **Videos keep their details and chapters** (Mac, Windows, Linux and Android): saved videos and sound files now
  carry the title, channel or artist, date and description, and the video's chapters, so players show chapter marks
  and media libraries list them properly.

## 0.14.0

- **Windows and Linux: a classic toolbar.** Large coloured buttons with their names, in this order: Add URL,
  Torrents, Resume, Stop, Stop All, Select All, Delete, Delete Completed, Scheduler, Start Queue, Stop Queue, Grabber,
  Batch and Options. Resume, Stop and Delete are greyed out until downloads are selected.
- **Windows and Linux: classic menus.** Tasks, Downloads, View and Help, with shortcuts: Ctrl+R resume, Ctrl+.
  stop, Ctrl+Shift+R resume all, Ctrl+Shift+P stop all, Ctrl+O open, Ctrl+Shift+T add torrent, Ctrl+Shift+B batch,
  Ctrl+Shift+G grabber. View › Show Toolbar Buttons and Show Button Names hide the buttons or just their names.
- **Unzip when finished** (Mac, Windows and Linux; Downloads › Unzip Finished .zip Files, off by default): a finished
  `.zip` download is unpacked into a new folder next to it ("Photos", then "Photos (2)"…). Entries that would land
  outside that folder are skipped, and archives that unpack to more than 64 GB are left alone.

## 0.13.0

- **Torrents on Android.** Open a magnet link or a `.torrent` file (or share one to Nexonic), choose the files, and the
  torrent downloads in the background with the other downloads, showing seeds, peers and speeds. Every piece is
  checked; finished files go to your Downloads folder. Torrents stay off until you turn them on; phones don't keep
  sharing (seeding) after the download.
- **Torrents on iPhone and iPad.** Add a magnet link or a `.torrent` file from the Downloads menu, Files or another app.
  Torrents download while Nexonic is open, pause with a checkpoint when it goes to the background and continue when
  you come back. Finished files are in Files › Nexonic › Torrents.
- Android releases now also include `Android-Torrent-Sources.tar.gz`, the exact sources the torrent engine was built
  from.

## 0.12.0

- **Windows and Linux: torrent details like a BitTorrent client.** The Torrent Manager shows downloaded and uploaded
  amounts, speeds, seeds and peers (connected and in the swarm), connections, pieces, availability and time active.
  New **Peers** (IP, client, flags, progress, speeds) and **Trackers** (status, seeds, peers, Update Tracker) windows.
- **Windows and Linux: Torrent Settings take effect right away** on a running torrent: download and upload limits,
  connections per torrent, upload slots, download pieces in order, seeding, trackers and file priorities.
- **Windows and Linux: Torrent Network settings:** router port forwarding (UPnP and NAT-PMP, off by default) and
  encryption.
- **Windows and Linux: open torrents from anywhere.** Double-click a `.torrent` file or click a magnet link and the
  Add Torrent window opens (Windows registers them for the app unless another program already handles them; it is
  always listed under "Open with").
- **Faster torrents:** new torrents no longer cap uploading at 32 KB/s. Peers send faster to those who upload, as in
  other BitTorrent clients. Set an upload limit per torrent if you need one.

## 0.11.4

- **Mac: a classic toolbar.** Large coloured buttons with their names: Add URL, Torrent, Resume, Stop, Stop All,
  Select All, Delete, Delete Completed, Scheduler, Start Queue, Stop Queue, Grabber, Batch and Options. Turn the
  buttons or their names off under View.
- **Mac: menus for every command.** File has Add URL, Add Torrent, Add Batch Download and Site Grabber; a new
  Downloads menu has Resume, Stop, Resume All, Stop All, Open, Show in Finder, Properties, Delete, Delete Completed,
  Scheduler and the queue commands, with keyboard shortcuts.

## 0.11.3

- **Fixed: torrents wouldn't load** with the message "Torrents require No proxy". The default proxy setting ("Use the
  system settings") blocked every torrent. Torrents now follow your proxy setting instead: No proxy connects
  directly, an HTTP or SOCKS5 proxy from Settings carries peer, tracker and DHT traffic, and system settings use your
  computer's proxy when one is turned on. Mac, Windows and Linux.
- The speed limit for all downloads now also caps each torrent, instead of stopping torrents.

## 0.11.2

- **Mac: open torrents from anywhere.** Double-click a `.torrent` file in Finder or click a magnet link in your browser
  and Nexonic opens it in the Add Torrent window. A torrent pasted into Add URL goes there too, so you see its files
  before downloading (before, it was added as a plain download and disappeared).
- **Mac: torrent details like a BitTorrent client.** Select a torrent for General (pieces, downloaded and uploaded,
  speeds, seeds and peers connected and in the swarm, ratio, availability, connections, time active), Trackers
  (status, seeds, peers, Update Tracker), Peers (IP, client, flags, progress, speeds) and Files. The list has a
  Seeds / Peers column.
- **Mac: Torrent Settings** (right-click): download and upload limits, connections per torrent, upload slots, download
  pieces in order, seeding, trackers and file priorities. A running torrent takes the changes right away.
- **Mac: Settings → Torrents:** router port forwarding (UPnP and NAT-PMP, off by default) and encryption.
- Torrent engine (all platforms): peer list, tracker status, swarm and piece details, connection limits and tracker
  update. Settings, download history and update compatibility are unchanged.

## 0.11.1

- Everything in 0.11.0 below (torrents on Mac). 0.11.0 was not published: a source server failed while its Android
  source archive was being built.
- Android source archive: every downloaded source is now verified (recipe checksum, or a real archive rather than an
  error page), downloads retry, and FFmpeg and v4l-utils have backup sources.

## 0.11.0

- **Torrents on Mac:** the same built-in engine as Windows and Linux. Click **Torrents** in the toolbar, turn torrents
  on, and add a magnet link, a link to a `.torrent` file or a `.torrent` file from your Mac. Preview the files first,
  choose Skip/Low/Normal/High for each, pick a folder and queue, set download/upload limits, and optionally keep
  seeding until a ratio or time limit.
- Torrents use the existing queues and scheduler on Mac; seeding doesn't take a download slot. Every piece is checked
  and each finished file gets a SHA-256. Torrents stay off until you turn them on.
- Limits: proxies, the shared global speed limit and DNS over HTTPS are not used for torrents; peers and trackers can
  see your IP address. Android and iPhone/iPad torrent support is still in development and not part of this release.
- Application identifiers, settings, download history and update compatibility are unchanged.

## 0.10.0

- **Torrents on Windows and Linux:** a built-in torrent engine (libtorrent 2.0.11) replaces the optional Linux Python
  bridge; nothing extra to install. Open **Torrents → Add Torrent** and add a `.torrent` file, an HTTP(S) torrent link or
  a magnet link. Torrents stay off until you enable them.
- Preview the name, hash and files before downloading; choose Skip/Low/Normal/High per file, a destination and a queue.
- Progress, peers, seeds, speeds, ETA and ratio; pause/resume, per-torrent speed caps, DHT, tracker edits and optional
  seeding with ratio/time limits (off by default).
- Every piece is checked during the download and again before completion, then each selected file gets a SHA-256.
  Checkpoints survive restarts and crashes; removing a torrent keeps its files.
- Fixed: a damaged download list could be backed up more than once on Mac and Windows.
- Limits: system/custom proxies, the shared global speed limit and DNS over HTTPS are not used for torrents (they pause
  instead of bypassing your settings). Peers and trackers can see your IP address. Mac, Android and iPhone/iPad torrent
  support is still in development and not part of this release.
- Application identifiers, settings, download history and update compatibility are unchanged.

## 0.9.1

- Replace application artwork with the official white tile, gradient N, orbital swoosh and blue download arrow on Windows, macOS, Linux, Android, iPhone/iPad and browser extensions.
- Generate platform sizes and formats from the owner-supplied master, with cropped small icons, adaptive Android icons and explicit window/menu-bar resources.
- Install every Linux launcher size and refresh existing icon files during integration updates.
- Keep application identifiers, settings, download history, data locations and update compatibility unchanged.
- Restrict screenshot publishing to main; review builds produce artifacts only.

Torrent functionality is unchanged from v0.9.0. Native all-platform torrent development remains under review and is not part of this release.

## 0.9.0

- **New icon:** the approved Nexonic design across the desktop and mobile apps, installers and browser extensions.
  Application identifiers, existing data folders and update channels are unchanged.
- **Linux, experimental torrents (off by default):** preview a local `.torrent` file or magnet link, review its files,
  choose Skip/Low/Normal/High priorities, and download through the existing queues and scheduler.
- **Torrent resume:** native piece checkpoints persist between runs; missing or unusable checkpoints fall back to
  piece checks. Stop allows the worker to save its state. Removing a torrent retains its downloaded and partial files.
- **Optional Linux setup:** install system `python3-libtorrent` (2.x) for `/usr/bin/python3`. Ordinary file/video downloads
  keep working without it, including in the AppImage. Peers and trackers can see your IP address.
- **Initial torrent limits:** Linux only, v1 torrents only, no continued seeding after completion. System/custom proxy,
  shared global speed-limit and DNS-over-HTTPS configurations are refused by the torrent provider; choose No proxy,
  disable those shared settings, and use a per-torrent download cap. Torrent history is excluded from export/import
  backups. See [the torrent guide](docs/TORRENTS.md).
- **Linux download engines:** automatic source detection and a manual File/HLS/Video/Torrent choice reuse the existing
  HTTP, streamed video and video-site engines. Browser/CLI/local API additions remain HTTP(S)-only.
- Existing HTTP/video features, saved download progress, credentials and queues are preserved when upgrading.
- Full seeding, tracker management and new playlist/gallery/media features are still in development. Other platforms
  receive the icon update; this release does not add torrents to Windows, Mac, Android or iPhone/iPad.
- Android retains its GPL-3.0 distribution notices and required corresponding-source archive. Translations remain
  marked for human review.

## 0.8.1

- **Linux:** fixed a crash when adding a second download, creating a queue, or rebuilding the downloads list.
- **Linux:** the app now starts when its data folder has a long path.
- **Linux checks:** every build exercises the packaged app with real downloads, file integrity, pause and resume,
  command-line queues, local API security and the bundled video tools on both Intel/AMD and ARM computers.
- Clearer Linux crash reports and local API error logs help diagnose problems.
- No new user-facing features on Mac, Windows, Android, iPhone/iPad or the browser extension.

## 0.8.0

- **Site settings:** a login, cookies, user agent, proxy, connection count and speed limit per website (subdomains
  included). Logins are kept encrypted and sent only to that site. Windows, Linux and Mac.
- **Backup:** export and import settings, site settings, queues and the downloads list. Passwords and cookies are
  never put in a backup.
- **Network options:** reconnect after silent seconds, tries per part, DNS-over-HTTPS (Windows, Linux) and a network
  check.
- **Download on your phone:** Show QR Code on any download in the Mac, Windows and Linux apps; scan it and the Android
  app adds the download. Only the link is shared, never cookies or passwords.
- **Android:** bookmarks in the built-in browser, a choice of search engine, save to an SD card or USB folder, and
  separate switches for finished and failed notifications.
- **iPhone and iPad:** Pause, Resume and Status actions for Shortcuts and Siri; Command-N adds a download on iPad.
- **Browser extension:** keep chosen sites in the browser, pause catching downloads for a while, clearer badge.
- **Tray:** a Speed Limit menu; the main window remembers its size and place.
- **Automation (optional, off by default):** a local API on Windows and Linux for scripts, reachable only from this
  computer and protected by a key. See [docs/API.md](docs/API.md).
- **Languages:** Arabic, German, Spanish, French, Hindi, Portuguese and Urdu on every app (Arabic and Urdu right to
  left). These are machine translations waiting for review by native speakers; see
  [docs/TRANSLATIONS.md](docs/TRANSLATIONS.md).
- **Packages:** Scoop bucket, winget and Homebrew manifests ([docs/PACKAGES.md](docs/PACKAGES.md)).
- **License:** the project is now available under MIT OR Apache-2.0, at your option.
- **Android licenses:** the Android app's video engine is GPL-3.0, so the app as a whole is distributed under GPL-3.0.
  Settings → About → Open-source licenses lists every component, and each release now includes
  `Android-GPL-Sources.tar.gz` with their source code.
- **Safer:** importing a backup never takes passwords or the automation switch from the file; QR codes drop a user
  name and password from links and warn when a link looks private (a token or signature); the local API accepts a
  few connections at a time.
- Removed the unused video server for the old iPhone shortcut.

## 0.7.0

- **New: Linux app.** The same download manager as on Windows: fast multi-connection downloads that pause and resume,
  queues and scheduler, batch download, site grabber, videos from YouTube and 1,000+ sites with quality choices,
  clipboard watching, tray icon, notifications, light and dark mode. Works with Chrome, Chromium, Edge, Brave,
  Vivaldi, Opera and Firefox, and adds the `ndm` command.
- Linux downloads: an AppImage for every distribution (updates itself), `.deb` for Ubuntu, Debian, Mint and Pop!_OS,
  `.rpm` for Fedora and openSUSE, each for 64-bit Intel/AMD and ARM. Passwords and cookies are kept encrypted with
  your desktop's keyring. See the [Linux guide](docs/LINUX.md).
- Android: videos are added right away (the page is read in the background), real progress with size and speed for
  videos, and long-press to select several downloads to pause, start or delete.
- Mac and Windows apps are unchanged.

## 0.6.10

- **Android: video downloads work.** In 0.6.9 every video link stopped with an "s2.e" message because a part of the
  video engine was removed from the app by mistake. Fixed, and every build is now checked for it.
- Android: Facebook share links (facebook.com/share/…, fb.watch) open the right video.
- Android: videos that need you to be signed in (some Instagram and Facebook videos) work after you sign in once in
  the app's Browser tab.
- Android: clear messages when a video can't be saved, instead of technical codes.
- Mac and Windows apps are unchanged.

## 0.6.9

- **Android: videos from YouTube, Facebook, Instagram, TikTok, X and 1,000+ other sites.** Share or paste a video
  link and pick the quality (up to 4K, or sound only). Before, these links saved the web page instead of the video.
  It uses the same video engine as the Mac and Windows apps, which updates itself once a day.
- Android: **Download this video** button in the built-in browser on video pages.
- Android: two downloads now. `NexonicDownloadManager-Android.apk` fits almost every phone (64-bit);
  `NexonicDownloadManager-Android-32bit.apk` is for older phones.
- Mac and Windows apps are unchanged.

## 0.6.8

- **New: Android app.** Built-in browser that finds the videos, music and files on a page, Share → Nexonic from any
  app, fast multi-connection downloads that resume, queue and schedule, Wi-Fi only, and notifications. Download
  `NexonicDownloadManager-Android.apk` below (Android 10 or later).
- **iPhone and iPad app (in testing):** Download with Nexonic in the Share sheet, a Shortcuts/Siri action, background
  downloads and Files app folders. Not on the App Store yet.
- Mac and Windows apps are unchanged.

## 0.6.7

- **Clear message when a video needs you to be signed in** (for example some Vimeo videos): instead of the video
  engine's technical text, the app explains what to do: open the video in your browser while signed in and click
  Download this video, or enter your account under Properties → Login.

## 0.6.6

- **Select All** button in the toolbar (click again to deselect).
- **Asks before deleting:** Delete, Delete and Move to Trash, and Delete Completed now ask first. Removing from the
  list keeps the files unless you tick "Also move the downloaded files to the Trash".
- **Download this video** in the browser shows *Video, best quality* and *Sound only* at once again (no waiting).
  The app's download window still lets you pick another quality.
- **Categories:** files are sorted by type automatically. All Downloads, Unfinished and Finished each open
  into Compressed, Documents, Music, Video, Programs, Images and General, and each type is saved in its own folder
  (Downloads/Video, Downloads/Music…; General files stay in Downloads). On for everyone; turn it off in Settings.
- **Pasted image links from Google Images** now download the picture itself instead of Google's page (also Google
  result links, Facebook and Reddit redirect links). Several links pasted on one line, separated by commas, are added
  one by one.
- **Updates:** only one update can run at a time. Checking for updates while one is downloading shows its progress
  instead of starting a second download.

## 0.6.5

- **Update checks work on busy networks:** GitHub allows only 60 update checks an hour per network, so on shared
  office or mobile networks "Check for Updates" could fail with "Check your internet connection". The app now
  falls back to a copy of the update details attached to every release (still verified by SHA-256 before
  installing).
- **First launch on Mac:** step-by-step pictures for allowing the app the first time (README, website, release
  notes and Help).

## 0.6.4

- **No more Keychain password prompts on Mac:** after an update, macOS no longer asks for your login password when
  the app starts. Cookies, download passwords and the proxy password are now kept in a private file that only your
  user account can read (`secrets.json` in the app's Library folder, protected on disk by FileVault), never in the
  download lists. Values saved by 0.6.2/0.6.3 are moved over when macOS allows it without asking; otherwise
  re-enter the proxy password once in Settings.
- The "Passwords and cookies can't be saved in the Keychain" message is gone.

## 0.6.3

- **Pick the video quality:** the Download this video button and the download window list the qualities each video
  is offered in (for example 2160p (4K), 1080p, 720p, 480p), with the approximate size, plus Sound only. The list is
  read from the video itself; the best one is chosen by default. The downloads list shows the chosen quality.

## 0.6.2

- **Security:** cookies and logins are only ever sent to the download's own server (not to video pieces on other
  hosts, not after a redirect to another host or from https to http). Logins answer only the original server.
- **Secrets at rest:** cookies, download passwords and the proxy password are kept in the macOS Keychain or
  encrypted for your Windows user (DPAPI). Lists saved by older versions are moved over on first launch.
- **Video engine:** uses the proxy from Settings; cookies, logins and the proxy are no longer visible in the list of
  running programs.
- **Updates:** only this app's own release file is installed, and only if it matches the SHA-256 GitHub publishes;
  on Mac the new app's identity and signature are checked first.
- **Reliable resume:** a file that changed on the server is downloaded again from the start instead of being mixed
  with the old parts; every part the server sends is checked; parts that make progress get fresh retries.
- **Saved lists:** written safely on Windows; a damaged list is kept as a copy instead of being replaced.
- **Checksums:** a mismatch is now shown as an error on the download.
- **Extension:** only web links are handed to the app; a page can only ask about its own tab.
- **Keychain problems are explained:** if the Keychain is locked or access is denied, the app says so (with Try
  Again) instead of writing passwords to a file.
- **Time left** no longer jumps back after 24 hours or shows nonsense for huge files (Windows could crash on it).
- **Releases:** tests and a full check of every bundled tool run before anything is published; downloaded tools are
  verified by checksum; full license texts for ffmpeg and QuickJS are included.

## 0.6.1

- Fix: the Windows build of 0.6.0 (same features as 0.6.0 below).

## 0.6.0

- **In-app updates:** when a new version is released, the app tells you when it opens (and once a day while it runs),
  with what's new and three choices: Update Now, Remind Me Later or Skip This Version. Update Now downloads the new
  version, closes the app, installs it and opens it again (Mac: the app in Applications; Windows: the installed app,
  the portable copy opens the download page). Turn it off or check by hand in Settings (Options on Windows) and from
  Check for Updates in the app and Help menus.
- **Video progress window shows real activity:** Show Details lists the picture and sound pieces with how much of each
  is downloaded, like the connection list of a normal download, and the window shrinks when details are hidden and
  grows back when shown.
- **Transfer rate and time left for videos:** the speed is averaged over the last few seconds, so videos (which arrive
  in bursts) show a steady transfer rate, a time left and a smooth graph instead of empty values and spikes.
- **Clear last step:** at the end of a video the status says "Joining picture and sound…" instead of staying on 99%.
- **Real video name from the start:** the list and the progress window show the video's title (with a video icon)
  as soon as the download begins.

## 0.5.9

- **Firefox add-on signed by Mozilla:** the `.xpi` in each release now installs in regular Firefox by dragging it onto
  the window (no more "could not be installed because it has not been verified").

## 0.5.8

- **Browser extension uses much less processing power:** it no longer inspects every request of every page, only the
  ones that can be audio, video or a stream playlist, and the video button re-positions at most once per frame while
  scrolling. Busy sites in Firefox and Chrome no longer keep the extension working in the background.

## 0.5.7

- Published by mistake from the 0.5.6 code; use 0.5.8.

## 0.5.6

- **Fix: wrong video size and progress.** Videos downloaded in many small pieces could show a size and amount far too
  large (for example 1.5 GB for a 73 MB video) and jumpy speeds. Picture and sound are now counted separately and each
  only ever grows, so size, progress, speed and time left are accurate.

## 0.5.5

- **Videos start right away:** the download window now looks the video up while it is open, as it does for a file
  (real title, file size and best quality, with "Finding the best quality…" meanwhile). Pressing Start reuses what was
  found, so the download begins at once instead of waiting 10–15 seconds at 0%.
- **Progress window for videos:** a compact window with real details (video site, best quality or sound only, folder,
  saved file name) under Show Details, instead of an empty area.
- **Installer:** waits until the running app has really quit, so the new version opens afterwards.

## 0.5.4

- Releases include a plain zip of the Mac app, so the one-line Terminal installer is faster and quieter (no disk image to mount).

## 0.5.3

- **Videos open the download window too:** the video button on pages, the extension popup and the right-click menu now
  show the same download window as file links (name, size or best quality, folder, sound only), instead of starting
  straight away.
- **"Preparing video…" status:** video sites need a few seconds to find the best quality before the first byte arrives;
  the list and the progress window now say so instead of sitting at 0%.

## 0.5.2

- Mac: the progress window is taller and can be resized, so more connections are visible at once.

## 0.5.1

- Mac build fix for the new progress window (0.5.0 was not published).

## 0.5.0

- **Download window:** clicking a download link in Chrome, Edge, Brave, Opera or Firefox opens a compact window with the
  file name (editable), size, address, category, folder and queue, and Start Download / Download Later / Cancel. The
  size and the real file name are read from the server when the browser doesn't know them.
- **Progress window for each download:** status, size, downloaded, transfer rate, time left, resume capability, a live
  speed graph, the start positions and progress of every connection, and Pause/Resume, Cancel and Hide details.
  Several downloads each get their own window; finished downloads close theirs.
- **New options** (Settings/Options, General): show the download window, show progress windows, and bring the main
  window to the front for browser downloads. Otherwise the app stays in the background (menu bar or tray).
- **No duplicates:** the same link is never added twice (a second click shows the running download), and the extension
  ignores repeated hand-offs of one link. If the app doesn't answer within 8 seconds, the browser keeps the download.
- Show Progress in the right-click menu of the download list.

## 0.4.5

- **One app window only:** downloads sent from the browser are added to the app that is already running instead of
  opening another window. Opening the app again brings the running window to the front (Mac and Windows).
- New releases are published automatically once the Mac and Windows files are built.

## 0.4.4

- **Terms of Use and License Agreement:** shown when you open the Mac disk image (Agree / Disagree) and in the Windows
  installer (I accept the agreement); included with the app as TERMS.txt and linked from About and the Help menu.
- Windows installer lists the publisher, support and update links.
- Clearer first-launch steps for macOS ("could not verify" and "damaged" messages) and for updating, in the README
  and the built-in Help.

## 0.4.3

- **Help:** a built-in Help window on Mac (Help menu, ⌘?) and Windows (Help button, F1) with topics for getting started,
  the browser extension, videos, queues, batch and grabber, settings, the command line, troubleshooting and shortcuts.
  The same guide is online in docs/HELP.md.
- **About:** a new About window with the version, "Made by Shahrukh Khalid", links to the website, GitHub, source code
  and problem reports, the license and a Check for Updates button.
- Help menu on Mac: Online Help, Report a Problem, Release Notes, Website and Source Code.

## 0.4.2

- New app icon on Mac, Windows and in the browser extension.
- Mac installer window: clear "drag to Applications" layout, the browser add-ons below, and a thank-you note with links
  to github.com/nexonic-technologies and nexonictechnologies.com.
- Windows installer: the same thank-you note and links on the last page.

## 0.4.1

- Video sites: the progress bar, speed and time left now update while a video downloads (before, it jumped from 0% to
  done), and continue smoothly from the picture to the sound part.
- Cleaner file names for saved videos (the page title only).

## 0.4.0

- **YouTube, Instagram, Facebook, X (Twitter), TikTok, Vimeo, Reddit and 1,000+ other sites:** save videos in the best
  quality (up to 4K/8K) or sound only, from the video button, the extension popup, the right-click menu, Add URL or `ndm`.
  Feeds work too: the button saves the post a video belongs to.
- Built-in video engine that keeps itself up to date, and it now also joins WebM/VP9/AV1 and Opus. Nothing else to
  install.
- Copy-protected services stay unsupported.

## 0.3.0

- **Streamed video (HLS):** the extension now finds streamed videos on any site that doesn't copy-protect them, lists
  them best quality first (for example 1080p) with the page's title as the name, and hides the lower qualities.
- The app downloads the highest resolution and bit rate, fetches the pieces in parallel, resumes after a pause or
  restart, and joins picture and sound into one `.mp4`.
- Everything is included, so streamed video always comes out as one `.mp4` with no extra installs.
- Copy-protected videos are shown as protected instead of failing later.
- README shows real screenshots of the Mac and Windows apps, taken automatically from each build.
- Paste a `.m3u8` link into Add URL, or use `ndm https://…/master.m3u8`.

## 0.2.1

- Cleaner, more professional windows on Mac and Windows: the system's file icons in the list, coloured status dots,
  item counts in the sidebar, a search box, a status bar with totals and speed, and a helpful empty view.
- Release files now keep the same names, so the download links in the README always fetch the newest version.
- README: direct downloads and step-by-step setup for Mac, Windows, Chrome-type browsers and Firefox.

## 0.2.0

The Mac and Windows apps now have the same features and toolbar, and there is a Firefox add-on.

- **Scheduler and queues:** several queues, each with start and stop times, weekdays, its own limit and an action when
  done (quit, sleep or shut down). Move downloads between queues.
- **Batch downloads** from patterns such as `file[001-100].jpg`, `[a-z]` and `[0-100:5]`.
- **Site Grabber:** explore a website section and pick its files by type.
- **Clipboard monitoring:** copying a link to a file opens the Add window.
- **Download this video** button over players, plus media and link lists in the extension popup.
- **Proxy** (system, HTTP, SOCKS5) and **password-protected downloads**.
- **Refresh Link:** continue an expired download from a new link, pasted or caught from the browser.
- **After a download:** Download Complete window, sound, checksum check, optional virus scan, files marked as downloaded.
- **Per-download speed limit** and a richer Add window (name, folder, queue, login, checksum, limit, Download Later).
- **Command line:** `ndm` to add links, batches, queues and options from scripts.
- **Firefox add-on** (`.xpi`) next to the Chrome extension.

## 0.1.0

First release.

- Downloads split into up to 32 parallel connections; a free connection takes over half of the largest remaining part.
- Pause, resume after quitting, automatic retries, speed limit and a download queue.
- Categories, a per-part progress bar, notifications, a menu bar icon and a Dock badge.
- Windows app with the same engine: installer and portable zip, tray icon, single instance.
- Browser extension: catches downloads (with the page's sign-in cookies), right-click "Download with Nexonic", popup with settings.
