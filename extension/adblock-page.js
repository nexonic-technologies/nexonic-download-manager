// Hides leftover ad boxes as early as the page allows. Selectors come from the extension, never from the page.
(() => {
  if (window.__nexonicAdblock) return;
  window.__nexonicAdblock = true;
  chrome.runtime.sendMessage({ type: "adblock-selectors", url: location.href }, (selectors) => {
    if (chrome.runtime.lastError || !Array.isArray(selectors) || !selectors.length) return;
    const css = [];
    for (let i = 0; i < selectors.length; i += 800) css.push(`${selectors.slice(i, i + 800).join(",\n")}{display:none!important}`);
    const style = document.createElement("style");
    style.id = "nexonic-adblock";
    style.textContent = css.join("\n");
    (document.head || document.documentElement).appendChild(style);
  });
})();
