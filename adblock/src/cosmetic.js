// Element-hiding rules: selectors hidden on every site, and selectors for named sites, with site exceptions.

const ok = (s) => s.length < 500 && !/[{}]/.test(s) && !s.includes("</");

/** @returns {{ generic: string[], sites: Record<string, string[]>, exceptions: Record<string, string[]> }} */
export function toCosmetic(cosmetic) {
  const generic = new Set(), sites = {}, exceptions = {};
  const add = (map, d, s) => { (map[d] ??= new Set()).add(s); };
  for (const c of cosmetic) {
    if (!ok(c.selector)) continue;
    if (c.allow) { for (const d of c.domains.length ? c.domains : ["*"]) add(exceptions, d, c.selector); continue; }
    if (!c.domains.length) {
      if (c.notDomains.length) for (const d of c.notDomains) add(exceptions, d, c.selector);
      generic.add(c.selector);
      continue;
    }
    for (const d of c.domains) add(sites, d, c.selector);
    for (const d of c.notDomains) add(exceptions, d, c.selector);
  }
  const plain = (m) => Object.fromEntries(Object.entries(m).sort(([a], [b]) => a.localeCompare(b)).map(([k, v]) => [k, [...v].sort()]));
  return { generic: [...generic].sort(), sites: plain(sites), exceptions: plain(exceptions) };
}

/** Selectors for one page host: generic + every matching site entry (example.com covers www.example.com), minus exceptions. */
export function selectorsFor(host, data, { generic = true } = {}) {
  const parts = host.toLowerCase().split(".");
  const names = parts.map((_, i) => parts.slice(i).join(".")).filter((n) => n.includes("."));
  const out = new Set(generic ? data.generic : []);
  for (const n of names) for (const s of data.sites[n] ?? []) out.add(s);
  for (const n of [...names, "*"]) for (const s of data.exceptions[n] ?? []) out.delete(s);
  return [...out];
}
