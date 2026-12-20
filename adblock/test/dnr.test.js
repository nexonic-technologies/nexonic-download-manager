import { test } from "node:test";
import assert from "node:assert/strict";
import { parseList } from "../src/parse.js";
import { toDnr, trackingRule, validDomain } from "../src/dnr.js";

const build = (txt, o) => toDnr(parseList(txt).network, o);

test("host filters with the same options are packed into one rule", () => {
  const { rules, stats } = build("||a.test^\n||b.test^\n||c.test^$third-party\n||d.test^$third-party\n");
  assert.equal(rules.length, 2); assert.equal(stats.packed, 2); assert.equal(stats.filters, 4);
  const plain = rules.find((r) => !r.condition.domainType);
  assert.deepEqual(plain.condition.requestDomains, ["a.test", "b.test"]);
  assert.equal(rules.find((r) => r.condition.domainType).condition.domainType, "thirdParty");
  assert.deepEqual(rules.map((r) => r.id), [1, 2]);
});

test("patterns, exceptions, priorities and types", () => {
  const { rules } = build("/ads/banner.$image\n@@||cdn.test^$script\n||evil.test^$important\n@@||site.test^$document\n");
  const by = (t) => rules.filter((r) => r.action.type === t);
  assert.equal(by("block").find((r) => r.condition.urlFilter).condition.resourceTypes[0], "image");
  assert.ok(by("allow")[0].priority > by("block").find((r) => r.condition.urlFilter).priority, "exceptions beat blocks");
  assert.ok(by("block").find((r) => r.condition.requestDomains?.includes("evil.test")).priority > by("allow")[0].priority, "important beats exceptions");
  assert.deepEqual(by("allowAllRequests")[0].condition.requestDomains, ["site.test"]);
});

test("rules the browser cannot express are skipped, never widened", () => {
  const { rules, stats } = build("||ad.test^$domain=example.*\n/^https?:\\/\\/x/\n||*bad^\n");
  assert.equal(rules.length, 0); assert.equal(stats.skipped, 3);
  assert.equal(validDomain("example.*"), false); assert.equal(validDomain("news.example.co.uk"), true);
});

test("budget keeps exceptions first and reports what was dropped", () => {
  const { rules, stats } = build("/a1.\n/a2.\n@@/keep.\n", { maxRules: 2 });
  assert.equal(stats.dropped, 1); assert.ok(rules.some((r) => r.action.type === "allow"));
});

test("tracking rule removes known parameters from page addresses", () => {
  const r = trackingRule(9);
  assert.equal(r.action.type, "redirect"); assert.ok(r.action.redirect.transform.queryTransform.removeParams.includes("fbclid"));
  assert.deepEqual(r.condition.resourceTypes, ["main_frame"]);
});
