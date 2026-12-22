import assert from "node:assert/strict";
import test from "node:test";

for (const accepted of [false, true]) {
  test(`duplicate browser downloads wait for the native handoff (${accepted ? "accepted" : "rejected"})`, async () => {
    const event = { addListener() {} };
    const actions = [];
    const record = (action) => async (id) => actions.push([action, id.id ?? id]);
    const actionsFor = (action) => actions.filter(([name]) => name === action).map(([, id]) => id);
    let onCreated;
    let handoffs = 0;
    let answer;
    let nativeStarted;
    const reply = new Promise((resolve) => { answer = resolve; });
    const started = new Promise((resolve) => { nativeStarted = resolve; });
    const nothing = async () => {};
    globalThis.chrome = {
      storage: { sync: { get: async () => ({}) }, local: { set: nothing, get: async () => ({}) }, session: { get: async () => ({}) }, onChanged: event },
      i18n: { getUILanguage: () => "en" },
      contextMenus: { update: (id, o, done) => done(), create: (o, done) => done(), removeAll: (done) => done(), onClicked: event },
      runtime: { onInstalled: event, onStartup: event, getManifest: () => ({ version: "1.0.0" }), onMessage: event, sendNativeMessage() { handoffs++; nativeStarted(); return reply; } },
      cookies: { getAll: async () => [] },
      action: { setBadgeText: async () => { throw Error("toolbar unavailable"); } },
      downloads: {
        onCreated: { addListener(fn) { onCreated = fn; } },
        pause: record("pause"), cancel: record("cancel"), erase: record("erase"), resume: record("resume"),
      },
      webRequest: { onResponseStarted: event },
      tabs: { onUpdated: event, onRemoved: event },
    };
    try {
      await import(`./background.js?accepted=${accepted}`);
      const item = { url: "https://example.test/archive.zip", filename: "archive.zip", totalBytes: 50_000_000 };
      const first = onCreated({ ...item, id: 1 });
      await started;
      const second = onCreated({ ...item, id: 2 });
      await new Promise(setImmediate);
      assert.deepEqual(actions, [["pause", 1], ["pause", 2]]);
      answer({ ok: accepted });
      await Promise.all([first, second]);

      assert.equal(handoffs, 1);
      assert.deepEqual(actionsFor("resume"), accepted ? [] : [1, 2]);
      assert.deepEqual(actionsFor("cancel"), accepted ? [1, 2] : []);
      assert.deepEqual(actionsFor("erase"), accepted ? [1, 2] : []);
    } finally {
      answer({ ok: false });
      delete globalThis.chrome;
    }
  });
}
