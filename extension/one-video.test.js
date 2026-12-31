// "Download this video" and the right-click menu hand over one video, never the profile, feed or playlist around it.
import assert from "node:assert/strict";
import test from "node:test";

const EXT = "abc";
const listeners = {};
const on = (name) => ({ addListener(fn) { listeners[name] = fn; } });
const nothing = async () => {};
let sent = [], pageAnswer = {}, notes = [], injected = [];
globalThis.chrome = {
  storage: { sync: { get: async () => ({}), set: nothing }, local: { set: nothing, get: async () => ({}) }, session: { get: async () => ({}), set: nothing, remove: nothing }, onChanged: on("storage") },
  i18n: { getUILanguage: () => "en" },
  contextMenus: { update: (id, o, done) => done(), create: (o, done) => done(), removeAll: (done) => done(), onClicked: on("menu") },
  runtime: {
    id: EXT, onInstalled: on("installed"), onStartup: on("startup"), getManifest: () => ({ version: "1.0.0" }), onMessage: on("message"),
    sendNativeMessage: async (host, m) => { sent.push(m); return m.type === "qualities" ? { ok: true, qualities: [{ height: 720, size: 5 }], soundSize: 1 } : { ok: true }; },
  },
  cookies: { getAll: async () => [] },
  action: { setBadgeText: nothing, setTitle: nothing, setBadgeBackgroundColor: nothing },
  downloads: { onCreated: on("created"), onDeterminingFilename: on("name"), onErased: on("erased") },
  webRequest: { onResponseStarted: on("response") },
  scripting: { executeScript: async () => injected },
  tabs: { onUpdated: on("updated"), onRemoved: on("removed"), sendMessage: async (id, m) => { if (m.type === "right-click-note") { notes.push(m.text); return {}; } return pageAnswer; } },
};
await import("./background.js?one-video");

const reset = () => { sent = []; notes = []; pageAnswer = {}; injected = []; };
const ask = (msg, url) => new Promise((respond) => listeners.message(msg, url ? { id: EXT, url, frameId: 0, tab: { id: 7, url } } : { id: EXT }, respond));
const menu = (info, id = "nexonic-download") => listeners.menu({ menuItemId: id, ...info }, { id: 7, url: info.pageUrl });
const PROFILE = "https://www.instagram.com/some.one/reels/";

test("the page button never hands over a profile, feed or playlist", async () => {
  for (const url of [PROFILE, "https://www.instagram.com/", "https://www.youtube.com/playlist?list=PLx", "https://www.tiktok.com/@a", "https://x.com/home"]) {
    reset();
    assert.deepEqual(await ask({ type: "send-link", url, site: true }, url), { ok: false }, url);
    assert.deepEqual(sent, [], url);
  }
});

test("the page button hands over the video itself", async () => {
  reset();
  assert.deepEqual(await ask({ type: "send-link", url: "https://www.instagram.com/reels/DAbc123xyz/", site: true }, PROFILE), { ok: true });
  assert.equal(sent[0].url, "https://www.instagram.com/reel/DAbc123xyz/");
  assert.equal(sent[0].gallery, true);
  assert.equal(sent[0].profile, undefined);
  reset();
  await ask({ type: "send-link", url: "https://www.youtube.com/watch?v=aqz-KE-bpKQ&list=PLx", site: true, maxHeight: 720 }, "https://www.youtube.com/watch?v=aqz-KE-bpKQ&list=PLx");
  assert.equal(sent[0].url, "https://www.youtube.com/watch?v=aqz-KE-bpKQ");
  assert.equal(sent[0].maxHeight, 720);
  assert.equal(sent[0].site, true);
});

test("sites without known paths keep working (SoundCloud and the like)", async () => {
  reset();
  assert.deepEqual(await ask({ type: "send-link", url: "https://soundcloud.com/a/song", site: true, audioOnly: true }), { ok: true });
  assert.equal(sent[0].url, "https://soundcloud.com/a/song");
});

test("right-click on a video in a profile: that video, or a note, never the profile", async () => {
  reset(); pageAnswer = { src: "", post: "https://www.instagram.com/reel/DAbc123xyz/" };
  await menu({ pageUrl: PROFILE, mediaType: "video" });
  assert.deepEqual(sent.map((m) => [m.url, m.profile]), [["https://www.instagram.com/reel/DAbc123xyz/", undefined]]);
  for (const id of ["nexonic-download", "nexonic-page-video", "nexonic-convert-mp3"]) {
    for (const answer of [{ src: "", post: "" }, {}]) {
      reset(); pageAnswer = answer;
      await menu({ pageUrl: PROFILE }, id);
      assert.deepEqual(sent, [], id);
      assert.equal(notes.length, 1, id);
    }
  }
});

test("right-click on a link: a post is saved as a post, a profile opens Profile Batch to choose", async () => {
  reset();
  await menu({ pageUrl: PROFILE, linkUrl: "https://www.instagram.com/p/DAbc123xyz/", srcUrl: "https://scontent.cdninstagram.com/a.jpg", mediaType: "image" });
  assert.deepEqual(sent.map((m) => [m.url, m.gallery]), [["https://www.instagram.com/p/DAbc123xyz/", true]]);
  reset();
  await menu({ pageUrl: "https://www.instagram.com/", linkUrl: "https://www.instagram.com/some.one/" });
  assert.deepEqual(sent.map((m) => [m.url, m.profile]), [["https://www.instagram.com/some.one/", true]]);
});

test("YouTube's sizes come from its player at once, other sites ask the app", async () => {
  const url = "https://www.youtube.com/watch?v=aqz-KE-bpKQ";
  reset(); injected = [{ result: [{ width: 1920, height: 1080, fps: 30, size: 900, bitrate: 1, type: "video/mp4; codecs=\"avc1\"" }, { size: 100, bitrate: 1, type: "audio/mp4; codecs=\"mp4a\"" }] }];
  assert.deepEqual(await ask({ type: "site-qualities", url }, url), { ok: true, qualities: [{ height: 1080, size: 1000 }], soundSize: 100 });
  assert.deepEqual(sent, []);
  reset();
  assert.deepEqual(await ask({ type: "site-qualities", url: "https://vimeo.com/76979871" }, "https://vimeo.com/76979871"), { ok: true, qualities: [{ height: 720, size: 5 }], soundSize: 1 });
  reset();
  assert.equal((await ask({ type: "site-qualities", url: "https://vimeo.com/76979871" }, "https://x.com/home")).ok, false, "only a page's own site");
  assert.deepEqual(sent, []);
});
