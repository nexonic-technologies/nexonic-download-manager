// Turns parsed filters into WebKit content-blocking rules (the JSON format used by iOS and macOS web views and Safari).
import { hostOf } from "./parse.js";
import { validDomain } from "./dnr.js";

const TYPE = { script: "script", image: "image", stylesheet: "style-sheet", font: "font", media: "media", sub_frame: "document", xmlhttprequest: "raw", websocket: "raw", ping: "raw", other: "raw", object: "raw" };
const esc = (s) => s.replace(/[.+?${}()[\]\\]/g, "\\$&");

/** The filter pattern as a WebKit url-filter regular expression (no alternation, no counted repeats). */
export function urlRegex(pattern) {
  const host = hostOf(pattern);
  if (host) return `^[a-z][a-z0-9.+-]*://([^/:]+\\.)?${esc(host)}[:/]`;
  let p = pattern, prefix = "", suffix = "";
  if (p.startsWith("||")) { prefix = "^[a-z][a-z0-9.+-]*://([^/:]+\\.)?"; p = p.slice(2); }
  else if (p.startsWith("|")) { prefix = "^"; p = p.slice(1); }
  if (p.endsWith("|")) { suffix = "$"; p = p.slice(0, -1); }
  if (!p || p === "*") return null;
  if (!/^[\x20-\x7e]+$/.test(p) || p.includes("|")) return null; // WebKit has no alternation; a literal "|" mid-pattern is rare
  const body = p.split("*").map((part) => esc(part).replace(/\^/g, "[^a-zA-Z0-9_.%-]")).join(".*");
  return prefix + body + suffix;
}

const domains = (list) => list.filter(validDomain).map((d) => `*${d}`);

function trigger(r, filter) {
  const t = { "url-filter": filter };
  if (r.matchCase) t["url-filter-is-case-sensitive"] = true;
  const types = [...new Set(r.types.map((x) => TYPE[x]).filter(Boolean))];
  if (types.length) t["resource-type"] = types;
  if (r.thirdParty === true) t["load-type"] = ["third-party"];
  if (r.thirdParty === false) t["load-type"] = ["first-party"];
  if (r.domains.length) { const d = domains(r.domains); if (!d.length) return null; t["if-domain"] = d; }
  else if (r.notDomains.length && domains(r.notDomains).length) t["unless-domain"] = domains(r.notDomains);
  return t;
}

/** @returns {object[]} rules in WebKit order: blocks, then hiding, then exceptions (later "ignore-previous-rules" wins). */
export function toWebkit(network, cosmetic, { max = 150000 } = {}) {
  const block = [], allow = [], hide = [];
  for (const r of network) {
    if (r.regex || r.removeparam !== null) continue;
    if (r.document) {
      const host = hostOf(r.pattern);
      if (r.allow && host) allow.push({ trigger: { "url-filter": ".*", "if-domain": [`*${host}`] }, action: { type: "ignore-previous-rules" } });
      continue;
    }
    const f = urlRegex(r.pattern);
    if (!f) continue;
    const t = trigger(r, f);
    if (t) (r.allow ? allow : block).push({ trigger: t, action: { type: r.allow ? "ignore-previous-rules" : "block" } });
  }
  // Hiding: generic selectors in batches; site selectors per site.
  const generic = cosmetic.generic;
  for (let i = 0; i < generic.length; i += 400) hide.push({ trigger: { "url-filter": ".*" }, action: { type: "css-display-none", selector: generic.slice(i, i + 400).join(", ") } });
  for (const [site, sels] of Object.entries(cosmetic.sites)) {
    if (!validDomain(site)) continue;
    const keep = sels.filter((s) => !(cosmetic.exceptions[site] ?? []).includes(s));
    if (keep.length) hide.push({ trigger: { "url-filter": ".*", "if-domain": [`*${site}`] }, action: { type: "css-display-none", selector: keep.join(", ") } });
  }
  return [...block, ...hide, ...allow].slice(0, max);
}

/** Dangerous sites for WebKit: every load from them is blocked, the page itself too. */
export function malwareWebkit(hosts) {
  const esc = (h) => h.replace(/\./g, "\\.");
  return hosts.filter(validDomain).map((h) => ({ trigger: { "url-filter": `^[a-z][a-z0-9.+-]*://([^/:]+\\.)?${esc(h)}[:/]` }, action: { type: "block" } }));
}
