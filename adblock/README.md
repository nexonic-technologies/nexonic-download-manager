# Built-in ad blocker: rule builder

Turns community filter lists into rule files for every platform NDM runs on. Our own code, no third-party engine.

| Output | Used by |
|---|---|
| `extension/rules/ads.json`, `privacy.json` | browser extension, network blocking (one rule set per list, switchable) |
| `extension/rules/tracking.json` | browser extension, removes tracking tags (utm_*, fbclid, gclid…) from page addresses |
| `extension/rules/cosmetic-<id>.json` | browser extension, hiding leftover ad boxes (`adblock-page.js`) |
| `android/app/src/main/assets/adblock/engine.json` | Android in-app browser (host sets plus patterns for the app's own matcher) |
| `ios/AdBlock/webkit-<id>.json` | iPhone browser and the Safari content blockers (Nexonic Ad Block, Nexonic Privacy) |
| `dist/report.json` | counts for release notes and checks |

```bash
cd adblock
npm test                       # unit tests
node build.mjs                 # download the lists in lists.json and rebuild everything
node build.mjs --cache <dir>   # build from list files already downloaded (<id>.txt)
```

**How it fits the browser's limits.** Chrome guarantees 30,000 static rules per extension. Plain host filters
(`||ads.example^`) with the same options are packed into one rule (`requestDomains`, 1,000 hosts each), so about
112,000 filters become about 13,000 rules. Exceptions keep priority over blocks; `$important` blocks beat exceptions.
Filters the browser cannot express (regular expressions, site names with wildcards) are skipped, never widened.

**Not supported yet:** extended element-hiding syntax (`#?#`, `:has-text`), page scripts (`#$#`, `+js`), `$csp`,
`$redirect`, `$removeparam` per filter, `$popup`. The report lists how many lines were skipped per list.

**Lists and licence.** The lists in `lists.json` are EasyList, EasyPrivacy and the annoyance list (cookie banners, pop-ups, social widgets) from the same project, used under CC BY-SA 3.0 and credited
to "The EasyList authors (https://easylist.to/)". The generated rule files keep that licence; see
`extension/rules/LICENSES.txt`. Check the licence of any list before adding it.

**Updates.** `.github/workflows/adblock-rules.yml` rebuilds the rules every week and opens a pull request when they
change. Extension users get new rules with the next extension update.
