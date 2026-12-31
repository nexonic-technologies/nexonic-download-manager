import { DEFAULTS, LANGUAGES, RIGHT_TO_LEFT, TROUBLESHOOT, filterLinks, isVideoSite, loadStrings, qualityLabel, siteOf, translator } from "./helpers.js";

import "./posts.js"; // which one video a page stands for

const $ = (id) => document.getElementById(id);
const ask = (msg) => chrome.runtime.sendMessage(msg);
const [tab] = await chrome.tabs.query({ active: true, currentWindow: true });

// The background script is still the one from before an update (see BUILT_FOR in background.js; versions before 0.45
// don't answer): the extension is reloaded, once for each version.
{
  const { version } = chrome.runtime.getManifest();
  const old = await ask({ type: "built-for" }).catch(() => null);
  const built = (old && old.version) || "";
  const { reloadedFor } = await chrome.storage.local.get("reloadedFor");
  if (!built.startsWith("__") && version !== built && !version.startsWith(`${built || "?"}.`) && reloadedFor !== version) {
    await chrome.storage.local.set({ reloadedFor: version });
    chrome.runtime.reload();
  }
}

// Settings
const s = { ...DEFAULTS, language: "", ...(await chrome.storage.sync.get([...Object.keys(DEFAULTS), "language"])) };

// Interface language: translate the page's own texts, then everything set below goes through t().
const { code, strings } = await loadStrings(s.language);
const t = translator(strings);
document.documentElement.lang = code;
document.documentElement.dir = RIGHT_TO_LEFT.has(code) ? "rtl" : "ltr";
for (const el of document.querySelectorAll("h1 ~ *, h1 ~ * *")) {
  if (el.placeholder) el.placeholder = t(el.placeholder);
  if (el.children.length === 0 && el.textContent.trim() && el.tagName !== "SCRIPT") el.textContent = t(el.textContent.trim());
}
const pick = $("language");
pick.append(new Option(t("Same as the browser"), ""));
for (const [c, name] of Object.entries(LANGUAGES)) pick.append(new Option(name, c));
pick.value = s.language in LANGUAGES ? s.language : "";
pick.onchange = async () => {
  await chrome.storage.sync.set({ language: pick.value });
  location.reload();
};

$("enabled").checked = s.enabled;
$("video").checked = s.videoButton;
$("min").value = s.minSizeMB;
$("skip").value = s.skipTypes;
$("enabled").onchange = () => chrome.storage.sync.set({ enabled: $("enabled").checked });
// Built-in ad blocker: on by default; the count is what the browser blocked on this tab since it loaded.
const ab = await chrome.storage.sync.get(["adblock", "adblockTracking", "adblockLists", "adblockMalware", "adblockYouTube"]);
$("adblock").checked = ab.adblock !== false;
$("adblockTracking").checked = ab.adblockTracking !== false;
$("adblock").onchange = async () => { await chrome.storage.sync.set({ adblock: $("adblock").checked }); showAdblock(); };
$("adblockTracking").onchange = () => chrome.storage.sync.set({ adblockTracking: $("adblockTracking").checked });
$("adblockAnnoyances").checked = (ab.adblockLists || {}).annoyances !== false;
$("adblockYouTube").checked = ab.adblockYouTube !== false;
$("adblockYouTube").onchange = () => chrome.storage.sync.set({ adblockYouTube: $("adblockYouTube").checked });
$("adblockMalware").checked = ab.adblockMalware !== false;
$("adblockMalware").onchange = () => chrome.storage.sync.set({ adblockMalware: $("adblockMalware").checked });
$("adblockAnnoyances").onchange = () => chrome.storage.sync.set({ adblockLists: { ...(ab.adblockLists || {}), annoyances: $("adblockAnnoyances").checked } });
async function showAdblock() {
  const [active] = await chrome.tabs.query({ active: true, currentWindow: true });
  const r = await chrome.runtime.sendMessage({ type: "adblock-status", tabId: active && active.id }).catch(() => null);
  if (!r) return;
  $("adblockCount").textContent = !r.on ? t("Ad blocker is off")
    : r.allowed ? t("Ads are allowed on {site}", { site: r.site })
    : r.blocked == null ? t("Ad blocker is on") : t("{count} ads and trackers blocked on this page", { count: r.blocked });
  $("adblockSite").hidden = !r.on || !r.site;
  $("adblockSite").textContent = t(r.allowed ? "Block ads on this site" : "Allow ads on this site");
  // A download stopped because its site spreads malware: said once, until the person closes it.
  $("dangerRow").hidden = !r.danger;
  if (r.danger) $("dangerText").textContent = t("Stopped a download from a dangerous site: {site}", { site: r.danger.host });
  $("dangerOk").onclick = async () => { await chrome.runtime.sendMessage({ type: "adblock-danger-seen" }); $("dangerRow").hidden = true; };
  // Element picker: hide any part of this page for good; the count is how many the person hid on this site.
  $("pickRow").hidden = !r.on || !r.site || r.allowed;
  $("hiddenCount").textContent = r.hidden ? t("{count} hidden by you on this site", { count: r.hidden }) : "";
  $("unhide").hidden = !r.hidden;
  $("unhide").onclick = async () => { await chrome.runtime.sendMessage({ type: "adblock-unhide", site: r.site }); await chrome.tabs.reload(active.id); showAdblock(); };
  $("pick").onclick = async () => { const ok = await chrome.runtime.sendMessage({ type: "adblock-picker", tabId: active.id }).catch(() => null); if (ok && ok.ok) window.close(); };
  $("adblockSite").onclick = async () => { await chrome.runtime.sendMessage({ type: "adblock-allow", site: r.site, allowed: !r.allowed }); await chrome.tabs.reload(active.id); showAdblock(); };
}
showAdblock();
$("video").onchange = () => chrome.storage.sync.set({ videoButton: $("video").checked });
$("vbCorner").value = s.videoButtonCorner;
$("vbSize").value = s.videoButtonSize;
$("vbColor").value = s.videoButtonColor;
$("vbText").checked = s.videoButtonText;
$("vbFull").checked = s.videoButtonFullScreen;
$("vbCorner").onchange = () => chrome.storage.sync.set({ videoButtonCorner: $("vbCorner").value });
$("vbSize").onchange = () => chrome.storage.sync.set({ videoButtonSize: $("vbSize").value });
$("vbColor").onchange = () => chrome.storage.sync.set({ videoButtonColor: $("vbColor").value });
$("vbText").onchange = () => chrome.storage.sync.set({ videoButtonText: $("vbText").checked });
$("vbFull").onchange = () => chrome.storage.sync.set({ videoButtonFullScreen: $("vbFull").checked });
const { fullMenu = false } = await chrome.storage.sync.get("fullMenu");
$("fullMenu").checked = fullMenu;
$("fullMenu").onchange = () => chrome.storage.sync.set({ fullMenu: $("fullMenu").checked });
$("min").onchange = () => chrome.storage.sync.set({ minSizeMB: Math.max(0, Number($("min").value) || 0) });
$("skip").onchange = () => chrome.storage.sync.set({ skipTypes: $("skip").value });
$("sites").value = s.skipSites;
$("sites").onchange = () => chrome.storage.sync.set({ skipSites: $("sites").value });

// Keep downloads in the browser for a while, or always for this site.
function showPause(until) {
  const paused = until > Date.now();
  $("pause").textContent = t(paused ? "Resume taking over" : "Pause for 30 minutes");
  $("paused").hidden = !paused;
  if (paused) $("paused").textContent = t("Downloads stay in the browser until {time}.", { time: new Date(until).toLocaleTimeString([], { hour: "2-digit", minute: "2-digit" }) });
}
showPause(s.pausedUntil);
$("pause").onclick = async () => {
  const { pausedUntil = 0 } = await chrome.storage.sync.get("pausedUntil");
  const until = pausedUntil > Date.now() ? 0 : Date.now() + 30 * 60 * 1000;
  await chrome.storage.sync.set({ pausedUntil: until });
  showPause(until);
};
const site = tab && /^https?:/i.test(tab.url || "") ? siteOf(tab.url) : "";
$("thisSite").hidden = !site;
if (site) $("thisSite").textContent = t("Keep downloads from {site} in the browser", { site });
$("thisSite").onclick = async () => {
  const list = $("sites").value.split(/[\s,]+/).filter(Boolean);
  if (!list.map(siteOf).includes(site)) list.push(site);
  $("sites").value = list.join(", ");
  await chrome.storage.sync.set({ skipSites: $("sites").value });
};

// Site access (Firefox asks for it separately)
const all = { origins: ["<all_urls>"] };
if (chrome.permissions && !(await chrome.permissions.contains(all))) {
  $("access").hidden = false;
  $("grant").onclick = () => chrome.permissions.request(all).then((ok) => ($("access").hidden = ok));
}

// One link
$("send").onclick = async () => {
  const url = $("link").value.trim();
  if (!/^https?:\/\//i.test(url)) return;
  const r = await ask({ type: "send-link", url, referrer: tab && tab.url });
  $("link").value = r && r.ok ? "" : url;
};

function item(url, label, extra) {
  const li = document.createElement("li");
  const span = document.createElement("span");
  span.textContent = label;
  span.title = url;
  li.append(extra, span);
  return li;
}

// YouTube, Instagram, Facebook, X … : the app saves the page's video in the best quality
// (on a profile, a feed or a playlist there is no one video: Download all below is for those).
const oneVideo = tab ? globalThis.nexonicPosts.postOf(tab.url) : "";
const listOnly = !oneVideo && /^https?:\/\/([\w-]+\.)*(youtube|instagram|tiktok|x|twitter|threads)\.(com|net)\//i.test((tab && tab.url) || "");
if (tab && isVideoSite(tab.url) && !listOnly) {
  $("siteBox").hidden = false;
  const video = oneVideo || tab.url;
  // Best quality, or a picture size. Common sizes first (the app takes the closest one the video has, never a bigger
  // one); the sizes this video really has, with their file sizes, replace them once the app has looked them up.
  const sizes = (list) => {
    const keep = $("siteQuality").value;
    $("siteQuality").textContent = "";
    for (const q of [{ height: 0 }, ...list]) {
      const o = document.createElement("option");
      o.value = String(q.height);
      const mb = q.size > 0 ? ` (${q.size >= 1073741824 ? `${(q.size / 1073741824).toFixed(1)} GB` : `${Math.max(1, Math.round(q.size / 1048576))} MB`})` : "";
      o.textContent = q.height ? `${q.height}p${mb}` : t("Best quality");
      $("siteQuality").append(o);
    }
    if ([...$("siteQuality").options].some((o) => o.value === keep)) $("siteQuality").value = keep;
  };
  const oneQuality = /^https:\/\/www\.instagram\.com\//.test(video); // Instagram offers no sizes to pick
  sizes(oneQuality ? [] : [2160, 1440, 1080, 720, 480, 360, 240].map((height) => ({ height, size: 0 })));
  if (!oneQuality) ask({ type: "site-qualities", url: video, referrer: tab.url, tabId: tab.id }).then((r) => { if (r && r.ok) sizes(r.qualities); });
  const go = (audioOnly, b) => async () => {
    const msg = { type: "send-link", url: video, referrer: tab.url, site: true, audioOnly };
    const h = Number($("siteQuality").value);
    if (!audioOnly && h) msg.maxHeight = h;
    const r = await ask(msg);
    b.textContent = t(r && r.ok ? "Sent" : "Failed");
  };
  $("siteVideo").onclick = go(false, $("siteVideo"));
  $("siteAudio").onclick = go(true, $("siteAudio"));
}

// Download all (Instagram, Facebook, TikTok, YouTube, X …): Nexonic's window opens with this page's videos listed, to
// choose the folder and quality, and finds the rest in the background with this browser's sign-in (see background.js).
if (tab && isVideoSite(tab.url)) {
  $("profileBox").hidden = false;
  const key = "all:" + tab.url;
  // What was sent is shown again after switching tabs; the button stays usable, to send the page again (after
  // scrolling further, or to look for new posts).
  const say = (r) => {
    $("profileCount").textContent = r && r.ok ? t("Opened in Nexonic with {count} from this page; choose the folder and quality there", { count: r.sent })
      : t("Open Nexonic first");
  };
  const done = (await chrome.storage.session.get(key).catch(() => ({})))[key];
  if (done) say(done);
  $("profileAll").onclick = async () => {
    $("profileAll").disabled = true;
    const r = await ask({ type: "download-all", url: tab.url, tabId: tab.id });
    if (r && r.ok) await chrome.storage.session.set({ [key]: r }).catch(() => {});
    say(r);
    $("profileAll").disabled = false;
  };
}

// Media seen on this tab
if (tab) {
  const { media = [] } = (await ask({ type: "media-list", tabId: tab.id })) || {};
  $("noMedia").hidden = media.length > 0;
  for (const m of media) {
    const b = document.createElement("button");
    b.textContent = t(m.protected ? "Protected" : "Download");
    b.disabled = !!m.protected;
    b.title = t(m.protected ? "The site protects this video, so it can't be saved" : "Best quality");
    // A stream offered in several sizes: pick one (best first).
    let pick = null;
    if ((m.qualities || []).length > 1 && !m.protected) {
      pick = document.createElement("select");
      pick.title = t("Quality");
      for (const q of m.qualities) {
        const o = document.createElement("option");
        o.value = q.url;
        o.textContent = `${q.height}p`;
        pick.append(o);
      }
    }
    b.onclick = async () => {
      const chosen = pick ? m.qualities.find((q) => q.url === pick.value) : null;
      const url = chosen && pick.selectedIndex > 0 ? chosen.url : m.url;
      const msg = { type: "send-link", url, referrer: tab.url };
      if (m.kind === "stream") Object.assign(msg, { stream: true, fileName: url === m.url ? m.name : m.name.replace(/(\.mp4)?$/i, ` ${chosen.height}p.mp4`) });
      const r = await ask(msg);
      b.textContent = t(r && r.ok ? "Sent" : "Failed");
    };
    const li = item(m.url, `${m.name} · ${qualityLabel(m)}`, document.createTextNode(""));
    if (pick) li.append(pick);
    li.append(b);
    $("media").append(li);
  }
}

// Links on this page
let found = [];
$("find").onclick = async () => {
  if (!tab) return;
  const { links = [] } = (await ask({ type: "page-links", tabId: tab.id })) || {};
  found = filterLinks(links, $("types").value);
  $("links").textContent = "";
  for (const url of found) {
    const box = document.createElement("input");
    box.type = "checkbox";
    box.checked = true;
    box.value = url;
    let label = url.split("/").pop() || url;
    try { label = decodeURI(label); } catch (_) { /* a broken %-escape: show it as written */ }
    $("links").append(item(url, label, box));
  }
  $("links").hidden = $("linkActions").hidden = found.length === 0;
  if (!found.length) $("find").textContent = t("None found");
};
const boxes = () => [...$("links").querySelectorAll("input")];
$("all").onclick = () => boxes().forEach((b) => (b.checked = true));
$("none").onclick = () => boxes().forEach((b) => (b.checked = false));
async function sendChecked(later) {
  const urls = boxes().filter((b) => b.checked).map((b) => b.value);
  if (!urls.length) return;
  const r = await ask({ type: "send-links", urls, later, referrer: tab && tab.url });
  $("download").textContent = r && r.ok ? t("Sent {count}", { count: r.sent }) : t("Failed");
}
$("download").onclick = () => sendChecked(false);
$("later").onclick = () => sendChecked(true);

// App status
const r = await ask({ type: "ping" });
$("status").textContent = r && r.ok ? t("Connected to the app ({version})", { version: r.version }) : t(TROUBLESHOOT);
$("status").className = r && r.ok ? "ok" : "bad";
