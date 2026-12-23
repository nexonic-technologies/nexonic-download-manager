// "Download this video" button over audio and video players on web pages.
(() => {
  if (window.__nexonicVideoButton) return;
  window.__nexonicVideoButton = true;

  // The interface language's strings, kept by the background script ({} = English).
  let strings = {};
  const t = (english) => strings[english] || english;
  chrome.storage.local.get({ uiStrings: {} }, (s) => (strings = s.uiStrings || {}));
  chrome.storage.onChanged.addListener((c, area) => {
    if (area === "local" && c.uiStrings) strings = c.uiStrings.newValue || {};
  });

  let enabled = true;
  // Where and how the button is drawn (extension menu → Settings): corner, size, colour, text or icon only.
  let look = { corner: "top-right", size: "normal", color: "#008f9e", text: true };
  const LOOK = { videoButtonCorner: "top-right", videoButtonSize: "normal", videoButtonColor: "#008f9e", videoButtonText: true };
  function applyLook(s) {
    look = {
      corner: ["top-right", "top-left", "bottom-right", "bottom-left"].includes(s.videoButtonCorner) ? s.videoButtonCorner : "top-right",
      size: ["small", "normal", "large"].includes(s.videoButtonSize) ? s.videoButtonSize : "normal",
      color: /^#[0-9a-fA-F]{6}$/.test(s.videoButtonColor || "") ? s.videoButtonColor : "#008f9e",
      text: s.videoButtonText !== false,
    };
    const font = { small: 11, normal: 12, large: 15 }[look.size];
    const pad = { small: "4px 7px", normal: "6px 10px", large: "8px 14px" }[look.size];
    button.style.cssText = `font-size:${font}px;padding:${pad};background:${look.color}`;
    setLabel();
  }
  // Full screen: the button stays out of the way unless asked for (extension menu → Settings).
  let inFullScreen = false;
  chrome.storage.sync.get({ videoButton: true, videoButtonFullScreen: false, ...LOOK }, (s) => {
    enabled = s.videoButton; inFullScreen = s.videoButtonFullScreen; applyLook(s);
  });
  chrome.storage.onChanged.addListener((c, area) => {
    if (area !== "sync") return;
    if (c.videoButton) enabled = c.videoButton.newValue;
    if (c.videoButtonFullScreen) { inFullScreen = c.videoButtonFullScreen.newValue; if (!inFullScreen && fullScreen()) hide(); }
    if (Object.keys(LOOK).some((k) => c[k])) chrome.storage.sync.get(LOOK, applyLook);
  });

  const host = document.createElement("div");
  host.style.cssText = "position:fixed;z-index:2147483647;top:0;left:0;display:none";
  const root = host.attachShadow({ mode: "closed" });
  root.innerHTML = `
    <style>
      button{font:600 12px system-ui,sans-serif;color:#fff;background:#008f9e;border:0;border-radius:6px;padding:6px 10px;
        cursor:pointer;box-shadow:0 2px 8px rgba(0,0,0,.35)}
      button:hover{filter:brightness(.85)}
      ul{list-style:none;margin:4px 0 0;padding:4px;background:#fff;color:#111;border-radius:6px;max-width:360px;
        box-shadow:0 2px 10px rgba(0,0,0,.35);font:12px system-ui,sans-serif}
      li{padding:5px 8px;border-radius:4px;cursor:pointer;white-space:nowrap;overflow:hidden;text-overflow:ellipsis}
      li:hover{background:#e3f4f6}
      .note{color:#666;cursor:default}
    </style>
    <button type="button">Download this video</button>
    <ul hidden></ul>`;
  const button = root.querySelector("button");
  let current = t("Download this video");
  // Text, or only an arrow (the text stays as its tooltip and for screen readers).
  function setLabel() {
    button.textContent = look.text ? current : "\u2B07";
    button.title = current;
    button.setAttribute("aria-label", current);
  }
  const list = root.querySelector("ul");
  let target = null;
  let hideTimer = 0;

  const label = (m) =>
    m.kind === "stream"
      ? ` (${[m.height ? `${m.height}p` : "", m.live ? t("live") : "", t("best quality")].filter(Boolean).join(", ")})`
      : m.size > 0 ? ` (${(m.size / 1048576).toFixed(1)} MB)` : "";

  /** A video (or the page) is full screen: the page's own full screen, or the browser's (F11) over a page-filling video. */
  function fullScreen() {
    if (document.fullscreenElement || document.webkitFullscreenElement) return true;
    const r = target && target.isConnected ? target.getBoundingClientRect() : null;
    return !!r && innerWidth >= screen.width - 2 && innerHeight >= screen.height - 2 && r.width >= innerWidth - 2 && r.height >= innerHeight - 2;
  }

  function place() {
    if (!target || !target.isConnected) return hide();
    if (!inFullScreen && fullScreen()) { host.style.display = "none"; list.hidden = true; return; }
    const r = target.getBoundingClientRect();
    if (r.width < 160 || r.height < 40 || r.bottom < 0 || r.top > innerHeight) return hide();
    host.style.display = "block";
    const w = button.offsetWidth || 180, h = button.offsetHeight || 28;
    const left = look.corner.endsWith("left") ? r.left + 8 : r.right - w - 8;
    const top = look.corner.startsWith("bottom") ? r.bottom - h - 8 : r.top + 8;
    host.style.left = `${Math.min(innerWidth - w - 4, Math.max(4, left))}px`;
    host.style.top = `${Math.min(innerHeight - h - 4, Math.max(4, top))}px`;
  }

  function hide() {
    host.style.display = "none";
    list.hidden = true;
    target = null;
  }

  function show(el) {
    if (!enabled) return;
    clearTimeout(hideTimer);
    target = el;
    current = t(el.tagName === "AUDIO" ? "Download this audio" : "Download this video");
    setLabel();
    if (!host.isConnected) document.documentElement.appendChild(host);
    place();
  }

  // YouTube, Instagram, Facebook, X, TikTok … : the app's video engine saves the post's video in the best quality.
  const SITES = /(^|\.)(youtube\.com|youtu\.be|youtube-nocookie\.com|instagram\.com|facebook\.com|fb\.watch|x\.com|twitter\.com|tiktok\.com|vimeo\.com|dailymotion\.com|reddit\.com|twitch\.tv|linkedin\.com|pinterest\.com|threads\.net|bilibili\.com|rumble\.com|streamable\.com)$/i;
  const onVideoSite = SITES.test(location.hostname);
  const POST = /\/(watch|shorts|reel|reels|p|tv|videos?|status|post|clip)\b|\/v\//i;

  // Picture sizes offered on video sites when the app can't say which ones a video has: it then picks the closest one
  // the video has, never a bigger one.
  const SIZES = [2160, 1440, 1080, 720, 480, 360, 240];
  const sizesFor = new Map();  // video link → the sizes it really has, looked up once per page
  const mb = (bytes) => (bytes >= 1073741824 ? `${(bytes / 1073741824).toFixed(1)} GB` : `${Math.max(1, Math.round(bytes / 1048576))} MB`);
  const sizeName = (h) => `${h}p${h >= 2160 ? " (4K)" : h >= 1440 ? " (2K)" : h >= 720 ? " (HD)" : ""}`;

  function safeUrl(href) {
    try { return new URL(href, location.href); } catch (e) { return null; }
  }

  /** The link of the post a player belongs to (feeds show many videos on one page). */
  function postLink(el) {
    if (/\/(watch|shorts|reel|p|status|videos?)\b/i.test(location.pathname)) return location.href;
    for (let n = el, i = 0; n && i < 25; n = n.parentElement, i++) {
      // One malformed href on the page must not stop the button: such links are skipped.
      const a = n.querySelector && [...n.querySelectorAll("a[href]")].find((x) => { const u = safeUrl(x.href); return !!u && POST.test(u.pathname); });
      if (a) return safeUrl(a.href).href;
    }
    return location.href;
  }

  function send(m) {
    const msg = { type: "send-link", url: m.url, referrer: location.href };
    if (m.kind === "stream") Object.assign(msg, { stream: true, fileName: m.name });
    if (m.kind === "site") Object.assign(msg, { site: true, audioOnly: !!m.audioOnly });
    if (m.kind === "site" && m.maxHeight) msg.maxHeight = m.maxHeight;
    chrome.runtime.sendMessage(msg, (r) => {
      button.textContent = t(r && r.ok ? "Sent to Nexonic" : "Open Nexonic first");
      setTimeout(hide, 1500);
    });
  }

  button.addEventListener("click", (e) => {
    e.preventDefault();
    e.stopPropagation();
    if (onVideoSite && target) {
      // Shown at once: best quality and sound only. The sizes this video really has (with their file sizes) are
      // looked up by the app and added as soon as they are known; if the app can't tell, common sizes are offered
      // (the app then takes the closest one the video has, never a bigger one).
      const link = postLink(target);
      const draw = (sizes, busy) => {
        list.textContent = "";
        const add = (text, audioOnly, maxHeight, note) => {
          const li = document.createElement("li");
          li.textContent = text;
          if (note) li.className = "note";
          else li.onclick = () => send({ url: link, kind: "site", audioOnly, maxHeight });
          list.appendChild(li);
        };
        add(t("Video, best quality"), false, 0);
        if (busy) add(t("Finding the qualities on offer…"), false, 0, true);
        for (const q of sizes) add(`${sizeName(q.height)}${q.size > 0 ? ` (${mb(q.size)})` : ""}`, false, q.height);
        add(t("Sound only"), true, 0);
        list.hidden = false;
      };
      const known = sizesFor.get(link);
      if (known) return draw(known, false);
      draw([], true);
      chrome.runtime.sendMessage({ type: "site-qualities", url: link, referrer: location.href }, (r) => {
        const found = r && r.ok ? r.qualities : SIZES.map((height) => ({ height, size: 0 }));
        if (r && r.ok) sizesFor.set(link, found);
        if (!list.hidden && target && postLink(target) === link) draw(found, false);
      });
      return;
    }
    const src = target && (target.currentSrc || target.src);
    chrome.runtime.sendMessage({ type: "video-button", src }, (r) => {
      const media = (r && r.media) || [];
      list.textContent = "";
      if (media.length === 1 && !(media[0].qualities || []).length) return send(media[0]);
      if (!media.length) {
        const li = document.createElement("li");
        li.className = "note";
        li.textContent = t(r && r.locked
          ? "This video is copy-protected by the site, so it can't be saved."
          : "No video found yet. Play the video for a few seconds, then click again.");
        li.style.whiteSpace = "normal";
        list.appendChild(li);
      }
      for (const m of media) {
        const li = document.createElement("li");
        li.textContent = `${m.name}${label(m)}`;
        li.title = m.url;
        li.onclick = () => send(m);
        list.appendChild(li);
        // A stream offered in several sizes: each one can be picked.
        for (const q of m.qualities || []) {
          const sub = document.createElement("li");
          sub.textContent = `\u2003${sizeName(q.height)}`;
          sub.title = q.url;
          sub.onclick = () => send({ url: q.url, kind: "stream", name: m.name.replace(/(\.mp4)?$/i, ` ${q.height}p.mp4`) });
          list.appendChild(sub);
        }
      }
      list.hidden = false;
    });
  });

  const bigEnough = (v) => { const r = v.getBoundingClientRect(); return r.width >= 120 && r.height >= 80; };
  const under = (v, x, y) => { const r = v.getBoundingClientRect(); return x >= r.left && x <= r.right && y >= r.top && y <= r.bottom; };

  /** Every video on the page, including those inside players built as web components (shadow roots). */
  function allVideos() {
    const out = [];
    const walk = (root, depth) => {
      for (const v of root.querySelectorAll("video")) out.push(v);
      if (depth > 4) return;
      for (const el of root.querySelectorAll("*")) if (el.shadowRoot) walk(el.shadowRoot, depth + 1);
    };
    walk(document, 0);
    return out;
  }
  let videos = [], videosAt = 0;

  /**
   * The visible video under a point, through any layers on top of it (none when the pointer is on our button).
   * Some players hide the video from the pointer (pointer-events: none) or keep it in a shadow root, so the video's
   * own box counts too.
   */
  function playerAt(x, y) {
    if (host.isConnected && host.contains(document.elementFromPoint(x, y))) return null;
    for (const n of document.elementsFromPoint(x, y)) {
      if (n.tagName === "VIDEO") return bigEnough(n) ? n : null;
      const inner = n.shadowRoot && n.shadowRoot.elementsFromPoint ? n.shadowRoot.elementsFromPoint(x, y).find((c) => c.tagName === "VIDEO") : null;
      if (inner) return bigEnough(inner) ? inner : null;
    }
    // At most twice a second: the page's videos, found by their place on screen.
    if (performance.now() - videosAt > 500) { videos = allVideos(); videosAt = performance.now(); }
    return videos.find((v) => v.isConnected && under(v, x, y) && bigEnough(v)) || null;
  }

  host.addEventListener("mouseenter", () => clearTimeout(hideTimer));
  host.addEventListener("mouseleave", () => (hideTimer = setTimeout(hide, 800)));
  document.addEventListener(
    "mouseover",
    (e) => {
      if (!enabled) return;
      // Instagram, Facebook, TikTok … lay see-through layers over their players, so the pointer is often over a
      // layer, not the video: the player under the pointer counts too.
      const inShadow = e.composedPath ? e.composedPath().find((n) => n && (n.tagName === "VIDEO" || n.tagName === "AUDIO")) : null;
      const el = inShadow || (e.target && e.target.closest ? e.target.closest("video, audio") : null) || playerAt(e.clientX, e.clientY);
      if (el) show(el);
      else if (target && !host.contains(e.target)) {
        const r = target.getBoundingClientRect();
        const inside = e.clientX >= r.left && e.clientX <= r.right && e.clientY >= r.top && e.clientY <= r.bottom;
        if (!inside) {
          clearTimeout(hideTimer);
          hideTimer = setTimeout(hide, 800);
        }
      }
    },
    true,
  );
  // Re-position at most once per frame, and only while the button is showing.
  let queued = false;
  const placeSoon = () => {
    if (!target || queued) return;
    queued = true;
    requestAnimationFrame(() => {
      queued = false;
      place();
    });
  };
  addEventListener("scroll", placeSoon, { capture: true, passive: true });
  addEventListener("resize", placeSoon, { passive: true });
  document.addEventListener("fullscreenchange", placeSoon);
  document.addEventListener("webkitfullscreenchange", placeSoon);

  // ---- Right-click › Download with Nexonic: what is under the pointer ----

  let clicked = null; // { el, x, y } of the last right-click in this frame
  window.addEventListener("contextmenu", (e) => { clicked = { el: (e.composedPath && e.composedPath()[0]) || e.target, x: e.clientX, y: e.clientY }; }, true);

  /** The closest element matching a selector, also out of the web components it sits in. */
  function up(el, selector) {
    for (let n = el; n; ) {
      if (n instanceof Element) { const hit = n.closest(selector); if (hit) return hit; }
      const root = n.getRootNode ? n.getRootNode() : null;
      n = root && root.host ? root.host : null;
    }
    return null;
  }
  const web = (text) => { const u = text ? safeUrl(text) : null; return u && /^https?:$/.test(u.protocol) ? u.href : ""; };
  // "Download" in the languages web pages use most, for buttons that have no address of their own.
  const DOWNLOAD = /download|t\u00e9l\u00e9charg|herunterlad|descarg|scarica|baixar|pobierz|ladda ner|last ned|lataa|let\u00f6lt|st\u00e1hn|stiahn|desc\u0103rc|\bindir\b|unduh|muat turun|t\u1ea3i (v\u1ec1|xu\u1ed1ng)|\u0441\u043a\u0430\u0447|\u0437\u0430\u0432\u0430\u043d\u0442\u0430\u0436|\u4e0b\u8f7d|\u4e0b\u8f09|\u30c0\u30a6\u30f3\u30ed\u30fc\u30c9|\ub2e4\uc6b4\ub85c\ub4dc|\u062a\u0646\u0632\u064a\u0644|\u062a\u062d\u0645\u064a\u0644|\u062f\u0627\u0646\u0644\u0648\u062f|\u0688\u0627\u0624\u0646 \u0644\u0648\u0688|\u0921\u093e\u0909\u0928\u0932\u094b\u0921|\u05d4\u05d5\u05e8\u05d3|\u0e14\u0e32\u0e27\u0e19\u0e4c\u0e42\u0e2b\u0e25\u0e14/i;

  // Never pressed, even with "download" in its name (a "Delete download" button, say).
  const NEVER = /delet|remov|cancel|clear|stop|pause|abort|discard|\bpay|\bbuy|purchas|order|checkout|subscri|upgrade|transfer|upload/i;
  // The same words in a button's id or classes ("btnOrder" too), but not the names of page layout: border, clearfix, order-1.
  const NEVER_NAMED = /delet|remov|cancel|clear(?! ?(?:fix|both|left|right|none|start|end))|stop|pause|abort|discard|\bpay|\bbuy|purchas|(?<!b)order(?! ?(?:\d|first|last|none))|checkout|subscri|upgrade|transfer|upload/;
  const named = (b) => `${b.id} ${b.getAttribute("class") || ""}`.replace(/([a-z0-9])([A-Z])/g, "$1 $2").toLowerCase().replace(/[^a-z0-9]+/g, " ");

  /** The address a button carries itself (a link around or inside it, a data attribute, or its click code), or "". */
  function buttonLink(b) {
    const inside = b.querySelectorAll("a[href]");
    if (inside.length === 1 && web(inside[0].href)) return web(inside[0].href);
    for (const name of ["data-href", "data-url", "data-download-url", "data-download", "data-link", "data-file", "data-src", "href"]) {
      const v = b.getAttribute(name);
      if (v && /^(https?:)?\/\/|^\.{0,2}\/|\.\w{2,5}([?#]|$)/i.test(v) && web(v)) return web(v);
    }
    const code = (b.getAttribute("onclick") || "").match(/(?:location(?:\.href)?\s*=|location\.(?:assign|replace)\(|window\.open\()\s*['"]([^'"]+)['"]/);
    return code ? web(code[1]) : "";
  }

  function underPointer() {
    if (!clicked) return {};
    const { el, x, y } = clicked;
    const link = up(el, "a[href]");
    if (link && web(link.href)) return { url: web(link.href) };
    const b = up(el, 'button, [role="button"], input[type="submit"], input[type="button"], input[type="image"], [onclick], a');
    if (b) {
      const url = buttonLink(b);
      if (url) return { url };
      // Only a button that says it downloads is pressed for the user, never any other. One with no words at all (an
      // icon) is known by its id or class.
      const said = [b.textContent, b.value, b.getAttribute("aria-label"), b.title].filter(Boolean).join(" ").trim();
      const name = `${b.id} ${b.getAttribute("class") || ""}`;
      if (!b.disabled && said.length < 200 && DOWNLOAD.test(said || name) && !NEVER.test(said) && !NEVER_NAMED.test(named(b))) { b.click(); return { pressed: true }; }
    }
    const v = up(el, "video, audio") || playerAt(x, y);
    if (v) return { src: web(v.currentSrc || v.src), post: onVideoSite ? postLink(v) : "" };
    const picture = document.elementsFromPoint(x, y).find((n) => n.tagName === "IMG" && web(n.currentSrc || n.src));
    return picture ? { url: web(picture.currentSrc || picture.src) } : {};
  }

  /** A short message next to where the user right-clicked. */
  function note(text) {
    const box = document.createElement("div");
    const { x = 20, y = 20 } = clicked || {};
    box.style.cssText = `position:fixed;z-index:2147483647;left:${Math.max(8, Math.min(x, innerWidth - 300))}px;top:${Math.max(8, Math.min(y, innerHeight - 70))}px`;
    const inner = box.attachShadow({ mode: "closed" });
    const p = document.createElement("div");
    p.setAttribute("role", "status");
    p.style.cssText = "font:13px system-ui,sans-serif;color:#fff;background:#1e1f22;border-radius:6px;padding:8px 12px;max-width:270px;box-shadow:0 2px 10px rgba(0,0,0,.35)";
    p.textContent = t(text);
    inner.append(p);
    document.documentElement.appendChild(box);
    setTimeout(() => box.remove(), 4000);
  }

  chrome.runtime.onMessage.addListener((msg, sender, respond) => {
    if (!msg || sender.id !== chrome.runtime.id) return false;
    if (msg.type === "right-clicked") respond(underPointer());
    if (msg.type === "right-click-note") { note(String(msg.text || "")); respond({}); }
    return false;
  });

  // Alt+click on a link: the browser downloads that link itself instead of handing it to Nexonic.
  window.addEventListener(
    "click",
    (e) => {
      const link = e.altKey && e.target instanceof Element ? e.target.closest("a[href]") : null;
      if (link) {
        try { chrome.runtime.sendMessage({ type: "bypassInterception", url: link.href }); } catch (_) {}
      }
    },
    true,
  );
})();
