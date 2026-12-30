import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import test from "node:test";

/** A browser with real storage and rule keeping, so the ad blocker's own bookkeeping is tested. */
function browser(sync = {}) {
  const area = (data) => ({
    data,
    get: async (keys) => Object.fromEntries((Array.isArray(keys) ? keys : [keys]).filter((k) => k in data).map((k) => [k, structuredClone(data[k])])),
    set: async (o) => { Object.assign(data, structuredClone(o)); },
    remove: async (keys) => { for (const k of [].concat(keys)) delete data[k]; },
  });
  const calls = { sets: 0 };
  let rules = [];
  globalThis.chrome = {
    storage: { sync: area(sync), local: area({}), session: area({}) },
    i18n: { getUILanguage: () => "en" },
    runtime: { getManifest: () => ({ version: "1.0.0" }), getURL: (p) => `file:///${p}` },
    scripting: { getRegisteredContentScripts: async () => [], registerContentScripts: async () => {}, unregisterContentScripts: async () => {} },
    declarativeNetRequest: {
      updateEnabledRulesets: async () => { calls.sets++; },
      getDynamicRules: async () => rules,
      updateDynamicRules: async ({ removeRuleIds = [], addRules = [] }) => { rules = rules.filter((r) => !removeRuleIds.includes(r.id)).concat(addRules); },
    },
  };
  return { calls, rules: () => rules, sync, local: chrome.storage.local.data };
}
const settled = () => new Promise((r) => setTimeout(r, 20));
let copy = 0;
const load = () => import(`./adblock.js?copy=${++copy}`);

test("the lists are downloaded once a day, and an hour after a failure", async () => {
  const b = browser();
  let asked = 0, answer = { malware: null, phishing: null };
  globalThis.fetch = async (url) => {
    asked++;
    const text = url.includes("malware-hosts") ? answer.malware : answer.phishing === null ? null
      : url.endsWith(".manifest.txt") ? "phishing-domains-ACTIVE1.txt\n" : answer.phishing;
    return { ok: text !== null, status: 404, text: async () => text };
  };
  const { applyAdblock } = await load();
  await applyAdblock(); await settled();
  assert.equal(asked, 2);
  await applyAdblock(); await settled();
  assert.equal(asked, 2, "a failed download is not tried again at every start");
  answer = { malware: '["bad.example"]', phishing: "phish.example\n" };
  b.local.adblockDangerTried -= 61 * 60 * 1000;
  await applyAdblock(); await settled();
  assert.deepEqual(b.rules().flatMap((r) => r.condition.requestDomains).sort(), ["bad.example", "phish.example"]);
  // One list fails the next day: the other is renewed and the failed one keeps what it had.
  answer = { malware: '["worse.example"]', phishing: null };
  b.local.adblockDangerTried = b.local.adblockDangerChecked = 0;
  await applyAdblock(); await settled();
  assert.deepEqual(b.rules().flatMap((r) => r.condition.requestDomains).sort(), ["phish.example", "worse.example"]);
  // Off: the rules go away; on again: they come back at once.
  b.sync.adblockMalware = false;
  await applyAdblock(); await settled();
  assert.equal(b.rules().length, 0);
  b.sync.adblockMalware = true;
  await applyAdblock(); await settled();
  assert.deepEqual(b.rules().flatMap((r) => r.condition.requestDomains), ["worse.example"]);
});

test("the phishing list is put together from the parts its manifest names", async () => {
  const { phishingSites } = await load();
  const folder = "https://raw.githubusercontent.com/Phishing-Database/Phishing.Database/master/phishing-domains-ACTIVE/";
  const asked = [];
  const from = (files) => async (url) => {
    assert.ok(url.startsWith(folder), url);
    const name = url.slice(folder.length);
    asked.push(name);
    if (!(name in files)) throw new Error("404");
    return files[name];
  };
  const manifest = "phishing-domains-ACTIVE.manifest.txt", part = (n) => `phishing-domains-ACTIVE${n}.txt`;
  // A part named twice (as the real manifest does) is downloaded once; a line cut between two parts is whole again.
  const files = { [manifest]: `${part(1)}\n${part(1)}\r\n${part(2)}\n`, [part(1)]: "a.example\nb.exa", [part(2)]: "mple\nC.example\nnot a host\n" };
  assert.deepEqual(await phishingSites(from(files)), ["a.example", "b.example", "c.example"]);
  assert.deepEqual(asked, [manifest, part(1), part(2)]);
  // Half a list is no list, and only the list's own parts are ever downloaded.
  await assert.rejects(phishingSites(from({ [manifest]: files[manifest], [part(1)]: files[part(1)] })));
  await assert.rejects(phishingSites(from({ [manifest]: "../../other.txt\nhttps://evil.example/x.txt\n" })));
});

test("rules are set again only when a switch changed", async () => {
  const b = browser({ adblockMalware: false });
  const { applyAdblock, setSiteAllowed } = await load();
  await applyAdblock(); await applyAdblock();
  assert.equal(b.calls.sets, 1);
  await setSiteAllowed("example.com", true);
  await applyAdblock();
  assert.equal(b.calls.sets, 2);
  assert.deepEqual(b.rules().map((r) => r.condition.requestDomains), [["example.com"]]);
});

test("allowing ads on a site covers its other addresses, and blocking them again works from any of them", async () => {
  const b = browser({ adblockAllowed: ["example.com", "other.org"] });
  const { adsAllowed, setSiteAllowed, selectorsForPage } = await load();
  assert.equal(adsAllowed(["example.com"], "news.example.com"), true);
  assert.equal(adsAllowed(["example.com"], "notexample.com"), false);
  assert.deepEqual(await selectorsForPage("https://news.example.com/a"), []);
  await setSiteAllowed("news.example.com", false);
  assert.deepEqual(b.sync.adblockAllowed, ["other.org"]);
});

test("an exception in one list counts for the others", async () => {
  browser();
  globalThis.fetch = async (url) => ({
    json: async () => url.includes("cosmetic-ads") ? { generic: [".ad", ".promo"], sites: {}, exceptions: { "shop.example": [".promo"] } }
      : url.includes("cosmetic-annoyances") ? { generic: [".promo"], sites: { "shop.example": [".x"] }, exceptions: { "*": [".ad"] } }
      : { generic: [], sites: {}, exceptions: {} },
  });
  const { selectorsForPage } = await load();
  assert.deepEqual(await selectorsForPage("https://www.shop.example/"), [".x"]);
});

test("a download button is known by its words, not by the names of page layout", () => {
  const source = readFileSync(new URL("./content.js", import.meta.url), "utf8");
  const never = source.match(/const NEVER_NAMED = (\/.*\/);/)[1], named = source.match(/const named = (.*);/)[1];
  const refused = new Function("b", `const NEVER_NAMED = ${never}; const named = ${named}; return NEVER_NAMED.test(named(b));`);
  const button = (id, cls) => ({ id, getAttribute: () => cls });
  for (const c of ["btn border border-gray-200 rounded", "clearfix btn", "clear-both", "md:order-2 btn", "order-first", "btnDownload borderless"]) assert.equal(refused(button("", c)), false, c);
  for (const c of ["btnDeleteDownload", "cancel-download", "download clear", "order-button", "btnOrder", "upload-download", "pay", "unsubscribe"]) assert.equal(refused(button(c, "")), true, c);
});
