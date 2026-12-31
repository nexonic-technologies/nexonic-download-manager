import { test } from "node:test";
import assert from "node:assert/strict";
import { blockedSites, changedTooMuch, knownHosts } from "../check.mjs";

test("well-known sites are found in a host list, their look-alikes are not", () => {
  assert.deepEqual(knownHosts(["evil.test", "github.com", "www.google.com", "google.com.evil.test", "ads.google.com"]), ["github.com", "www.google.com"]);
});

test("a rule that blocks a whole well-known site is found", () => {
  const block = (condition) => ({ action: { type: "block" }, condition });
  assert.deepEqual(blockedSites([block({ requestDomains: ["ads.test", "wikipedia.org"] })]), ["wikipedia.org"]);
  assert.deepEqual(blockedSites([block({ urlFilter: "||paypal.com^", resourceTypes: ["main_frame"] })]), ["paypal.com"]);
});

test("ordinary ad rules on well-known sites are fine", () => {
  const block = (condition) => ({ action: { type: "block" }, condition });
  assert.deepEqual(blockedSites([
    block({ requestDomains: ["facebook.com"], domainType: "thirdParty" }),
    block({ requestDomains: ["google.com"], initiatorDomains: ["news.test"] }),
    block({ urlFilter: "||google.com/ads/" }),
    block({ requestDomains: ["reddit.com"], resourceTypes: ["ping"] }),
    { action: { type: "allow" }, condition: { requestDomains: ["youtube.com"] } },
  ]), []);
});

test("a cut-off or exploded list is found, a normal week is not", () => {
  assert.equal(changedTooMuch(1_600_000, 1_640_000), false);
  assert.equal(changedTooMuch(1_600_000, 900_000), true);
  assert.equal(changedTooMuch(1_600_000, 2), true);
  assert.equal(changedTooMuch(1_600_000, 0), true);
  assert.equal(changedTooMuch(48_000, 70_000, true), false);
  assert.equal(changedTooMuch(48_000, 5_000, true), true);
  assert.equal(changedTooMuch(0, 5_000), false);
});
