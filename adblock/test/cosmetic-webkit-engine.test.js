import { test } from "node:test";
import assert from "node:assert/strict";
import { parseList } from "../src/parse.js";
import { toCosmetic, selectorsFor } from "../src/cosmetic.js";
import { toWebkit, urlRegex } from "../src/webkit.js";
import { toEngine } from "../src/engine.js";

const list = parseList("##.ad\n##.promo\nnews.test##.side-ad\nnews.test#@#.promo\n~shop.test##.banner\n||ads.test^\n@@||ads.test/ok^\n/track/*.js$script,third-party\n");

test("element hiding per site with exceptions", () => {
  const c = toCosmetic(list.cosmetic);
  assert.deepEqual(selectorsFor("www.news.test", c).sort(), [".ad", ".banner", ".side-ad"]);
  assert.ok(!selectorsFor("shop.test", c).includes(".banner"));
  assert.ok(selectorsFor("other.test", c).includes(".promo"));
});

test("WebKit url filters and rule order", () => {
  assert.equal(urlRegex("||ads.test^"), "^[a-z][a-z0-9.+-]*://([^/:@]+\\.)?ads\\.test(:[0-9]+)?/");
  assert.equal(urlRegex("/track/*.js"), "/track/.*\\.js");
  assert.ok(new RegExp(urlRegex("||ads.test^")).test("https://cdn.ads.test/x.js"));
  assert.ok(!new RegExp(urlRegex("||ads.test^")).test("https://badads.test/x.js"));
  const rules = toWebkit(list.network, toCosmetic(list.cosmetic));
  const types = rules.map((r) => r.action.type);
  assert.ok(types.lastIndexOf("block") < types.indexOf("css-display-none"));
  assert.ok(types.indexOf("ignore-previous-rules") > types.lastIndexOf("css-display-none"));
  const t = rules.find((r) => r.trigger["url-filter"] === "/track/.*\\.js").trigger;
  assert.deepEqual([t["resource-type"], t["load-type"]], [["script"], ["third-party"]]);
});

test("engine file: host sets and kept patterns", () => {
  const e = toEngine(list.network, toCosmetic(list.cosmetic));
  assert.deepEqual(e.hosts.block, ["ads.test"]);
  assert.equal(e.patterns.length, 2);
  assert.deepEqual(e.patterns.find((p) => p.a), { p: "||ads.test/ok^", a: 1 });
});

test("WebKit patterns never contain alternation", () => {
  assert.equal(urlRegex("/addyn|*;adtech;"), null);
});

test("WebKit host rules don't match a trusted name placed before @ (user info)", () => {
  const re = new RegExp(urlRegex("||trusted.test^"));
  assert.equal(re.test("https://trusted.test/a"), true);
  assert.equal(re.test("https://cdn.trusted.test:8443/a"), true);
  assert.equal(re.test("https://trusted.test:80@tracker.example/a"), false);
  assert.equal(re.test("https://x@trusted.test.evil.example/a"), false);
});
