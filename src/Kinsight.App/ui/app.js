/* Kinsight dashboard. Talks to the Windows app through WebView2 messages (or to mock.js in a normal browser). */
(() => {
  "use strict";

  const $ = (sel, root = document) => root.querySelector(sel);
  const $$ = (sel, root = document) => [...root.querySelectorAll(sel)];

  // ---------------------------------------------------------------- bridge
  const pending = new Map();
  let seq = 0;
  const webview = window.chrome && window.chrome.webview;

  if (webview) {
    webview.addEventListener("message", (e) => {
      const msg = e.data;
      const resolve = pending.get(msg.id);
      if (resolve) { pending.delete(msg.id); resolve(msg.res); }
    });
  }

  function send(req) {
    if (!webview) return window.KinsightMock.handle(req);
    return new Promise((resolve) => {
      const id = ++seq;
      pending.set(id, resolve);
      webview.postMessage({ id, req });
      setTimeout(() => {
        if (pending.has(id)) { pending.delete(id); resolve({ ok: false, error: "The Kinsight service did not answer.", offline: true }); }
      }, 20000);
    });
  }

  async function api(type, extra = {}) {
    const res = await send({ type, ...extra });
    if (res && res.locked) { lock("Your session expired. Enter your password again."); throw new Error("locked"); }
    return res;
  }

  const rangeArgs = () => ({ from: state.from, to: state.to, user: state.user });

  // ---------------------------------------------------------------- formatting
  const esc = (s) => String(s ?? "").replace(/[&<>"']/g, (c) => ({ "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;", "'": "&#39;" }[c]));

  function dur(sec) {
    sec = Math.round(sec || 0);
    if (sec < 60) return `${sec} sec`;
    const h = Math.floor(sec / 3600), m = Math.floor((sec % 3600) / 60);
    if (h === 0) return `${m} min`;
    return m === 0 ? `${h} hr` : `${h} hr ${m} min`;
  }
  function durShort(sec) {
    sec = Math.round(sec || 0);
    if (sec < 60) return `${sec}s`;
    const h = Math.floor(sec / 3600), m = Math.floor((sec % 3600) / 60);
    if (h === 0) return `${m}m`;
    return m === 0 ? `${h}h` : `${h}h ${m}m`;
  }
  const time = (ms) => new Date(ms).toLocaleTimeString([], { hour: "numeric", minute: "2-digit" });
  const dateLong = (ms) => new Date(ms).toLocaleDateString([], { weekday: "long", month: "long", day: "numeric" });
  const dateShort = (ms) => new Date(ms).toLocaleDateString([], { month: "short", day: "numeric" });

  function when(ms) {
    const d = new Date(ms), now = new Date();
    const y = new Date(now); y.setDate(now.getDate() - 1);
    if (d.toDateString() === now.toDateString()) return `Today ${time(ms)}`;
    if (d.toDateString() === y.toDateString()) return `Yesterday ${time(ms)}`;
    return `${dateShort(ms)} ${time(ms)}`;
  }
  const plural = (n, word) => `${n} ${word}${n === 1 ? "" : "s"}`;

  // ---------------------------------------------------------------- icons
  const PALETTE = ["#0f6cbd", "#c239b3", "#038387", "#ca5010", "#8764b8", "#498205", "#d13438", "#0099bc", "#986f0b", "#4f6bed"];
  const BRAND = {
    "youtube.com": "#e62117", "google.com": "#1a73e8", "roblox.com": "#335fff", "tiktok.com": "#111111", "discord.com": "#5865f2",
    "wikipedia.org": "#54595d", "netflix.com": "#e50914", "reddit.com": "#ff4500", "instagram.com": "#c13584", "khanacademy.org": "#14bf96",
    "minecraft.net": "#3c8527", "twitch.tv": "#9146ff", "spotify.com": "#1db954", "github.com": "#24292f", "x.com": "#111111",
  };
  function colorFor(name) {
    const key = String(name || "").toLowerCase();
    if (BRAND[key]) return BRAND[key];
    let h = 0;
    for (const c of key) h = (h * 31 + c.charCodeAt(0)) >>> 0;
    return PALETTE[h % PALETTE.length];
  }

  /** Real icon when known; otherwise a letter tile that is swapped for the real icon once it loads. */
  const iconCache = new Map(); // key -> url | null
  const appKey = (process) => (process ? `app:${String(process).toLowerCase()}` : "");
  const siteKey = (domain) => (domain ? `site:${String(domain).toLowerCase()}` : "");

  function ic(label, key, size = "") {
    const name = String(label || "?").replace(/^www\./, "");
    const letter = (name.match(/[a-z0-9]/i) || ["?"])[0];
    const color = colorFor(name);
    const url = key ? iconCache.get(key) : null;
    if (url) return `<span class="ic ${size}" data-l="${esc(letter)}" data-c="${color}"><img src="${esc(url)}" alt=""></span>`;
    const wait = key && !iconCache.has(key) ? ` data-ik="${esc(key)}"` : "";
    return `<span class="ic letter ${size}"${wait} data-l="${esc(letter)}" data-c="${color}" style="--c:${color}">${esc(letter)}</span>`;
  }

  const inflight = new Set();
  async function hydrateIcons(root = document) {
    const wanted = [...new Set($$("[data-ik]", root).map((el) => el.dataset.ik))].filter((k) => !iconCache.has(k) && !inflight.has(k));
    for (let i = 0; i < wanted.length; i += 40) {
      const chunk = wanted.slice(i, i + 40);
      chunk.forEach((k) => inflight.add(k));
      let res;
      try { res = await send({ type: "icons", keys: chunk }); } catch { res = null; }
      chunk.forEach((k) => { inflight.delete(k); iconCache.set(k, res && res.ok && res.icons ? res.icons[k] || null : null); });
    }
    for (const el of $$("[data-ik]")) {
      if (!iconCache.has(el.dataset.ik)) continue;
      const url = iconCache.get(el.dataset.ik);
      el.removeAttribute("data-ik");
      if (url) {
        el.classList.remove("letter");
        el.style.removeProperty("--c");
        el.innerHTML = `<img src="${esc(url)}" alt="">`;
      }
    }
  }

  // A broken image falls back to its letter.
  document.addEventListener("error", (e) => {
    const img = e.target;
    if (!(img instanceof HTMLImageElement)) return;
    const box = img.closest(".ic");
    if (!box) return;
    box.classList.add("letter");
    box.style.setProperty("--c", box.dataset.c || PALETTE[0]);
    box.textContent = box.dataset.l || "?";
  }, true);

  const svg = (id) => `<svg><use href="#i-${id}"/></svg>`;
  const privTag = (text = "Private") => `<span class="tag private">${svg("private")}${esc(text)}</span>`;

  function toast(text, kind = "good") {
    const el = document.createElement("div");
    el.className = `toast ${kind}`;
    el.innerHTML = `${svg(kind === "good" ? "check" : "warn")}<span>${esc(text)}</span>`;
    $("#toasts").append(el);
    setTimeout(() => el.remove(), 3500);
  }

  const emptyState = (title, text, icon = "info") => `<div class="empty">${svg(icon)}<b>${esc(title)}</b>${esc(text)}</div>`;

  // ---------------------------------------------------------------- theme
  const media = window.matchMedia("(prefers-color-scheme: dark)");
  function themePref() {
    try { return localStorage.getItem("kinsight-theme") || "system"; } catch { return "system"; }
  }
  function applyTheme(pref = themePref()) {
    const dark = pref === "dark" || (pref === "system" && media.matches);
    document.documentElement.dataset.theme = dark ? "dark" : "light";
    if (webview) send({ type: "theme", dark });
  }
  function setThemePref(pref) {
    try { localStorage.setItem("kinsight-theme", pref); } catch { /* ignore */ }
    applyTheme(pref);
  }
  media.addEventListener("change", () => applyTheme());

  // ---------------------------------------------------------------- state
  const state = {
    view: "overview", range: "today", from: 0, to: 0, user: "",
    settings: { autoLockMinutes: 10 }, search: "", privateOnly: false, openSites: new Set(),
  };

  function setRange(range, customFrom, customTo) {
    const start = new Date(); start.setHours(0, 0, 0, 0);
    const day = 86400000;
    let from, to;
    switch (range) {
      case "yesterday": { const y = new Date(start); y.setDate(y.getDate() - 1); from = +y; to = +start; break; }
      case "7d": { const s = new Date(start); s.setDate(s.getDate() - 6); from = +s; to = +start + day; break; }
      case "30d": { const s = new Date(start); s.setDate(s.getDate() - 29); from = +s; to = +start + day; break; }
      case "custom": {
        const f = new Date(customFrom + "T00:00"); const t = new Date(customTo + "T00:00"); t.setDate(t.getDate() + 1);
        from = +f; to = +t; break;
      }
      default: from = +start; to = +start + day;
    }
    to = Math.min(to, Date.now() + 60000);
    Object.assign(state, { range, from, to });
    $$("#rangeSeg button").forEach((b) => b.classList.toggle("active", b.dataset.range === range));
    $("#rangeLabel").textContent = range === "today" || range === "yesterday" ? dateLong(from) : `${dateShort(from)} – ${dateShort(to - 1)}`;
  }

  // ---------------------------------------------------------------- lock screen
  let mode = "login";

  async function initLock() {
    const status = await send({ type: "status" });
    if (!status.ok) {
      $("#lockTitle").textContent = "Kinsight isn't running";
      $("#lockSubtitle").textContent = status.error || "Restart the PC, or reinstall Kinsight.";
      $("#lockSubmit").textContent = "Try again";
      $$(".lock-panel .field").forEach((f) => (f.hidden = true));
      mode = "retry";
      return;
    }
    $$(".lock-panel .field").forEach((f) => (f.hidden = false));
    mode = status.passwordSet ? "login" : "setup";
    $("#pw2Field").hidden = mode !== "setup";
    $("#lockTitle").textContent = mode === "setup" ? "Set up Kinsight" : "Kinsight";
    $("#lockSubtitle").textContent = mode === "setup"
      ? "Create a password. You'll need it each time you open Kinsight."
      : "Enter your password to continue.";
    $("#pw1Label").textContent = mode === "setup" ? "New password" : "Password";
    $("#pw1").setAttribute("autocomplete", mode === "setup" ? "new-password" : "current-password");
    $("#lockSubmit").textContent = mode === "setup" ? "Create password" : "Unlock";
    setTimeout(() => $("#pw1").focus(), 50);
  }

  function strength(pw) {
    if (!pw) return 0;
    let s = 0;
    if (pw.length >= 6) s++;
    if (pw.length >= 10) s++;
    if (/[A-Z]/.test(pw) && /[a-z]/.test(pw)) s++;
    if (/\d/.test(pw) && /[^A-Za-z0-9]/.test(pw)) s++;
    return Math.max(1, Math.min(4, s));
  }

  const lockError = (text) => { $("#lockError").textContent = text || ""; };

  async function submitLock(e) {
    e.preventDefault();
    if (mode === "retry") { await initLock(); return; }
    const pw = $("#pw1").value;
    const btn = $("#lockSubmit");
    if (mode === "setup") {
      if (pw.length < 6) return lockError("Use at least 6 characters.");
      if (pw !== $("#pw2").value) return lockError("The passwords don't match.");
    } else if (!pw) {
      return lockError("Enter your password.");
    }
    btn.disabled = true;
    btn.textContent = mode === "setup" ? "Setting up…" : "Checking…";
    const res = await send({ type: mode, password: pw });
    btn.disabled = false;
    if (!res.ok) {
      await initLock();
      $("#pw1").select();
      return lockError(res.error);
    }
    $("#pw1").value = ""; $("#pw2").value = "";
    lockError("");
    if (res.settings) state.settings = res.settings;
    if (mode === "setup") toast("Password created. Kinsight is now recording activity.");
    enterApp();
  }

  function lock(message) {
    send({ type: "logout" });
    $("#app").hidden = true;
    $("#lock").hidden = false;
    initLock().then(() => lockError(message || ""));
  }

  let lastActivity = Date.now();
  ["mousemove", "keydown", "mousedown", "wheel"].forEach((ev) => document.addEventListener(ev, () => { lastActivity = Date.now(); }, { passive: true }));
  setInterval(() => {
    const mins = state.settings.autoLockMinutes;
    if (!$("#app").hidden && mins > 0 && Date.now() - lastActivity > mins * 60000) lock("Locked after inactivity.");
  }, 15000);

  // ---------------------------------------------------------------- app shell
  async function enterApp() {
    $("#lock").hidden = true;
    $("#app").hidden = false;
    setRange(state.range === "custom" ? "today" : state.range);
    await loadUsers();
    show(state.view);
  }

  async function loadUsers() {
    const res = await api("users");
    const sel = $("#userSelect");
    const users = res.ok ? res.users : [];
    sel.innerHTML = `<option value="">All accounts</option>` + users.map((u) => `<option value="${esc(u)}">${esc(u)}</option>`).join("");
    sel.value = users.includes(state.user) ? state.user : "";
    state.user = sel.value;
  }

  const TITLES = { overview: "Overview", sites: "Websites", apps: "Apps", timeline: "Timeline", events: "Alerts", settings: "Settings" };
  const VIEWS = {};
  let renderToken = 0;

  async function show(view) {
    state.view = view;
    $$("#nav button, .nav-foot button[data-view]").forEach((b) => b.classList.toggle("active", b.dataset.view === view));
    $("#viewTitle").textContent = TITLES[view];
    const ranged = view !== "settings";
    $("#controls").style.visibility = ranged ? "visible" : "hidden";
    $("#rangeLabel").style.visibility = ranged ? "visible" : "hidden";
    if (!ranged) $("#customRange").hidden = true;
    const el = $("#view");
    const token = ++renderToken;
    const slow = setTimeout(() => { if (token === renderToken) el.innerHTML = `<div class="loading"><div class="ring"></div></div>`; }, 150);
    try {
      const html = await VIEWS[view]();
      clearTimeout(slow);
      if (token !== renderToken) return;
      el.innerHTML = html;
      el.classList.remove("enter"); void el.offsetWidth; el.classList.add("enter");
      el.scrollTop = 0;
      bindView(view);
      hydrateIcons(el);
    } catch (err) {
      clearTimeout(slow);
      if (err.message !== "locked" && token === renderToken) {
        el.innerHTML = `<div class="infobar critical">${svg("warn")}<div><b>Couldn't load</b>${esc(err.message)}</div></div>`;
      }
    }
  }

  const check = (res) => { if (!res.ok) throw new Error(res.error || "Something went wrong."); return res; };

  // ---------------------------------------------------------------- overview
  VIEWS.overview = async () => {
    const d = check(await api("overview", rangeArgs()));
    updateAlertBadge(d.alerts);
    const multiDay = state.to - state.from > 86400000 + 60000;
    const topApp = d.topApps[0];

    const stats = `<div class="grid stats">
      <div class="card stat"><div class="label">Screen time</div>
        <div class="value">${durShort(d.activeSeconds)}</div>
        <div class="sub">${!d.firstActivity ? "No activity"
          : multiDay ? `${durShort(d.activeSeconds / Math.max(1, d.daily.length))} a day on average`
          : `${time(d.firstActivity)} – ${time(d.lastActivity)}`}${d.idleSeconds > 60 ? ` · ${durShort(d.idleSeconds)} idle` : ""}</div></div>
      <div class="card stat"><div class="label">Websites</div>
        <div class="value">${d.uniqueSites}</div>
        <div class="sub">${plural(d.visits, "page visit")} · ${durShort(d.webSeconds)} browsing</div></div>
      <div class="card stat ${d.privateVisits ? "private" : ""}"><div class="label">Private browsing</div>
        <div class="value">${d.privateVisits}</div>
        <div class="sub">${d.privateVisits ? `${durShort(d.privateSeconds)} in Incognito / InPrivate windows` : "No private windows used"}</div></div>
      <div class="card stat"><div class="label">Most used app</div>
        <div class="value text">${topApp ? `<span class="app-ic">${ic(topApp.app, appKey(topApp.process))}</span>${esc(topApp.app)}` : "—"}</div>
        <div class="sub">${topApp ? dur(topApp.seconds) : "No apps used"}</div></div>
    </div>`;

    const chart = multiDay
      ? barChart(d.daily.map((x) => {
        const dt = new Date(x.day + "T00:00");
        return { v: x.seconds, label: dt.toLocaleDateString([], d.daily.length > 10 ? { day: "numeric" } : { weekday: "short" }), tip: `${dt.toLocaleDateString([], { weekday: "long", month: "short", day: "numeric" })}: ${dur(x.seconds)}` };
      }))
      : barChart(d.hourly.map((v, h) => ({ v, label: h % 3 === 0 ? hourLabel(h) : "", tip: `${hourLabel(h)} – ${hourLabel((h + 1) % 24)}: ${dur(v)}` })));

    const maxSite = Math.max(1, ...d.topSites.map((s) => s.seconds));
    const sites = d.topSites.length
      ? `<div class="list">${d.topSites.map((s) => `
          <button class="row" data-goto-site="${esc(s.domain)}">${ic(s.domain, siteKey(s.domain))}
            <div style="min-width:0"><div class="name"><span>${esc(s.domain)}</span>${s.privateVisits ? privTag(s.privateVisits) : ""}</div>
            <div class="meter"><i style="width:${(s.seconds / maxSite) * 100}%"></i></div></div>
            <div class="right">${durShort(s.seconds)}<small>${plural(s.visits, "visit")}</small></div></button>`).join("")}</div>`
      : emptyState("No websites yet", "Pages opened in Chrome, Edge, Brave or Firefox show up here.", "globe");

    const maxApp = Math.max(1, ...d.topApps.map((a) => a.seconds));
    const apps = d.topApps.length
      ? `<div class="list">${d.topApps.map((a) => `
          <div class="row">${ic(a.app, appKey(a.process))}
            <div style="min-width:0"><div class="name"><span>${esc(a.app)}</span></div>
            <div class="meter"><i style="width:${(a.seconds / maxApp) * 100}%"></i></div></div>
            <div class="right">${durShort(a.seconds)}</div></div>`).join("")}</div>`
      : emptyState("No apps yet", "Programs used on this PC show up here.", "apps");

    const priv = d.recentPrivate.length ? `
      <div class="card mt">
        <div class="card-head"><h2>Recent private browsing</h2><button class="link" data-goto="sites-private">Show all</button></div>
        <div class="list plist">${d.recentPrivate.map((p) => `
          <div class="row">${ic(p.domain, siteKey(p.domain))}
            <div style="min-width:0"><div class="t">${esc(p.title || p.domain)}</div><div class="u">${esc(p.url || p.domain)}</div></div>
            <div class="right caption">${when(p.time)}<br>${esc(p.browser || "")}${state.user ? "" : ` · ${esc(p.user)}`}</div></div>`).join("")}</div>
      </div>` : "";

    return `${stats}
      <div class="card mt">
        <div class="card-head"><h2>${multiDay ? "Screen time per day" : "Screen time by hour"}</h2><span class="caption">Idle time not included</span></div>
        ${chart}
      </div>
      ${priv}
      <div class="grid two mt">
        <div class="card"><div class="card-head"><h2>Top websites</h2><button class="link" data-goto="sites">See all</button></div>${sites}</div>
        <div class="card"><div class="card-head"><h2>Top apps</h2><button class="link" data-goto="apps">See all</button></div>${apps}</div>
      </div>`;
  };

  function hourLabel(h) {
    const d = new Date(); d.setHours(h, 0, 0, 0);
    return d.toLocaleTimeString([], { hour: "numeric" }).replace(/\s/g, " ");
  }

  function barChart(points) {
    const max = Math.max(...points.map((p) => p.v), 0);
    const top = max <= 0 ? 3600 : niceMax(max);
    return `<div class="chart">
      <div class="y"><span style="top:0">${durShort(top)}</span><span style="top:50%">${durShort(top / 2)}</span><span style="top:100%">0</span></div>
      <div class="plot"><div class="grid-line" style="top:0"></div><div class="grid-line" style="top:50%"></div><div class="grid-line" style="top:100%"></div>
        ${points.map((p) => `<div class="bar ${p.v ? "" : "zero"}" data-tip="${esc(p.tip)}"><i style="height:${Math.max(1, (p.v / top) * 100)}%"></i></div>`).join("")}</div>
      <div class="x">${points.map((p) => `<span>${esc(p.label)}</span>`).join("")}</div>
    </div>`;
  }
  function niceMax(v) {
    const steps = [300, 600, 900, 1200, 1800, 2700, 3600, 5400, 7200, 10800, 14400, 21600, 28800, 43200, 86400];
    return steps.find((s) => s >= v) || Math.ceil(v / 3600) * 3600;
  }

  function updateAlertBadge(n) {
    const b = $("#alertBadge");
    b.hidden = !n;
    b.textContent = n > 99 ? "99+" : n;
  }

  // ---------------------------------------------------------------- websites
  VIEWS.sites = async () => {
    const d = check(await api("sites", { ...rangeArgs(), search: state.search, privateOnly: state.privateOnly }));
    const max = Math.max(1, ...d.sites.map((s) => s.seconds));
    const toolbar = `<div class="toolbar">
        <div class="search"><input type="search" id="siteSearch" placeholder="Search websites, titles or links" value="${esc(state.search)}" />${svg("search")}</div>
        <button class="btn chip ${state.privateOnly ? "on" : ""}" id="privToggle">${svg("private")}Private browsing only</button>
        <span class="count">${plural(d.sites.length, "website")}</span>
      </div>`;
    if (!d.sites.length) {
      return toolbar + `<div class="card">${state.search || state.privateOnly
        ? emptyState("No matches", state.privateOnly ? "No private (Incognito / InPrivate) browsing in this period." : "Try a different search.", "search")
        : emptyState("No websites in this period", "Visited pages appear here with the time spent on each.", "globe")}</div>`;
    }
    return toolbar + `<div class="card flush">
      <div class="thead"><span>Website</span><span>Time</span><span>Visits</span><span>Private</span><span>Last visit</span><span></span></div>
      ${d.sites.map((s) => {
        const open = state.openSites.has(s.domain);
        return `<div class="trow ${open ? "open" : ""}" data-site="${esc(s.domain)}">
          <div class="site">${ic(s.domain, siteKey(s.domain))}<b>${esc(s.domain)}</b></div>
          <div><div class="tm">${durShort(s.seconds)}</div><div class="meter"><i style="width:${(s.seconds / max) * 100}%"></i></div></div>
          <div class="num secondary">${s.visits}</div>
          <div>${s.privateVisits ? privTag(s.privateVisits) : `<span class="tertiary">—</span>`}</div>
          <div class="caption">${when(s.lastVisit)}</div>
          <div class="chev">${svg("chev")}</div>
        </div>
        <div class="pages" ${open ? "" : "hidden"} data-pages="${esc(s.domain)}">${s.pages.map((p) => `
          <div class="page">
            <div style="min-width:0"><div class="pt">${esc(p.title || p.url || s.domain)}</div><div class="pu">${esc(p.url || "")}</div></div>
            <div>${p.incognito ? privTag(p.browser ? `${p.browser} private` : "Private") : p.browser ? `<span class="tag neutral">${esc(p.browser)}</span>` : ""}</div>
            <div class="r">${durShort(p.seconds)}</div>
            <div class="r caption">${when(p.lastVisit)}</div>
            <div>${p.url && /^https?:/.test(p.url) ? `<button class="btn subtle icon" data-open-url="${esc(p.url)}" title="Open in browser">${svg("open")}</button>` : ""}</div>
          </div>`).join("")}</div>`;
      }).join("")}
    </div>`;
  };

  // ---------------------------------------------------------------- apps
  VIEWS.apps = async () => {
    const d = check(await api("apps", rangeArgs()));
    if (!d.apps.length) return `<div class="card">${emptyState("No apps in this period", "Every program used on this PC shows up here.", "apps")}</div>`;
    const max = Math.max(1, ...d.apps.map((a) => a.seconds));
    return `<div class="apps-grid">${d.apps.map((a) => `
      <div class="card app-card">
        <div class="top">${ic(a.app, appKey(a.process), "lg")}<div style="min-width:0"><b>${esc(a.app)}</b><div class="caption">Last used ${when(a.lastUsed)}</div></div>
          <div class="big">${durShort(a.seconds)}</div></div>
        <div class="meter"><i style="width:${(a.seconds / max) * 100}%"></i></div>
        <ul>${a.titles.slice(0, 5).map((t) => `<li><span>${esc(t.title)}</span><span>${durShort(t.seconds)}</span></li>`).join("") || `<li><span>No window titles</span></li>`}</ul>
      </div>`).join("")}</div>`;
  };

  // ---------------------------------------------------------------- timeline
  VIEWS.timeline = async () => {
    const d = check(await api("timeline", rangeArgs()));
    if (!d.items.length) return `<div class="card">${emptyState("Nothing recorded in this period", "The timeline lists every app and page in order.", "history")}</div>`;
    const days = new Map();
    for (const it of d.items) {
      const dt = new Date(it.start);
      const key = dt.toDateString();
      if (!days.has(key)) days.set(key, { ms: it.start, hours: new Map() });
      const hours = days.get(key).hours;
      if (!hours.has(dt.getHours())) hours.set(dt.getHours(), []);
      hours.get(dt.getHours()).push(it);
    }
    let html = d.truncated ? `<div class="infobar caution">${svg("warn")}<div><b>Showing the latest 3,000 entries.</b>Pick a shorter period to see everything.</div></div>` : "";
    for (const [, day] of days) {
      html += `<div class="tl-day"><h3>${dateLong(day.ms)}</h3>`;
      for (const [h, items] of day.hours) {
        html += `<div class="tl-hour"><div class="h">${hourLabel(h)}</div><div class="card">${items.map((it) => it.idle ? `
          <div class="tl-item idle">
            <span class="ic sm idle-ic">${svg("sleep")}</span>
            <div style="min-width:0">
              <div class="t"><span>Idle</span></div>
              <div class="s">No keyboard or mouse use · ${esc(it.app)} was open${state.user ? "" : ` · ${esc(it.user)}`}</div>
            </div>
            <div class="d">${durShort((it.end - it.start) / 1000)}<small>${time(it.start)} – ${time(it.end)}</small></div>
          </div>` : `
          <div class="tl-item">
            ${it.domain ? ic(it.domain, siteKey(it.domain), "sm") : ic(it.app, appKey(it.process), "sm")}
            <div style="min-width:0">
              <div class="t"><span>${esc(it.title || it.app)}</span>${it.incognito ? privTag() : ""}${it.idle ? `<span class="tag idle">Idle</span>` : ""}</div>
              <div class="s">${esc(it.app)}${it.url ? ` · ${esc(it.url)}` : ""}${state.user ? "" : ` · ${esc(it.user)}`}</div>
            </div>
            <div class="d">${durShort((it.end - it.start) / 1000)}<small>${time(it.start)} – ${time(it.end)}</small></div>
          </div>`).join("")}</div></div>`;
      }
      html += `</div>`;
    }
    return html;
  };

  // ---------------------------------------------------------------- events
  const EVENT_INFO = {
    tracker_restarted: { t: "Tracker was closed", c: "caution", i: "warn" },
    login_failed: { t: "Wrong password entered", c: "critical", i: "key" },
    login: { t: "Dashboard unlocked", c: "", i: "lock" },
    tracker_start: { t: "Tracking started", c: "", i: "eye" },
    service_start: { t: "Kinsight started", c: "", i: "power" },
    lock: { t: "PC locked", c: "", i: "lock" },
    unlock: { t: "PC unlocked", c: "", i: "lock" },
    logoff: { t: "Signed out or shut down", c: "", i: "power" },
    settings_changed: { t: "Settings changed", c: "", i: "gear" },
    password_changed: { t: "Password changed", c: "caution", i: "key" },
    data_cleared: { t: "Recorded activity deleted", c: "critical", i: "delete" },
  };

  VIEWS.events = async () => {
    const d = check(await api("events", rangeArgs()));
    const alerts = d.events.filter((e) => e.kind === "tracker_restarted" || e.kind === "login_failed").length;
    updateAlertBadge(alerts);
    if (!d.events.length) return `<div class="card">${emptyState("No events in this period", "Sign-ins, locks and alerts appear here.", "bell")}</div>`;
    const intro = alerts
      ? `<div class="infobar caution">${svg("warn")}<div><b>${plural(alerts, "alert")} in this period.</b>"Tracker was closed" means Kinsight was ended from Task Manager. It restarted automatically.</div></div>`
      : "";
    return intro + `<div class="card flush">${d.events.map((e) => {
      const info = EVENT_INFO[e.kind] || { t: e.kind, c: "", i: "bell" };
      return `<div class="ev ${info.c}"><div class="ei">${svg(info.i)}</div>
        <div style="min-width:0"><div>${esc(info.t)}</div><div class="d">${esc(e.detail || "")}${e.user ? `${e.detail ? " · " : ""}${esc(e.user)}` : ""}</div></div>
        <div class="when">${when(e.time)}</div></div>`;
    }).join("")}</div>`;
  };

  // ---------------------------------------------------------------- settings
  const toggle = (id, on) => `<label class="toggle"><span class="state">${on ? "On" : "Off"}</span><span class="switch"><input type="checkbox" id="${id}" ${on ? "checked" : ""}/><span></span></span></label>`;

  VIEWS.settings = async () => {
    const res = check(await api("getSettings"));
    const s = (state.settings = res.settings);
    const opt = (v, cur, label) => `<option value="${v}" ${String(cur) === String(v) ? "selected" : ""}>${label}</option>`;
    const theme = themePref();
    return `<div class="settings">
      <h2>Browsing</h2>
      <div class="setting-group">
        <div class="setting">${svg("private")}
          <div class="txt"><div>Block Incognito and InPrivate windows</div><div class="d">Turns off private windows in Chrome, Edge, Brave and Firefox. Open browsers must be restarted.</div></div>
          ${toggle("setBlock", s.blockPrivateBrowsing)}</div>
        <div class="setting">${svg("image")}
          <div class="txt"><div>Show website icons</div><div class="d">Downloads each website's icon once, from the website itself. Turn off to keep Kinsight completely offline.</div></div>
          ${toggle("setIcons", s.fetchSiteIcons !== false)}</div>
      </div>

      <h2>Tracking</h2>
      <div class="setting-group">
        <div class="setting">${svg("sleep")}
          <div class="txt"><div>Mark the PC as idle after</div><div class="d">With no keyboard or mouse use for this long, the time counts as idle instead of app or website use. Idle time starts from the last input.</div></div>
          <select id="setIdle">${opt(2, s.idleMinutes ?? 5, "2 minutes")}${opt(5, s.idleMinutes ?? 5, "5 minutes")}${opt(10, s.idleMinutes ?? 5, "10 minutes")}${opt(15, s.idleMinutes ?? 5, "15 minutes")}${opt(30, s.idleMinutes ?? 5, "30 minutes")}</select></div>
        <div class="setting">${svg("video")}
          <div class="txt"><div>Count watching videos as screen time</div><div class="d">Browsers and video players can go up to 1 hour without input before counting as idle, so watching a film isn't marked idle.</div></div>
          ${toggle("setVideo", !!s.videoCountsAsActive)}</div>
      </div>

      <h2>Security</h2>
      <div class="setting-group">
        <div class="setting">${svg("lock")}
          <div class="txt"><div>Lock automatically</div><div class="d">Ask for the password again after this much inactivity</div></div>
          <select id="setAutoLock">${opt(2, s.autoLockMinutes, "After 2 minutes")}${opt(5, s.autoLockMinutes, "After 5 minutes")}${opt(10, s.autoLockMinutes, "After 10 minutes")}${opt(30, s.autoLockMinutes, "After 30 minutes")}${opt(0, s.autoLockMinutes, "Never")}</select></div>
        <div class="setting expanded">${svg("key")}
          <div class="txt"><div>Change password</div><div class="d">Used to open this dashboard</div></div>
          <button class="btn" id="pwToggle">Change</button>
          <form class="pw-form" id="pwForm" autocomplete="off" hidden>
            <input type="password" id="pwCur" placeholder="Current password" />
            <input type="password" id="pwNew" placeholder="New password" />
            <input type="password" id="pwNew2" placeholder="Confirm new password" />
            <button class="btn accent" type="submit">Save</button>
          </form></div>
      </div>

      <h2>Data</h2>
      <div class="setting-group">
        <div class="setting">${svg("clock")}
          <div class="txt"><div>Keep history for</div><div class="d">Older activity is deleted automatically</div></div>
          <select id="setRetention">${opt(30, s.retentionDays, "30 days")}${opt(90, s.retentionDays, "90 days")}${opt(180, s.retentionDays, "6 months")}${opt(365, s.retentionDays, "1 year")}${opt(730, s.retentionDays, "2 years")}</select></div>
        <div class="setting">${svg("delete")}
          <div class="txt"><div>Delete all recorded activity</div><div class="d">Removes every website, app and event recorded so far</div></div>
          <button class="btn danger" id="clearBtn">Delete</button></div>
      </div>

      <h2>Appearance</h2>
      <div class="setting-group">
        <div class="setting">${svg("paint")}
          <div class="txt"><div>Theme</div><div class="d">Choose light, dark, or follow Windows</div></div>
          <select id="setTheme">${opt("system", theme, "Use Windows setting")}${opt("light", theme, "Light")}${opt("dark", theme, "Dark")}</select></div>
      </div>

      <h2>About</h2>
      <div class="setting-group">
        <div class="setting">${svg("shield")}
          <div class="txt"><div>Keep Kinsight running</div><div class="d">Give children standard Windows accounts, not administrator. Then they can't stop or uninstall Kinsight, and if the tray icon is closed it restarts within seconds.</div></div></div>
      </div>
    </div>`;
  };

  async function saveSetting(patch, message) {
    const res = await api("saveSettings", patch);
    if (res.ok) { state.settings = res.settings; toast(message); }
    else toast(res.error, "bad");
  }

  function dialog({ title, text, action, needsPassword }) {
    return new Promise((resolve) => {
      const m = $("#modal");
      m.innerHTML = `<div class="dialog" role="dialog"><div class="body"><h2>${esc(title)}</h2><p>${esc(text)}</p>
        ${needsPassword ? `<input type="password" id="modalPw" placeholder="Kinsight password" />` : ""}</div>
        <div class="foot"><button class="btn accent" data-m="ok">${esc(action)}</button><button class="btn" data-m="cancel">Cancel</button></div></div>`;
      m.hidden = false;
      const pw = $("#modalPw");
      (pw || $("[data-m=cancel]", m)).focus();
      const done = (ok) => { const v = pw ? pw.value : ""; m.hidden = true; m.innerHTML = ""; resolve(ok ? v || true : false); };
      m.onclick = (e) => { const b = e.target.closest("[data-m]"); if (b) done(b.dataset.m === "ok"); };
      m.onkeydown = (e) => { if (e.key === "Enter") done(true); if (e.key === "Escape") done(false); };
    });
  }

  // ---------------------------------------------------------------- bindings
  let searchTimer;
  function bindView(view) {
    if (view === "sites") {
      const input = $("#siteSearch");
      input.addEventListener("input", () => {
        clearTimeout(searchTimer);
        searchTimer = setTimeout(async () => {
          state.search = input.value;
          const pos = input.selectionStart;
          await show("sites");
          const again = $("#siteSearch");
          again.focus(); again.setSelectionRange(pos, pos);
        }, 300);
      });
      $("#privToggle").addEventListener("click", () => { state.privateOnly = !state.privateOnly; show("sites"); });
    }
    if (view === "settings") {
      const onToggle = (id, fn) => $(`#${id}`).addEventListener("change", (e) => {
        e.target.closest(".toggle").querySelector(".state").textContent = e.target.checked ? "On" : "Off";
        fn(e.target.checked);
      });
      onToggle("setBlock", (on) => saveSetting({ blockPrivateBrowsing: on }, on ? "Private windows blocked. Restart open browsers." : "Private windows allowed."));
      onToggle("setIcons", (on) => saveSetting({ fetchSiteIcons: on }, on ? "Website icons turned on." : "Website icons turned off."));
      $("#setIdle").addEventListener("change", (e) => saveSetting({ idleMinutes: +e.target.value }, `The PC now counts as idle after ${e.target.value} minutes without input.`));
      onToggle("setVideo", (on) => saveSetting({ videoCountsAsActive: on }, on ? "Watching videos now counts as screen time." : "Videos follow the normal idle time."));
      $("#setAutoLock").addEventListener("change", (e) => saveSetting({ autoLockMinutes: +e.target.value }, "Auto-lock updated."));
      $("#setRetention").addEventListener("change", (e) => saveSetting({ retentionDays: +e.target.value }, "History length updated."));
      $("#setTheme").addEventListener("change", (e) => setThemePref(e.target.value));
      $("#pwToggle").addEventListener("click", () => { const f = $("#pwForm"); f.hidden = !f.hidden; if (!f.hidden) $("#pwCur").focus(); });
      $("#pwForm").addEventListener("submit", async (e) => {
        e.preventDefault();
        const cur = $("#pwCur").value, n1 = $("#pwNew").value, n2 = $("#pwNew2").value;
        if (n1.length < 6) return toast("New password must be at least 6 characters.", "bad");
        if (n1 !== n2) return toast("New passwords don't match.", "bad");
        const res = await send({ type: "changePassword", current: cur, next: n1 });
        if (!res.ok) return toast(res.error, "bad");
        toast("Password changed.");
        lock("Password changed. Sign in with your new password.");
      });
      $("#clearBtn").addEventListener("click", async () => {
        const pw = await dialog({
          title: "Delete all recorded activity?",
          text: "Every website, app and event recorded so far will be permanently deleted. Enter your password to confirm.",
          action: "Delete", needsPassword: true,
        });
        if (!pw) return;
        const res = await api("clearData", { password: pw === true ? "" : pw });
        toast(res.ok ? "All recorded activity deleted." : res.error, res.ok ? "good" : "bad");
      });
    }
  }

  $("#view").addEventListener("click", (e) => {
    const openUrl = e.target.closest("[data-open-url]");
    const goto = e.target.closest("[data-goto]");
    const gotoSite = e.target.closest("[data-goto-site]");
    const row = e.target.closest(".trow");
    if (openUrl) { send({ type: "openUrl", url: openUrl.dataset.openUrl }); return; }
    if (goto) {
      if (goto.dataset.goto === "sites-private") { state.privateOnly = true; state.search = ""; show("sites"); }
      else { if (goto.dataset.goto === "sites") state.privateOnly = false; show(goto.dataset.goto); }
      return;
    }
    if (gotoSite) { state.search = gotoSite.dataset.gotoSite; state.privateOnly = false; state.openSites.add(gotoSite.dataset.gotoSite); show("sites"); return; }
    if (row) {
      const domain = row.dataset.site;
      const pages = $(`[data-pages="${CSS.escape(domain)}"]`);
      const open = pages.hidden;
      pages.hidden = !open;
      row.classList.toggle("open", open);
      open ? state.openSites.add(domain) : state.openSites.delete(domain);
    }
  });

  // Chart tooltips
  const tip = document.createElement("div");
  tip.className = "tooltip"; tip.hidden = true; document.body.append(tip);
  $("#view").addEventListener("mouseover", (e) => {
    const bar = e.target.closest("[data-tip]");
    if (!bar) { tip.hidden = true; return; }
    const r = bar.getBoundingClientRect();
    tip.textContent = bar.dataset.tip;
    tip.style.left = `${r.left + r.width / 2}px`;
    tip.style.top = `${r.bottom - bar.firstElementChild.getBoundingClientRect().height}px`;
    tip.hidden = false;
  });
  $("#view").addEventListener("mouseleave", () => { tip.hidden = true; });

  function wire() {
    applyTheme();
    $("#lockForm").addEventListener("submit", submitLock);
    $(".reveal").addEventListener("click", () => {
      const type = $("#pw1").type === "password" ? "text" : "password";
      $("#pw1").type = type; $("#pw2").type = type;
    });
    $("#pw1").addEventListener("input", () => {
      if (mode !== "setup") return;
      const s = strength($("#pw1").value);
      $("#strength").dataset.s = s;
      $("#strengthText").textContent = ["At least 6 characters.", "Weak", "Fair", "Good", "Strong"][s];
    });

    $("#nav").addEventListener("click", (e) => { const b = e.target.closest("button[data-view]"); if (b) show(b.dataset.view); });
    $("#settingsBtn").addEventListener("click", () => show("settings"));
    $("#lockBtn").addEventListener("click", () => lock());
    $("#rangeSeg").addEventListener("click", (e) => {
      const b = e.target.closest("button[data-range]");
      if (!b) return;
      if (b.dataset.range === "custom") {
        const box = $("#customRange");
        box.hidden = !box.hidden;
        if (!box.hidden) {
          const iso = (ms) => { const d = new Date(ms); return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, "0")}-${String(d.getDate()).padStart(2, "0")}`; };
          $("#dateFrom").value = iso(state.from); $("#dateTo").value = iso(state.to - 1);
        }
        return;
      }
      $("#customRange").hidden = true;
      setRange(b.dataset.range);
      show(state.view);
    });
    $("#applyRange").addEventListener("click", () => {
      const f = $("#dateFrom").value, t = $("#dateTo").value;
      if (!f || !t || f > t) return toast("Pick a valid date range.", "bad");
      setRange("custom", f, t);
      show(state.view);
    });
    $("#userSelect").addEventListener("change", (e) => { state.user = e.target.value; show(state.view); });
    $("#refreshBtn").addEventListener("click", (e) => {
      const btn = e.currentTarget;
      btn.classList.remove("spin"); void btn.offsetWidth; btn.classList.add("spin");
      if (state.range !== "custom") setRange(state.range);
      show(state.view);
    });

    // Keep "Today" fresh while the overview is open.
    setInterval(() => {
      if (!$("#app").hidden && state.range === "today" && state.view === "overview" && document.hasFocus()) {
        setRange("today");
        show("overview");
      }
    }, 60000);
  }

  // ---------------------------------------------------------------- boot
  async function boot() {
    wire();
    if (!webview && !window.KinsightMock) {
      await new Promise((resolve) => {
        const s = document.createElement("script");
        s.src = "mock.js"; s.onload = resolve; s.onerror = resolve;
        document.head.append(s);
      });
    }
    if (!webview && !window.KinsightMock) {
      $("#lockSubtitle").textContent = "Open this page from the Kinsight app.";
      return;
    }
    const demo = !webview && window.KinsightMock.demo;
    if (demo) {
      if (demo.theme) document.documentElement.dataset.theme = demo.theme;
      if (demo.range) state.range = demo.range;
      if (!demo.lock) {
        state.view = demo.view in TITLES ? demo.view : "overview";
        if (state.view === "sites") state.openSites.add("youtube.com");
        enterApp();
        return;
      }
    }
    initLock();
  }

  boot();
})();
