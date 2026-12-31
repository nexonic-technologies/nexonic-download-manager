# Browser extension stores

`python3 scripts/build-extensions.py` makes the uploads in `build/store/`:

| Store | File |
|---|---|
| Chrome Web Store | `NexonicExtension-chrome-web-store-<version>.zip` |
| Microsoft Edge Add-ons | `NexonicExtension-edge-add-ons-<version>.zip` |
| addons.mozilla.org | `NexonicFirefoxAddon-amo-<version>.zip` and, when asked for source, `NexonicFirefoxAddon-amo-source-<version>.zip` |

`npm test` in `extension/` checks the rules that can be checked before submitting: manifest version 3, name and
description length in every language, icons, no unused permissions, and no remote or generated code.

The store uploads have no `key` field: each store gives the extension its own ID. After the first upload, add that ID
to `NativeMessaging.AllowedExtensionIds` (`windows/Core/NativeMessaging.cs`) and `allowedExtensionIDs`
(`mac/Sources/NexonicCore/NativeMessaging.swift`) so the browser helper accepts the store version, and release the apps.
The Firefox ID stays the same (`browser_specific_settings` in the add-on).

Each release signs the Firefox add-on twice with the AMO keys: as <version> for the GitHub download (unlisted), and as
<version>.1 for the public listing on addons.mozilla.org (listed, after Mozilla's review). Mozilla accepts each version
number only once, which is why the listed copy has the extra `.1`.

## Listing texts

**Single purpose:** sends downloads, videos and links from the browser to the Nexonic Download Manager app on the same
computer.

**Permissions:**

| Permission | Why |
|---|---|
| `downloads` | to hand a download the user starts to the app instead of the browser (the browser keeps it if the app can't be reached) |
| `downloads.ui` | to keep the browser's own download list closed while the app takes a download over; it opens for every download the browser keeps |
| `nativeMessaging` | to talk to the app on the same computer |
| `contextMenus` | "Download with Nexonic" in the right-click menu, and converting, all links and "Hide an element on this page" when the user turns on more options |
| `storage` | the extension's own settings (language, sites to skip, sites where ads are allowed, page parts the user hid) |
| `cookies` | the cookies of the download's own site, so downloads that need a login work in the app; for "Download all" on a profile, the site's cookies so the app can list the profile as you see it |
| `scripting` | to collect the links of the current page (or of the selected text) when the user asks to download them all, to start the element picker when the user asks to hide part of a page, and to remove the ad entries from YouTube's player data (on YouTube only, with its own switch) |
| `webRequest` | to notice video streams the page plays, for "Download this video" |
| `tabs` | the current page's address and title for the context menu and the popup |
| `declarativeNetRequest` | the built-in ad blocker: the browser blocks ads, trackers and tracking tags in links using the rule lists shipped inside the extension. About once a day the extension downloads two public lists of dangerous sites (the project's own list and an MIT-licensed phishing list, both from GitHub); nothing about the user is sent |
| `declarativeNetRequestFeedback` | to show how many ads and trackers were blocked on the current page in the popup |
| host access (all sites) | downloads and videos can come from any site |

**Data:** the extension collects nothing and sends nothing anywhere except to the app on the same computer. When you
choose "Download all" on a profile (Instagram, Facebook, TikTok, X …), it hands the page's address, the links of the
videos and posts on it, and your cookies for that site to the app, whose Profile Batch lists the profile's photos and videos at a person's pace for you
to download. No
analytics, no accounts. Privacy policy: the "Privacy and terms" section of the README and TERMS.md.

The owner submits the uploads; this repository never publishes to a store automatically.
