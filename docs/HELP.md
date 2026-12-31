# Nexonic Download Manager Help

The same guide is built into the app: **Help → Nexonic Download Manager Help** (⌘?) on Mac, the **Help** button (F1) on Windows. Shortcuts below use Mac keys; on Windows use Ctrl instead of ⌘.

## Contents

- [Getting Started](#getting-started)
- [Browser Extension](#browser-extension)
- [Saving Videos](#saving-videos)
- [Converting Files](#converting-files)
- [Queues and Scheduler](#queues-and-scheduler)
- [Batch and Site Grabber](#batch-and-site-grabber)
- [Speed and Settings](#speed-and-settings)
- [Site Settings, Backup and Network](#site-settings-backup-and-network)
- [Download on Your Phone](#download-on-your-phone)
- [Command Line](#command-line)
- [Troubleshooting](#troubleshooting)
- [Keyboard Shortcuts](#keyboard-shortcuts)

## Getting Started

**Add a download.** Click Add URL (⌘N), paste one or more links and press Start Download. Links you copy are offered automatically when the Add window opens.

**Pause and resume.** Select a download and press Stop or Resume. HTTP downloads continue where they stopped when the server supports ranges and identifies the same file version. If the version changed or cannot be confirmed, the download starts again.

**Find your files.** Finished files are saved in the folder chosen in the Add window (your Downloads folder by default). Double-click a download to open it, or right-click and choose Show in Finder.

## Browser Extension

**Chrome, Edge, Brave and Opera.** Open the app once. Unzip NexonicExtension-Chrome.zip, open the browser's extensions page, turn on Developer mode, click Load unpacked and choose the folder. You can also save the extension folder from Settings, under Browsers & Command Line.

**Firefox** (128 or newer). Open the [Firefox Add-ons page](https://addons.mozilla.org/firefox/addon/nexonic-download-manager/) and click Add to Firefox. Firefox keeps it up to date by itself. You can also drag NexonicAddon-Firefox.xpi from the release onto Firefox.

**Download and progress windows.** When you click a download link in the browser, the download starts right away and gets its own progress window with the speed, time left, a speed graph and every connection. To choose the name, category and folder first, switch on "Show the download window when a link is clicked in the browser" in Settings, General: it offers Start Download, Download Later and Cancel. Both windows can be switched on and off there.

**What it does.** Downloads from the browser are handed to the app automatically. Right-click any link, picture, video, download button or selected address and choose Download with Nexonic, or use the video button that appears on pages with video. A button that has no address of its own is pressed for you when it says it downloads, and the app takes the download it starts.

**More right-click options.** Turn this on under Settings in the extension's menu to add Convert, this page's video, all links and hide an element. The browser then puts everything in a Nexonic Download Manager submenu.

**From other apps.** Mac: select text with a link, right-click and choose Download with Nexonic (some apps show it under Services). Android: select the text and choose Download with Nexonic in the menu with Copy and Share. iPhone and iPad: use Share. Windows and Linux: copy the link, then right-click the tray icon and choose Add URL….

**Convert with Nexonic.** (Needs More right-click options.) Right-click a link, picture, video or sound (or a page with a video) › Convert with Nexonic › MP4, MP3, JPG, PNG or PDF. The app downloads the file into a temporary folder of its own, converts it and saves only the result in your download folder; the original is deleted. If converting fails, the original is saved instead. MP3 from a video website downloads only the sound. (Mac, Windows and Linux.)

**Keeping a download in the browser.** In the extension's menu: **Pause for 30 minutes**, **Keep downloads from this site in the browser**, or list sites and file types under Settings. Files smaller than the size set there also stay in the browser.

**A red ! on the extension's button** means the app could not be reached. Open the app once so it registers with the browser, then restart the browser; meanwhile downloads stay in the browser.

## Saving Videos

**From a website.** Click the video button the extension shows on the page, or paste the page link into Add URL. Videos are saved in the best available quality as .mp4.

**Sound only.** Choose Sound only in the Add window to save just the audio.

**Playlists and channels.** Choose Add Playlist or Channel… (Tasks menu on Windows and Linux, File menu on Mac), paste the link and pick the videos you want; they open in the Add window.

**Subtitles.** Turn on Downloads › Save Subtitles With Videos to keep the subtitles a site offers in your language and in English inside the video.

**Media Library.** Downloads › Media Library… shows your finished videos and music with preview pictures. Double-click one to play it.

**On phones.** Android: the playlist button on the Downloads screen lists a playlist's or channel's videos (sharing such a link to Nexonic does the same), Settings › Save subtitles with videos keeps subtitles, and the library button opens the Media Library. iPhone and iPad: Downloads › More › Media Library.

**Streamed video.** Streams (.m3u8) are found by the extension, downloaded in parallel and joined into one .mp4. Copy-protected services are not supported.

## Converting Files

**From the list.** Right-click a finished download › Convert and pick a format. Videos can become MP4 (H.264, or H.265 for about half the size), MKV, WebM, MOV, AVI, WMV, FLV, 3GP, an animated GIF or sound only; sounds MP3, M4A, WAV, FLAC, OGG, Opus, WMA, AIFF, AC3 or an iPhone ringtone (M4R); pictures JPG, PNG, WebP, BMP, TIFF, ICO, GIF or PDF; a PDF can become text, a Word document (its text) or an Excel sheet (its tables). Select several downloads to convert them together.

**The Converter tab.** Click Converter in the sidebar (or Tasks › Converter…: Ctrl+Shift+V on Windows and Linux, ⇧⌘E on the Mac), drop files on it or click Add Files…, choose what to do, then Convert. Besides converting you can make files smaller, cut a part (type From and To, like 1:30), join videos or sounds, replace a video's sound with another file's, save pictures from a video every few seconds, merge or split PDFs, keep only some pages (like 1-3, 5), put pictures into one PDF or save the pictures inside a PDF. Word, Excel, PowerPoint and OpenDocument files become PDFs with LibreOffice (free) or Microsoft Office, if one is installed; text files become PDFs on every platform.

**Make smaller.** Choose **Make smaller (same format)** for videos, sounds, pictures, PDFs, and Word, Excel, PowerPoint or OpenDocument files (DOCX, XLSX, PPTX, ODT, ODS, ODP), then **How much smaller**: **Light** keeps the best quality, **Medium** is in between and **Strong** makes the smallest file. For PDFs and Office files only the pictures inside are made smaller; text, links and the layout stay exactly as they were. Older .doc, .xls and .ppt files: save them in the new format first. A file that can't get smaller says so.

**Cut and split.** Choose **Cut: keep or take out parts** for one video or sound. Move the slider to see the video at that spot (on the Mac, play it), then **Set start** and **Set end** and **Add part**; add as many parts as you like. **Keep only these parts** saves them joined in time order; **Take these parts out** removes them and joins the rest. **Split into pieces** makes a new file every few minutes, or at the times you type (like 1:30, 5:00), in a new folder.

**PDF pages.** **Delete pages** (like 2, 5-7). **Split** one page per file, every few pages, or one file per range (like 1-3, 4-6, 7-). **Insert the other files into the first PDF**: add the PDF first, then the files to put in (PDFs, pictures, text, Office files), and type the page they go after (0 = before the first page).

**Combine into one file.** Add PDFs, pictures, text files and Office files, put them in order with ↑ ↓, and choose **Combine all into one PDF** or **Combine all into one Word document**. The Word document keeps the layout and pictures when LibreOffice (or Microsoft Word on Windows) is installed; otherwise it has the text, page by page.

**Edit and more options.** Resize, cut off the edges, turn, flip, black and white, fix interlaced lines; change the speed, fade in and out, change the frame rate; change the volume, even out loudness, mono or remove the sound; add a text or a logo in a corner; add subtitles (.srt, .vtt or .ass) as a track players can turn on, or drawn into the picture; or type a size in MB to get a file about that big (for example 10 for Discord, 25 for email).

**Your originals are kept.** Results are saved next to the original (or in the folder you chose) under a new name, never over another file. A cancelled or failed conversion leaves nothing behind. Everything runs on your computer.

**On Android.** Open the Converter tab, tap Add files (or open a finished download and tap Convert), choose what to make and tap Convert. Videos to MP4 use the phone's own encoder; results go to Download/Nexonic/Converted. Cut, split, PDF pages and Combine work too (combining takes PDFs, pictures and text files; a Word result has the text). Office files to PDF are not available on phones.

**H.264 and H.265.** Windows and Mac use the computer's own encoder. On the Mac, text and subtitles are drawn by macOS. For H.265 on Windows, install HEVC Video Extensions from the Microsoft Store. On Linux, install ffmpeg from your software center for H.264 and H.265; without it, MP4 files use the older MPEG-4 Part 2.

## Queues and Scheduler

**Queues.** Put downloads in a queue to run them one after another or a few at a time. Right-click a download and choose Move to Queue.

**Scheduler.** Start a queue at a set time, stop it at another, and optionally quit the app, sleep or shut down the Mac when it is done.

## Batch and Site Grabber

**Batch download.** Download a numbered series such as file01.jpg to file50.jpg by writing the link once with a pattern, for example file[01-50].jpg.

**Site Grabber.** Enter a page address to list every file linked from it, filter by type and download the ones you check.

## Speed and Settings

**Faster downloads.** Each file is split into parts that download at the same time. Change Connections per download in Settings (up to 32).

**Speed limit.** Set a limit for all downloads in Settings, or for one download in its Properties.

**Proxy and sign-in.** Set a proxy in Settings. For password-protected downloads, add the user name and password in the Add window or under Properties.

**Unzip when finished.** Turn on Downloads › Unzip Finished .zip Files and each finished `.zip` is unpacked into a folder next to it.

**Toolbar and menus.** The coloured toolbar has the same commands as the Tasks and Downloads menus. View › Show Toolbar Buttons and Show Button Names hide the buttons or just their names.

## Site Settings, Backup and Network

*Windows, Linux and Mac. On Mac they are under Settings → Sites, Backup and Connection; DNS over HTTPS and Check the
Connection are on Windows and Linux.*

- **Site settings** (Options → Sites): connections, speed limit, tries, timeout, user agent, folder, queue, login and
  proxy for every download from one website. `example.com` also covers its subdomains. A site's login is only sent to
  that site, never to a site it redirects to, and is saved encrypted.
- **Backup** (Options → Backup): export your settings, site settings, queues and downloads list to a file, and import
  it on another computer. Passwords and cookies are never put in a backup. **Export Links** saves every link as text.
- **Advanced network** (Options → Connection): smallest part size, tries, timeouts, DNS over HTTPS, and
  **Check the Connection** to see how long the name lookup and the connection take.

## Download on Your Phone

Right-click one or more downloads and choose **Show QR Code**. Scan the code with your phone's camera: the Nexonic app
on the phone (Android now; iPhone when its app is released) opens with the links in its Add window. Only the links are
in the code, never cookies or passwords, so downloads that need you to be signed in may not work on the phone. About
10–20 links fit in one code.

## Command Line

**Install.** Open Settings, go to Browsers & Command Line and click Install ndm Command…. Then open Terminal and type ndm help.

**Examples.** ndm https://example.com/file.zip adds a download. ndm https://example.com/file.zip --queue Night adds it to a queue, and ndm help lists every option.

## Troubleshooting

**A link has expired.** Right-click the download, choose Refresh Link and paste a fresh link. The download continues without starting over.

**macOS won't open the app.** Install or update with one Terminal command and macOS won't ask: curl -fsSL https://raw.githubusercontent.com/nexonic-technologies/nexonic-download-manager/main/site/install.sh | bash — otherwise: 1) when macOS says the app was Not Opened, click Done; 2) open System Settings, then Privacy & Security, scroll to Security and click Open Anyway; 3) click Open Anyway again and enter your Mac password. macOS asks only once, and updates installed with Update Now open without a warning. On macOS 13 and 14 you can also right-click the app and choose Open. Pictures of each step: https://github.com/nexonic-technologies/nexonic-download-manager#first-launch-on-mac

**macOS says the app is damaged.** Open Terminal and run: xattr -cr "/Applications/Nexonic Download Manager.app" Then open the app again. This happens because the app is free and not sold through Apple.

**The old icon still shows.** Install the new version over the old one in Applications, quit the app and open it again. Restarting the Mac refreshes the icon cache.

**The browser doesn't hand over downloads.** Open the app once so it can register itself with your browsers, then restart the browser.

**A video site stopped working.** The video engine updates itself every day. Try again later, and if it still fails, report the problem with the page link.

**Updating the app.** When a new version is released, the app tells you when it opens, with what's new. Choose Update Now to install it (the app closes, updates and opens again), Remind Me Later, or Skip This Version. You can also use Check for Updates in the menu, or turn the check off in Settings.

## Keyboard Shortcuts

**Mac.** ⌘N  Add URL  
⇧⌘T  Add torrent  
⌘R  Resume · ⌘.  Stop  
⇧⌘R  Resume all · ⇧⌘P  Stop all  
⌘O  Open · ⌘I  Properties  
⇧⌘L  Add playlist · ⌘L  Media Library  
⌘,  Settings · ⌘?  Help

**Windows and Linux.** Ctrl+N  Add URL · Ctrl+Shift+T  Add torrent  
Ctrl+R  Resume · Ctrl+.  Stop  
Ctrl+Shift+R  Resume all · Ctrl+Shift+P  Stop all  
Ctrl+O  Open · Ctrl+Shift+B  Batch · Ctrl+Shift+G  Grabber  
Ctrl+Shift+L  Add playlist · Ctrl+L  Media Library  
Ctrl+Shift+V  Converter  
Ctrl+F  Search · Del  Delete · F1  Help

## Still stuck?

- [Report a problem](https://github.com/nexonic-technologies/nexonic-download-manager/issues/new) (include your system, the app version from About, and the link if it is public).
- [Latest version and release notes](https://github.com/nexonic-technologies/nexonic-download-manager/releases/latest)
- [Terms of Use and License Agreement](../TERMS.md)

Made by [Nexonic Technologies](https://nexonictechnologies.com) · [GitHub](https://github.com/nexonic-technologies) · MIT OR Apache-2.0
