// Builds every ad-blocking rule file from the filter lists in lists.json.
//   node build.mjs                 download the lists, then build
//   node build.mjs --cache <dir>   use list files already in <dir> (named <id>.txt) where they exist
// Outputs:
//   ../extension/rules/<id>.json            browser rule sets (one per list, so each list can be switched on and off)
//   ../extension/rules/tracking.json        tracking-parameter removal
//   ../extension/rules/cosmetic-<id>.json   element hiding for the extension's page script
//   ../extension/rules/malware-hosts.json   dangerous sites, for the extension's download check
//   ../android/app/src/main/assets/adblock/engine.json            rules for the Android browser (with dangerous sites)
//   ../android/app/src/main/assets/adblock/engine-region-<xx>.json  the same, for one language's sites
//   ../ios/AdBlock/webkit-<id>.json         WebKit content-blocking rules (iPhone browser and Safari extensions)
//   ../ios/AdBlock/malware-hosts.json       dangerous sites, for the iPhone download check
//   ../mac/Sources/NexonicCore/DangerousSitesList.swift   the same, for the Mac app
//   ../windows/Core/malware-hosts.json      the same, embedded by the Windows and Linux apps
//   ../extension/scriptlets/youtube.js, android assets adblock/youtube.js, ios/AdBlock/youtube.js   the YouTube fix (adblock/scriptlets)
//   index.json                              size and SHA-256 of each app rule file, for updates between releases
//   dist/report.json                        counts, for the release notes and checks
// A list marked "optional" (one whose server some build machines can't reach) keeps its last files when it can't be
// downloaded; the first time, it gets empty files so every platform still builds.
import { mkdirSync, readFileSync, writeFileSync, existsSync, copyFileSync } from "node:fs";
import { createHash } from "node:crypto";
import { dirname, join } from "node:path";
import { fileURLToPath } from "node:url";
import { parseList } from "./src/parse.js";
import { toDnr, trackingRule, malwareRules } from "./src/dnr.js";
import { toCosmetic } from "./src/cosmetic.js";
import { toWebkit, malwareWebkit } from "./src/webkit.js";
import { toEngine } from "./src/engine.js";
import { domainsToFilters } from "./src/sources.js";

const here = dirname(fileURLToPath(import.meta.url));
const { lists } = JSON.parse(readFileSync(join(here, "lists.json"), "utf8"));
const cacheAt = process.argv.indexOf("--cache");
const cache = cacheAt > 0 ? process.argv[cacheAt + 1] : null;
// Share of the browser's guaranteed 30,000 static rules per list; regional lists are on only for their language.
const BUDGET = { ads: 19000, privacy: 10500, annoyances: 6000, antiadblock: 3000, malware: 400 };
const REGION_BUDGET = 9000;

const MAX_LIST_BYTES = 64 * 1024 * 1024;
async function fetchText(url) {
  if (!/^https:\/\//i.test(url)) throw new Error(`${url}: only https addresses are fetched`);
  const r = await fetch(url, { headers: { "user-agent": "NexonicDownloadManager-rules-builder" }, signal: AbortSignal.timeout(120000) });
  if (!r.ok) throw new Error(`${url}: HTTP ${r.status}`);
  const body = await r.text();
  if (body.length > MAX_LIST_BYTES) throw new Error(`${url}: larger than ${MAX_LIST_BYTES} bytes`);
  return body;
}

/** An %include path% of a template, resolved inside the template's own folder on the same server (never elsewhere). */
function includeUrl(path, template) {
  const base = new URL(template), u = new URL(path, base);
  const folder = base.href.slice(0, base.href.lastIndexOf("/") + 1);
  if (u.protocol !== "https:" || u.origin !== base.origin || !u.href.startsWith(folder)) throw new Error(`${template}: %include ${path}% points outside the list's folder`);
  return u.href;
}

/** A list's text: one address, the first of several that answers, several parts joined, or a template whose
 * %include path% lines are replaced by those files (paths are relative to the template). */
async function text(list) {
  let body;
  if (cache && existsSync(join(cache, `${list.id}.txt`))) body = readFileSync(join(cache, `${list.id}.txt`), "utf8");
  if (body !== undefined) { /* from the cache */ }
  else if (list.sources) body = "[Adblock Plus 2.0]\n" + (await Promise.all(list.sources.map(fetchText))).join("\n");
  else if (list.template) {
    const t = await fetchText(list.template);
    const parts = await Promise.all([...t.matchAll(/^%include ([^%\s]+)%\s*$/gm)].map((m) => fetchText(includeUrl(m[1], list.template))));
    let i = 0;
    body = t.replace(/^%include ([^%\s]+)%\s*$/gm, () => parts[i++]);
  } else {
    let lastError;
    for (const url of list.urls ?? [list.url]) {
      try { body = await fetchText(url); break; } catch (e) { lastError = e; }
    }
    if (body === undefined) throw lastError;
  }
  if (list.format === "domains") body = domainsToFilters(body);
  else if (!/^\[Adblock Plus/.test(body.trimStart())) throw new Error(`${list.id}: not a filter list`);
  return body;
}

const ext = join(here, "../extension/rules"), dist = join(here, "dist");
const android = join(here, "../android/app/src/main/assets/adblock"), ios = join(here, "../ios/AdBlock");
for (const d of [ext, dist, android, ios]) mkdirSync(d, { recursive: true });
const report = { built: new Date().toISOString(), lists: {} };
const mainNetwork = [], mainCosmetic = [], webkitExtra = {}, webkitLast = {};
let malwareHosts = null;
let nextId = 1;
const write = (file, data) => writeFileSync(file, JSON.stringify(data));

for (const list of lists) {
  let body;
  try { body = await text(list); } catch (e) {
    if (!list.optional) throw e;
    console.log(`${list.id}: not downloaded (${e.message}); keeping the last files`);
    report.lists[list.id] = { skipped: e.message };
    if (list.kind === "malware") {
      const keep = join(ext, "malware-hosts.json");
      malwareHosts = existsSync(keep) ? JSON.parse(readFileSync(keep, "utf8")) : [];
      if (!existsSync(join(ext, `${list.id}.json`))) write(join(ext, `${list.id}.json`), []);
      nextId += JSON.parse(readFileSync(join(ext, `${list.id}.json`), "utf8")).length;
    }
    continue;
  }
  const version = (body.match(/^! (?:Version|Last modified|Updated): (.+)$/m) ?? [])[1] ?? "";
  const parsed = parseList(body);
  if (list.kind === "malware") {
    // Dangerous sites: blocked everywhere, page loads too, and checked before a download starts.
    malwareHosts = [...new Set(parsed.network.map((r) => r.pattern.match(/^\|\|([^/^]+)\^$/)?.[1]).filter(Boolean))].sort();
    const rules = malwareRules(malwareHosts, { startId: nextId }).slice(0, BUDGET.malware);
    nextId += rules.length;
    write(join(ext, `${list.id}.json`), rules);
    (webkitLast[list.webkitInto] ??= []).push(...malwareWebkit(malwareHosts)); // last: no exception may undo them
    report.lists[list.id] = { version, hosts: malwareHosts.length, rules: rules.length };
    console.log(`${list.id} ${version}: ${malwareHosts.length} dangerous sites → ${rules.length} rules`);
    continue;
  }
  const { rules, stats } = toDnr(parsed.network, { startId: nextId, maxRules: list.region ? REGION_BUDGET : BUDGET[list.id] ?? 5000 });
  nextId += rules.length;
  const cosmetic = toCosmetic(parsed.cosmetic);
  write(join(ext, `${list.id}.json`), rules);
  write(join(ext, `cosmetic-${list.id}.json`), cosmetic);
  const webkit = toWebkit(parsed.network, cosmetic);
  if (list.webkitInto) (webkitExtra[list.webkitInto] ??= []).push(...webkit);
  else report.lists[list.id] = { webkit };
  if (list.region) write(join(android, `engine-${list.id}.json`), toEngine(parsed.network, cosmetic));
  else { mainNetwork.push(...parsed.network); mainCosmetic.push(...parsed.cosmetic); }
  report.lists[list.id] = { ...(report.lists[list.id] ?? {}), version, network: parsed.network.length, cosmetic: parsed.cosmetic.length, unsupported: parsed.unsupported, rules: rules.length, ...stats, genericSelectors: cosmetic.generic.length, sites: Object.keys(cosmetic.sites).length };
  console.log(`${list.id} ${version}: ${stats.filters} filters → ${rules.length} rules (${stats.packed} packed), ${stats.skipped} skipped, ${parsed.unsupported} unsupported lines`);
}

// WebKit lists: a list folded into another one (anti-adblock into ads, dangerous sites into privacy) joins it with
// blocks and hiding first and every "ignore-previous-rules" exception last, the order WebKit needs.
for (const [id, r] of Object.entries(report.lists)) {
  if (!r.webkit) continue;
  const extra = webkitExtra[id] ?? [];
  const blocks = r.webkit.filter((x) => x.action.type !== "ignore-previous-rules"), allows = r.webkit.filter((x) => x.action.type === "ignore-previous-rules");
  const all = [...blocks, ...extra.filter((x) => x.action.type !== "ignore-previous-rules"), ...allows, ...extra.filter((x) => x.action.type === "ignore-previous-rules"), ...(webkitLast[id] ?? [])];
  if (all.length > 140000) throw new Error(`${id}: ${all.length} WebKit rules, over the safe limit for one Safari list`);
  write(join(ios, `webkit-${id}.json`), all);
  r.webkitRules = all.length;
  delete r.webkit;
}

malwareHosts ??= [];
write(join(ext, "tracking.json"), [trackingRule(nextId)]);
write(join(ext, "malware-hosts.json"), malwareHosts);
write(join(ios, "malware-hosts.json"), malwareHosts);
write(join(here, "../windows/Core/malware-hosts.json"), malwareHosts); // embedded by the Windows and Linux apps
// The Mac app carries the list in its code (a Swift package has no simple resource files): one host per line.
writeFileSync(join(here, "../mac/Sources/NexonicCore/DangerousSitesList.swift"),
  "// Written by adblock/build.mjs from the dangerous-sites list: one host per line. Do not edit by hand.\nenum DangerousSitesList {\n    static let bundled = \"\"\"\n"
  + malwareHosts.filter((h) => /^[a-z0-9.-]+$/.test(h)).map((h) => h + "\n").join("") + "\"\"\"\n}\n");
write(join(android, "engine.json"), { ...toEngine(mainNetwork, toCosmetic(mainCosmetic)), malware: malwareHosts });
writeFileSync(join(dist, "report.json"), JSON.stringify(report, null, 2));
const licences = [
  "Ad-blocking rules in this folder are built from these filter lists:",
  ...lists.map((l) => `- ${l.title}: ${l.credit}. Licence: ${l.licence}.`),
  "The rule files keep the licence of the lists they are made from.",
  "Downloaded at run time by the browser extension (not stored here): active phishing sites from Phishing.Database",
  "(https://github.com/Phishing-Database/Phishing.Database), MIT licence.", "",
].join("\n");
for (const d of [ext, android, ios]) writeFileSync(join(d, "LICENSES.txt"), licences);

// The apps check this index (on the repository's main branch) about once a day and download a rule file only when its
// SHA-256 differs from theirs; they keep using the files they have when anything doesn't match.
const index = { built: report.built, files: {} };
const add = (path) => {
  const data = readFileSync(join(here, "..", path));
  index.files[path] = { size: data.length, sha256: createHash("sha256").update(data).digest("hex") };
};
add("android/app/src/main/assets/adblock/engine.json");
for (const l of lists.filter((x) => x.region)) if (existsSync(join(android, `engine-${l.id}.json`))) add(`android/app/src/main/assets/adblock/engine-${l.id}.json`);
for (const l of lists.filter((x) => !x.webkitInto && !x.kind)) if (existsSync(join(ios, `webkit-${l.id}.json`))) add(`ios/AdBlock/webkit-${l.id}.json`);
add("ios/AdBlock/malware-hosts.json");
add("extension/rules/malware-hosts.json");
writeFileSync(join(here, "index.json"), JSON.stringify(index, null, 2) + "\n");

// The YouTube fix (adblock/scriptlets/youtube.js): the same file for the extension and the phone browsers.
mkdirSync(join(here, "../extension/scriptlets"), { recursive: true });
for (const to of [join(here, "../extension/scriptlets/youtube.js"), join(android, "youtube.js"), join(ios, "youtube.js")]) copyFileSync(join(here, "scriptlets/youtube.js"), to);
