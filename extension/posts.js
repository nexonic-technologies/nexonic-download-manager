// Which one video a link, a page or a player on a video site stands for. Loaded before content.js on every page and
// imported by background.js, so both judge a link the same way. A profile, channel, playlist or feed is never a video:
// asking for one of those would save everything on it.
(() => {
  const at = (u, ...hosts) => hosts.some((h) => u.hostname === h || u.hostname.endsWith(`.${h}`));
  const YOUTUBE_ID = /^[\w-]{11}$/;

  function youtube(u) {
    const p = u.pathname.split("/").filter(Boolean);
    const id = at(u, "youtu.be") ? p[0] : p[0] === "watch" || p[0] === "watch_popup" ? u.searchParams.get("v")
      : ["shorts", "live", "embed", "v", "e"].includes(p[0]) ? p[1] : "";
    // Only the video: a list= (playlist, mix) in the link would bring the rest of the list with it.
    return YOUTUBE_ID.test(id || "") ? `https://www.youtube.com/watch?v=${id}` : "";
  }

  function instagram(u) {
    const m = u.pathname.match(/^\/(?:[^/]+\/)?(p|reel|reels|tv)\/([\w-]{5,})(?:\/|$)/);
    if (m && m[2] !== "audio") return `https://www.instagram.com/${m[1] === "p" ? "p" : "reel"}/${m[2]}/`;
    const s = u.pathname.match(/^\/stories\/([\w.]+)\/(\d{6,})(?:\/|$)/);
    return s && s[1] !== "highlights" ? `https://www.instagram.com/stories/${s[1]}/${s[2]}/` : "";
  }

  function facebook(u) {
    if (at(u, "fb.watch")) return /^\/[\w-]{4,}\/?$/.test(u.pathname) ? u.href : "";
    if (/^\/plugins\/(video|post)\.php$/.test(u.pathname)) {  // a video embedded on another site
      const inner = parse(u.searchParams.get("href"));
      return inner && at(inner, "facebook.com", "fb.watch") && !inner.pathname.startsWith("/plugins/") ? facebook(inner) : "";
    }
    const v = u.searchParams.get("v");
    if (/^\/(watch(\/live)?\/?|video\.php|video\/embed\/?)$/.test(u.pathname)) return /^\d{6,}$/.test(v || u.searchParams.get("video_id") || "") ? `https://www.facebook.com/watch/?v=${v || u.searchParams.get("video_id")}` : "";
    const m = u.pathname.match(/^\/reel\/(\d{6,})/);
    if (m) return `https://www.facebook.com/reel/${m[1]}/`;
    if (/^\/(?:[^/]+\/)?videos\/(?:[^/]+\/)?\d{6,}(?:\/|$)/.test(u.pathname) || /^\/(?:groups\/)?[^/]+\/(?:posts|permalink)\/(?:[^/]+\/)?[\w]{6,}(?:\/|$)/.test(u.pathname)
      || /^\/share\/[rvp]\/[\w-]+/.test(u.pathname)) return `https://www.facebook.com${u.pathname}`;
    const story = u.searchParams.get("story_fbid"), id = u.searchParams.get("id");
    return /^\/(story|permalink)\.php$/.test(u.pathname) && story && id
      ? `https://www.facebook.com${u.pathname}?story_fbid=${encodeURIComponent(story)}&id=${encodeURIComponent(id)}` : "";
  }

  function x(u) {
    if (/^\/embed\/tweet\.html$/i.test(u.pathname) && /^\d{5,}$/.test(u.searchParams.get("id") || "")) return `https://x.com/i/status/${u.searchParams.get("id")}`;
    const m = u.pathname.match(/^\/(?:i\/web|i|\w{1,15})\/status(?:es)?\/(\d{5,})(?:\/video\/(\d))?(?:\/|$)/);
    if (m) {
      const user = u.pathname.split("/")[1];
      return `https://x.com/${user}/status/${m[1]}${m[2] ? `/video/${m[2]}` : ""}`;
    }
    return /^\/i\/broadcasts\/\w+/.test(u.pathname) ? `https://x.com${u.pathname}` : "";
  }

  function tiktok(u) {
    const m = u.pathname.match(/^\/@([\w.-]*)\/(video|photo)\/(\d{8,})/);
    if (m) return `https://www.tiktok.com/@${m[1] || "_"}/${m[2]}/${m[3]}`;
    const e = u.pathname.match(/^\/(?:embed(?:\/v\d)?|player\/v\d)\/(\d{8,})/);
    if (e) return `https://www.tiktok.com/@_/video/${e[1]}`;
    return /^\/t\/\w+/.test(u.pathname) || (/^(vm|vt)\.tiktok\.com$/.test(u.hostname) && u.pathname.length > 4) ? u.origin + u.pathname : "";
  }

  // The rest: the paths that are one video, on each site.
  const PATHS = [
    [["vimeo.com"], /^\/(?:video\/|(?:channels|groups|showcase|album|ondemand)\/(?:[^/]+\/)+?)?\d{5,}(?:\/|$)/],
    [["dailymotion.com"], /^\/(?:embed\/)?video\/\w+/],
    [["reddit.com"], /^\/(?:(?:r|user|u)\/[^/]+\/)?comments\/\w+|^\/r\/[^/]+\/s\/\w+/],
    [["redd.it"], /^\/\w{4,}/],
    [["linkedin.com"], /^\/(?:posts|feed\/update|embed\/feed\/update)\/[^/]+/],
    [["pinterest.com"], /^\/pin\/[\w-]+/],
    [["threads.net", "threads.com"], /^\/@[\w.]+\/post\/[\w-]+/],
    [["bilibili.com"], /^\/(?:video|bangumi\/play)\/\w+/],
    [["rumble.com"], /^\/(?:v[\w]+-|embed\/\w+)/],
    [["streamable.com"], /^\/(?:[eo]\/)?[a-z0-9]{4,8}\/?$/],
  ];

  function parse(href) {
    try {
      const u = new URL(href);
      return /^https?:$/.test(u.protocol) ? u : null;
    } catch (_) { return null; }
  }

  /** The address of the one video (or post) a link on a video site stands for; "" for profiles, feeds, playlists … */
  function postOf(href) {
    const u = parse(href);
    if (!u) return "";
    u.hash = "";
    if (at(u, "youtube.com", "youtu.be", "youtube-nocookie.com")) return youtube(u);
    if (at(u, "instagram.com")) return instagram(u);
    if (at(u, "facebook.com", "fb.watch")) return facebook(u);
    if (at(u, "x.com", "twitter.com")) return x(u);
    if (at(u, "tiktok.com")) return tiktok(u);
    if (at(u, "twitch.tv")) {
      if (/^\/videos\/\d+/.test(u.pathname) || /^\/[^/]+\/(?:clip|video|v)\/[\w-]+/.test(u.pathname) || (u.hostname === "clips.twitch.tv" && u.pathname.length > 3)) return u.origin + u.pathname;
      const live = u.hostname === "player.twitch.tv" ? u.searchParams.get("channel") || "" : (u.pathname.match(/^\/(\w{3,25})\/?$/) || [])[1] || "";
      const video = u.hostname === "player.twitch.tv" ? (u.searchParams.get("video") || "").replace(/^v/, "") : "";
      if (/^\d+$/.test(video)) return `https://www.twitch.tv/videos/${video}`;
      // A channel's own page is its live stream: one video.
      return /^\w{3,25}$/.test(live) && !/^(directory|search|settings|subscriptions|inventory|wallet|drops|downloads|store|jobs|turbo|videos|friends|messages|prime)$/i.test(live)
        ? `https://www.twitch.tv/${live}` : "";
    }
    if (at(u, "dailymotion.com") && /^\/player/.test(u.pathname) && /^\w+$/.test(u.searchParams.get("video") || "")) return `https://www.dailymotion.com/video/${u.searchParams.get("video")}`;
    return PATHS.some(([hosts, path]) => at(u, ...hosts) && path.test(u.pathname)) ? u.href : "";
  }

  /** The element above this one, also out of the web component it sits in. */
  const above = (n) => n.parentElement || (n.getRootNode && n.getRootNode().host) || null;

  // One post of a feed, on the sites where a page shows posts next to each other.
  const CARD = 'article, shreddit-post, [data-urn^="urn:li:activity:"], [data-pressable-container="true"]';

  /** A post's own address as its container states it, whatever else it links to (a quoted post, comments, a profile). */
  function statedBy(n, site) {
    const attr = (name) => (n.getAttribute && n.getAttribute(name)) || "";
    if (at(site, "tiktok.com")) {
      const id = (attr("id").match(/^xgwrapper-\d+-(\d{15,})$/) || [])[1];
      return id ? `https://www.tiktok.com/@_/video/${id}` : "";
    }
    if (at(site, "facebook.com")) return /^\d{6,}$/.test(attr("data-video-id")) ? `https://www.facebook.com/watch/?v=${attr("data-video-id")}` : "";
    if (at(site, "reddit.com")) return attr("permalink") ? postOf(new URL(attr("permalink"), site).href) : "";
    if (at(site, "linkedin.com")) return /^urn:li:(activity|ugcPost|share):\d+$/.test(attr("data-urn")) ? `https://www.linkedin.com/feed/update/${attr("data-urn")}/` : "";
    if (at(site, "x.com", "twitter.com", "threads.net", "threads.com") && n.matches && n.matches(CARD)) {
      // The date links to the post itself; the first one is the post's, a second one belongs to the post it quotes.
      const time = n.querySelector("a[href] time");
      // Without a date in a link (X for visitors): the first link to a post.
      const link = time ? time.closest("a") : [...n.querySelectorAll("a[href]")].find((a) => postOf(a.href));
      return link ? postOf(link.href).replace(/\/video\/\d$/, "") : "";
    }
    return "";
  }

  /**
   * The one post a player belongs to, or "" when the page does not tell which: better to ask the person to open the
   * video than to save another one, or everything on the page.
   */
  function postOfPlayer(el, page) {
    const site = parse(page);
    if (!site) return "";
    for (let n = el, i = 0; n && i < 40; n = above(n), i++) {
      const own = statedBy(n, site);
      if (own) return own;
    }
    const here = postOf(page);
    // YouTube plays small previews over the lists around (or instead of) the main player: those are other videos.
    const preview = at(site, "youtube.com") && el.closest && el.closest("ytd-video-preview, #inline-preview-player, ytd-thumbnail, ytd-rich-item-renderer, ytd-compact-video-renderer, yt-lockup-view-model");
    if (here && !preview) return here;
    const box = el.getBoundingClientRect(), cx = box.left + box.width / 2, cy = box.top + box.height / 2;
    for (let n = el, i = 0; n && i < 25 && n !== document.body && n !== document.documentElement; n = above(n), i++) {
      if (n.tagName === "A" && postOf(n.href)) return postOf(n.href);
      if (!n.querySelectorAll) continue;
      const links = [...n.querySelectorAll("a[href]")].map((a) => [a, postOf(a.href)]).filter(([, post]) => post);
      const posts = new Set(links.map(([, post]) => post));
      if (!posts.size) {
        if (n.querySelectorAll("video").length > 1) return "";  // more than one player and no link yet: no telling whose the next one is
        continue;
      }
      // One post, one player (or one card with several videos of the same post).
      if (posts.size === 1) return n.querySelectorAll("video").length > 1 && !(n.matches && n.matches(CARD)) ? "" : links[0][1];
      // Several posts: the link that lies over the player is its own.
      const over = links.find(([a]) => { const r = a.getBoundingClientRect(); return r.width > 0 && r.left <= cx && r.right >= cx && r.top <= cy && r.bottom >= cy; });
      return over ? over[1] : "";
    }
    return "";
  }

  globalThis.nexonicPosts = { postOf, postOfPlayer };
})();
