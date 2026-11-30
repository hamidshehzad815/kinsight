/* Fake Kinsight service for previewing the dashboard in a normal browser. Not shipped with the app. */
(() => {
  "use strict";
  const MIN = 60000, HOUR = 3600000, DAY = 86400000;
  let seed = 7;
  const rnd = () => ((seed = (seed * 16807) % 2147483647) / 2147483647);
  const pick = (a) => a[Math.floor(rnd() * a.length)];

  const SITES = [
    ["youtube.com", ["Minecraft but every block is random - YouTube", "Satisfying slime videos - YouTube", "How volcanoes work | Science for kids - YouTube", "Top 10 Roblox games 2026 - YouTube"], "/watch?v="],
    ["roblox.com", ["Adopt Me! - Roblox", "Brookhaven RP - Roblox", "Roblox - Home"], "/games/"],
    ["google.com", ["how to draw a dragon - Google Search", "minecraft seeds - Google Search", "fractions worksheet - Google Search"], "/search?q="],
    ["wikipedia.org", ["Solar System - Wikipedia", "Ancient Egypt - Wikipedia"], "/wiki/"],
    ["khanacademy.org", ["Adding fractions | Khan Academy", "Intro to multiplication | Khan Academy"], "/math/"],
    ["tiktok.com", ["TikTok - Make Your Day", "#funnycats | TikTok"], "/@"],
    ["discord.com", ["Discord | #general | Minecraft Friends", "Discord | Friends"], "/channels/"],
    ["netflix.com", ["Netflix", "Stranger Things | Netflix"], "/watch/"],
    ["reddit.com", ["r/Minecraft", "r/aww"], "/r/"],
    ["coolmathgames.com", ["Run 3 - Cool Math Games", "Papa's Pizzeria - Cool Math Games"], "/0-"],
  ];
  const APPS = [
    ["chrome", "Google Chrome"], ["msedge", "Microsoft Edge"], ["Minecraft.Windows", "Minecraft"], ["Discord", "Discord"],
    ["WINWORD", "Microsoft Word"], ["explorer", "File Explorer"], ["Spotify", "Spotify"], ["RobloxPlayerBeta", "Roblox"],
  ];
  const APP_TITLES = {
    "Minecraft": ["Minecraft"], "Discord": ["#general - Minecraft Friends", "Friends"], "Microsoft Word": ["Science project.docx - Word", "Book report.docx - Word"],
    "File Explorer": ["Downloads", "Pictures", "This PC"], "Spotify": ["Spotify Free", "Kids Pop Hits"], "Roblox": ["Roblox"],
  };

  const segments = [];
  const events = [];
  const now = Date.now();
  const today = new Date(); today.setHours(0, 0, 0, 0);

  for (let d = 13; d >= 0; d--) {
    for (const user of ["Ali", "Sara"]) {
      const day = +today - d * DAY;
      const sessions = [[15.5, 17.5 + rnd() * 1.5], [19, 20.5 + rnd()]];
      if ([0, 6].includes(new Date(day).getDay())) sessions.unshift([9.5, 12 + rnd() * 2]);
      for (const [a, b] of sessions) {
        let t = day + a * HOUR + (user === "Sara" ? 25 * MIN : 0);
        const end = day + b * HOUR;
        events.push({ time: t, user, kind: "unlock", detail: null });
        while (t < end && t < now) {
          const len = Math.round((1 + rnd() * 14) * MIN);
          const web = rnd() < 0.62;
          let s;
          if (web) {
            const [domain, titles, path] = SITES[Math.floor(Math.pow(rnd(), 1.6) * SITES.length)];
            const browser = rnd() < 0.75 ? "Chrome" : "Edge";
            const incognito = rnd() < (user === "Ali" ? 0.09 : 0.04);
            const title = pick(titles);
            s = { process: browser === "Chrome" ? "chrome" : "msedge", app: browser === "Chrome" ? "Google Chrome" : "Microsoft Edge", title,
              url: `https://www.${domain}${path}${Math.floor(rnd() * 9e5).toString(36)}`, domain, browser, incognito };
          } else {
            const [process, app] = pick(APPS.slice(2));
            s = { process, app, title: pick(APP_TITLES[app] || [app]), url: null, domain: null, browser: null, incognito: false };
          }
          const segEnd = Math.min(t + len, end, now);
          segments.push({ ...s, start: t, end: segEnd, user, idle: rnd() < 0.05, continued: false });
          t = segEnd + Math.round(rnd() * 40000);
        }
        events.push({ time: Math.min(end, now), user, kind: "lock", detail: null });
      }
    }
    if (d === 2) events.push({ time: +today - d * DAY + 16.2 * HOUR, user: "Ali", kind: "tracker_restarted", detail: "The tracker was closed and has been restarted" });
    if (d === 1) events.push({ time: +today - d * DAY + 18.1 * HOUR, user: "", kind: "login_failed", detail: "Wrong password (attempt 1)" });
  }
  events.push({ time: +today - 13 * DAY + 9 * HOUR, user: "", kind: "service_start", detail: "Kinsight started" });

  let password = null;
  let settings = { blockPrivateBrowsing: false, fetchSiteIcons: true, idleMinutes: 5, videoCountsAsActive: false, retentionDays: 90, autoLockMinutes: 10 };

  // Preview only: the real service returns icons as data: URLs (app icons from the .exe, site icons cached once).
  const APP_ICON_SITES = { discord: "discord.com", spotify: "open.spotify.com", robloxplayerbeta: "www.roblox.com", "minecraft.windows": "www.minecraft.net" };
  function iconUrl(key) {
    const [kind, name] = key.split(/:(.*)/s);
    if (kind === "site") return `https://${name.includes(".") && name.split(".").length > 2 ? name : "www." + name}/favicon.ico`;
    if (kind === "app" && APP_ICON_SITES[name]) return `https://${APP_ICON_SITES[name]}/favicon.ico`;
    return null;
  }
  let token = null;

  const secs = (s) => Math.max(0, s.end - s.start) / 1000;
  const sum = (a) => Math.round(a.reduce((x, s) => x + secs(s), 0));
  const groupBy = (arr, key) => arr.reduce((m, x) => { const k = key(x); (m.get(k) || m.set(k, []).get(k)).push(x); return m; }, new Map());

  function range(req) {
    return segments
      .filter((s) => s.end > req.from && s.start < req.to && (!req.user || s.user === req.user))
      .map((s) => ({ ...s, start: Math.max(s.start, req.from), end: Math.min(s.end, req.to) }));
  }

  const handlers = {
    status: () => ({ ok: true, passwordSet: !!password }),
    setup: (r) => { if (password) return { ok: false, error: "A password has already been set." }; if (!r.password || r.password.length < 6) return { ok: false, error: "Password must be at least 6 characters." }; password = r.password; token = "t"; return { ok: true, settings }; },
    login: (r) => r.password === password ? ((token = "t"), { ok: true, settings }) : { ok: false, error: "Wrong password." },
    logout: () => { token = null; return { ok: true }; },
    users: () => ({ ok: true, users: ["Ali", "Sara"] }),
    icons: (r) => ({ ok: true, icons: Object.fromEntries(r.keys.map((k) => [k, iconUrl(k)])) }),
    getSettings: () => ({ ok: true, settings }),
    saveSettings: (r) => { settings = { ...settings, ...Object.fromEntries(Object.entries(r).filter(([k]) => k in settings)) }; return { ok: true, settings }; },
    changePassword: (r) => r.current !== password ? { ok: false, error: "Current password is wrong." } : ((password = r.next), { ok: true }),
    clearData: (r) => r.password !== password ? { ok: false, error: "Wrong password." } : (segments.length = 0, events.length = 0, { ok: true }),

    overview: (r) => {
      const segs = range(r), active = segs.filter((s) => !s.idle), web = active.filter((s) => s.domain);
      const hourly = Array(24).fill(0);
      for (const s of active) { let t = s.start; while (t < s.end) { const d = new Date(t); const nh = new Date(d); nh.setMinutes(60, 0, 0); const e = Math.min(s.end, +nh); hourly[d.getHours()] += (e - t) / 1000; t = e; } }
      const daily = [];
      for (let t = r.from; t < r.to; t += DAY) {
        const d = new Date(t);
        daily.push({ day: `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, "0")}-${String(d.getDate()).padStart(2, "0")}`, seconds: Math.round(active.reduce((x, s) => x + Math.max(0, Math.min(s.end, t + DAY) - Math.max(s.start, t)) / 1000, 0)) });
      }
      return {
        ok: true,
        activeSeconds: sum(active), idleSeconds: sum(segs.filter((s) => s.idle)), webSeconds: sum(web),
        uniqueSites: new Set(web.map((s) => s.domain)).size, visits: web.length,
        privateVisits: web.filter((s) => s.incognito).length, privateSeconds: sum(web.filter((s) => s.incognito)),
        firstActivity: active.length ? Math.min(...active.map((s) => s.start)) : null,
        lastActivity: active.length ? Math.max(...active.map((s) => s.end)) : null,
        hourly: hourly.map(Math.round), daily,
        topApps: [...groupBy(active, (s) => s.app)].map(([app, g]) => ({ app, process: g[0].process, seconds: sum(g) })).sort((a, b) => b.seconds - a.seconds).slice(0, 8),
        topSites: [...groupBy(web, (s) => s.domain)].map(([domain, g]) => ({ domain, seconds: sum(g), visits: g.length, privateVisits: g.filter((s) => s.incognito).length })).sort((a, b) => b.seconds - a.seconds).slice(0, 8),
        recentPrivate: web.filter((s) => s.incognito).sort((a, b) => b.start - a.start).slice(0, 8).map((s) => ({ time: s.start, title: s.title, url: s.url, domain: s.domain, browser: s.browser, user: s.user })),
        alerts: events.filter((e) => e.time >= r.from && e.time < r.to && ["tracker_restarted", "login_failed"].includes(e.kind)).length,
      };
    },
    sites: (r) => {
      let web = range(r).filter((s) => s.domain && !s.idle);
      if (r.privateOnly) web = web.filter((s) => s.incognito);
      if (r.search) { const q = r.search.toLowerCase(); web = web.filter((s) => (s.domain + s.title + s.url).toLowerCase().includes(q)); }
      const sites = [...groupBy(web, (s) => s.domain)].map(([domain, g]) => ({
        domain, seconds: sum(g), visits: g.length, privateVisits: g.filter((s) => s.incognito).length, lastVisit: Math.max(...g.map((s) => s.end)),
        pages: [...groupBy(g, (s) => s.url)].map(([url, p]) => ({ url, title: p[0].title, seconds: sum(p), visits: p.length, lastVisit: Math.max(...p.map((s) => s.end)), incognito: p.some((s) => s.incognito), browser: p[0].browser })).sort((a, b) => b.lastVisit - a.lastVisit),
      })).sort((a, b) => b.seconds - a.seconds);
      return { ok: true, sites };
    },
    apps: (r) => ({
      ok: true,
      apps: [...groupBy(range(r).filter((s) => !s.idle), (s) => s.app)].map(([app, g]) => ({
        app, process: g[0].process, seconds: sum(g), lastUsed: Math.max(...g.map((s) => s.end)),
        titles: [...groupBy(g, (s) => s.title)].map(([title, t]) => ({ title, seconds: sum(t) })).sort((a, b) => b.seconds - a.seconds).slice(0, 12),
      })).sort((a, b) => b.seconds - a.seconds),
    }),
    timeline: (r) => ({ ok: true, truncated: false, items: range(r).sort((a, b) => b.start - a.start).slice(0, 3000) }),
    events: (r) => ({ ok: true, events: events.filter((e) => e.time >= r.from && e.time < r.to && (!r.user || !e.user || e.user === r.user)).sort((a, b) => b.time - a.time) }),
  };

  // Preview/screenshot mode: index.html?demo=overview&theme=light&range=7d skips the password screen.
  const params = new URLSearchParams(location.search);
  const demo = params.get("demo") ? { view: params.get("demo"), theme: params.get("theme"), range: params.get("range"), lock: params.get("lock") } : null;
  if (demo && !demo.lock) { password = "demo-only"; token = "t"; }
  if (demo && demo.lock === "setup") password = null;
  if (demo && demo.lock === "login") password = "demo-only";

  window.KinsightMock = {
    demo,
    handle(req) {
      return new Promise((resolve) => setTimeout(() => {
        const open = ["status", "setup", "login", "logout"];
        if (!open.includes(req.type) && !token) return resolve({ ok: false, error: "Session expired.", locked: true });
        const h = handlers[req.type];
        resolve(h ? h(req) : { ok: false, error: "Unknown request" });
      }, 120 + Math.random() * 120));
    },
  };
})();
