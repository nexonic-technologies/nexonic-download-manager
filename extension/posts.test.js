// Which one video a link stands for (posts.js): a profile, a feed or a playlist must never pass for a video.
import assert from "node:assert/strict";
import test from "node:test";
import "./posts.js";
import { playerSizes } from "./helpers.js";

const { postOf } = globalThis.nexonicPosts;

test("a profile, feed, playlist or search is not a video", () => {
  for (const url of [
    "https://www.instagram.com/", "https://www.instagram.com/someone/", "https://www.instagram.com/someone/reels/", "https://www.instagram.com/someone/tagged/",
    "https://www.instagram.com/reels/", "https://www.instagram.com/reels/audio/123456789/", "https://www.instagram.com/explore/", "https://www.instagram.com/stories/highlights/17900000000000000/",
    "https://www.youtube.com/", "https://www.youtube.com/@someone", "https://www.youtube.com/@someone/videos", "https://www.youtube.com/@someone/shorts",
    "https://www.youtube.com/playlist?list=PL123456789012", "https://www.youtube.com/results?search_query=x", "https://www.youtube.com/watch",
    "https://www.tiktok.com/", "https://www.tiktok.com/@someone", "https://www.tiktok.com/foryou", "https://www.tiktok.com/tag/cats",
    "https://x.com/home", "https://x.com/someone", "https://x.com/someone/media", "https://x.com/i/bookmarks",
    "https://www.facebook.com/", "https://www.facebook.com/someone", "https://www.facebook.com/someone/videos", "https://www.facebook.com/someone/reels/", "https://www.facebook.com/watch/", "https://www.facebook.com/reel/",
    "https://www.reddit.com/r/videos/", "https://www.reddit.com/user/someone/", "https://www.threads.com/@someone", "https://www.pinterest.com/someone/board/",
    "https://www.linkedin.com/feed/", "https://www.linkedin.com/in/someone/", "https://vimeo.com/someone", "https://www.dailymotion.com/someone",
    "https://www.twitch.tv/directory", "https://www.twitch.tv/someone/videos", "https://space.bilibili.com/12345", "https://rumble.com/c/someone",
    "https://example.com/watch?v=aqz-KE-bpKQ", "https://notinstagram.com/p/AbCdEfG/", "javascript:alert(1)", "", undefined, "https://",
  ]) assert.equal(postOf(url), "", String(url));
});

test("a video's own address, without the list or page it was opened from", () => {
  for (const [url, want] of [
    ["https://www.youtube.com/watch?v=aqz-KE-bpKQ&list=PLabc&index=4&t=30s", "https://www.youtube.com/watch?v=aqz-KE-bpKQ"],
    ["https://youtu.be/aqz-KE-bpKQ?si=x", "https://www.youtube.com/watch?v=aqz-KE-bpKQ"],
    ["https://m.youtube.com/shorts/aqz-KE-bpKQ", "https://www.youtube.com/watch?v=aqz-KE-bpKQ"],
    ["https://www.youtube-nocookie.com/embed/aqz-KE-bpKQ?rel=0", "https://www.youtube.com/watch?v=aqz-KE-bpKQ"],
    ["https://www.instagram.com/reels/DAbc_1-xYz/", "https://www.instagram.com/reel/DAbc_1-xYz/"],
    ["https://www.instagram.com/some.one/reel/DAbc_1-xYz/?igsh=1", "https://www.instagram.com/reel/DAbc_1-xYz/"],
    ["https://www.instagram.com/p/DAbc_1-xYz/liked_by/", "https://www.instagram.com/p/DAbc_1-xYz/"],
    ["https://www.instagram.com/stories/some.one/3412345678901234567/", "https://www.instagram.com/stories/some.one/3412345678901234567/"],
    ["https://web.facebook.com/reel/1234567890?s=x", "https://www.facebook.com/reel/1234567890/"],
    ["https://www.facebook.com/watch/?v=1234567890&ref=sharing", "https://www.facebook.com/watch/?v=1234567890"],
    ["https://www.facebook.com/somepage/videos/some-title/1234567890/?__tn__=x", "https://www.facebook.com/somepage/videos/some-title/1234567890/"],
    ["https://www.facebook.com/plugins/video.php?href=https%3A%2F%2Fwww.facebook.com%2Fp%2Fvideos%2F1234567890%2F&show_text=0", "https://www.facebook.com/p/videos/1234567890/"],
    ["https://twitter.com/someone/status/1234567890123/photo/1", "https://x.com/someone/status/1234567890123"],
    ["https://x.com/someone/status/1234567890123/video/2", "https://x.com/someone/status/1234567890123/video/2"],
    ["https://platform.twitter.com/embed/Tweet.html?id=1234567890123", "https://x.com/i/status/1234567890123"],
    ["https://www.tiktok.com/@some.one/video/7412345678901234567?is_from_webapp=1", "https://www.tiktok.com/@some.one/video/7412345678901234567"],
    ["https://www.tiktok.com/embed/v2/7412345678901234567", "https://www.tiktok.com/@_/video/7412345678901234567"],
    ["https://vimeo.com/76979871#t=1", "https://vimeo.com/76979871"],
    ["https://player.vimeo.com/video/76979871?h=8272103f6e", "https://player.vimeo.com/video/76979871?h=8272103f6e"],
    ["https://vimeo.com/channels/staffpicks/76979871", "https://vimeo.com/channels/staffpicks/76979871"],
    ["https://www.reddit.com/r/videos/comments/1abcd2/some_title/", "https://www.reddit.com/r/videos/comments/1abcd2/some_title/"],
    ["https://www.twitch.tv/someone", "https://www.twitch.tv/someone"],
    ["https://www.twitch.tv/videos/123456", "https://www.twitch.tv/videos/123456"],
    ["https://player.twitch.tv/?channel=someone&parent=e.com", "https://www.twitch.tv/someone"],
    ["https://www.threads.com/@some.one/post/DAbc123", "https://www.threads.com/@some.one/post/DAbc123"],
    ["https://rumble.com/v4abcd-a-title.html", "https://rumble.com/v4abcd-a-title.html"],
  ]) assert.equal(postOf(url), want, url);
});

test("a video's own address stays the same when it is asked again", () => {
  for (const url of ["https://youtu.be/aqz-KE-bpKQ", "https://www.instagram.com/reels/DAbc_1-xYz/", "https://x.com/a/status/1234567890123/video/2", "https://www.facebook.com/a/posts/pfbid02abcDEF"]) {
    assert.equal(postOf(postOf(url)), postOf(url)); assert.notEqual(postOf(url), "");
  }
});

test("the sizes and file sizes come from the format the app will take", () => {
  const f = (width, height, fps, size, type) => ({ width, height, fps, size, bitrate: size / 100, type });
  const r = playerSizes([
    f(3840, 2160, 60, 1000, 'video/webm; codecs="vp9"'), f(1920, 1080, 30, 500, 'video/mp4; codecs="avc1.6"'), f(1920, 1080, 60, 300, 'video/mp4; codecs="avc1.6"'),
    f(1920, 1080, 60, 400, 'video/webm; codecs="vp9"'), f(608, 1080, 30, 90, 'video/mp4; codecs="avc1.6"'), f(80, 45, 1, 5, "video/mp4"),
    { size: 20, bitrate: 128, type: 'audio/mp4; codecs="mp4a.40.2"' }, { size: 50, bitrate: 160, type: 'audio/webm; codecs="opus"' },
  ]);
  assert.deepEqual(r, { soundSize: 20, qualities: [{ height: 2160, size: 1020 }, { height: 1080, size: 320 }, { height: 608, size: 110 }] });
  for (const bad of [null, undefined, "x", [null, 1, {}, { type: "video/mp4" }]]) assert.deepEqual(playerSizes(bad).qualities, []);
});
