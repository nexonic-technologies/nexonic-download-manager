// Lists that come as plain host names (one per line, # or ! comments, optionally "0.0.0.0 host" hosts-file lines).

const HOST = /^(?:[a-z0-9-]+\.)+[a-z0-9-]+$/;

/** Plain host names → filter lines (||host^), skipping comments, local names and anything that isn't a host. */
export function domainsToFilters(text) {
  const out = ["[Adblock Plus 2.0]"];
  for (const raw of text.split(/\r?\n/)) {
    const line = raw.replace(/[#!].*$/, "").trim().toLowerCase();
    if (!line) continue;
    const host = line.split(/\s+/).pop();
    if (!HOST.test(host) || host === "localhost" || host.endsWith(".local")) continue;
    out.push(`||${host}^`);
  }
  return out.join("\n");
}
