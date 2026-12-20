// Builds every ad-blocking rule file from the filter lists in lists.json.
//   node build.mjs                 download the lists, then build
//   node build.mjs --cache <dir>   use list files already in <dir> (named <id>.txt)
// Outputs:
//   ../extension/rules/<id>.json            browser rule sets (one per list, so each list can be switched on and off)
//   ../extension/rules/tracking.json        tracking-parameter removal
//   ../extension/rules/cosmetic-<id>.json   element hiding for the extension's page script
//   ../android/app/src/main/assets/adblock/engine.json   rules for apps that match requests themselves (Android browser)
//   ../ios/AdBlock/webkit-<id>.json         WebKit content-blocking rules (iPhone browser and Safari extensions; also macOS)
//   dist/report.json                        counts, for the release notes and checks
import { mkdirSync, readFileSync, writeFileSync, existsSync } from "node:fs";
import { dirname, join } from "node:path";
import { fileURLToPath } from "node:url";
import { parseList } from "./src/parse.js";
import { toDnr, trackingRule } from "./src/dnr.js";
import { toCosmetic } from "./src/cosmetic.js";
import { toWebkit } from "./src/webkit.js";
import { toEngine } from "./src/engine.js";

const here = dirname(fileURLToPath(import.meta.url));
const { lists } = JSON.parse(readFileSync(join(here, "lists.json"), "utf8"));
const cacheAt = process.argv.indexOf("--cache");
const cache = cacheAt > 0 ? process.argv[cacheAt + 1] : null;
// Share of the browser's guaranteed 30,000 static rules per list; the rest stays free for the tracking rule and growth.
const BUDGET = { ads: 19000, privacy: 10500, annoyances: 6000 };

async function text(list) {
  if (cache && existsSync(join(cache, `${list.id}.txt`))) return readFileSync(join(cache, `${list.id}.txt`), "utf8");
  const r = await fetch(list.url, { headers: { "user-agent": "NexonicDownloadManager-rules-builder" } });
  if (!r.ok) throw new Error(`${list.id}: HTTP ${r.status}`);
  const t = await r.text();
  if (!t.startsWith("[Adblock Plus")) throw new Error(`${list.id}: not a filter list`);
  return t;
}

const ext = join(here, "../extension/rules"), dist = join(here, "dist"), android = join(here, "../android/app/src/main/assets/adblock"), ios = join(here, "../ios/AdBlock");
mkdirSync(ext, { recursive: true }); mkdirSync(dist, { recursive: true }); mkdirSync(android, { recursive: true }); mkdirSync(ios, { recursive: true });
const report = { built: new Date().toISOString(), lists: {} };
const allNetwork = [], allCosmetic = [];
let nextId = 1;
for (const list of lists) {
  const body = await text(list);
  const version = (body.match(/^! Version: (.+)$/m) ?? [])[1] ?? "";
  const parsed = parseList(body);
  const { rules, stats } = toDnr(parsed.network, { startId: nextId, maxRules: BUDGET[list.id] ?? 5000 });
  nextId += rules.length;
  const cosmetic = toCosmetic(parsed.cosmetic);
  writeFileSync(join(ext, `${list.id}.json`), JSON.stringify(rules));
  writeFileSync(join(ext, `cosmetic-${list.id}.json`), JSON.stringify(cosmetic));
  const webkit = toWebkit(parsed.network, cosmetic);
  if (webkit.length > 140000) throw new Error(`${list.id}: ${webkit.length} WebKit rules, over the safe limit for one Safari list`);
  writeFileSync(join(ios, `webkit-${list.id}.json`), JSON.stringify(webkit));
  allNetwork.push(...parsed.network); allCosmetic.push(...parsed.cosmetic);
  report.lists[list.id] = { version, network: parsed.network.length, cosmetic: parsed.cosmetic.length, unsupported: parsed.unsupported, rules: rules.length, ...stats, genericSelectors: cosmetic.generic.length, sites: Object.keys(cosmetic.sites).length };
  console.log(`${list.id} ${version}: ${stats.filters} filters → ${rules.length} rules (${stats.packed} packed), ${stats.skipped} skipped, ${parsed.unsupported} unsupported lines`);
}
writeFileSync(join(ext, "tracking.json"), JSON.stringify([trackingRule(nextId)]));
writeFileSync(join(android, "engine.json"), JSON.stringify(toEngine(allNetwork, toCosmetic(allCosmetic))));
writeFileSync(join(dist, "report.json"), JSON.stringify(report, null, 2));
const licences = [
  "Ad-blocking rules in this folder are built from these filter lists:",
  ...lists.map((l) => `- ${l.title}: ${l.credit}. Licence: ${l.licence}. Source: ${l.url}`),
  "The rule files keep the licence of the lists they are made from (CC BY-SA 3.0).", "",
].join("\n");
writeFileSync(join(ext, "LICENSES.txt"), licences);
writeFileSync(join(android, "LICENSES.txt"), licences);
writeFileSync(join(ios, "LICENSES.txt"), licences);
