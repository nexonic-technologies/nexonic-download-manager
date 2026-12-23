import assert from "node:assert/strict";
import test from "node:test";

test("many links go through one connection, and the app is told which is the last", async () => {
  const event = { addListener() {} }, nothing = async () => {};
  let onMessage, connections = 0, single = 0;
  const posted = [];
  const badges = [];
  globalThis.fetch = async () => ({ ok: false, json: async () => [] });
  globalThis.chrome = {
    storage: { sync: { get: nothing }, local: { set: nothing, get: async () => ({}), remove: nothing }, session: { get: async () => ({}), set: nothing }, onChanged: event },
    i18n: { getUILanguage: () => "en" },
    contextMenus: { update: (id, o, done) => done(), create: (o, done) => done(), removeAll: (done) => done(), onClicked: event },
    runtime: {
      id: "me", onInstalled: event, onStartup: event, getURL: (p) => p, getManifest: () => ({ version: "1.0.0" }),
      onMessage: { addListener(fn) { onMessage = fn; } },
      sendNativeMessage: async () => { single++; return { ok: true }; },
      connectNative() {
        connections++;
        let hear;
        return {
          onMessage: { addListener(fn) { hear = fn; } }, onDisconnect: event, disconnect() {},
          postMessage(m) { posted.push(m); setImmediate(() => hear({ ok: !m.url.endsWith("/2") })); },
        };
      },
    },
    cookies: { getAll: async () => [] },
    action: { setBadgeText: async (b) => { badges.push(b); }, setBadgeBackgroundColor: nothing, setTitle: nothing },
    downloads: { onCreated: event },
    webRequest: { onResponseStarted: event },
    tabs: { onUpdated: event, onRemoved: event },
  };
  chrome.storage.sync.get = async () => ({});
  await import("./background.js?many");
  const ask = (msg) => new Promise((resolve) => onMessage(msg, { id: "me" }, resolve));

  const r = await ask({ type: "send-links", later: true, urls: ["https://a.test/1", "javascript:alert(1)", "https://a.test/2", "https://a.test/3"] });
  assert.deepEqual(r, { ok: true, sent: 2 });
  assert.equal(connections, 1);
  assert.equal(single, 0);
  assert.deepEqual(posted.map((m) => [m.type, m.url, m.more, m.later]), [
    ["download", "https://a.test/1", true, true], ["download", "https://a.test/2", true, true], ["download", "https://a.test/3", false, true]]);

  assert.deepEqual(await ask({ type: "send-links", urls: ["https://a.test/1"] }), { ok: true, sent: 1 });
  assert.equal(connections, 1);
  assert.equal(single, 1);
});
