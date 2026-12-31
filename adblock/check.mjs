// Safety check for freshly built rules, before the weekly pull request may merge by itself:
//   node check.mjs            compares the built files with the ones of the last commit
// It fails when a well-known site is blocked, when the platforms' dangerous-site lists differ, or when a file changed
// so much that a list was probably cut off or broken.
import { execFileSync } from "node:child_process";
import { readFileSync, readdirSync } from "node:fs";
import { dirname, join } from "node:path";
import { fileURLToPath } from "node:url";

const root = join(dirname(fileURLToPath(import.meta.url)), "..");

/** Sites that must never be on the dangerous-sites list or blocked as a whole. */
export const WELL_KNOWN = `google.com youtube.com gmail.com wikipedia.org wikimedia.org github.com githubusercontent.com gitlab.com
microsoft.com live.com office.com bing.com windows.com apple.com icloud.com amazon.com facebook.com instagram.com whatsapp.com
x.com twitter.com linkedin.com reddit.com pinterest.com tiktok.com telegram.org discord.com zoom.us netflix.com spotify.com
twitch.tv vimeo.com dailymotion.com yahoo.com duckduckgo.com yandex.ru baidu.com bilibili.com vk.com ebay.com aliexpress.com
paypal.com stripe.com visa.com mastercard.com cloudflare.com mozilla.org debian.org ubuntu.com archlinux.org fedoraproject.org
kernel.org python.org nodejs.org npmjs.com stackoverflow.com archive.org dropbox.com wordpress.com wordpress.org adobe.com
steampowered.com bbc.co.uk bbc.com cnn.com nytimes.com theguardian.com spiegel.de lemonde.fr elpais.com dawn.com daraz.pk
nadra.gov.pk who.int un.org europa.eu gov.uk nasa.gov nexonictechnologies.com shahrukhalid.com`.split(/\s+/);
const known = new Set(WELL_KNOWN.flatMap((h) => [h, `www.${h}`]));

/** Well-known sites in a list of hosts. */
export const knownHosts = (hosts) => hosts.filter((h) => known.has(h));

/** Well-known sites that browser rules block completely: for every page, whatever the address on that site. */
export function blockedSites(rules) {
  const found = new Set();
  for (const { action, condition: c } of rules) {
    if (action.type !== "block" || c.domainType === "thirdParty" || c.initiatorDomains || c.regexFilter) continue;
    if (c.resourceTypes && !c.resourceTypes.includes("main_frame")) continue;
    const hosts = c.urlFilter ? (/^\|\|([a-z0-9.-]+)\^?$/.exec(c.urlFilter)?.slice(1) ?? []) : c.requestDomains ?? [];
    for (const h of knownHosts(hosts)) found.add(h);
  }
  return [...found];
}

/** How far a size may move in one week. Dangerous sites come and go quickly, small regional lists jump more. */
export function changedTooMuch(before, after, dangerous = false) {
  if (!before) return false;
  if (!after) return true;
  if (before < 100_000 && !dangerous) return after < before / 2 || after > before * 2;
  const limit = dangerous ? 0.6 : 0.25;
  return Math.abs(after - before) / before > limit;
}

function main() {
  const problems = [];
  const at = (path) => readFileSync(join(root, path));
  const json = (path) => JSON.parse(at(path));
  const last = (path) => { try { return Number(execFileSync("git", ["cat-file", "-s", `HEAD:${path}`], { cwd: root, stdio: ["ignore", "pipe", "ignore"] })); } catch { return 0; } };

  const folders = ["extension/rules", "ios/AdBlock", "android/app/src/main/assets/adblock"];
  const files = folders.flatMap((d) => readdirSync(join(root, d)).filter((f) => f.endsWith(".json")).map((f) => `${d}/${f}`));
  for (const f of files) {
    const before = last(f), after = at(f).length;
    if (changedTooMuch(before, after, /malware/.test(f))) problems.push(`${f}: ${before} -> ${after} bytes`);
  }

  const dangerous = json("windows/Core/malware-hosts.json");
  for (const h of knownHosts(dangerous)) problems.push(`${h} is on the dangerous-sites list`);
  const same = JSON.stringify(dangerous);
  const others = {
    "extension/rules/malware-hosts.json": json("extension/rules/malware-hosts.json"),
    "ios/AdBlock/malware-hosts.json": json("ios/AdBlock/malware-hosts.json"),
    "android/app/src/main/assets/adblock/engine.json": json("android/app/src/main/assets/adblock/engine.json").malware,
  };
  for (const [f, hosts] of Object.entries(others)) if (JSON.stringify(hosts) !== same) problems.push(`${f}: another dangerous-sites list than Windows`);

  for (const f of files.filter((x) => x.startsWith("extension/rules/") && !/cosmetic|hosts|tracking/.test(x)))
    for (const h of blockedSites(json(f))) problems.push(`${f} blocks ${h}`);
  for (const f of files.filter((x) => /adblock\/engine/.test(x)))
    for (const h of knownHosts(json(f).hosts.block)) problems.push(`${f} blocks ${h}`);

  if (problems.length) { console.error(problems.join("\n")); process.exit(1); }
  console.log(`${files.length} rule files look right, ${dangerous.length} dangerous sites, no well-known site blocked.`);
}
if (process.argv[1] && fileURLToPath(import.meta.url) === process.argv[1]) main();
