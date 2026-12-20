// A compact, platform-neutral rule file for apps that match requests themselves (the Android in-app browser).
// Host filters become sets for constant-time lookups; other filters keep their pattern for the app's matcher.
import { hostOf } from "./parse.js";

export function toEngine(network, cosmetic) {
  const hosts = { block: new Set(), block3p: new Set(), allow: new Set(), allowSite: new Set() };
  const patterns = [];
  for (const r of network) {
    if (r.regex || r.removeparam !== null) continue;
    const host = hostOf(r.pattern);
    if (r.document) { if (r.allow && host) hosts.allowSite.add(host); continue; }
    const plain = host && !r.types.length && !r.notTypes.length && !r.domains.length && !r.notDomains.length && !r.important;
    if (plain && r.thirdParty !== false) {
      (r.allow ? hosts.allow : r.thirdParty ? hosts.block3p : hosts.block).add(host);
      continue;
    }
    const p = { p: r.pattern };
    if (r.allow) p.a = 1;
    if (r.important) p.i = 1;
    if (r.types.length) p.t = [...new Set(r.types)];
    if (r.notTypes.length) p.nt = [...new Set(r.notTypes)];
    if (r.thirdParty !== undefined) p.tp = r.thirdParty ? 1 : 0;
    if (r.domains.length) p.d = r.domains;
    if (r.notDomains.length) p.nd = r.notDomains;
    if (r.matchCase) p.mc = 1;
    patterns.push(p);
  }
  const arr = (s) => [...s].sort();
  return { version: 1, hosts: { block: arr(hosts.block), block3p: arr(hosts.block3p), allow: arr(hosts.allow), allowSite: arr(hosts.allowSite) }, patterns, cosmetic };
}
