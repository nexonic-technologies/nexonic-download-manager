import assert from "node:assert/strict";
import test from "node:test";

for (const accepted of [false, true]) {
  test(`duplicate browser downloads wait for the native handoff (${accepted ? "accepted" : "rejected"})`, async () => {
    const event = { addListener() {} };
    const actions = [];
    const record = (action) => async (id) => actions.push([action, id.id ?? id]);
    const actionsFor = (action) => actions.filter(([name]) => name === action).map(([, id]) => id);
    let onCreated;
    let onDeterminingFilename;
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
        onDeterminingFilename: { addListener(fn) { onDeterminingFilename = fn; } },
        onErased: event,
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
      // Chrome asks for the filename while the app is still deciding: the step is held, so no "Save As" dialog
      // opens next to the app's own window.
      for (const id of [1, 2]) {
        assert.equal(onDeterminingFilename({ ...item, id }, () => actions.push(["suggest", id])), true);
      }
      answer({ ok: accepted });
      await Promise.all([first, second]);

      assert.equal(handoffs, 1);
      // Accepted: the browser copies are dropped without ever releasing the filename step. Rejected: the step is
      // released (the "Save As" dialog may now open) and the downloads resume.
      assert.deepEqual(actionsFor("suggest"), accepted ? [] : [1, 2]);
      assert.deepEqual(actionsFor("resume"), accepted ? [] : [1, 2]);
      assert.deepEqual(actionsFor("cancel"), accepted ? [1, 2] : []);
      assert.deepEqual(actionsFor("erase"), accepted ? [1, 2] : []);
    } finally {
      answer({ ok: false });
      delete globalThis.chrome;
    }
  });
}

test("a download the app does not take over releases its filename step", async () => {
  const event = { addListener() {} };
  const actions = [];
  const record = (action) => async (id) => actions.push([action, id.id ?? id]);
  let onCreated;
  let onDeterminingFilename;
  const nothing = async () => {};
  globalThis.chrome = {
    storage: { sync: { get: async () => ({}) }, local: { set: nothing, get: async () => ({}) }, session: { get: async () => ({}) }, onChanged: event },
    i18n: { getUILanguage: () => "en" },
    contextMenus: { update: (id, o, done) => done(), create: (o, done) => done(), removeAll: (done) => done(), onClicked: event },
    runtime: { onInstalled: event, onStartup: event, getManifest: () => ({ version: "1.0.0" }), onMessage: event, sendNativeMessage: async () => ({ ok: true }) },
    cookies: { getAll: async () => [] },
    action: { setBadgeText: nothing },
    downloads: {
      onCreated: { addListener(fn) { onCreated = fn; } },
      onDeterminingFilename: { addListener(fn) { onDeterminingFilename = fn; } },
      onErased: event,
      pause: record("pause"), cancel: record("cancel"), erase: record("erase"), resume: record("resume"),
    },
    webRequest: { onResponseStarted: event },
    tabs: { onUpdated: event, onRemoved: event },
  };
  try {
    await import("./background.js?small=1");
    // Under the 1 MB minimum, so the browser keeps it. The filename step arrives first and is held only until
    // that is decided, then released so Chrome's own dialog can open.
    const item = { id: 7, url: "https://example.test/small.zip", filename: "small.zip", totalBytes: 1000 };
    assert.equal(onDeterminingFilename(item, () => actions.push(["suggest", 7])), true);
    await onCreated(item);
    assert.deepEqual(actions, [["suggest", 7]]);
    // A filename step after the decision is answered at once, never held.
    assert.equal(onDeterminingFilename(item, () => actions.push(["suggest", 7])), false);
    assert.deepEqual(actions, [["suggest", 7], ["suggest", 7]]);
  } finally {
    delete globalThis.chrome;
  }
});

test("another extension's download stays in the browser, unless its site is known to spread malware", async () => {
  const event = { addListener() {} };
  const actions = [];
  const record = (action) => async (id) => actions.push([action, id.id ?? id]);
  let onCreated;
  const nothing = async () => {};
  const realFetch = globalThis.fetch;
  globalThis.fetch = async () => ({ ok: true, json: async () => ["evil.test"] });
  globalThis.chrome = {
    storage: { sync: { get: async () => ({}) }, local: { set: nothing, get: async () => ({}) }, session: { get: async () => ({}) }, onChanged: event },
    i18n: { getUILanguage: () => "en" },
    contextMenus: { update: (id, o, done) => done(), create: (o, done) => done(), removeAll: (done) => done(), onClicked: event },
    runtime: { onInstalled: event, onStartup: event, getManifest: () => ({ version: "1.0.0" }), getURL: (p) => p, onMessage: event, sendNativeMessage: async () => ({ ok: true }) },
    cookies: { getAll: async () => [] },
    action: { setBadgeText: nothing, setBadgeBackgroundColor: nothing },
    downloads: {
      onCreated: { addListener(fn) { onCreated = fn; } }, onDeterminingFilename: event, onErased: event,
      pause: record("pause"), cancel: record("cancel"), erase: record("erase"), resume: record("resume"),
    },
    webRequest: { onResponseStarted: event },
    tabs: { onUpdated: event, onRemoved: event },
  };
  try {
    await import("./background.js?other-extension=1");
    const item = { byExtensionId: "abc", filename: "file.zip", totalBytes: 2e8 };
    await onCreated({ ...item, id: 8, url: "https://example.test/file.zip" });
    assert.deepEqual(actions, []);
    await onCreated({ ...item, id: 9, url: "https://cdn.evil.test/file.zip" });
    assert.deepEqual(actions, [["cancel", 9], ["erase", 9]]);
  } finally {
    globalThis.fetch = realFetch;
    delete globalThis.chrome;
  }
});
