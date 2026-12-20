// Element picker: point at anything on the page, click it, and it stays hidden on this site from then on.
// Runs only when the person starts it (popup or right-click menu). Its bar sits in a closed shadow root so the page
// can't style or read it; the chosen selector goes to the extension, which keeps it for this site only.
(() => {
  if (window.__nexonicPicker) { window.__nexonicPicker.stop(); return; }
  const t = (s) => (window.__nexonicStrings && window.__nexonicStrings[s]) || s;

  const host = document.createElement("div");
  host.style.cssText = "all:initial;position:fixed;inset:0;z-index:2147483647;pointer-events:none";
  const root = host.attachShadow({ mode: "closed" });
  root.innerHTML = `
    <style>
      .box{position:fixed;pointer-events:none;background:rgba(220,38,38,.18);outline:2px solid #dc2626;border-radius:2px;display:none}
      .bar{position:fixed;left:50%;bottom:16px;transform:translateX(-50%);pointer-events:auto;display:flex;align-items:center;gap:8px;
        padding:8px 10px;border-radius:10px;background:#111827;color:#f9fafb;font:13px/1.3 system-ui,sans-serif;box-shadow:0 4px 16px rgba(0,0,0,.35);max-width:calc(100vw - 32px)}
      .msg{white-space:nowrap;overflow:hidden;text-overflow:ellipsis;max-width:40vw}
      button{font:inherit;border:0;border-radius:6px;padding:5px 10px;cursor:pointer;background:#374151;color:#f9fafb}
      button.go{background:#dc2626}
      button:disabled{opacity:.45;cursor:default}
    </style>
    <div class="box"></div>
    <div class="bar"><span class="msg"></span>
      <button class="less" title="">−</button><button class="more" title="">+</button>
      <button class="go" disabled></button><button class="stop"></button></div>`;
  const box = root.querySelector(".box"), msg = root.querySelector(".msg");
  const go = root.querySelector(".go"), stopBtn = root.querySelector(".stop");
  const less = root.querySelector(".less"), more = root.querySelector(".more");
  msg.textContent = t("Click the part of the page you want to hide");
  go.textContent = t("Hide");
  stopBtn.textContent = t("Cancel");
  less.title = t("Smaller part");
  more.title = t("Bigger part");
  (document.body || document.documentElement).appendChild(host);

  let picked = null, chain = [];

  /** A selector for el that matches as few other elements as possible, and survives a reload where it can. */
  function selectorFor(el) {
    const cssEsc = (s) => (window.CSS && CSS.escape ? CSS.escape(s) : s.replace(/[^a-zA-Z0-9_-]/g, "\\$&"));
    const parts = [];
    for (let e = el; e && e.nodeType === 1 && e !== document.documentElement; e = e.parentElement) {
      if (e.id && /^[a-zA-Z][\w-]{1,60}$/.test(e.id) && !/\d{4,}/.test(e.id)) { parts.unshift(`#${cssEsc(e.id)}`); break; }
      let part = e.tagName.toLowerCase();
      const classes = [...e.classList].filter((c) => /^[a-zA-Z][\w-]{1,40}$/.test(c) && !/\d{4,}/.test(c)).slice(0, 3);
      if (classes.length) part += classes.map((c) => "." + cssEsc(c)).join("");
      const sibs = e.parentElement ? [...e.parentElement.children].filter((s) => s.tagName === e.tagName) : [];
      if (sibs.length > 1 && !classes.length) part += `:nth-of-type(${sibs.indexOf(e) + 1})`;
      parts.unshift(part);
      const sel = parts.join(" > ");
      try { if (document.querySelectorAll(sel).length === 1) return sel; } catch (_) { /* keep building */ }
      if (parts.length >= 6) break;
    }
    return parts.join(" > ");
  }

  function show(el) {
    if (!el || el === host) { box.style.display = "none"; return; }
    const r = el.getBoundingClientRect();
    Object.assign(box.style, { display: "block", left: `${r.left}px`, top: `${r.top}px`, width: `${r.width}px`, height: `${r.height}px` });
  }
  function choose(el) {
    picked = el;
    show(el);
    const sel = selectorFor(el);
    msg.textContent = sel;
    go.disabled = false;
  }
  const under = (x, y) => {
    host.style.display = "none";
    const el = document.elementFromPoint(x, y);
    host.style.display = "";
    return el && el !== document.documentElement && el !== document.body ? el : null;
  };

  function onMove(e) { if (!picked) show(under(e.clientX, e.clientY)); }
  function onClick(e) {
    if (e.composedPath().includes(host)) return;
    e.preventDefault(); e.stopPropagation(); e.stopImmediatePropagation();
    const el = under(e.clientX, e.clientY);
    if (el) { chain = [el]; choose(el); }
  }
  function onKey(e) { if (e.key === "Escape") { e.preventDefault(); stop(); } }

  more.onclick = () => { const p = picked && picked.parentElement; if (p && p !== document.body && p !== document.documentElement) { chain.push(p); choose(p); } };
  less.onclick = () => { if (chain.length > 1) { chain.pop(); choose(chain[chain.length - 1]); } };
  go.onclick = () => {
    if (!picked) return;
    const selector = selectorFor(picked);
    picked.style.setProperty("display", "none", "important");
    chrome.runtime.sendMessage({ type: "adblock-hide", selector }, () => void chrome.runtime.lastError);
    stop();
  };
  stopBtn.onclick = () => stop();

  function stop() {
    document.removeEventListener("mousemove", onMove, true);
    document.removeEventListener("click", onClick, true);
    document.removeEventListener("keydown", onKey, true);
    host.remove();
    delete window.__nexonicPicker;
  }
  document.addEventListener("mousemove", onMove, true);
  document.addEventListener("click", onClick, true);
  document.addEventListener("keydown", onKey, true);
  window.__nexonicPicker = { stop };
})();
