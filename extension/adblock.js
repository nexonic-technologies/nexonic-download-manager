// Built-in ad blocker. Network blocking uses the browser's rule sets in rules/ (built by adblock/build.mjs);
// element hiding is answered here for the page script adblock-page.js. On by default, with every list switched on.
export const ADBLOCK_DEFAULTS = { adblock: true, adblockLists: { ads: true, privacy: true, annoyances: true, antiadblock: true }, adblockTracking: true, adblockAllowed: [], adblockMalware: true, adblockYouTube: true };
const LISTS = ["ads", "privacy", "annoyances", "antiadblock"];
// Lists for one language's sites, switched on when the browser uses that language (built by adblock/build.mjs).
export const REGIONS = { "region-de": ["de"], "region-fr": ["fr"], "region-nl": ["nl"], "region-it": ["it"], "region-es": ["es"], "region-pt": ["pt"], "region-zh": ["zh"], "region-ru": ["ru", "uk", "be", "kk"] };

/** The regional lists for the languages the browser uses. */
export function regionLists() {
  const langs = new Set([chrome.i18n.getUILanguage(), ...(navigator.languages || [])].map((l) => String(l).toLowerCase().split(/[-_]/)[0]));
  return Object.entries(REGIONS).filter(([, codes]) => codes.some((c) => langs.has(c))).map(([id]) => id);
}
const ALLOW_BASE = 900000; // dynamic rule ids for "allow ads on this site"

const hostOk = (h) => typeof h === "string" && h.length <= 253 && /^[a-z0-9]([a-z0-9-]{0,61}[a-z0-9])?(\.[a-z0-9]([a-z0-9-]{0,61}[a-z0-9])?)+$/.test(h);
/** A page's site for the ad blocker: lower case, without "www." and without a trailing dot ("evil.com." = "evil.com"). */
export const adblockSite = (url) => { try { return new URL(url).hostname.toLowerCase().replace(/\.+$/, "").replace(/^www\./, ""); } catch (_) { return ""; } };
/** The host of a link, lower case and without a trailing dot. */
const hostOfUrl = (url) => { try { return new URL(url).hostname.toLowerCase().replace(/\.+$/, ""); } catch (_) { return ""; } };

async function prefs() {
  const s = await chrome.storage.sync.get(Object.keys(ADBLOCK_DEFAULTS));
  const p = { ...ADBLOCK_DEFAULTS, ...s, adblockLists: { ...ADBLOCK_DEFAULTS.adblockLists, ...(s.adblockLists || {}) } };
  if (!Array.isArray(p.adblockAllowed)) p.adblockAllowed = [];
  return p;
}

/** Whether ads are allowed on a page: on the site itself or a site it belongs to ("example.com" covers "news.example.com"). */
export const adsAllowed = (allowed, host) => !!host && (allowed || []).some((site) => host === site || host.endsWith(`.${site}`));

/** Applies the switches: which rule sets run, and one "allow everything" rule per allowed site. */
// Changes run one after another, so two quick switch changes can't interleave their rule updates.
let applying = Promise.resolve();
export function applyAdblock() {
  applying = applying.then(applyNow, applyNow);
  return applying;
}
async function applyNow() {
  const p = await prefs();
  // The browser starts this script again and again; the rules it already has are left alone until something changes.
  const now = JSON.stringify([chrome.runtime.getManifest().version, regionLists(), p]);
  const { adblockApplied } = await chrome.storage.session.get("adblockApplied").catch(() => ({}));
  if (p.adblockMalware) updateDangerous().catch(() => {});
  if (adblockApplied === now) return;
  const on = [
    ...(p.adblock ? [...LISTS.filter((id) => p.adblockLists[id]), ...regionLists(), ...(p.adblockTracking ? ["tracking"] : [])] : []),
    ...(p.adblockMalware ? ["malware"] : []), // dangerous sites: protection of its own, on even with ads allowed
  ];
  const all = [...LISTS, ...Object.keys(REGIONS), "tracking", "malware"];
  await chrome.declarativeNetRequest.updateEnabledRulesets({ enableRulesetIds: on, disableRulesetIds: all.filter((id) => !on.includes(id)) });
  await applyYouTube(p.adblock && p.adblockYouTube);
  if (!p.adblockMalware) await clearDangerRules();
  const old = (await chrome.declarativeNetRequest.getDynamicRules()).filter((r) => r.id >= ALLOW_BASE).map((r) => r.id);
  const sites = p.adblockAllowed.filter(hostOk).slice(0, 3900);
  await chrome.declarativeNetRequest.updateDynamicRules({
    removeRuleIds: old,
    addRules: sites.map((site, i) => ({ id: ALLOW_BASE + i, priority: 10, action: { type: "allowAllRequests" }, condition: { requestDomains: [site], resourceTypes: ["main_frame", "sub_frame"] } })),
  });
  await chrome.storage.session.set({ adblockApplied: now }).catch(() => {});
}

let cosmetic = null;
async function hideData() {
  if (!cosmetic) {
    const loaded = {};
    for (const id of [...LISTS, ...regionLists()]) loaded[id] = await (await fetch(chrome.runtime.getURL(`rules/cosmetic-${id}.json`))).json();
    cosmetic = loaded; // kept only when every list loaded, so one failed read is tried again next time
  }
  return cosmetic;
}

// ---- Elements the person hid with the picker: kept on this device, per site, and only ever applied to that site ----
const HIDDEN_KEY = "adblockHidden", MAX_PER_SITE = 200, MAX_SITES = 2000;
// Whole-page selectors would blank the site, so they are never saved.
const BROAD = /^\s*(\*|html|body|:root|head|main|html\s*>\s*body|body\s*>\s*\*)\s*$/i;
const selectorOk = (s) => typeof s === "string" && s.length > 0 && s.length <= 400 && !/[{}<>]|\/\*|@/.test(s) && !BROAD.test(s);

/** A site and its parent domains: what is hidden on one of them is hidden on the site. */
const withParents = (host) => host.split(".").map((_, i, parts) => parts.slice(i).join(".")).filter((n) => n.includes("."));

/** The selectors hidden by hand on a site (and its parent domains). */
export async function userHides(host) {
  const { [HIDDEN_KEY]: all = {} } = await chrome.storage.local.get(HIDDEN_KEY);
  return withParents(host).flatMap((n) => all[n] || []);
}

export async function addUserHide(host, selector) {
  if (!hostOk(host) || !selectorOk(selector)) return false;
  const { [HIDDEN_KEY]: all = {} } = await chrome.storage.local.get(HIDDEN_KEY);
  const list = all[host] || [];
  if (!list.includes(selector)) list.push(selector);
  all[host] = list.slice(-MAX_PER_SITE);
  const sites = Object.keys(all);
  if (sites.length > MAX_SITES) for (const old of sites.slice(0, sites.length - MAX_SITES)) delete all[old];
  await chrome.storage.local.set({ [HIDDEN_KEY]: all });
  return true;
}

export async function clearUserHides(host) {
  const { [HIDDEN_KEY]: all = {} } = await chrome.storage.local.get(HIDDEN_KEY);
  for (const name of withParents(host)) delete all[name];
  await chrome.storage.local.set({ [HIDDEN_KEY]: all });
}

/** Selectors to hide on one page: every list's generic and site selectors, minus that site's exceptions, plus the
 * elements the person hid by hand on this site. */
export async function selectorsForPage(url) {
  const p = await prefs();
  const host = adblockSite(url);
  if (!p.adblock || !host || adsAllowed(p.adblockAllowed, host)) return [];
  const data = await hideData();
  const parts = host.split("."), names = parts.map((_, i) => parts.slice(i).join(".")).filter((n) => n.includes("."));
  const out = new Set();
  const lists = [...LISTS, ...regionLists()].filter((id) => !LISTS.includes(id) || p.adblockLists[id]).map((id) => data[id]);
  for (const d of lists) {
    for (const s of d.generic) out.add(s);
    for (const n of names) for (const s of d.sites[n] || []) out.add(s);
  }
  // An exception counts for every list, whichever list it comes from.
  for (const d of lists) for (const n of [...names, "*"]) for (const s of d.exceptions[n] || []) out.delete(s);
  for (const s of await userHides(host)) out.add(s);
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
  if (allowed) list.add(site);
  else for (const s of list) if (adsAllowed([s], site)) list.delete(s); // also a site it belongs to, or ads would stay allowed
  await chrome.storage.sync.set({ adblockAllowed: [...list].sort() });
}

// ---- Dangerous sites: a download from one never starts ----
let dangerous = null;
async function dangerousHosts() {
  if (!dangerous) {
    const bundled = await (await fetch(chrome.runtime.getURL("rules/malware-hosts.json"))).json();
    const { adblockMalwareHosts: downloaded = [] } = await chrome.storage.local.get("adblockMalwareHosts");
    dangerous = new Set([...bundled, ...downloaded]);
  }
  return dangerous;
}

/** Whether the address is on a site known to spread malware (the site or any of its parent domains). */
export async function isDangerous(url) {
  let p;
  try { p = await prefs(); } catch (_) { return false; }
  if (!p.adblockMalware) return false;
  const host = hostOfUrl(url);
  if (!host) return false;
  let set;
  try { set = await dangerousHosts(); } catch (_) { return false; } // no list: never stop a download by mistake
  const parts = host.split(".");
  return parts.some((_, i) => set.has(parts.slice(i).join(".")));
}

/** Remembers the last download stopped for the popup, and shows "!" on the toolbar button. */
export async function noteDangerous(url) {
  let host = "";
  try { host = new URL(url).hostname; } catch (_) { /* keep empty */ }
  await chrome.storage.local.set({ adblockDanger: { host, at: Date.now() } });
  await chrome.action.setBadgeText({ text: "!" }).catch(() => {});
  await chrome.action.setBadgeBackgroundColor({ color: "#cf222e" }).catch(() => {});
}

// ---- YouTube: the ad entries are removed from the player's data (scriptlets/youtube.js, in the page's own world) ----
const YT_ID = "nexonic-youtube";
async function applyYouTube(on) {
  const have = (await chrome.scripting.getRegisteredContentScripts({ ids: [YT_ID] }).catch(() => [])).length > 0;
  if (on && !have) {
    await chrome.scripting.registerContentScripts([{
      id: YT_ID, js: ["scriptlets/youtube.js"], matches: ["*://youtube.com/*", "*://*.youtube.com/*"],
      runAt: "document_start", world: "MAIN", allFrames: false, persistAcrossSessions: true,
    }]).catch(() => {});
  } else if (!on && have) {
    await chrome.scripting.unregisterContentScripts({ ids: [YT_ID] }).catch(() => {});
  }
}

// ---- Dangerous sites between extension updates ----
// About once a day the extension downloads the project's current dangerous-sites list and a list of active phishing
// sites (Phishing.Database, MIT), and blocks both with dynamic rules: one rule per 1,000 sites, above any exception.
// Only the lists are downloaded; nothing about the user is sent. A failed download keeps the rules it has.
// Each list has its own rule numbers, so one failed download never removes the other list's rules.
const DANGER_BASE = 700000, PHISHING_BASE = 750000, DANGER_MAX_RULES = 1000, HOUR = 60 * 60 * 1000, DAY = 24 * HOUR;
const MALWARE_URL = "https://raw.githubusercontent.com/nexonic-technologies/nexonic-download-manager/main/extension/rules/malware-hosts.json";
// The phishing list is too big for one file on GitHub: a manifest names the parts, which belong together in that order.
const PHISHING_FOLDER = "https://raw.githubusercontent.com/Phishing-Database/Phishing.Database/master/phishing-domains-ACTIVE/";
const PHISHING_MANIFEST = "phishing-domains-ACTIVE.manifest.txt", PHISHING_PART = /^phishing-domains-ACTIVE\d{1,2}\.txt$/, MAX_PARTS = 20;
const DANGER_TYPES = ["main_frame", "sub_frame", "stylesheet", "script", "image", "font", "object", "xmlhttprequest", "ping", "media", "websocket", "other"];

async function clearDangerRules() {
  const old = (await chrome.declarativeNetRequest.getDynamicRules()).filter((r) => r.id >= DANGER_BASE && r.id < ALLOW_BASE).map((r) => r.id);
  if (old.length) await chrome.declarativeNetRequest.updateDynamicRules({ removeRuleIds: old });
  await chrome.storage.local.remove(["adblockDangerChecked", "adblockDangerTried"]); // switched on again: downloaded at once
}

/** Downloads the lists once a day (after a failed download: again an hour later) and replaces their rules. */
export async function updateDangerous() {
  if (updating) return;
  updating = true;
  try {
    const { adblockDangerChecked = 0, adblockDangerTried = 0 } = await chrome.storage.local.get(["adblockDangerChecked", "adblockDangerTried"]);
    const now = Date.now();
    if (now - adblockDangerChecked < DAY || now - adblockDangerTried < HOUR) return;
    await chrome.storage.local.set({ adblockDangerTried: now });
    await updateDangerousNow();
  } finally { updating = false; }
}
let updating = false;
const MAX_LIST_BYTES = 32 * 1024 * 1024;

/** The active phishing sites, put together from the parts the manifest names. One missing part fails the whole list, so
 * half a list never replaces the rules there are. `get` downloads one address as text. */
export async function phishingSites(get) {
  const lines = (await get(PHISHING_FOLDER + PHISHING_MANIFEST)).split(/\r?\n/).map((l) => l.trim());
  const parts = [...new Set(lines.filter((l) => PHISHING_PART.test(l)))]; // the manifest may name a part twice
  if (!parts.length || parts.length > MAX_PARTS) throw new Error("unexpected manifest");
  let text = "";
  for (const part of parts) {
    text += await get(PHISHING_FOLDER + part);
    if (text.length > MAX_LIST_BYTES) throw new Error("too large");
  }
  return text.split(/\r?\n/).map((l) => l.trim().toLowerCase()).filter((h) => h && !h.startsWith("#") && hostOk(h));
}

async function updateDangerousNow() {
  // Each file must arrive within a minute and each list stay under 32 MB; a failed or odd download keeps the rules there are.
  const get = async (url) => {
    const c = new AbortController(), t = setTimeout(() => c.abort(), 60000);
    try {
      const r = await fetch(url, { cache: "no-store", credentials: "omit", signal: c.signal });
      if (!r.ok) throw new Error(String(r.status));
      const text = await r.text();
      if (text.length > MAX_LIST_BYTES) throw new Error("too large");
      return text;
    } finally { clearTimeout(t); }
  };
  let malware = [], phishing = [];
  try { const list = JSON.parse(await get(MALWARE_URL)); malware = Array.isArray(list) ? list.filter((h) => typeof h === "string" && hostOk(h)) : []; } catch (_) { /* keep */ }
  try { phishing = await phishingSites(get); } catch (_) { /* keep */ }
  // A list that suddenly names a very common site is treated as broken (it would block the web for everyone).
  const NEVER = new Set(["google.com", "youtube.com", "github.com", "githubusercontent.com", "microsoft.com", "apple.com", "facebook.com", "wikipedia.org", "amazon.com", "cloudflare.com"]);
  if (malware.some((h) => NEVER.has(h))) malware = [];
  if (phishing.some((h) => NEVER.has(h))) phishing = [];
  if (!malware.length && !phishing.length) return;
  if (!(await prefs()).adblockMalware) return; // switched off while the lists were downloading
  const have = (await chrome.declarativeNetRequest.getDynamicRules()).map((r) => r.id);
  const replace = async (list, from, to) => {
    if (!list.length) return;
    const hosts = [...new Set(list)].slice(0, DANGER_MAX_RULES * 1000), rules = [];
    for (let i = 0; i < hosts.length; i += 1000) {
      rules.push({ id: from + rules.length, priority: 20, action: { type: "block" }, condition: { requestDomains: hosts.slice(i, i + 1000), resourceTypes: DANGER_TYPES } });
    }
    await chrome.declarativeNetRequest.updateDynamicRules({ removeRuleIds: have.filter((id) => id >= from && id < to), addRules: rules });
  };
  await replace(phishing, PHISHING_BASE, ALLOW_BASE);
  await replace(malware, DANGER_BASE, PHISHING_BASE);
  if (malware.length) {
    await chrome.storage.local.set({ adblockMalwareHosts: malware });
    dangerous = null; // the download check reads the new list next time
  }
  await chrome.storage.local.set({ adblockDangerChecked: Date.now() }); // only after a successful update
}
