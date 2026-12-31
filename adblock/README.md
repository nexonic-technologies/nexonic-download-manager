# Built-in ad blocker: rule builder

Turns community filter lists into rule files for every platform NDM runs on. Our own code, no third-party engine.

| Output | Used by |
|---|---|
| `extension/rules/<id>.json` | browser extension, network blocking (one rule set per list, switchable; regional lists switch on with the browser's language) |
| `extension/rules/tracking.json` | browser extension, removes tracking tags (utm_*, fbclid, gclid…) from page addresses |
| `extension/rules/cosmetic-<id>.json` | browser extension, hiding leftover ad boxes (`adblock-page.js`) |
| `extension/rules/malware.json`, `malware-hosts.json` | browser extension, dangerous sites: pages and downloads stopped |
| `android/app/src/main/assets/adblock/engine.json` | Android in-app browser (host sets plus patterns for the app's own matcher, and dangerous sites) |
| `android/app/src/main/assets/adblock/engine-region-<xx>.json` | Android, the list for the phone's language |
| `ios/AdBlock/webkit-<id>.json` | iPhone browser and the Safari content blockers (Nexonic Ad Block, Nexonic Privacy, Nexonic Annoyances); `webkit-region-<xx>` in the app only |
| `ios/AdBlock/malware-hosts.json` | iPhone app and Share extension, download check |
| `mac/Sources/NexonicCore/DangerousSitesList.swift` | Mac app, download check |
| `windows/Core/malware-hosts.json` | Windows and Linux apps, download check (embedded) |
| `extension/scriptlets/youtube.js`, Android `assets/adblock/youtube.js`, `ios/AdBlock/youtube.js` | YouTube: removes the ad entries from the player's data in the page (copied from `adblock/scriptlets/youtube.js`) |
| `adblock/index.json` | size and SHA-256 of each app rule file, for updates between releases |
| `dist/report.json` | counts for release notes and checks |

```bash
cd adblock
npm test                       # unit tests
node build.mjs                 # download the lists in lists.json and rebuild everything
node check.mjs                 # look at the built files before they are committed
node build.mjs --cache <dir>   # build from list files already downloaded (<id>.txt)
```

**How it fits the browser's limits.** Chrome guarantees 30,000 static rules per extension. Plain host filters
(`||ads.example^`) with the same options are packed into one rule (`requestDomains`, 1,000 hosts each), so about
112,000 filters become about 13,000 rules. Exceptions keep priority over blocks; `$important` blocks beat exceptions.
Filters the browser cannot express (regular expressions, site names with wildcards) are skipped, never widened.

**Not supported yet:** extended element-hiding syntax (`#?#`, `:has-text`), page scripts (`#$#`, `+js`), `$csp`,
`$redirect`, `$removeparam` per filter, `$popup`. The report lists how many lines were skipped per list.

**Lists and licence.** `lists.json` holds:
- the ad, tracker and annoyance lists (cookie banners, pop-ups, social widgets), and the ad-blocker-wall list, all from
  the EasyList project (CC BY-SA 3.0 or GPLv3);
- regional lists for German, French, Dutch, Italian, Spanish, Portuguese, Chinese and Russian/Ukrainian sites, from the
  same project's repositories (their own licences are in `LICENSES.txt`);
- dangerous sites (CC0), marked `optional`. Its server can't be reached from every build machine; a build that can't
  download it keeps the last files. The weekly workflow on GitHub fetches it.

A list can be one address, several alternative addresses, several parts joined, or a template with `%include%` lines,
in filter syntax or as plain host names. The generated files keep the licence of their lists; see `LICENSES.txt`.
Check the licence of any list before adding it.

**Updates.** `.github/workflows/adblock-rules.yml` rebuilds the rules every week and opens a pull request when they
change. `check.mjs` looks at them first: no well-known site blocked, the same dangerous-sites list on every platform, no
file that shrank or grew strongly. If it finds something, the pull request is a draft and waits for the owner. Otherwise
`.github/workflows/adblock-merge.yml` merges it as soon as every check is green (it looks every hour on Monday and
Tuesday and runs jobs again that got no machine). Once merged, the Android, iPhone, Mac and Windows apps pick the new files up within a day. Each app reads
`adblock/index.json` from the main branch, downloads a file only when its SHA-256 differs, and keeps it only when its
size and SHA-256 match; nothing about the user is sent. The browser extension gets new list rules with the next extension
update; for dangerous sites it downloads, about once a day, the project's current list and the active phishing sites
from Phishing.Database (MIT, several parts named by a manifest) and blocks them with dynamic rules (about 390 rules for
390,000 sites). The weekly workflow also checks that this list can still be downloaded.

**YouTube.** `scriptlets/youtube.js` runs in the page at document start on YouTube only and deletes the ad entries
(`adPlacements`, `adSlots`, `playerAds`, …) from the player data, whether the page reads it from its first HTML, with
`JSON.parse` or with `fetch().json()`. YouTube changes often: when video ads come back, check those keys first.
