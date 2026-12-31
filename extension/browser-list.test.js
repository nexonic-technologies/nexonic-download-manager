// The browser's own download list stays closed while the app takes downloads over, and opens for those the browser keeps.
import assert from "node:assert/strict";
import test from "node:test";

const listeners = {};
const on = (name) => ({ addListener(fn) { listeners[name] = fn; } });
const nothing = async () => {};
const tick = async () => { for (let i = 0; i < 30; i++) await new Promise(setImmediate); };

async function start(name, { app = { ok: true }, sync = {} } = {}) {
  const shown = [], session = {};
  let running = [];
  globalThis.chrome = {
    storage: { sync: { get: async () => sync, set: nothing }, local: { set: nothing, get: async () => ({}) }, session: { get: async () => session, set: async (o) => Object.assign(session, o), remove: nothing }, onChanged: { addListener(fn) { (listeners.storage ||= []).push(fn); } } },
    i18n: { getUILanguage: () => "en" },
    contextMenus: { update: (id, o, done) => done(), create: (o, done) => done(), removeAll: (done) => done(), onClicked: on("menu") },
    runtime: { id: "x", onInstalled: on("i"), onStartup: on("s"), getManifest: () => ({ version: "1.0.0" }), onMessage: on("m"), sendNativeMessage: async (h, m) => { if (!app) throw new Error("no host"); return m.type === "ping" ? { ok: true } : app; } },
    cookies: { getAll: async () => [] },
    action: { setBadgeText: async ({ text }) => { shown.badge = text; }, setTitle: nothing, setBadgeBackgroundColor: nothing },
    downloads: {
      onCreated: on("created"), onDeterminingFilename: on("name"), onErased: on("erased"), onChanged: on("changed"),
      pause: nothing, resume: nothing, cancel: nothing, erase: nothing, search: async () => running, setUiOptions: async ({ enabled }) => { shown.push(enabled); },
    },
    webRequest: { onResponseStarted: on("w") }, tabs: { onUpdated: on("u"), onRemoved: on("r") },
  };
  await import(`./background.js?list=${name}`);
  await tick();
  return { shown, setRunning: (list) => { running = list; } };
}
const item = { id: 1, url: "https://example.test/a.zip", filename: "a.zip", totalBytes: 50_000_000, state: "in_progress" };

test("closed before the first download, and it stays closed when the app takes it", async () => {
  const { shown } = await start("taken");
  assert.deepEqual(shown, [false]);
  await listeners.created(item); await tick();
  assert.deepEqual([...shown], [false]);
});

test("opens when the app leaves the download to the browser, without saying the app is missing", async () => {
  const { shown } = await start("kept", { app: { ok: false, keep: true } });
  await listeners.created(item); await tick();
  assert.deepEqual([...shown], [false, true]);
  assert.notEqual(shown.badge, "!");
});

test("opens for downloads that never go to the app", async () => {
  for (const [name, d] of [["blob", { ...item, url: "blob:https://example.test/1" }], ["small", { ...item, totalBytes: 1000 }], ["other", { ...item, byExtensionId: "y" }]]) {
    const { shown } = await start(name);
    await listeners.created(d); await tick();
    assert.deepEqual([...shown], [false, true], name);
  }
});

test("never closed without the app, or while taking over is switched off", async () => {
  assert.deepEqual([...(await start("none", { app: null })).shown], [true]);
  assert.deepEqual([...(await start("off", { sync: { enabled: false } })).shown], [true]);
  assert.deepEqual([...(await start("paused", { sync: { pausedUntil: Date.now() + 60000 } })).shown], [true]);
});

test("the app gets time to check the link and to start before the browser goes ahead", async () => {
  const { shown } = await start("slow");
  const waits = [], real = globalThis.setTimeout;
  globalThis.setTimeout = (fn, ms, ...a) => { waits.push(ms); return real(fn, ms, ...a); };
  try { await listeners.created(item); } finally { globalThis.setTimeout = real; }
  assert.ok(waits.includes(16000) && waits.includes(20000), `${waits}`); // the answer is due before the hold ends
  assert.deepEqual([...shown], [false]);
});
