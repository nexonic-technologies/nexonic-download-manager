// YouTube: removes the ad entries from the video player's data before the page reads them, so videos start without
// ads and no ad slots are shown. Runs in the page's own JavaScript world at document start, on YouTube only.
// Our own code. YouTube changes its pages often; when ads come back, the keys below are the place to look.
(() => {
  if (!/(^|\.)youtube\.com$/.test(location.hostname) || window.__nexonicYouTube) return;
  window.__nexonicYouTube = true;
  const AD_KEYS = ["adPlacements", "adSlots", "playerAds", "adBreakHeartbeatParams", "adBreakParams"];
  const looksLikePlayer = (o) => o && typeof o === "object" && (AD_KEYS.some((k) => k in o) || "playerResponse" in o);
  const clean = (o) => {
    if (!looksLikePlayer(o)) return o;
    for (const k of AD_KEYS) if (k in o) delete o[k];
    if (o.playerResponse && typeof o.playerResponse === "object") clean(o.playerResponse);
    return o;
  };
  // Data parsed from text (the player's own requests and the embedded page data).
  const parse = JSON.parse;
  JSON.parse = function (...args) {
    const r = parse.apply(this, args);
    try { clean(r); } catch (_) { /* never break the page */ }
    return r;
  };
  // Data read with fetch(...).json().
  const json = Response.prototype.json;
  Response.prototype.json = function () {
    return json.call(this).then((r) => { try { clean(r); } catch (_) { /* keep the data */ } return r; });
  };
  // The player data the first page sets as a variable.
  for (const name of ["ytInitialPlayerResponse", "playerResponse"]) {
    let value;
    try {
      Object.defineProperty(window, name, { configurable: true, get: () => value, set: (v) => { value = clean(v); } });
    } catch (_) { /* already defined by the page */ }
  }
})();
