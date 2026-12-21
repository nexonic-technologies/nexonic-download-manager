// Turns parsed network filters into browser declarativeNetRequest rules.
// Plain host filters that share the same options are packed into one rule (requestDomains), so far more filters fit
// in the browser's per-extension rule budget than one rule per filter would allow.
import { hostOf } from "./parse.js";

const PRIORITY = { block: 1, allow: 2, important: 3, allowDocument: 4 };
const PACK = 1000; // hosts per packed rule
const ALL_TYPES = ["sub_frame", "stylesheet", "script", "image", "font", "object", "xmlhttprequest", "ping", "csp_report", "media", "websocket", "other"];

// The browser accepts only plain lowercase ASCII host names (no wildcards or entity names like example.*).
export const validDomain = (d) => /^[a-z0-9-]+(\.[a-z0-9-]+)+$/.test(d);

const typesOf = (r) => {
  if (r.types.length) return [...new Set(r.types)].sort();
  if (r.notTypes.length) return ALL_TYPES.filter((t) => !r.notTypes.includes(t));
  return null; // browser default: every type except the page itself
};
const condition = (r) => {
  const c = {};
  const t = typesOf(r);
  if (t) c.resourceTypes = t;
  if (r.thirdParty === true) c.domainType = "thirdParty";
  if (r.thirdParty === false) c.domainType = "firstParty";
  if (r.domains.length) c.initiatorDomains = [...r.domains].filter(validDomain).sort();
  if (r.notDomains.length) c.excludedInitiatorDomains = [...r.notDomains].filter(validDomain).sort();
  if (c.excludedInitiatorDomains && !c.excludedInitiatorDomains.length) delete c.excludedInitiatorDomains;
  if (r.matchCase) c.isUrlFilterCaseSensitive = true;
  return c;
};
// The browser's url filter accepts || ^ * and | anchors, like the filter syntax, but no regular expressions.
const urlFilterOk = (p) => p.length > 1 && /^[\x20-\x7e]+$/.test(p) && !/^\/.*\/$/.test(p) && !p.startsWith("||*") && p !== "||" && p !== "|*";

/**
 * @returns {{ rules: object[], stats: { packed: number, single: number, allow: number, skipped: number, filters: number } }}
 */
export function toDnr(network, { startId = 1, maxRules = 30000 } = {}) {
  const stats = { packed: 0, single: 0, allow: 0, skipped: 0, filters: 0 };
  const groups = new Map(); // packed host rules by action + condition
  const singles = [];
  for (const r of network) {
    if (r.removeparam !== null || r.regex) { stats.skipped++; continue; }
    if (r.document) {
      // "Allow this whole site" exceptions (@@||site^$document).
      const host = hostOf(r.pattern);
      if (r.allow && host) { singles.push({ priority: PRIORITY.allowDocument, action: { type: "allowAllRequests" }, condition: { requestDomains: [host], resourceTypes: ["main_frame", "sub_frame"] } }); stats.allow++; stats.filters++; }
      else stats.skipped++;
      continue;
    }
    // A site-limited filter whose sites the browser cannot express would apply everywhere: skip it instead.
    if (r.domains.length && !r.domains.some(validDomain)) { stats.skipped++; continue; }
    const action = r.allow ? "allow" : "block";
    const priority = r.allow ? PRIORITY.allow : r.important ? PRIORITY.important : PRIORITY.block;
    const host = hostOf(r.pattern);
    const cond = condition(r);
    if (host) {
      const key = JSON.stringify([action, priority, cond]);
      if (!groups.has(key)) groups.set(key, { action, priority, cond, hosts: new Set() });
      groups.get(key).hosts.add(host);
      stats.filters++;
      continue;
    }
    if (!urlFilterOk(r.pattern)) { stats.skipped++; continue; }
    singles.push({ priority, action: { type: action }, condition: { urlFilter: r.pattern, ...cond } });
    if (r.allow) stats.allow++;
    stats.filters++;
  }
  const rules = [];
  for (const g of groups.values()) {
    const hosts = [...g.hosts].sort();
    for (let i = 0; i < hosts.length; i += PACK) {
      rules.push({ priority: g.priority, action: { type: g.action }, condition: { requestDomains: hosts.slice(i, i + PACK), ...g.cond } });
      stats.packed++;
    }
  }
  for (const s of singles) rules.push(s);
  stats.single = singles.length;
  // Allow rules first (packed or single), so a full budget never drops an exception and leaves its block rule in place.
  rules.sort((a, b) => (b.action.type !== "block") - (a.action.type !== "block"));
  const kept = rules.slice(0, maxRules).map((r, i) => ({ id: startId + i, ...r }));
  stats.dropped = rules.length - kept.length;
  return { rules: kept, stats };
}

/** Tracking parameters removed from every address (a query transform). Kept short and well known on purpose. */
export const TRACKING_PARAMS = ["utm_source", "utm_medium", "utm_campaign", "utm_term", "utm_content", "utm_id", "fbclid", "gclid", "dclid", "gbraid", "wbraid", "msclkid", "mc_eid", "igshid", "yclid", "twclid", "ttclid", "_hsenc", "_hsmi", "mkt_tok"];
export function trackingRule(id) {
  return { id, priority: 1, action: { type: "redirect", redirect: { transform: { queryTransform: { removeParams: TRACKING_PARAMS } } } }, condition: { resourceTypes: ["main_frame"] } };
}

/** Dangerous sites: blocked for every request, page loads included, above any exception or "allow this site". */
export function malwareRules(hosts, { startId = 1 } = {}) {
  const ok = hosts.filter(validDomain);
  const rules = [];
  for (let i = 0; i < ok.length; i += PACK) {
    rules.push({ id: startId + rules.length, priority: 20, action: { type: "block" }, condition: { requestDomains: ok.slice(i, i + PACK), resourceTypes: ["main_frame", ...ALL_TYPES] } });
  }
  return rules;
}
