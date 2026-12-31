import {
  DEFAULTS, HOST, TROUBLESHOOT, addMedia, cleanFileName, cookieHeader, downloadKey, header, isMedia, isStreamPlaylist, isVideoSite, isWebLink, linkOrPicture, linksInText,
  mayBeMedia, nameFromUrl, originOf, playerSizes, shouldTakeOver, sortMedia, summarizePlaylist, titleToName, loadStrings, translator,
} from "./helpers.js";
import "./posts.js"; // globalThis.nexonicPosts: which one video a link stands for (shared with content.js)
import { addUserHide, applyAdblock, blockedOnTab, clearUserHides, adsAllowed, isDangerous, noteDangerous, selectorsForPage, setSiteAllowed, adblockSite, userHides, ADBLOCK_DEFAULTS } from "./adblock.js";

const { postOf } = globalThis.nexonicPosts;

// ---- After an update of an extension loaded from a folder ----

// The version this file was built for (written by scripts/build-extensions.py). When the app's update replaces the files
// of an extension loaded from a folder, the browser goes on running its saved copy of this script, even after a restart,
// next to the new files. Such an old copy reloads the extension, once for each version.
const BUILT_FOR = "__VERSION__";
(async () => {
  const version = chrome.runtime.getManifest().version;
  if (!/^\d/.test(BUILT_FOR) || version === BUILT_FOR || version.startsWith(`${BUILT_FOR}.`)) return;
  const { reloadedFor } = await chrome.storage.local.get("reloadedFor");
  if (reloadedFor === version) return;
  await chrome.storage.local.set({ reloadedFor: version });
  chrome.runtime.reload();
})().catch(() => {});

// ---- Interface language: the popup and the page buttons read the strings kept here ----

let say = translator({});
const MENUS = [
  ["nexonic-download", "Download with Nexonic"],
  ["nexonic-page-video", "Download this page's video with Nexonic"],
  ["nexonic-all", "Download all links with Nexonic"],
  ["nexonic-convert", "Convert with Nexonic"],
  ["nexonic-convert-mp4", "MP4 video"],
  ["nexonic-convert-mp3", "MP3 sound"],
  ["nexonic-convert-jpg", "JPG picture"],
  ["nexonic-convert-png", "PNG picture"],
  ["nexonic-convert-pdf", "PDF document"],
  ["nexonic-hide-element", "Hide an element on this page"],
];
// "Convert with Nexonic": the app downloads the file into a temporary folder, converts it and keeps only the result.
const CONVERT_PREFIX = "nexonic-convert-";
// The most links one "Send links" hands to the app (the app takes at most this many from the extension too).
const MAX_LINKS = 1000;
async function useLanguage() {
  const { language = "" } = await chrome.storage.sync.get("language");
  const { code, strings } = await loadStrings(language);
  say = translator(strings);
  await chrome.storage.local.set({ uiLanguage: code, uiStrings: strings });
}
chrome.storage.onChanged.addListener((c, area) => {
  if (area === "sync" && (c.language || c.fullMenu)) buildMenus(true);
  if (area === "sync" && (c.enabled || c.pausedUntil)) void updateBrowserUi();
});

async function settings() {
  return { ...DEFAULTS, ...(await chrome.storage.sync.get(Object.keys(DEFAULTS))) };
}

async function cookiesFor(url) {
  try {
    return cookieHeader(await chrome.cookies.getAll({ url }));
  } catch (_) {
    return ""; // no cookie access for this address
  }
}

/**
 * Hands over many links through one connection to the app's helper, instead of starting the helper (and the app) for each
 * link. Returns how many the app took. The app is told more links follow, so it opens once, with the last one.
 */
async function sendMany(urls, extra = {}) {
  const links = [];
  for (const url of urls.slice(0, MAX_LINKS)) {
    if (!isWebLink(url)) continue;
    if (await isDangerous(url)) await noteDangerous(url);
    else links.push(url);
  }
  if (links.length < 2) return links.length && (await send(links[0], extra)) ? 1 : 0;
  let port, answer = null, closed = false, sent = 0;
  try {
    port = chrome.runtime.connectNative(HOST);
    port.onMessage.addListener((m) => answer?.(m));
    port.onDisconnect.addListener(() => { void chrome.runtime.lastError; closed = true; answer?.(null); });
    for (const [i, url] of links.entries()) {
      const cookies = await cookiesFor(url);
      if (closed) break;
      const reply = await new Promise((resolve) => {
        const timeout = setTimeout(() => resolve(null), 8000);
        answer = (m) => { clearTimeout(timeout); resolve(m); };
        port.postMessage({ ...extra, type: "download", url, cookies, userAgent: navigator.userAgent, more: i < links.length - 1 });
      });
      answer = null;
      if (reply?.ok) sent++;
      if (!reply) break; // no helper, or it stopped answering: the rest would fail too
    }
  } catch (_) {
    // The native helper is unavailable.
  }
  try { port?.disconnect(); } catch (_) { /* already closed */ }
  void showStatus(sent > 0).catch(() => {});
  return sent;
}

async function send(url, extra = {}) {
  if (!isWebLink(url)) return false;  // nothing else is ever sent to the app (or gets cookies looked up)
  if (await isDangerous(url)) { await noteDangerous(url); return false; } // a site known to spread malware
  const cookies = await cookiesFor(url);
  // The fixed fields come last, so nothing in extra can change the link, the cookies or the browser it names.
  const message = { ...extra, type: "download", url, cookies, userAgent: navigator.userAgent };
  let timeout;
  let reply;
  try {
    reply = await Promise.race([
      chrome.runtime.sendNativeMessage(HOST, message),
      new Promise((resolve) => { timeout = setTimeout(() => resolve(null), message.handoff ? HANDOFF_MS : 8000); }),
    ]);
  } catch (_) {
    // The native helper is unavailable.
  } finally {
    clearTimeout(timeout);
  }
  // Any answer means the app is there, also "the browser should keep this one".
  void showStatus(!!reply).catch(() => {});
  return !!reply?.ok;
}

/** The toolbar button shows "!" and says what to do while the app can't be reached. */
async function showStatus(ok) {
  if (ok !== appThere) {
    appThere = ok;
    await chrome.storage.session.set({ appThere: ok }).catch(() => {});
    void updateBrowserUi();
  }
  await chrome.action.setBadgeText({ text: ok ? "" : "!" });
  if (!ok) await chrome.action.setBadgeBackgroundColor({ color: "#cf222e" }).catch(() => {});
  await chrome.action.setTitle({ title: ok ? "Nexonic Download Manager" : say(TROUBLESHOOT) }).catch(() => {});
}

// ---- The browser's own download list ----

// A download starts in the browser before the app has it, so the browser's list opened first and Nexonic's window after
// it. While the app takes downloads over, that list stays closed (Chrome, Edge and similar; Firefox has no such switch)
// and it opens only for a download the browser really keeps. It is never closed when the app can't be reached.
let appThere = null; // whether the app answered last time (null: not known yet)
let uiShown = null; // what the browser was told last
let keptUntil = 0; // a download the browser keeps: its list stays open until this time
const KEPT_MS = 20000; // and this long after the last one ended

async function browserUi(show) {
  if (!chrome.downloads.setUiOptions || uiShown === show) return;
  uiShown = show;
  try { await chrome.downloads.setUiOptions({ enabled: show }); } catch (_) { uiShown = null; } // another extension decides
}

/** Whether the browser is making a download itself. One that just started is still being decided; showKept() is for it. */
async function browserKeeps() {
  try { return (await chrome.downloads.search({ state: "in_progress" })).some((d) => !heldDownloads.has(d.id) && !(Date.now() - Date.parse(d.startTime) < 5000)); } catch (_) { return true; }
}

async function updateBrowserUi() {
  if (!chrome.downloads.setUiOptions) return;
  if (appThere === null) appThere = (await chrome.storage.session.get("appThere").catch(() => ({}))).appThere ?? null;
  const s = await settings();
  const takesOver = appThere === true && s.enabled && !(s.pausedUntil > Date.now());
  await browserUi(!takesOver || Date.now() < keptUntil || await browserKeeps());
}

/** The browser keeps a download: its list opens, and closes again some time after the last kept download ended. */
function showKept() {
  keptUntil = Date.now() + KEPT_MS;
  void browserUi(true);
}

chrome.downloads.onChanged?.addListener((d) => {
  if (!d.state || d.state.current === "in_progress") return;
  if (uiShown !== false) { keptUntil = Date.now() + KEPT_MS; setTimeout(updateBrowserUi, KEPT_MS + 500); }
});

/** Asks once per browser start whether the app is there (it is not opened by this). */
async function findApp() {
  if (!chrome.downloads.setUiOptions) return;
  const known = (await chrome.storage.session.get("appThere").catch(() => ({}))).appThere;
  if (known === undefined) {
    const r = await chrome.runtime.sendNativeMessage(HOST, { type: "ping" }).catch(() => null);
    appThere = !!r?.ok;
    await chrome.storage.session.set({ appThere }).catch(() => {});
  }
  await updateBrowserUi();
}

// ---- Browser downloads go to the app ----

const pendingHandoffs = new Map(); // link -> outstanding acknowledgement
const handedOver = new Map(); // link -> time the app accepted it
// "Download with Nexonic" on a page's button presses it: the download it starts goes to the app, whatever the settings.
const WANTED_MS = 15000;
let wantedUntil = 0;

// A browser download whose fate is not decided yet. While it is held, its filename step is held too (see
// onDeterminingFilename below): Chrome shows its "Save As" dialog only after that step, so holding it keeps the
// dialog from opening next to the app's own download window while the app checks it can fetch the file. The
// dialog then appears only when the browser really keeps the download.
const heldDownloads = new Map(); // download id -> { suggest, fileName, done, timer }
const decidedDownloads = new Map(); // download id -> time, for a filename step that arrives after the decision
// How long the app may take to answer for a download the browser holds: it checks the link first (5 seconds at most) and
// may have to start. With a shorter wait the browser went ahead, and then the app downloaded the same file as well.
const HANDOFF_MS = 16000;
const HOLD_MS = 20000; // a safety net only: the checks and the app's answer are both bounded well under this

function holdDownload(id) {
  let held = heldDownloads.get(id);
  if (!held) {
    held = { suggest: null, fileName: undefined, done: false, timer: null };
    held.timer = setTimeout(() => {
      // The decision is taking far longer than it should: let the browser go ahead rather than hold its download
      // hostage. The entry stays, so a late answer from the app can still stop the browser's copy.
      showKept();
      try { held.suggest?.(); } catch (_) { /* the download is already gone */ }
      held.suggest = null;
      void chrome.downloads.resume(id).catch(() => {});
    }, HOLD_MS);
    heldDownloads.set(id, held);
  }
  return held;
}

function finishHold(id) {
  const held = heldDownloads.get(id);
  if (!held || held.done) return null;
  held.done = true;
  clearTimeout(held.timer);
  heldDownloads.delete(id);
  const now = Date.now();
  for (const [other, at] of decidedDownloads) if (now - at > HOLD_MS) decidedDownloads.delete(other);
  decidedDownloads.set(id, now);
  return held;
}

/** The browser keeps this download: let its filename step (and with it any "Save As" dialog) go ahead. */
async function releaseDownload(id, resume = false) {
  const held = finishHold(id);
  if (!held) return;
  showKept();
  try { held.suggest?.(); } catch (_) { /* the download is already gone */ }
  held.suggest = null;
  if (resume) await chrome.downloads.resume(id).catch(() => {});
}

async function stopDownload(id) {
  await chrome.downloads.cancel(id).catch(() => {});
  await chrome.downloads.erase({ id }).catch(() => {});
}

/** The app (or the malware check) has this download: stop the browser's copy without ever releasing its filename
 * step, so no "Save As" dialog opens for a download the browser is not making. */
async function dropDownload(id) {
  if (finishHold(id)) await stopDownload(id);
}

chrome.downloads.onDeterminingFilename?.addListener((item, suggest) => {
  const url = item.finalUrl || item.url || "";
  if (item.byExtensionId || !/^https?:\/\//i.test(url) || decidedDownloads.has(item.id)) {
    suggest();
    return false;
  }
  // The decision may still be running (or onCreated may not have fired yet): hold the filename step until it is made.
  const held = holdDownload(item.id);
  held.suggest = suggest;
  if (item.filename) held.fileName = item.filename.split(/[\\/]/).pop();
  return true;
});

chrome.downloads.onErased?.addListener((id) => {
  const held = heldDownloads.get(id);
  if (held) { held.done = true; clearTimeout(held.timer); heldDownloads.delete(id); }
});

chrome.downloads.onCreated.addListener(async (item) => {
  const url = item.finalUrl || item.url || "";
  if (!/^https?:\/\//i.test(url)) { showKept(); return; } // blob:, data: and file: stay in the browser
  if (item.byExtensionId) { // so do other extensions' downloads, unless the site is known to spread malware
    if (await isDangerous(url)) { await stopDownload(item.id); await noteDangerous(url); }
    else showKept();
    return;
  }
  const held = holdDownload(item.id);
  // A download from a site known to spread malware is stopped, whether or not the app takes downloads over.
  if (await isDangerous(url)) {
    await dropDownload(item.id);
    await noteDangerous(url);
    return;
  }
  if (held.done) return;
  if (await bypassed(item)) { await releaseDownload(item.id); return; }
  const s = await settings();
  if (Date.now() < wantedUntil) { wantedUntil = 0; Object.assign(s, { enabled: true, pausedUntil: 0, minSizeMB: 0, skipTypes: "", skipSites: "" }); }
  if (!shouldTakeOver(item, s)) { await releaseDownload(item.id); return; }
  void updateBrowserUi(); // a pause of taking over that ended by itself: the list closes again
  try {
    await chrome.downloads.pause(item.id);
  } catch (_) {
    await releaseDownload(item.id);
    return; // already finished or not pausable
  }
  if (held.done) return;
  const key = downloadKey(url);
  const now = Date.now();
  for (const [u, t] of handedOver) if (now - t > 10000) handedOver.delete(u);
  let ok = handedOver.has(key);
  if (!ok) {
    let pending = pendingHandoffs.get(key);
    if (!pending) {
      const name = held.fileName || (item.filename ? item.filename.split(/[\\/]/).pop() : undefined);
      const size = item.totalBytes > 0 ? item.totalBytes : item.fileSize > 0 ? item.fileSize : undefined;
      // handoff: the app first checks it can fetch the file itself; if not, the browser keeps its download.
      pending = send(url, { referrer: item.referrer || "", fileName: name, size, browser: true, handoff: true })
        .catch(() => false)
        .then((accepted) => {
          if (accepted) handedOver.set(key, Date.now());
          pendingHandoffs.delete(key);
          return accepted;
        });
      pendingHandoffs.set(key, pending);
    }
    ok = await pending;
  }
  if (ok) {
    await dropDownload(item.id);
  } else {
    await releaseDownload(item.id, true); // the app is not reachable: let the browser finish
  }
});

// ---- Right-click menu ----

// "Download with Nexonic" is the only item, because a browser moves two or more into a submenu named after the extension.
// The rest (page's video, all links, Convert, hide an element) is added by "More right-click options" in the settings.
const EVERYWHERE = ["link", "image", "video", "audio", "selection", "page"];
const MEDIA_CONTEXTS = ["link", "video", "audio", "page"];
const MORE_CONTEXTS = {
  "nexonic-page-video": ["page", "video"], "nexonic-all": ["page", "selection"],
  "nexonic-convert": ["link", "image", "video", "audio", "page"],
  "nexonic-convert-mp4": MEDIA_CONTEXTS, "nexonic-convert-mp3": MEDIA_CONTEXTS,
  "nexonic-convert-jpg": ["link", "image"], "nexonic-convert-png": ["link", "image"], "nexonic-convert-pdf": ["link", "image"],
  "nexonic-hide-element": ["page", "image", "link", "frame", "video"],
};
const menuCall = (name, ...args) => new Promise((resolve) => chrome.contextMenus[name](...args, () => resolve(!chrome.runtime.lastError)));

let menuWork = Promise.resolve();
/**
 * Makes the menu for this version, the chosen language and the settings. Browsers keep a menu between starts and say
 * nothing when an extension's files are replaced by an update, so it is checked at every start and made again when it
 * is missing or was made by another version.
 */
function buildMenus(force = false) {
  menuWork = menuWork.then(async () => {
    await useLanguage();
    const { fullMenu = false } = await chrome.storage.sync.get("fullMenu");
    const made = `${chrome.runtime.getManifest().version}${fullMenu ? " full" : ""}`;
    const { menuMade } = await chrome.storage.local.get("menuMade");
    if (!force && menuMade === made && (await menuCall("update", "nexonic-download", { title: say("Download with Nexonic") }))) return;
    await menuCall("removeAll");
    for (const [id, title] of MENUS) {
      const contexts = id === "nexonic-download" ? EVERYWHERE : fullMenu ? MORE_CONTEXTS[id] : null;
      if (!contexts) continue;
      const parentId = id.startsWith(CONVERT_PREFIX) ? "nexonic-convert" : undefined;
      await menuCall("create", { id, title: say(title), contexts, ...(parentId ? { parentId } : {}) });
    }
    await chrome.storage.local.set({ menuMade: made });
  }).catch(() => {});
  return menuWork;
}
chrome.runtime.onInstalled.addListener(() => { buildMenus(true); });
chrome.runtime.onStartup.addListener(() => { buildMenus(); });
buildMenus();

// Tabs where the person opened the element picker (for 10 minutes): only those may save hidden elements.
const pickers = new Map();
/** Starts the element picker on a tab (adblock-picker.js), with the interface strings it shows. */
async function startPicker(tabId) {
  const now = Date.now();
  for (const [t, at] of pickers) if (now - at > 600000) pickers.delete(t);
  pickers.set(tabId, now);
  const { uiStrings = {} } = await chrome.storage.local.get("uiStrings");
  try {
    await chrome.scripting.executeScript({ target: { tabId }, args: [uiStrings], func: (s) => { window.__nexonicStrings = s; } });
    await chrome.scripting.executeScript({ target: { tabId }, files: ["adblock-picker.js"] });
    return true;
  } catch (_) { return false; } // browser pages and the extension store can't be changed by extensions
}

chrome.contextMenus.onClicked.addListener(async (info, tab) => {
  if (info.menuItemId === "nexonic-hide-element") { if (tab) startPicker(tab.id); return; }
  const referrer = info.pageUrl || (tab && tab.url) || "";
  if (info.menuItemId === "nexonic-all" && tab) {
    const links = [...new Set((await pageLinks(tab.id, !!info.selectionText)).filter(isWebLink))].slice(0, MAX_LINKS);
    await sendMany(links, { referrer });
    return;
  }
  if (typeof info.menuItemId === "string" && info.menuItemId.startsWith(CONVERT_PREFIX)) {
    const convert = info.menuItemId.slice(CONVERT_PREFIX.length);
    const link = info.linkUrl || info.srcUrl;
    // A link or a file shown on the page; otherwise (or a video without its own address) the page's video.
    if (link && /^https?:\/\//i.test(link)) send(postOf(link) || link, { referrer, convert });
    else if (convert === "mp4" || convert === "mp3") {
      const url = await videoHere(info, tab);
      if (url) send(url, { referrer, site: true, convert });
    }
    return;
  }
  if (info.menuItemId === "nexonic-page-video") {
    const url = await videoHere(info, tab);
    if (url && !(await sendPicked({ url, site: true }, referrer))) await askPage(info, tab, { type: "right-click-note", text: "Open Nexonic first" });
    return;
  }
  if (info.menuItemId === "nexonic-download") await downloadHere(info, tab, referrer);
});

/** Asks the page script in the frame that was right-clicked. */
async function askPage(info, tab, message) {
  if (!tab || !Number.isInteger(tab.id) || tab.id < 0) return null;
  return chrome.tabs.sendMessage(tab.id, message, { frameId: info.frameId || 0 }).catch(() => null);
}

const OPEN_IT = "Open this video on its own page, then click again.";

/**
 * The one video a right-click on a page means: the player's under the pointer, or else the page's own. A profile, a feed
 * or a playlist is not one video: the person is told so (null), never handed everything on it.
 */
async function videoHere(info, tab, here = null) {
  const page = info.frameUrl || info.pageUrl || (tab && tab.url) || "";
  if (!isVideoSite(page)) return page;
  here ||= (await askPage(info, tab, { type: "right-clicked" })) || {};
  const post = postOf(here.post) || (here.src === undefined && postOf(page));
  if (post) return post;
  if (here.src === undefined && !ONE_VIDEO_SITES.test(new URL(page).hostname)) return page; // a site whose paths aren't known
  await askPage(info, tab, { type: "right-click-note", text: OPEN_IT });
  return null;
}
// The sites where every link that is one video is known (posts.js): anything else there is a list of videos.
const ONE_VIDEO_SITES = /(^|\.)(youtube\.com|youtu\.be|youtube-nocookie\.com|instagram\.com|tiktok\.com|x\.com|twitter\.com|threads\.net|threads\.com)$/i;

/** "Download with Nexonic": the link, picture, video, address or button under the pointer. */
async function downloadHere(info, tab, referrer) {
  const sent = async (ok) => { if (!ok) await askPage(info, tab, { type: "right-click-note", text: "Open Nexonic first" }); };
  const page = info.frameUrl || info.pageUrl || (tab && tab.url) || "";
  const player = info.mediaType === "video" || info.mediaType === "audio";
  const direct = linkOrPicture(info.linkUrl, info.srcUrl, info.mediaType);
  // A player on YouTube, Instagram and the like: the app saves the whole post, not the piece the player has loaded.
  if (direct && !(player && !info.linkUrl && isVideoSite(page))) {
    if (isVideoSite(direct)) {
      const post = postOf(direct);
      if (post) return sent(await sendPicked({ url: post, site: true }, referrer));
      // A link to a profile: Profile Batch opens, where the person chooses; nothing is downloaded by itself.
      if (profileOf(direct)) return sent(await send(direct, { referrer, profile: true }));
    }
    return sent(await send(direct, { referrer, browser: true }));
  }
  const picked = linksInText(info.selectionText);
  if (picked.length) {
    return sent(picked.length === 1 ? await send(picked[0], { referrer, browser: true }) : (await sendMany(picked, { referrer })) > 0);
  }
  const here = (await askPage(info, tab, { type: "right-clicked" })) || {};
  if (isWebLink(here.url)) return sent(await send(here.url, { referrer, browser: true }));
  if (here.pressed) { wantedUntil = Date.now() + WANTED_MS; return; } // the page's own button was pressed: its download comes next
  if (isVideoSite(page)) {
    const url = await videoHere(info, tab, here);
    return url ? sent(await sendPicked({ url, site: true }, referrer)) : undefined;
  }
  const media = tab ? (await mediaOf(tab.id)).filter((m) => !m.protected) : [];
  if (isWebLink(here.src)) return sent(await send(here.src, { referrer, browser: true }));
  if (media.length) return sent(await sendPicked({ url: media[0].url, stream: media[0].kind === "stream", fileName: media[0].name }, referrer));
  if (info.selectionText && tab) {
    const links = [...new Set((await pageLinks(tab.id, true)).filter(isWebLink))].slice(0, MAX_LINKS);
    if (links.length) return sent((await sendMany(links, { referrer })) > 0);
  }
  await askPage(info, tab, { type: "right-click-note", text: "Nothing to download here. Right-click the link or button itself, or play the video first." });
}

/** One link the user picked (video button, popup, right-click menu): the app shows its download window. */
async function sendPicked(msg, referrer) {
  if (msg.site) {
    // One video, whatever the link was: its own address, without the playlist or profile it was opened from.
    const post = postOf(msg.url);
    if (!post && (!isWebLink(msg.url) || ONE_VIDEO_SITES.test(new URL(msg.url).hostname))) return false;
    msg = { ...msg, url: post || msg.url };
  }
  const extra = { referrer, later: !!msg.later, browser: true };
  if (msg.stream) Object.assign(extra, { stream: true, fileName: msg.fileName ? cleanFileName(msg.fileName) : undefined });
  else if (msg.site && !msg.audioOnly && /^https:\/\/www\.instagram\.com\/(p|reel|stories)\//.test(msg.url)) {
    // An Instagram post: the gallery engine saves its video or photos with this browser's sign-in (the video engine
    // can't read Instagram posts for signed-in browsers); the app shows its download window first.
    extra.gallery = true;
  }
  else if (msg.site) {
    Object.assign(extra, { site: true, audioOnly: !!msg.audioOnly });
    if (Number.isInteger(msg.maxHeight) && msg.maxHeight >= 100 && !msg.audioOnly) extra.maxHeight = msg.maxHeight;
  }
  else if (msg.fileName) extra.fileName = cleanFileName(msg.fileName);
  return send(msg.url, extra);
}

/** Links on a page (only inside the selection when there is one). */
async function pageLinks(tabId, selectionOnly) {
  // Browser pages and the extension store can't be read by extensions: no links there, instead of an error.
  let result;
  try {
    [result] = await chrome.scripting.executeScript({
    target: { tabId },
    args: [selectionOnly],
    func: (onlySelected) => {
      const anchors = [...document.querySelectorAll("a[href]")];
      const sel = window.getSelection();
      const keep = onlySelected && sel && sel.rangeCount ? anchors.filter((a) => sel.containsNode(a, true)) : anchors;
      return keep.map((a) => a.href);
    },
    });
  } catch (e) {
    return [];
  }
  return (result && result.result) || [];
}

// ---- Audio and video seen on each tab ----

async function mediaOf(tabId) {
  const key = `media-${tabId}`;
  return (await chrome.storage.session.get(key))[key] || [];
}

async function setMedia(tabId, list) {
  await chrome.storage.session.set({ [`media-${tabId}`]: list });
}

// List changes run one after another, so two answers arriving together don't overwrite each other.
let queue = Promise.resolve();
function serial(fn) {
  queue = queue.then(fn, fn);
  return queue;
}

const checked = new Map(); // tab -> playlists already read on the current page

async function tabTitle(tabId) {
  try {
    return (await chrome.tabs.get(tabId)).title || "";
  } catch (_) {
    return "";
  }
}

/** Reads a streamed-video playlist once and lists it (best quality first), hiding the single-quality parts of it. */
async function addStream(tabId, url) {
  if (!checked.has(tabId)) checked.set(tabId, new Set());
  const seen = checked.get(tabId);
  if (seen.has(url) || seen.size >= 500) return;
  seen.add(url);
  if (await isDangerous(url)) return;
  let text = "";
  const c = new AbortController(), t = setTimeout(() => c.abort(), 15000);
  try {
    // The player already loaded it with the page's sign-in; read it the same way, but only a playlist's worth (1 MB).
    const r = await fetch(url, { credentials: "include", signal: c.signal });
    if (Number(r.headers.get("content-length") || 0) > 1048576) return;
    text = (await r.text()).slice(0, 1048576);
  } catch (_) {
    return;
  } finally {
    clearTimeout(t);
  }
  const s = summarizePlaylist(text, url);
  if (!s.valid) return;
  const name = titleToName(await tabTitle(tabId));
  await serial(async () => {
    let list = await mediaOf(tabId);
    const hidden = new Set(list.flatMap((m) => m.variants || []));
    if (hidden.has(url)) return; // one quality of a stream already listed
    list = list.filter((m) => !s.variants.includes(m.url));
    const item = {
      url, kind: "stream", name: `${name}.mp4`, size: -1, height: s.height, variants: s.variants, protected: s.protected, live: s.live,
    };
    // Each picture size can be saved on its own, unless the sound is in a separate playlist.
    if (!s.separateAudio && s.qualities.length > 1) item.qualities = s.qualities.map((q) => ({ url: q.url, height: q.height }));
    await setMedia(tabId, sortMedia(addMedia(list, item)));
  });
}

/**
 * The tab a request belongs to. Players that load the video from a worker (common on streaming sites) make requests
 * that belong to no tab (tabId -1): those go to the tab showing the page that started them, or else the tab in front.
 */
async function tabOf(d) {
  if (d.tabId >= 0) return d.tabId;
  const origin = originOf(d.initiator || d.documentUrl || d.originUrl || "");
  if (!origin) return -1;
  try {
    const tabs = await chrome.tabs.query({});
    const same = tabs.filter((t) => originOf(t.url || "") === origin);
    // Only a tab showing the same site: a request from nowhere is never put on an unrelated tab.
    const pick = same.find((t) => t.active) || same[0];
    return pick && pick.id !== undefined ? pick.id : -1;
  } catch (_) {
    return -1;
  }
}

async function onMediaResponse(d) {
    if (d.statusCode >= 400) return;
    const type = header(d.responseHeaders, "content-type");
    if ((d.type === "xmlhttprequest" || d.type === "other") && !mayBeMedia(d.url, type)) return; // most requests: cheap no
    // On video sites the app's video engine saves the whole video, so the small pieces the player loads are skipped.
    if (isVideoSite(d.initiator || d.documentUrl || d.originUrl || "")) return;
    const tabId = await tabOf(d);
    if (tabId < 0) return;
    d = { ...d, tabId };
    if (isStreamPlaylist(d.url, type)) return addStream(d.tabId, d.url);
    const range = header(d.responseHeaders, "content-range");
    const total = range.includes("/") ? Number(range.split("/").pop()) : Number(header(d.responseHeaders, "content-length") || -1);
    if (!isMedia(d.url, type, Number.isFinite(total) ? total : -1)) return;
    const item = { url: d.url, name: nameFromUrl(d.url), size: total > 0 ? total : -1, type: type.split(";")[0] };
    await serial(async () => setMedia(d.tabId, sortMedia(addMedia(await mediaOf(d.tabId), item))));
}

// Players' own requests (media, object) and script requests (XHR, fetch, workers). Script requests are checked by
// address and content type first, a cheap test, so streams served from addresses without a file extension are found
// too; everything else returns at once.
chrome.webRequest.onResponseStarted.addListener(onMediaResponse, { urls: ["<all_urls>"], types: ["media", "object"] }, ["responseHeaders"]);
chrome.webRequest.onResponseStarted.addListener(onMediaResponse, { urls: ["<all_urls>"], types: ["xmlhttprequest", "other"] }, ["responseHeaders"]);

chrome.tabs.onUpdated.addListener((tabId, change) => {
  if (change.status === "loading" && change.url) {
    checked.delete(tabId);
    serial(() => setMedia(tabId, []));
  }
});
chrome.tabs.onRemoved.addListener((tabId) => {
  checked.delete(tabId);
  chrome.storage.session.remove(`media-${tabId}`);
});

// ---- Messages from the popup and the page button ----

// Alt+click on a link: that one link downloads in the browser, not in Nexonic. Kept per link for a few seconds, in session
// storage so a restarted background script still knows (the browser may start it again for the download).
const BYPASS_MS = 10000;
const bypassMemory = new Map();
async function bypassList() {
  try { return (await chrome.storage.session.get("bypass")).bypass || {}; } catch (_) { return Object.fromEntries(bypassMemory); }
}
async function saveBypass(list) {
  try { await chrome.storage.session.set({ bypass: list }); } catch (_) { bypassMemory.clear(); for (const [k, v] of Object.entries(list)) bypassMemory.set(k, v); }
}
async function markBypass(url) {
  const now = Date.now(), list = await bypassList();
  for (const [k, until] of Object.entries(list)) if (until < now) delete list[k];
  if (Object.keys(list).length >= 200) return; // Alt+click is one link at a time; a flood is not
  list[url] = now + BYPASS_MS;
  await saveBypass(list);
}
async function bypassed(item) {
  const list = await bypassList(), now = Date.now();
  const hit = [item.url, item.finalUrl].find((u) => u && list[u] >= now);
  if (!hit) return false;
  delete list[hit];
  await saveBypass(list);
  return true;
}

chrome.runtime.onMessage.addListener((msg, sender, respond) => {
  // Only this extension's own scripts are listened to.
  if (!msg || typeof msg !== "object" || sender.id !== chrome.runtime.id) { respond({ ok: false }); return false; }
  // A page's own script only ever speaks for its own tab; only the popup (no sender.tab) may name a tab.
  const tabId = sender.tab ? sender.tab.id : msg.tabId;
  // A page script's referrer is its own page; only the popup may name one.
  const referrer = sender.tab ? (sender.url || sender.tab.url || "") : (isWebLink(msg.referrer) ? msg.referrer : "");
  // The extension's own popup (no tab) alone may list a page's links and media or send many links at once.
  const POPUP_ONLY = ["send-links", "download-all", "page-links", "media-list", "adblock-status", "adblock-allow", "adblock-picker", "adblock-unhide", "adblock-danger-seen", "ping", "built-for"];
  if (msg && POPUP_ONLY.includes(msg.type) && (sender.tab || sender.id !== chrome.runtime.id)) {
    respond({ ok: false });
    return false;
  }
  const run = async () => {
    switch (msg && msg.type) {
      // Built-in ad blocker: the page script asks what to hide; the popup reads and changes the switches.
      case "adblock-selectors":
        return sender.tab ? selectorsForPage(sender.url || sender.tab.url || "") : [];
      case "adblock-status": {
        const tab = Number.isInteger(tabId) ? await chrome.tabs.get(tabId).catch(() => null) : null;
        const site = adblockSite((tab && tab.url) || "");
        const p = await chrome.storage.sync.get(Object.keys(ADBLOCK_DEFAULTS));
        const hidden = site ? (await userHides(site)).length : 0;
        const { adblockDanger: danger = null } = await chrome.storage.local.get("adblockDanger");
        return { on: p.adblock !== false, site, allowed: adsAllowed(p.adblockAllowed, site), hidden, danger, blocked: Number.isInteger(tabId) ? await blockedOnTab(tabId) : null };
      }
      // The picker on a page: it saves for the page's own site only (from the tab's address, never from the message).
      case "adblock-hide": {
        // Only the picker the person opened, in the page itself (not a frame inside it), may save.
        if (!sender.tab || sender.frameId !== 0 || !(Date.now() - (pickers.get(sender.tab.id) || 0) < 600000)) return { ok: false };
        const site = adblockSite(sender.tab.url || "");
        return { ok: site ? await addUserHide(site, msg.selector) : false };
      }
      case "adblock-picker":
        return { ok: Number.isInteger(tabId) ? await startPicker(tabId) : false };
      case "adblock-danger-seen":
        await chrome.storage.local.remove("adblockDanger");
        await chrome.action.setBadgeText({ text: "" }).catch(() => {});
        return { ok: true };
      case "adblock-unhide":
        await clearUserHides(String(msg.site || ""));
        return { ok: true };
      case "adblock-allow":
        await setSiteAllowed(String(msg.site || ""), !!msg.allowed);
        return { ok: true };
      case "bypassInterception": {
        if (typeof msg.url !== "string" || !isWebLink(msg.url) || msg.url.length > 4096) return { ok: false };
        await markBypass(msg.url);
        return { ok: true };
      }
      case "send-link":
        return { ok: await sendPicked(msg, referrer) };
      case "download-all": {
        // Nexonic's Profile Batch window opens with this page's posts and videos listed (the user picks the folder and
        // quality there) while its gallery engine finds the rest with this browser's sign-in, in the background.
        if (!Number.isInteger(tabId)) return { ok: false };
        const [{ result: posts = [] } = {}] = await chrome.scripting.executeScript({ target: { tabId }, func: videosOnPage }).catch(() => []);
        const links = [...new Set(posts.map((p) => p.url))].slice(0, 1000);
        const ok = await send(msg.url, { referrer: msg.url, profile: true, links });
        return { ok, sent: links.length };
      }
      case "site-qualities": {
        // The sizes a video really has, with their file sizes, looked up by the app's video engine (it can take a
        // while; an older app that doesn't know this lookup answers no, and a standard list is shown instead).
        if (!isWebLink(msg.url) || !isVideoSite(msg.url)) return { ok: false, qualities: [] };
        // YouTube's own player already knows them: no lookup, no waiting.
        const own = Number.isInteger(tabId) ? await sizesOnPage(tabId, sender.tab ? sender.frameId : 0, msg.url) : null;
        if (own) return own;
        // A page may only ask about a video on its own site (the lookup carries that site's sign-in).
        if (sender.tab && adblockSite(msg.url) !== adblockSite(sender.url || sender.tab.url || "")) return { ok: false, qualities: [] };
        const cookies = await cookiesFor(msg.url);
        const r = await Promise.race([
          chrome.runtime.sendNativeMessage(HOST, { type: "qualities", url: msg.url, referrer, cookies, userAgent: navigator.userAgent }).catch(() => null),
          new Promise((resolve) => setTimeout(() => resolve(null), 45000)),
        ]);
        const qualities = (r && r.ok && Array.isArray(r.qualities) ? r.qualities : [])
          .filter((q) => q && Number.isInteger(q.height) && q.height >= 100 && q.height <= 10000)
          .map((q) => ({ height: q.height, size: Number(q.size) > 0 ? Number(q.size) : 0 }));
        return { ok: qualities.length > 0, qualities, soundSize: r && Number(r.soundSize) > 0 ? Number(r.soundSize) : 0 };
      }
      case "send-links": {
        const urls = Array.isArray(msg.urls) ? msg.urls.filter((u) => typeof u === "string") : [];
        const sent = await sendMany(urls, { referrer, later: !!msg.later });
        return { ok: sent > 0, sent };
      }
      case "media-list":
        return { media: await mediaOf(tabId) };
      case "page-links":
        return { links: await pageLinks(tabId, false) };
      case "video-button": {
        // The page's own address when it is a plain file, otherwise what the tab has loaded.
        const seen = (await mediaOf(tabId)).filter((m) => !m.protected);
        if (/^https?:\/\//i.test(msg.src || "") && !seen.some((m) => m.url === msg.src)) {
          seen.push({ url: msg.src, name: nameFromUrl(msg.src), size: -1 });
        }
        return { media: sortMedia(seen), locked: (await mediaOf(tabId)).some((m) => m.protected) };
      }
      case "built-for":
        return { version: BUILT_FOR };
      case "ping": {
        const r = await chrome.runtime.sendNativeMessage(HOST, { type: "ping" }).catch(() => null);
        await showStatus(!!(r && r.ok));
        return { ok: !!(r && r.ok), version: r && r.version };
      }
      default:
        return { ok: false };
    }
  };
  run().then(respond, () => respond({ ok: false }));
  return true;
});

/** The sizes of a YouTube video from the player on the page, or null (another site, another video, not loaded yet). */
async function sizesOnPage(tabId, frameId, url) {
  const id = (/^https:\/\/www\.youtube\.com\/watch\?v=([\w-]{11})$/.exec(postOf(url)) || [])[1];
  if (!id) return null;
  try {
    const [{ result } = {}] = await chrome.scripting.executeScript({ target: { tabId, frameIds: [frameId || 0] }, world: "MAIN", func: youTubeFormats, args: [id] });
    const found = playerSizes(result);
    return found.qualities.length ? { ok: true, ...found } : null;
  } catch (_) { return null; }
}

/** Runs in the page: the formats YouTube's player lists for one video (self-contained). */
function youTubeFormats(id) {
  for (const p of document.querySelectorAll("#movie_player, #shorts-player, .html5-video-player")) {
    try {
      const r = p.getPlayerResponse();
      if (r.videoDetails.videoId !== id) continue;
      return (r.streamingData.adaptiveFormats || []).slice(0, 200).map((f) => ({
        width: f.width || 0, height: f.height || 0, fps: f.fps || 0, size: Number(f.contentLength) || 0, bitrate: f.averageBitrate || f.bitrate || 0,
        type: String(f.mimeType || ""),
      }));
    } catch (_) { /* a player without this video's details */ }
  }
  return [];
}

// ---- Download all: a whole profile with the app's gallery engine ----
// Sites whose profiles the gallery engine lists completely (photos and videos), with the browser's own sign-in.
const PROFILE_SITES = /(^|\.)(instagram\.com|tiktok\.com|x\.com|twitter\.com|threads\.net|threads\.com|pinterest\.(?:com|co\.uk|ca|de|fr|es|it|jp|com\.au|com\.mx|ch|at|nz|pt|se|dk|ie|ru|ph|cl|kr|co\.kr|in)|reddit\.com|tumblr\.com|bsky\.app|vk\.com|flickr\.com|deviantart\.com)$/;

/** A profile page's address on one of those sites, or null (single posts, feeds and settings pages are not profiles). */
function profileOf(url) {
  let u;
  try { u = new URL(url); } catch (_) { return null; }
  if (u.protocol !== "https:" || !PROFILE_SITES.test(u.hostname)) return null;
  const path = u.pathname.split("/").filter(Boolean);
  if (!path.length && u.pathname !== "/profile.php") return null;
  if (/^(p|pin|reel|reels|tv|stories|explore|accounts|direct|watch|search|settings|home|messages|notifications|i|login|share|hashtag|tag|video|status|compose|jobs)$/i.test(path[0] || "")) return null;
  if (/(^|\.)tiktok\.com$/.test(u.hostname) && !path[0]?.startsWith("@")) return null; // For You, Following, Live …
  return u.href;
}

/** Runs in the page: the links of the posts and videos it shows (self-contained). */
function videosOnPage() {
  const patterns = [
    [/^https:\/\/(www\.)?instagram\.com\/(?:[^/]+\/)?(p|reels?|tv)\/(?!audio\b)([\w-]+)/, (m) => `https://www.instagram.com/${m[2] === "p" ? "p" : "reel"}/${m[3]}/`],
    [/^https:\/\/(www\.|web\.|m\.)?facebook\.com\/(?:[^/]+\/)?(?:reel|videos)\/(?:[^/]+\/)?(\d{6,})/, (m) => `https://www.facebook.com/reel/${m[2]}/`],
    [/^https:\/\/(www\.|web\.|m\.)?facebook\.com\/watch\/?\?v=(\d{6,})/, (m) => `https://www.facebook.com/watch/?v=${m[2]}`],
    [/^https:\/\/(www\.)?tiktok\.com\/@([\w.-]+)\/video\/(\d+)/, (m) => `https://www.tiktok.com/@${m[2]}/video/${m[3]}`],
    [/^https:\/\/(www\.|m\.)?youtube\.com\/(?:watch\?v=|shorts\/)([\w-]{11})/, (m) => `https://www.youtube.com/watch?v=${m[2]}`],
    [/^https:\/\/(x|twitter)\.com\/(\w{1,15})\/status\/(\d+)\/video/, (m) => `https://x.com/${m[2]}/status/${m[3]}`],
  ];
  const seen = new Map();
  for (const href of [location.href, ...[...document.querySelectorAll("a[href]")].map((a) => a.href)]) {
    for (const [re, link] of patterns) {
      const m = href.match(re);
      if (m && !seen.has(link(m))) {
        const a = [...document.querySelectorAll("a[href]")].find((x) => x.href === href);
        const label = ((a && (a.getAttribute("aria-label") || a.textContent || (a.querySelector("img") || {}).alt)) || "").trim().replace(/\s+/g, " ").slice(0, 80);
        seen.set(link(m), label || link(m));
      }
    }
    if (seen.size >= 500) break;
  }
  return [...seen].map(([url, label]) => ({ url, label }));
}

void findApp().catch(() => {});

// Built-in ad blocker: apply the switches at start-up and whenever they change.
applyAdblock().catch(() => {});
chrome.storage.onChanged.addListener((c, area) => {
  if (area === "sync" && (c.adblock || c.adblockLists || c.adblockTracking || c.adblockAllowed || c.adblockMalware || c.adblockYouTube)) applyAdblock().catch(() => {});
});
