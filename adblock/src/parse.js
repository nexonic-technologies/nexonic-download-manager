// Parses lines of the common ad-block filter syntax into plain objects. Unsupported syntax is reported, never guessed.

/** Option names that map to a resource type. */
export const TYPES = {
  script: "script", image: "image", stylesheet: "stylesheet", css: "stylesheet", object: "object", xmlhttprequest: "xmlhttprequest", xhr: "xmlhttprequest",
  subdocument: "sub_frame", frame: "sub_frame", ping: "ping", beacon: "ping", media: "media", font: "font", websocket: "websocket", other: "other",
};
// Options that change nothing we can enforce safely; a rule that carries any other option is skipped.
const IGNORED = new Set(["match-case", "important", "third-party", "3p", "first-party", "1p", "~third-party", "~first-party", "domain", "document", "doc", "elemhide", "ehide", "generichide", "ghide", "genericblock", "all", "popup", "removeparam"]);

const domainList = (v) => {
  const inc = [], exc = [];
  for (const d of v.split("|").map((x) => x.trim().toLowerCase()).filter(Boolean)) (d.startsWith("~") ? exc : inc).push(d.replace(/^~/, ""));
  return { inc, exc };
};

/**
 * One filter line → { kind: 'network' | 'cosmetic' | 'comment' | 'unsupported', ... }.
 * Network: { pattern, allow, important, types, notTypes, thirdParty (true/false/undefined), domains, notDomains, matchCase, document, removeparam }.
 * Cosmetic: { selector, allow, domains, notDomains }.
 */
export function parseLine(raw) {
  const line = raw.trim();
  if (!line || line.startsWith("!") || line.startsWith("[")) return { kind: "comment" };
  // Cosmetic: ##, #@#. Extended (#?#, #$#, #%#) and scriptlet syntaxes are skipped for now.
  const cm = line.match(/^([^#]*?)(#@?#)(.+)$/);
  if (cm && !/^[^#]*#[?$%]#/.test(line) && !line.includes("#@?#") && !line.includes("#@$#")) {
    const [, doms, sep, selector] = cm;
    if (/:-abp-|:has-text\(|:xpath\(|:matches-css|:upward\(|:remove\(|:style\(|^\+js\(/.test(selector)) return { kind: "unsupported", reason: "extended selector" };
    const { inc, exc } = domainList(doms.replace(/,/g, "|"));
    return { kind: "cosmetic", selector: selector.trim(), allow: sep === "#@#", domains: inc, notDomains: exc };
  }
  if (/^[^#]*#[?$%@]+#/.test(line)) return { kind: "unsupported", reason: "extended cosmetic" };
  let text = line, allow = false;
  if (text.startsWith("@@")) { allow = true; text = text.slice(2); }
  // A regular expression filter: /.../ with optional options.
  let options = "";
  const dollar = text.startsWith("/") && text.lastIndexOf("/") > 0 ? text.indexOf("$", text.lastIndexOf("/")) : text.lastIndexOf("$");
  if (dollar >= 0) { options = text.slice(dollar + 1); text = text.slice(0, dollar); }
  const rule = { kind: "network", pattern: text, allow, important: false, types: [], notTypes: [], thirdParty: undefined, domains: [], notDomains: [], matchCase: false, document: false, removeparam: null, regex: false };
  if (/^\/.+\/$/.test(text)) rule.regex = true;
  if (options) {
    for (const opt of options.split(",").map((o) => o.trim()).filter(Boolean)) {
      const [name, value] = [opt.split("=")[0].toLowerCase(), opt.includes("=") ? opt.slice(opt.indexOf("=") + 1) : ""];
      const neg = name.startsWith("~"), base = name.replace(/^~/, "");
      if (TYPES[base]) { (neg ? rule.notTypes : rule.types).push(TYPES[base]); continue; }
      if (base === "third-party" || base === "3p") { rule.thirdParty = !neg; continue; }
      if (base === "first-party" || base === "1p") { rule.thirdParty = neg; continue; }
      if (base === "domain") { const d = domainList(value); rule.domains = d.inc; rule.notDomains = d.exc; continue; }
      if (base === "important") { rule.important = true; continue; }
      if (base === "match-case") { rule.matchCase = true; continue; }
      if (base === "document" || base === "doc") { rule.document = true; continue; }
      if (base === "removeparam") { rule.removeparam = value; continue; }
      if (!IGNORED.has(base)) return { kind: "unsupported", reason: `option ${base}` };
      if (["elemhide", "ehide", "generichide", "ghide", "genericblock", "popup"].includes(base)) return { kind: "unsupported", reason: `option ${base}` };
    }
  }
  if (!rule.pattern && !rule.document && !rule.removeparam) return { kind: "unsupported", reason: "empty pattern" };
  if (rule.pattern === "*" || rule.pattern === "") rule.pattern = rule.pattern || "*";
  return rule;
}

/** A plain host rule `||example.com^` (no path, no wildcard): the host, else null. */
export function hostOf(pattern) {
  const m = pattern.match(/^\|\|([a-z0-9.-]+\.[a-z0-9-]+)\^?\|?$/i);
  return m ? m[1].toLowerCase() : null;
}

export function parseList(text) {
  const out = { network: [], cosmetic: [], unsupported: 0, reasons: {} };
  for (const line of text.split(/\r?\n/)) {
    const r = parseLine(line);
    if (r.kind === "network") out.network.push(r);
    else if (r.kind === "cosmetic") out.cosmetic.push(r);
    else if (r.kind === "unsupported") { out.unsupported++; out.reasons[r.reason] = (out.reasons[r.reason] ?? 0) + 1; }
  }
  return out;
}
