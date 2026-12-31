// Pure helpers shared by the background worker and the popup (tested with node --test).

export const HOST = "com.nexonic.downloadmanager";

export const DEFAULTS = {
  enabled: true, minSizeMB: 1, skipTypes: "", skipSites: "", pausedUntil: 0, videoButton: true,
  // The "Download this video" button: corner of the player, size, colour and whether it shows its text.
  videoButtonCorner: "top-right", videoButtonSize: "normal", videoButtonColor: "#008f9e", videoButtonText: true,
  // Off: the button is hidden while a video plays full screen (added in 0.42.0).
  videoButtonFullScreen: false,
};


export function extensionOf(name) {
  const clean = String(name || "").split(/[?#]/)[0];
  const base = clean.split(/[\\/]/).pop();
  const dot = base.lastIndexOf(".");
  return dot > 0 ? base.slice(dot + 1).toLowerCase() : "";
}

export function parseTypes(text) {
  return String(text || "")
    .split(/[\s,]+/)
    .map((t) => t.replace(/^\./, "").toLowerCase())
    .filter(Boolean);
}

/** Should this browser download go to the app instead? */
export function shouldTakeOver(item, settings) {
  const s = { ...DEFAULTS, ...settings };
  if (!s.enabled) return false;
  if (s.pausedUntil > (s.now ?? Date.now())) return false; // taking over is paused for a while (popup)
  const url = item.finalUrl || item.url || "";
  if (!/^https?:\/\//i.test(url)) return false; // blob:, data:, file: stay in the browser
  if (siteListed(url, s.skipSites) || siteListed(item.referrer || "", s.skipSites)) return false;
  if (item.byExtensionId) return false;
  const size = item.totalBytes > 0 ? item.totalBytes : item.fileSize > 0 ? item.fileSize : -1;
  if (size >= 0 && size < s.minSizeMB * 1024 * 1024) return false;
  const ext = extensionOf(item.filename || url);
  if (ext && parseTypes(s.skipTypes).includes(ext)) return false;
  return true;
}

/** "example.com" (or a link) → "example.com"; "*.example.com" → "example.com". */
export function siteOf(text) {
  let h = String(text || "").trim().toLowerCase();
  try { if (h.includes("://")) h = new URL(h).hostname; } catch (_) { return ""; }
  h = h.split("/")[0].replace(/^\*\./, "").replace(/:\d+$/, "");
  return h.replace(/^\.+|\.+$/g, "");
}

/** True when the link's site (or a parent domain of it) is in the list ("example.com, files.other.org"). */
export function siteListed(url, listText) {
  let host;
  try { host = new URL(url).hostname.toLowerCase(); } catch (_) { return false; }
  return String(listText || "").split(/[\s,]+/).map(siteOf).filter(Boolean)
    .some((site) => host === site || host.endsWith("." + site));
}

/** The same download clicked twice (a redirect, a double click): same address without the #part. */
export function downloadKey(url) {
  return String(url || "").split("#")[0];
}

/** What to show when the app could not be reached. */
export const TROUBLESHOOT =
  "Nexonic Download Manager is not reachable. Open the app once so it can register with this browser, then restart the browser. " +
  "Downloads stay in the browser until then.";

/** Only plain web links are handed to the app (never file:, data:, javascript:, chrome: and the like). */
export function isWebLink(url) {
  try {
    const u = new URL(url);
    return (u.protocol === "http:" || u.protocol === "https:") && !!u.hostname;
  } catch (_) {
    return false;
  }
}

/**
 * What a right-click on a link and/or a picture, video or sound means: the link, except for a picture that only leads to
 * another page, where it is the picture. "" when neither is a web address (blob:, data:, javascript:).
 */
export function linkOrPicture(link, src, mediaType) {
  if (!isWebLink(link)) return isWebLink(src) ? src : "";
  if (mediaType !== "image" || !isWebLink(src) || isVideoSite(link)) return link;
  const u = new URL(link);
  const ext = extensionOf(u.pathname);
  const file = /^[a-z0-9]{1,5}$/.test(ext) && !/^(html?|xhtml|php\d?|aspx?|jspx?|cgi|do)$/.test(ext);
  return file || /download/i.test(u.pathname + u.search) ? link : src;
}

/** The web addresses written in a piece of selected text, each once. */
export function linksInText(text) {
  const found = String(text || "").slice(0, 200000).match(/https?:\/\/[^\s<>"'\u2018-\u201F]+/gi) || [];
  const clean = found.map((u) => {
    u = u.replace(/[.,;:!?\u3002\uFF0C]+$/, "");
    while (/[)\]}]$/.test(u) && !/[([{]/.test(u)) u = u.slice(0, -1);
    return u;
  });
  return [...new Set(clean.filter(isWebLink))];
}

export function cookieHeader(cookies) {
  // Line breaks would start a new request header in the app; they never belong in a cookie.
  return (cookies || []).map((c) => `${c.name}=${c.value}`.replace(/[\r\n]/g, "")).join("; ");
}

/**
 * A file name safe on every system: no path separators, control or invisible direction characters (they can make
 * "evil\u202Efdp.exe" look like "evilexe.pdf"), no Windows-reserved names, no trailing dots or spaces.
 */
export function cleanFileName(name, fallback = "download") {
  let n = String(name || "").replace(/[\\/:*?"<>|\u0000-\u001f\u007f\u200b-\u200f\u202a-\u202e\u2066-\u2069\ufeff]+/g, " ")
    .replace(/\s+/g, " ").trim().replace(/[. ]+$/, "").slice(0, 200);
  if (/^(con|prn|aux|nul|com[0-9]|lpt[0-9])(\.|$)/i.test(n)) n = "_" + n;
  return n && n !== "." && n !== ".." ? n : fallback;
}

export const MEDIA_TYPES = ["mp4", "m4v", "webm", "mkv", "mov", "flv", "avi", "mp3", "m4a", "aac", "ogg", "oga", "opus", "wav", "flac"];
// Streaming playlists and their small pieces cannot be saved as one file yet.
const STREAM_TYPES = ["m3u8", "mpd", "ts", "m4s"];

export function header(headers, name) {
  const h = (headers || []).find((x) => x.name.toLowerCase() === name);
  return h ? h.value : "";
}

/** Is this network response a whole audio or video file worth offering? */
export function isMedia(url, contentType, length) {
  if (!/^https?:\/\//i.test(url || "")) return false;
  const ext = extensionOf(url);
  const type = String(contentType || "").toLowerCase();
  if (STREAM_TYPES.includes(ext) || /mpegurl|dash\+xml|mp2t/.test(type)) return false;
  if (length >= 0 && length < 300 * 1024) return false;
  return /^(video|audio)\//.test(type) || MEDIA_TYPES.includes(ext);
}

export function nameFromUrl(url) {
  try {
    // A decoded name can hold path separators or control characters (%2F, %5C, %00): never let them through.
    let last = new URL(url).pathname.split("/").pop() || "";
    try { last = decodeURIComponent(last); } catch (_) { /* a broken %-escape: keep it as written */ }
    return cleanFileName(last);
  } catch (_) {
    return "download";
  }
}

export function formatSize(bytes) {
  if (!(bytes > 0)) return "";
  const units = ["B", "KB", "MB", "GB"];
  let v = bytes;
  let i = 0;
  while (v >= 1024 && i < units.length - 1) {
    v /= 1024;
    i++;
  }
  return `${v.toFixed(v >= 10 || i === 0 ? 0 : 1)} ${units[i]}`;
}

/** Keeps web links whose file type is listed (all file links when the list is empty), without duplicates. */
export function filterLinks(links, typesText) {
  const types = parseTypes(typesText);
  const seen = new Set();
  const out = [];
  for (const raw of links || []) {
    const url = String(raw).split("#")[0];
    if (!/^https?:\/\//i.test(url) || seen.has(url)) continue;
    const ext = extensionOf(url);
    if (types.length ? !types.includes(ext) : !ext || ["html", "htm", "php", "asp", "aspx"].includes(ext)) continue;
    seen.add(url);
    out.push(url);
  }
  return out;
}

/** Adds a media item to a tab's list (newest first, no duplicates, at most 30). */
export function addMedia(list, item) {
  const rest = (list || []).filter((m) => m.url !== item.url);
  return [item, ...rest].slice(0, 30);
}

/** Is this response a streamed-video playlist (HLS)? */
/**
 * Whether a script request (XHR or fetch) could be audio, video or a stream playlist, judged from its address or its
 * content type alone, so it is cheap to ask for every request. Many players load playlists from addresses without a
 * file extension (for example /playlist?id=1), which only the content type gives away.
 */
export function mayBeMedia(url, contentType) {
  if (!/^https?:\/\//i.test(url || "")) return false;
  const type = String(contentType || "").toLowerCase();
  if (/mpegurl|dash\+xml|^(video|audio)\//.test(type)) return true;
  const ext = extensionOf(url);
  return ext === "m3u8" || ext === "mpd" || MEDIA_TYPES.includes(ext);
}

/** The origin of an address ("https://e.com"), or "" when it isn't one. */
export function originOf(url) {
  try {
    const u = new URL(url);
    return /^https?:$/.test(u.protocol) ? u.origin : "";
  } catch (_) {
    return "";
  }
}

export function isStreamPlaylist(url, contentType) {
  if (!/^https?:\/\//i.test(url || "")) return false;
  return extensionOf(url) === "m3u8" || /mpegurl/i.test(String(contentType || ""));
}

/** Reads a playlist's text: best quality on offer, the variant links it points to, and whether it is protected or live. */
export function summarizePlaylist(text, base) {
  const lines = String(text || "").replace(/^\ufeff/, "").split(/\r?\n/, 20000).map((l) => l.trim()).filter(Boolean);
  const out = {
    valid: lines[0] === "#EXTM3U", master: false, height: 0, bandwidth: 0, variants: [], qualities: [], separateAudio: false,
    protected: false, live: false,
  };
  if (!out.valid) return out;
  let pending = null;
  for (const line of lines) {
    if (line.startsWith("#EXT-X-STREAM-INF")) {
      out.master = true;
      const res = /RESOLUTION=\d+x(\d+)/i.exec(line);
      const bw = /BANDWIDTH=(\d+)/i.exec(line);
      pending = { height: res ? Number(res[1]) : 0, bandwidth: bw ? Number(bw[1]) : 0 };
    } else if (/^#EXT-X-MEDIA:/i.test(line) && /TYPE=AUDIO/i.test(line) && /URI=/i.test(line)) {
      out.separateAudio = true;  // sound in its own playlist: a single quality's playlist would be silent
    } else if (/^#EXT-X-(SESSION-)?KEY/i.test(line)) {
      const m = /METHOD=([A-Z0-9-]+)/i.exec(line);
      if (m && m[1].toUpperCase() !== "NONE") out.protected = true;
    } else if (!line.startsWith("#") && pending) {
      try {
        const u = new URL(line, base);
        if ((u.protocol !== "http:" && u.protocol !== "https:") || out.variants.length >= 200) throw new Error("skip");
        const href = u.href;
        out.variants.push(href);
        if (pending.height) out.qualities.push({ url: href, height: pending.height, bandwidth: pending.bandwidth });
      } catch (_) {
        /* not a link */
      }
      if (pending.height > out.height || (pending.height === out.height && pending.bandwidth > out.bandwidth)) {
        out.height = pending.height;
        out.bandwidth = pending.bandwidth;
      }
      pending = null;
    }
  }
  if (!out.master) out.live = !lines.includes("#EXT-X-ENDLIST");
  // Every picture size on offer, best first (one entry per size: the sharpest of each).
  const best = new Map();
  for (const q of out.qualities) if (!best.has(q.height) || q.bandwidth > best.get(q.height).bandwidth) best.set(q.height, q);
  out.qualities = [...best.values()].sort((a, b) => b.height - a.height);
  return out;
}

/** A file name from a page title: "My Talk | Site" becomes "My Talk". */
export function titleToName(title, fallback = "video") {
  return cleanFileName(String(title || "").split(/\s[|–—-]\s/)[0], fallback).slice(0, 120);
}

/** Best first: streams by picture height, then files by size. */
export function sortMedia(list) {
  return [...(list || [])].sort((a, b) => (b.height || 0) - (a.height || 0) || (b.size || 0) - (a.size || 0));
}

export function qualityLabel(item) {
  if (item.kind !== "stream") return formatSize(item.size);
  const parts = [item.height ? `${item.height}p` : "", item.live ? "live" : "", "stream"].filter(Boolean);
  return parts.join(" · ");
}

/**
 * The picture sizes of a video and the size of its sound, from the formats its player lists. For each size it takes the
 * format the app will take (highest frame rate, then H.264, then the best picture), so the file sizes shown are right.
 */
export function playerSizes(formats) {
  const best = new Map();
  let sound = null;
  for (const f of Array.isArray(formats) ? formats : []) {
    if (!f || typeof f !== "object") continue;
    const type = String(f.type || "");
    if (type.startsWith("audio/")) {
      const rank = (/mp4a/.test(type) ? 1e9 : 0) + (Number(f.bitrate) || 0);
      if (!sound || rank > sound.rank) sound = { rank, size: Number(f.size) || 0 };
      continue;
    }
    const height = Math.min(Number(f.width) || 0, Number(f.height) || 0); // the shorter side: 1080 for upright videos too
    if (!type.startsWith("video/") || !Number.isInteger(height) || height < 100 || height > 10000) continue;
    const rank = Math.round(Number(f.fps) || 0) * 1e12 + (/avc1/.test(type) ? 1e11 : 0) + Math.min(Number(f.bitrate) || 0, 9e10);
    if (!best.has(height) || rank > best.get(height).rank) best.set(height, { rank, size: Number(f.size) || 0 });
  }
  const soundSize = sound ? sound.size : 0;
  const qualities = [...best].sort((a, b) => b[0] - a[0]).slice(0, 12).map(([height, f]) => ({ height, size: f.size ? f.size + soundSize : 0 }));
  return { qualities, soundSize };
}

/** Sites whose videos the app saves with its video engine (best quality, picture and sound joined). */
export const VIDEO_SITES = [
  "youtube.com", "youtu.be", "youtube-nocookie.com", "instagram.com", "facebook.com", "fb.watch", "x.com", "twitter.com",
  "tiktok.com", "vimeo.com", "dailymotion.com", "reddit.com", "redd.it", "twitch.tv", "soundcloud.com", "linkedin.com",
  "pinterest.com", "threads.net", "threads.com", "bilibili.com", "rumble.com", "streamable.com", "bandcamp.com", "mixcloud.com",
];

export function isVideoSite(url) {
  try {
    const host = new URL(url).hostname.toLowerCase().replace(/\.+$/, "");
    return VIDEO_SITES.some((h) => host === h || host.endsWith(`.${h}`));
  } catch (_) {
    return false;
  }
}


/** Interface languages (locales/<code>.json, English text → translation). English is built in. */
// BEGIN LANGUAGES (written by scripts/translate/translate.py apply)
export const LANGUAGES = {
  "en": "English",
  "ar": "العربية",
  "de": "Deutsch",
  "es": "Español",
  "fr": "Français",
  "hi": "हिन्दी",
  "id": "Bahasa Indonesia",
  "ja": "日本語",
  "ko": "한국어",
  "pt": "Português",
  "ru": "Русский",
  "tr": "Türkçe",
  "ur": "اردو",
  "zh-cn": "简体中文",
  "zh-tw": "繁體中文",
  "af": "Afrikaans",
  "am": "አማርኛ",
  "as": "অসমীয়া",
  "az": "Azərbaycan",
  "be": "Беларуская",
  "bg": "Български",
  "bn": "বাংলা",
  "bs": "Bosanski",
  "ca": "Català",
  "ceb": "Cebuano",
  "ckb": "کوردیی ناوەندی",
  "cs": "Čeština",
  "cy": "Cymraeg",
  "da": "Dansk",
  "el": "Ελληνικά",
  "eo": "Esperanto",
  "et": "Eesti",
  "eu": "Euskara",
  "fa": "فارسی",
  "fi": "Suomi",
  "fil": "Filipino",
  "fy": "Frysk",
  "ga": "Gaeilge",
  "gd": "Gàidhlig",
  "gl": "Galego",
  "gu": "ગુજરાતી",
  "ha": "Hausa",
  "haw": "ʻŌlelo Hawaiʻi",
  "he": "עברית",
  "hmn": "Hmoob",
  "hr": "Hrvatski",
  "ht": "Kreyòl ayisyen",
  "hu": "Magyar",
  "hy": "Հայերեն",
  "ig": "Igbo",
  "is": "Íslenska",
  "it": "Italiano",
  "jv": "Basa Jawa",
  "ka": "ქართული",
  "kk": "Қазақ тілі",
  "km": "ខ្មែរ",
  "kn": "ಕನ್ನಡ",
  "ku": "Kurdî",
  "ky": "Кыргызча",
  "la": "Latina",
  "lb": "Lëtzebuergesch",
  "lo": "ລາວ",
  "lt": "Lietuvių",
  "lv": "Latviešu",
  "mg": "Malagasy",
  "mi": "Te Reo Māori",
  "mk": "Македонски",
  "ml": "മലയാളം",
  "mn": "Монгол",
  "mr": "मराठी",
  "ms": "Bahasa Melayu",
  "mt": "Malti",
  "my": "မြန်မာ",
  "nb": "Norsk bokmål",
  "ne": "नेपाली",
  "nl": "Nederlands",
  "ny": "Chichewa",
  "or": "ଓଡ଼ିଆ",
  "pa": "ਪੰਜਾਬੀ",
  "pl": "Polski",
  "ps": "پښتو",
  "ro": "Română",
  "rw": "Kinyarwanda",
  "sd": "سنڌي",
  "si": "සිංහල",
  "sk": "Slovenčina",
  "sl": "Slovenščina",
  "sm": "Gagana Samoa",
  "sn": "chiShona",
  "so": "Soomaali",
  "sq": "Shqip",
  "sr": "Српски",
  "st": "Sesotho",
  "su": "Basa Sunda",
  "sv": "Svenska",
  "sw": "Kiswahili",
  "ta": "தமிழ்",
  "te": "తెలుగు",
  "tg": "Тоҷикӣ",
  "th": "ไทย",
  "tk": "Türkmen",
  "tt": "Татарча",
  "ug": "ئۇيغۇرچە",
  "uk": "Українська",
  "uz": "Oʻzbek",
  "vi": "Tiếng Việt",
  "xh": "isiXhosa",
  "yi": "ייִדיש",
  "yo": "Yorùbá",
  "zu": "isiZulu",
};

/** Languages written right to left. */
export const RIGHT_TO_LEFT = new Set(["ar", "ur", "ckb", "fa", "he", "ps", "sd", "ug", "yi"]);
// END LANGUAGES

/** A browser language tag ("zh-TW", "pt-BR", "in") to one of LANGUAGES, English when there is none. */
export function languageFor(tag) {
  const t = String(tag || "").replace(/_/g, "-").toLowerCase();
  const lang = t.split("-")[0];
  const alias = { in: "id", iw: "he", ji: "yi", tl: "fil", no: "nb", nn: "nb" };
  const code = lang === "zh" ? (/hant|-(tw|hk|mo)\b/.test(t) ? "zh-tw" : "zh-cn") : alias[lang] || lang;
  return code in LANGUAGES ? code : "en";
}

/** t("Sent {count}", { count: 3 }): the translation in strings, or the English text, with {names} filled in. */
export function translator(strings) {
  return (english, vars = {}) =>
    ((strings && strings[english]) || english).replace(/\{(\w+)\}/g, (m, k) => (k in vars ? String(vars[k]) : m));
}

/** The strings for a language code ("" = the browser's language). */
export async function loadStrings(choice) {
  const code = languageFor(choice || chrome.i18n.getUILanguage());
  if (code === "en") return { code, strings: {} };
  try {
    const r = await fetch(chrome.runtime.getURL(`locales/${code}.json`));
    return { code, strings: (await r.json()).strings || {} };
  } catch (_) {
    return { code: "en", strings: {} };
  }
}
