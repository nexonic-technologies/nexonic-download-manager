import { test } from "node:test";
import assert from "node:assert/strict";
import { parseLine, hostOf, parseList } from "../src/parse.js";

test("network filters: hosts, options, exceptions", () => {
  const r = parseLine("||ads.example.com^$third-party,script,domain=news.test|~shop.news.test");
  assert.equal(r.kind, "network"); assert.equal(hostOf(r.pattern), "ads.example.com");
  assert.deepEqual(r.types, ["script"]); assert.equal(r.thirdParty, true);
  assert.deepEqual(r.domains, ["news.test"]); assert.deepEqual(r.notDomains, ["shop.news.test"]);
  const a = parseLine("@@||cdn.example.com^$image");
  assert.equal(a.allow, true); assert.deepEqual(a.types, ["image"]);
  assert.equal(parseLine("@@||good.test^$document").document, true);
  assert.equal(parseLine("/banner/*/ad.$image,~third-party").thirdParty, false);
});

test("cosmetic filters and what is skipped", () => {
  const c = parseLine("news.test,~m.news.test##.ad-box");
  assert.deepEqual([c.kind, c.selector, c.domains, c.notDomains], ["cosmetic", ".ad-box", ["news.test"], ["m.news.test"]]);
  assert.equal(parseLine("##.sponsored").domains.length, 0);
  assert.equal(parseLine("news.test#@#.ad-box").allow, true);
  for (const l of ["news.test#?#div:-abp-has(.ad)", "news.test#$#abort-on-property-read x", "||x.test^$csp=script-src 'none'", "||x.test^$rewrite=abp-resource:blank-js"]) assert.equal(parseLine(l).kind, "unsupported", l);
  for (const l of ["! comment", "[Adblock Plus 2.0]", ""]) assert.equal(parseLine(l).kind, "comment");
});

test("hostOf only accepts plain host rules", () => {
  assert.equal(hostOf("||tracker.test^"), "tracker.test");
  assert.equal(hostOf("||tracker.test/path"), null);
  assert.equal(hostOf("||*.tracker.test^"), null);
  assert.equal(hostOf("tracker.test"), null);
});

test("parseList counts", () => {
  const r = parseList("[Adblock Plus 2.0]\n! x\n||a.test^\n##.ad\nx.test#?#y\n");
  assert.equal(r.network.length, 1); assert.equal(r.cosmetic.length, 1); assert.equal(r.unsupported, 1);
});
