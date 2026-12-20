// Built-in ad blocker. Network blocking uses the browser's rule sets in rules/ (built by adblock/build.mjs);
// element hiding is answered here for the page script adblock-page.js. On by default, with every list switched on.
export const ADBLOCK_DEFAULTS = { adblock: true, adblockLists: { ads: true, privacy: true, annoyances: true }, adblockTracking: true, adblockAllowed: [] };
const LISTS = ["ads", "privacy", "annoyances"];
const ALLOW_BASE = 900000; // dynamic rule ids for "allow ads on this site"

const hostOk = (h) => /^[a-z0-9-]+(\.[a-z0-9-]+)+$/.test(h);
export const siteOf = (url) => { try { return new URL(url).hostname.replace(/^www\./, "").toLowerCase(); } catch (_) { return ""; } };

async function prefs() {
  const s = await chrome.storage.sync.get(Object.keys(ADBLOCK_DEFAULTS));
  return { ...ADBLOCK_DEFAULTS, ...s, adblockLists: { ...ADBLOCK_DEFAULTS.adblockLists, ...(s.adblockLists || {}) } };
}

/** Applies the switches: which rule sets run, and one "allow everything" rule per allowed site. */
export async function applyAdblock() {
  const p = await prefs();
  const on = p.adblock ? [...LISTS.filter((id) => p.adblockLists[id]), ...(p.adblockTracking ? ["tracking"] : [])] : [];
  const all = [...LISTS, "tracking"];
  await chrome.declarativeNetRequest.updateEnabledRulesets({ enableRulesetIds: on, disableRulesetIds: all.filter((id) => !on.includes(id)) });
  const old = (await chrome.declarativeNetRequest.getDynamicRules()).filter((r) => r.id >= ALLOW_BASE).map((r) => r.id);
  const sites = (p.adblockAllowed || []).filter(hostOk).slice(0, 4000);
  await chrome.declarativeNetRequest.updateDynamicRules({
    removeRuleIds: old,
    addRules: sites.map((site, i) => ({ id: ALLOW_BASE + i, priority: 10, action: { type: "allowAllRequests" }, condition: { requestDomains: [site], resourceTypes: ["main_frame", "sub_frame"] } })),
  });
}

let cosmetic = null;
async function hideData() {
  if (!cosmetic) {
    cosmetic = {};
    for (const id of LISTS) cosmetic[id] = await (await fetch(chrome.runtime.getURL(`rules/cosmetic-${id}.json`))).json();
  }
  return cosmetic;
}

/** Selectors to hide on one page: every list's generic and site selectors, minus that site's exceptions. */
export async function selectorsForPage(url) {
  const p = await prefs();
  const host = siteOf(url);
  if (!p.adblock || !host || p.adblockAllowed.includes(host)) return [];
  const data = await hideData();
  const parts = host.split("."), names = parts.map((_, i) => parts.slice(i).join(".")).filter((n) => n.includes("."));
  const out = new Set();
  for (const id of LISTS) {
    if (!p.adblockLists[id]) continue;
    const d = data[id];
    for (const s of d.generic) out.add(s);
    for (const n of names) for (const s of d.sites[n] || []) out.add(s);
    for (const n of [...names, "*"]) for (const s of d.exceptions[n] || []) out.delete(s);
  }
  return [...out];
}

/** Ads and trackers blocked on a tab since it loaded (the browser keeps this count; it may be limited by rate). */
export async function blockedOnTab(tabId) {
  try { return (await chrome.declarativeNetRequest.getMatchedRules({ tabId })).rulesMatchedInfo.length; } catch (_) { return null; }
}

export async function setSiteAllowed(site, allowed) {
  if (!hostOk(site)) return;
  const p = await prefs();
  const list = new Set(p.adblockAllowed);
  if (allowed) list.add(site); else list.delete(site);
  await chrome.storage.sync.set({ adblockAllowed: [...list].sort() });
}
