// YouTube: removes the ad entries from the video player's data before the page reads them, so videos start without
// ads and no ad slots are shown. Runs in the page's own JavaScript world at document start, on YouTube only.
// Our own code. YouTube changes its pages often; when ads come back, the keys below are the place to look.
(() => {
  const host = location.hostname.toLowerCase().replace(/\.+$/, "");
  // The watching pages only (not YouTube Studio, accounts or other tools on youtube.com).
  if (!/^(www\.|m\.|music\.)?youtube\.com$/.test(host) || window.__nexonicYouTube) return;
  window.__nexonicYouTube = true;
  const AD_KEYS = ["adPlacements", "adSlots", "playerAds", "adBreakHeartbeatParams", "adBreakParams"];
  const own = (o, k) => Object.prototype.hasOwnProperty.call(o, k);
  const looksLikePlayer = (o) => o && typeof o === "object" && (AD_KEYS.some((k) => own(o, k)) || own(o, "playerResponse"));
  const clean = (o, depth = 0) => {
    if (depth > 4 || !looksLikePlayer(o)) return o;
    for (const k of AD_KEYS) if (own(o, k)) delete o[k];
    if (own(o, "playerResponse") && o.playerResponse && typeof o.playerResponse === "object" && o.playerResponse !== o) clean(o.playerResponse, depth + 1);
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
      Object.defineProperty(window, name, { configurable: true, enumerable: true, get: () => value, set: (v) => { try { value = clean(v); } catch (_) { value = v; } } });
    } catch (_) { /* already defined by the page */ }
  }
})();
