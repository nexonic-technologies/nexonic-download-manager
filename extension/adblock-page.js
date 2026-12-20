// Hides leftover ad boxes as early as the page allows. Selectors come from the extension, never from the page.
(() => {
  if (window.__nexonicAdblock) return;
  window.__nexonicAdblock = true;
  chrome.runtime.sendMessage({ type: "adblock-selectors", url: location.href }, (selectors) => {
    if (chrome.runtime.lastError || !Array.isArray(selectors) || !selectors.length) return;
    const style = document.createElement("style");
    style.id = "nexonic-adblock";
    (document.head || document.documentElement).appendChild(style);
    const sheet = style.sheet;
    // Groups of selectors; a group the browser can't read is added one selector at a time, so one odd selector
    // never undoes the rest.
    for (let i = 0; i < selectors.length; i += 400) {
      const group = selectors.slice(i, i + 400);
      try { sheet.insertRule(`${group.join(",")}{display:none!important}`, sheet.cssRules.length); }
      catch (_) { for (const s of group) { try { sheet.insertRule(`${s}{display:none!important}`, sheet.cssRules.length); } catch (_) { /* skip */ } } }
    }
  });
})();
