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

  function rangeArgs() {
    return { from: state.from, to: state.to, user: state.user };
  }

  // ---------------------------------------------------------------- helpers
  const esc = (s) => String(s ?? "").replace(/[&<>"']/g, (c) => ({ "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;", "'": "&#39;" }[c]));

  function dur(sec, short = false) {
    sec = Math.round(sec || 0);
    if (sec < 60) return `${sec}s`;
    const h = Math.floor(sec / 3600), m = Math.floor((sec % 3600) / 60);
    if (h === 0) return `${m}m`;
    if (short || m === 0) return m === 0 ? `${h}h` : `${h}h ${m}m`;
    return `${h}h ${m}m`;
  }
  const time = (ms) => new Date(ms).toLocaleTimeString([], { hour: "numeric", minute: "2-digit" });
  const dateLong = (ms) => new Date(ms).toLocaleDateString([], { weekday: "long", month: "long", day: "numeric" });
  const dateShort = (ms) => new Date(ms).toLocaleDateString([], { month: "short", day: "numeric" });

  function when(ms) {
    const d = new Date(ms), now = new Date();
    const sameDay = d.toDateString() === now.toDateString();
    const y = new Date(now); y.setDate(now.getDate() - 1);
    if (sameDay) return `Today, ${time(ms)}`;
    if (d.toDateString() === y.toDateString()) return `Yesterday, ${time(ms)}`;
    return `${dateShort(ms)}, ${time(ms)}`;
  }

  const PALETTE = ["#8B7CFF", "#3FC6FF", "#FF7A9A", "#3DDC97", "#FFB547", "#E26BFF", "#5B8CFF", "#FF8A5B", "#2EC4B6", "#C9A227"];
  const KNOWN = {
    "youtube.com": "#FF3B30", "google.com": "#4285F4", "roblox.com": "#3F7CFF", "tiktok.com": "#111111", "discord.com": "#5865F2",
    "wikipedia.org": "#6B7280", "netflix.com": "#E50914", "reddit.com": "#FF4500", "instagram.com": "#E1306C", "khanacademy.org": "#14BF96",
    "minecraft.net": "#62B47A", "twitch.tv": "#9146FF", "spotify.com": "#1DB954", "github.com": "#24292F", "x.com": "#111111",
  };
  function colorFor(name) {
    const key = String(name || "").toLowerCase();
    if (KNOWN[key]) return KNOWN[key];
    let h = 0;
    for (const c of key) h = (h * 31 + c.charCodeAt(0)) >>> 0;
    return PALETTE[h % PALETTE.length];
  }
  function avatar(name, cls = "") {
    const label = String(name || "?").replace(/^www\./, "");
    const ch = (label.match(/[a-z0-9]/i) || ["?"])[0];
    const c = colorFor(label);
    return `<div class="avatar ${cls}" style="background:linear-gradient(135deg, ${c}, color-mix(in srgb, ${c} 65%, #000))">${esc(ch)}</div>`;
  }
  const icon = (id) => `<svg><use href="#i-${id}"/></svg>`;
  const privBadge = (text = "Private") => `<span class="badge private">${icon("incognito")}${esc(text)}</span>`;

  function toast(text, kind = "good") {
    const el = document.createElement("div");
    el.className = `toast ${kind}`;
    el.textContent = text;
    $("#toasts").append(el);
    setTimeout(() => el.remove(), 3200);
  }

  function emptyState(title, text, ic = "eye") {
    return `<div class="empty"><div class="em-ico">${icon(ic)}</div><b>${esc(title)}</b>${esc(text)}</div>`;
  }

  // ---------------------------------------------------------------- state
  const state = {
    view: "overview", range: "today", from: 0, to: 0, user: "",
    settings: { autoLockMinutes: 10 }, search: "", privateOnly: false, openSites: new Set(),
  };

  function setRange(range, customFrom, customTo) {
    const now = new Date();
    const start = new Date(now); start.setHours(0, 0, 0, 0);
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
    // Live "today" style ranges should not run past now.
    to = Math.min(to, Date.now() + 60000);
    Object.assign(state, { range, from, to });
    $$("#rangeSeg button").forEach((b) => b.classList.toggle("active", b.dataset.range === range));
    const label = range === "today" ? dateLong(from)
      : range === "yesterday" ? dateLong(from)
      : `${dateShort(from)} – ${dateShort(to - 1)}`;
    $("#rangeLabel").textContent = label;
  }

  // ---------------------------------------------------------------- lock screen
  let mode = "login";

  async function initLock() {
    let status = await send({ type: "status" });
    if (!status.ok) {
      $("#lockTitle").textContent = "Kinsight service is not running";
      $("#lockSubtitle").textContent = status.error || "Restart the PC, or reinstall Kinsight.";
      $("#lockSubmit").textContent = "Try again";
      mode = "retry";
      return;
    }
    mode = status.passwordSet ? "login" : "setup";
    $("#pw2Field").hidden = mode !== "setup";
    $("#lockTitle").textContent = mode === "setup" ? "Welcome to Kinsight" : "Welcome back";
    $("#lockSubtitle").textContent = mode === "setup"
      ? "Create a password. You'll need it every time you open Kinsight."
      : "Enter your password to see activity.";
    $("#pw1Label").textContent = mode === "setup" ? "New password" : "Password";
    $("#pw1").setAttribute("autocomplete", mode === "setup" ? "new-password" : "current-password");
    $("#lockSubmit").textContent = mode === "setup" ? "Create password & continue" : "Unlock";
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

  function lockError(text) {
    $("#lockError").textContent = text || "";
    if (text) {
      const card = $("#lockForm");
      card.classList.remove("shake"); void card.offsetWidth; card.classList.add("shake");
    }
  }

  async function submitLock(e) {
    e.preventDefault();
    if (mode === "retry") { await initLock(); return; }
    const pw = $("#pw1").value;
    const btn = $("#lockSubmit");
    if (mode === "setup") {
      if (pw.length < 6) return lockError("Use at least 6 characters.");
      if (pw !== $("#pw2").value) return lockError("The two passwords don't match.");
    } else if (!pw) {
      return lockError("Enter your password.");
    }
    btn.disabled = true;
    btn.textContent = mode === "setup" ? "Securing…" : "Checking…";
    const res = await send({ type: mode, password: pw });
    btn.disabled = false;
    if (!res.ok) {
      await initLock();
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

  // ---------------------------------------------------------------- auto lock
  let lastActivity = Date.now();
  ["mousemove", "keydown", "mousedown", "wheel"].forEach((ev) => document.addEventListener(ev, () => { lastActivity = Date.now(); }, { passive: true }));
  setInterval(() => {
    const mins = state.settings.autoLockMinutes;
    if (!$("#app").hidden && mins > 0 && Date.now() - lastActivity > mins * 60000) lock("Locked after inactivity.");
  }, 15000);

  // ---------------------------------------------------------------- app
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

  const TITLES = { overview: "Overview", sites: "Websites", apps: "Apps", timeline: "Timeline", events: "Alerts & events", settings: "Settings" };
  const VIEWS = {};
  let renderToken = 0;

  async function show(view) {
    state.view = view;
    $$("#nav button").forEach((b) => b.classList.toggle("active", b.dataset.view === view));
    $("#viewTitle").textContent = TITLES[view];
    const showRange = view !== "settings";
    $(".controls").style.visibility = showRange ? "visible" : "hidden";
    $("#rangeLabel").style.visibility = showRange ? "visible" : "hidden";
    if (!showRange) $("#customRange").hidden = true;
    const el = $("#view");
    const token = ++renderToken;
    el.innerHTML = skeleton(view);
    try {
      const html = await VIEWS[view]();
      if (token !== renderToken) return;
      el.innerHTML = html;
      el.classList.remove("fade"); void el.offsetWidth; el.classList.add("fade");
      el.scrollTop = 0;
      bindView(view);
    } catch (err) {
      if (err.message !== "locked" && token === renderToken) el.innerHTML = `<div class="banner">${icon("alert")} ${esc(err.message)}</div>`;
    }
  }

  function skeleton(view) {
    if (view === "overview") {
      return `<div class="grid stats">${'<div class="skeleton" style="height:118px"></div>'.repeat(4)}</div>
        <div class="skeleton mt" style="height:250px"></div>
        <div class="grid two mt"><div class="skeleton" style="height:320px"></div><div class="skeleton" style="height:320px"></div></div>`;
    }
    return `<div class="skeleton" style="height:44px;max-width:420px;margin-bottom:14px"></div><div class="skeleton" style="height:420px"></div>`;
  }

  function check(res) {
    if (!res.ok) throw new Error(res.error || "Something went wrong.");
    return res;
  }

  // ---------------------------------------------------------------- overview
  VIEWS.overview = async () => {
    const d = check(await api("overview", rangeArgs()));
    updateAlertBadge(d.alerts);
    const multiDay = state.to - state.from > 86400000 + 60000;
    const topApp = d.topApps[0];

    const stats = `
      <div class="grid stats">
        <div class="card stat"><div class="label"><span class="ico">${icon("clock")}</span>Screen time</div>
          <div class="value">${dur(d.activeSeconds, true)}</div>
          <div class="sub">${d.firstActivity ? `${time(d.firstActivity)} – ${time(d.lastActivity)}` : "No activity yet"}${d.idleSeconds > 60 ? ` · ${dur(d.idleSeconds, true)} idle` : ""}</div></div>
        <div class="card stat sites"><div class="label"><span class="ico">${icon("globe")}</span>Websites</div>
          <div class="value">${d.uniqueSites}</div>
          <div class="sub">${d.visits} page visits · ${dur(d.webSeconds, true)} browsing</div></div>
        <div class="card stat private ${d.privateVisits ? "hot" : ""}"><div class="label"><span class="ico">${icon("incognito")}</span>Private browsing</div>
          <div class="value">${d.privateVisits}</div>
          <div class="sub">${d.privateVisits ? `${dur(d.privateSeconds, true)} in Incognito / InPrivate` : "No private windows used"}</div></div>
        <div class="card stat apps"><div class="label"><span class="ico">${icon("apps")}</span>Most used app</div>
          <div class="value" style="font-size:20px;margin-top:16px;white-space:nowrap;overflow:hidden;text-overflow:ellipsis">${topApp ? esc(topApp.app) : "—"}</div>
          <div class="sub">${topApp ? dur(topApp.seconds) : "No apps used"}</div></div>
      </div>`;

    const chart = multiDay
      ? barChart(d.daily.map((x) => ({ v: x.seconds, label: new Date(x.day + "T00:00").toLocaleDateString([], d.daily.length > 10 ? { day: "numeric" } : { weekday: "short" }), tip: `${new Date(x.day + "T00:00").toLocaleDateString([], { weekday: "short", month: "short", day: "numeric" })} · ${dur(x.seconds)}` })))
      : barChart(d.hourly.map((v, h) => ({ v, label: h % 3 === 0 ? hourLabel(h) : "", tip: `${hourLabel(h)}–${hourLabel((h + 1) % 24)} · ${dur(v)}` })));

    const maxSite = Math.max(1, ...d.topSites.map((s) => s.seconds));
    const sites = d.topSites.length
      ? `<div class="rank">${d.topSites.map((s) => `
          <button class="rank-row" data-goto-site="${esc(s.domain)}">${avatar(s.domain)}
            <div style="min-width:0"><div class="name"><span>${esc(s.domain)}</span>${s.privateVisits ? privBadge(s.privateVisits) : ""}</div>
            <div class="meter"><i style="width:${(s.seconds / maxSite) * 100}%"></i></div></div>
            <div class="time">${dur(s.seconds)}<small>${s.visits} visit${s.visits === 1 ? "" : "s"}</small></div></button>`).join("")}</div>`
      : emptyState("No websites yet", "Browsing in Chrome, Edge, Brave or Firefox shows up here.", "globe");

    const maxApp = Math.max(1, ...d.topApps.map((a) => a.seconds));
    const apps = d.topApps.length
      ? `<div class="rank">${d.topApps.map((a) => `
          <div class="rank-row">${avatar(a.app)}
            <div style="min-width:0"><div class="name"><span>${esc(a.app)}</span></div>
            <div class="meter"><i style="width:${(a.seconds / maxApp) * 100}%;background:linear-gradient(90deg,var(--good),var(--accent-2))"></i></div></div>
            <div class="time">${dur(a.seconds)}</div></div>`).join("")}</div>`
      : emptyState("No apps yet", "Apps used on this PC show up here.", "apps");

    const priv = d.recentPrivate.length ? `
      <div class="card mt">
        <div class="card-head"><h2 style="display:flex;align-items:center;gap:8px">${privBadge("Private")} Recent private browsing</h2>
          <button class="link" data-goto="sites-private">See all</button></div>
        <div class="priv-list">${d.recentPrivate.map((p) => `
          <div class="priv-item">${avatar(p.domain, "sm")}
            <div style="min-width:0"><div class="t">${esc(p.title || p.domain)}</div><div class="u">${esc(p.url || p.domain)}</div></div>
            <div class="when">${when(p.time)}<br><span class="muted small">${esc(p.browser || "")}${state.user ? "" : ` · ${esc(p.user)}`}</span></div></div>`).join("")}</div>
      </div>` : "";

    return `${stats}
      <div class="card mt">
        <div class="card-head"><h2>${multiDay ? "Screen time per day" : "Screen time by hour"}</h2><span class="muted small">Active time, idle excluded</span></div>
        ${chart}
      </div>
      ${priv}
      <div class="grid two mt">
        <div class="card"><div class="card-head"><h2>Top websites</h2><button class="link" data-goto="sites">All websites</button></div>${sites}</div>
        <div class="card"><div class="card-head"><h2>Top apps</h2><button class="link" data-goto="apps">All apps</button></div>${apps}</div>
      </div>`;
  };

  function hourLabel(h) {
    const d = new Date(); d.setHours(h, 0, 0, 0);
    return d.toLocaleTimeString([], { hour: "numeric" }).replace(":00", "").replace(" ", "").toLowerCase();
  }

  function barChart(points) {
    const max = Math.max(...points.map((p) => p.v), 0);
    const nice = max <= 0 ? 3600 : niceMax(max);
    return `<div class="chart">
      <div class="y"><span>${dur(nice, true)}</span><span>${dur(nice / 2, true)}</span><span>0</span></div>
      <div class="plot">${points.map((p, i) => `<div class="bar ${p.v ? "" : "zero"}" data-tip="${esc(p.tip)}"><i style="height:${Math.max(1, (p.v / nice) * 100)}%;animation-delay:${i * 12}ms"></i></div>`).join("")}</div>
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
        <div class="search">${icon("search")}<input type="search" id="siteSearch" placeholder="Search websites, page titles or links" value="${esc(state.search)}" /></div>
        <button class="chip ${state.privateOnly ? "on" : ""}" id="privToggle">${icon("incognito")}Private browsing only</button>
        <span class="count">${d.sites.length} site${d.sites.length === 1 ? "" : "s"}</span>
      </div>`;
    if (!d.sites.length) {
      return toolbar + `<div class="card">${state.search || state.privateOnly
        ? emptyState("Nothing matches", state.privateOnly ? "No private (Incognito / InPrivate) browsing in this period." : "Try a different search.", "search")
        : emptyState("No websites in this period", "Visited pages appear here with the time spent on each.", "globe")}</div>`;
    }
    return toolbar + `<div class="table">
      <div class="thead"><span>Website</span><span>Time</span><span>Visits</span><span>Private</span><span>Last visit</span><span></span></div>
      ${d.sites.map((s) => {
        const open = state.openSites.has(s.domain);
        return `<div class="trow ${open ? "open" : ""}" data-site="${esc(s.domain)}">
          <div class="site">${avatar(s.domain)}<b>${esc(s.domain)}</b></div>
          <div><div class="tm">${dur(s.seconds)}</div><div class="meter"><i style="width:${(s.seconds / max) * 100}%"></i></div></div>
          <div class="num">${s.visits}</div>
          <div>${s.privateVisits ? privBadge(s.privateVisits) : `<span class="muted">—</span>`}</div>
          <div class="num small">${when(s.lastVisit)}</div>
          <div class="chev">${icon("chev")}</div>
        </div>
        <div class="pages" ${open ? "" : "hidden"} data-pages="${esc(s.domain)}">${s.pages.map((p) => `
          <div class="page">
            <div style="min-width:0"><div class="pt">${esc(p.title || p.url || s.domain)}</div><div class="pu">${esc(p.url || "")}</div></div>
            <div>${p.incognito ? privBadge(p.browser ? `${p.browser} private` : "Private") : p.browser ? `<span class="badge neutral">${esc(p.browser)}</span>` : ""}</div>
            <div class="num">${dur(p.seconds)}</div>
            <div class="num">${when(p.lastVisit)}</div>
            <div>${p.url && /^https?:/.test(p.url) ? `<button class="icon-btn" data-open-url="${esc(p.url)}" title="Open in browser">${icon("ext")}</button>` : ""}</div>
          </div>`).join("")}</div>`;
      }).join("")}
    </div>`;
  };

  // ---------------------------------------------------------------- apps
  VIEWS.apps = async () => {
    const d = check(await api("apps", rangeArgs()));
    if (!d.apps.length) return `<div class="card">${emptyState("No apps in this period", "Every app used on this PC shows up here.", "apps")}</div>`;
    const max = Math.max(1, ...d.apps.map((a) => a.seconds));
    return `<div class="apps-grid">${d.apps.map((a) => `
      <div class="card app-card">
        <div class="top">${avatar(a.app)}<div style="min-width:0"><b>${esc(a.app)}</b><div class="muted">${esc(a.process)}.exe · last used ${when(a.lastUsed)}</div></div>
          <div class="big">${dur(a.seconds, true)}</div></div>
        <div class="meter"><i style="width:${(a.seconds / max) * 100}%"></i></div>
        <ul>${a.titles.slice(0, 5).map((t) => `<li><span>${esc(t.title)}</span><span>${dur(t.seconds)}</span></li>`).join("") || `<li><span class="muted">No window titles</span></li>`}</ul>
      </div>`).join("")}</div>`;
  };

  // ---------------------------------------------------------------- timeline
  VIEWS.timeline = async () => {
    const d = check(await api("timeline", rangeArgs()));
    if (!d.items.length) return `<div class="card">${emptyState("Nothing recorded in this period", "The timeline shows every app and page in order.", "clock")}</div>`;
    const days = new Map();
    for (const it of d.items) {
      const dt = new Date(it.start);
      const dayKey = dt.toDateString();
      if (!days.has(dayKey)) days.set(dayKey, { ms: it.start, hours: new Map() });
      const hours = days.get(dayKey).hours;
      const h = dt.getHours();
      if (!hours.has(h)) hours.set(h, []);
      hours.get(h).push(it);
    }
    let html = d.truncated ? `<div class="banner" style="background:var(--warn-soft);color:var(--warn);border-color:transparent">${icon("alert")} Showing the most recent 3,000 entries. Pick a shorter range to see everything.</div>` : "";
    for (const [, day] of days) {
      html += `<div class="tl-day"><h3>${dateLong(day.ms)}</h3>`;
      for (const [h, items] of day.hours) {
        html += `<div class="tl-hour"><div class="h">${hourLabel(h)}</div><div class="tl-items">${items.map((it) => `
          <div class="tl-item ${it.incognito ? "private" : ""} ${it.idle ? "idle" : ""}">
            ${avatar(it.domain || it.app, "sm")}
            <div style="min-width:0">
              <div class="t"><span>${esc(it.title || it.app)}</span>${it.incognito ? privBadge() : ""}${it.idle ? `<span class="badge idle">Idle</span>` : ""}</div>
              <div class="s">${esc(it.app)}${it.url ? ` · ${esc(it.url)}` : ""}${state.user ? "" : ` · ${esc(it.user)}`}</div>
            </div>
            <div class="d"><b>${dur((it.end - it.start) / 1000)}</b><span>${time(it.start)} – ${time(it.end)}</span></div>
          </div>`).join("")}</div></div>`;
      }
      html += `</div>`;
    }
    return html;
  };

  // ---------------------------------------------------------------- events
  const EVENT_INFO = {
    tracker_restarted: { t: "Tracker was closed", c: "warn", i: "alert" },
    login_failed: { t: "Wrong dashboard password", c: "danger", i: "key" },
    login: { t: "Dashboard unlocked", c: "good", i: "lock" },
    tracker_start: { t: "Tracking started", c: "", i: "eye" },
    service_start: { t: "Kinsight started", c: "", i: "power" },
    lock: { t: "PC locked", c: "", i: "lock" },
    unlock: { t: "PC unlocked", c: "", i: "lock" },
    logoff: { t: "Signed out / shut down", c: "", i: "power" },
    settings_changed: { t: "Settings changed", c: "", i: "gear" },
    password_changed: { t: "Password changed", c: "warn", i: "key" },
    data_cleared: { t: "Recorded data deleted", c: "danger", i: "trash" },
  };

  VIEWS.events = async () => {
    const d = check(await api("events", rangeArgs()));
    const alerts = d.events.filter((e) => e.kind === "tracker_restarted" || e.kind === "login_failed").length;
    updateAlertBadge(alerts);
    if (!d.events.length) return `<div class="card">${emptyState("No events in this period", "Sign-ins, locks and alerts appear here.", "bell")}</div>`;
    const intro = alerts
      ? `<div class="banner" style="background:var(--warn-soft);color:var(--warn);border-color:transparent">${icon("alert")} ${alerts} alert${alerts === 1 ? "" : "s"} in this period. "Tracker was closed" means someone ended Kinsight from Task Manager; it restarted automatically.</div>`
      : "";
    return intro + `<div class="ev-list">${d.events.map((e) => {
      const info = EVENT_INFO[e.kind] || { t: e.kind, c: "", i: "bell" };
      return `<div class="ev ${info.c}"><div class="ic">${icon(info.i)}</div>
        <div style="min-width:0"><b>${esc(info.t)}</b><div class="d">${esc(e.detail || "")}${e.user ? ` · ${esc(e.user)}` : ""}</div></div>
        <div class="when">${when(e.time)}</div></div>`;
    }).join("")}</div>`;
  };

  // ---------------------------------------------------------------- settings
  VIEWS.settings = async () => {
    const res = check(await api("getSettings"));
    const s = (state.settings = res.settings);
    const opt = (v, cur, label) => `<option value="${v}" ${+cur === v ? "selected" : ""}>${label}</option>`;
    return `<div class="settings">
      <div class="card">
        <div class="card-title"><div class="ico p">${icon("incognito")}</div><h2>Private browsing</h2></div>
        <div class="setting">
          <div><b>Block Incognito / InPrivate windows</b>
          <p>Turns off private windows in Chrome, Edge, Brave and Firefox, so all browsing stays in normal windows. Open browsers need to be closed and reopened.</p></div>
          <label class="switch"><input type="checkbox" id="setBlock" ${s.blockPrivateBrowsing ? "checked" : ""}/><span></span></label>
        </div>
        <div class="setting">
          <div><b>Private browsing is still recorded</b>
          <p>Even when allowed, pages opened in private windows are recorded and marked with ${privBadge()}.</p></div>
          <span class="badge good">Always on</span>
        </div>
      </div>

      <div class="card">
        <div class="card-title"><div class="ico">${icon("lock")}</div><h2>Security</h2></div>
        <div class="setting">
          <div><b>Lock the dashboard automatically</b><p>Asks for the password again after this much inactivity.</p></div>
          <select id="setAutoLock">${opt(2, s.autoLockMinutes, "After 2 minutes")}${opt(5, s.autoLockMinutes, "After 5 minutes")}${opt(10, s.autoLockMinutes, "After 10 minutes")}${opt(30, s.autoLockMinutes, "After 30 minutes")}${opt(0, s.autoLockMinutes, "Never")}</select>
        </div>
        <div class="setting" style="display:block">
          <b>Change password</b>
          <form class="form-row" id="pwForm" style="margin-top:10px" autocomplete="off">
            <label>Current<input type="password" id="pwCur" /></label>
            <label>New<input type="password" id="pwNew" /></label>
            <label>Confirm new<input type="password" id="pwNew2" /></label>
            <button class="btn" type="submit">Change</button>
          </form>
        </div>
      </div>

      <div class="card">
        <div class="card-title"><div class="ico">${icon("clock")}</div><h2>Data</h2></div>
        <div class="setting">
          <div><b>Keep history for</b><p>Older activity is deleted automatically. Everything stays on this PC.</p></div>
          <select id="setRetention">${opt(30, s.retentionDays, "30 days")}${opt(90, s.retentionDays, "90 days")}${opt(180, s.retentionDays, "6 months")}${opt(365, s.retentionDays, "1 year")}${opt(730, s.retentionDays, "2 years")}</select>
        </div>
        <div class="setting">
          <div><b>Delete all recorded activity</b><p>Removes every website, app and event recorded so far. This can't be undone.</p></div>
          <button class="btn danger" id="clearBtn">${icon("trash")}Delete everything</button>
        </div>
      </div>

      <div class="card">
        <div class="card-title"><div class="ico">${icon("shield")}</div><h2>Keeping Kinsight running</h2></div>
        <p class="muted" style="margin:0">Give your children <b>standard</b> Windows accounts (not administrator). Then they can't stop the Kinsight service, uninstall it, or read its data. If they close the tray tracker, it restarts within seconds and an alert appears under <b>Alerts &amp; events</b>.</p>
      </div>
    </div>`;
  };

  async function saveSetting(patch, message) {
    const res = await api("saveSettings", patch);
    if (res.ok) { state.settings = res.settings; toast(message); }
    else toast(res.error, "bad");
  }

  function confirmModal({ title, text, action, danger, needsPassword }) {
    return new Promise((resolve) => {
      const m = $("#modal");
      m.innerHTML = `<div class="modal-card"><h2>${esc(title)}</h2><p>${esc(text)}</p>
        ${needsPassword ? `<input type="password" id="modalPw" placeholder="Your Kinsight password" />` : ""}
        <div class="modal-actions"><button class="btn" data-m="cancel">Cancel</button><button class="btn ${danger ? "danger" : "primary"}" data-m="ok">${esc(action)}</button></div></div>`;
      m.hidden = false;
      const pw = $("#modalPw");
      if (pw) pw.focus();
      const done = (ok) => { const v = pw ? pw.value : ""; m.hidden = true; m.innerHTML = ""; resolve(ok ? v || true : false); };
      m.onclick = (e) => {
        if (e.target === m) done(false);
        const b = e.target.closest("[data-m]");
        if (b) done(b.dataset.m === "ok");
      };
      m.onkeydown = (e) => { if (e.key === "Enter") done(true); if (e.key === "Escape") done(false); };
    });
  }

  // ---------------------------------------------------------------- view bindings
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
      $("#setBlock").addEventListener("change", (e) => saveSetting({ blockPrivateBrowsing: e.target.checked },
        e.target.checked ? "Private windows blocked. Restart open browsers." : "Private windows allowed again."));
      $("#setAutoLock").addEventListener("change", (e) => saveSetting({ autoLockMinutes: +e.target.value }, "Auto-lock updated."));
      $("#setRetention").addEventListener("change", (e) => saveSetting({ retentionDays: +e.target.value }, "History length updated."));
      $("#pwForm").addEventListener("submit", async (e) => {
        e.preventDefault();
        const cur = $("#pwCur").value, n1 = $("#pwNew").value, n2 = $("#pwNew2").value;
        if (n1.length < 6) return toast("New password must be at least 6 characters.", "bad");
        if (n1 !== n2) return toast("New passwords don't match.", "bad");
        const res = await send({ type: "changePassword", current: cur, next: n1 });
        if (!res.ok) return toast(res.error, "bad");
        toast("Password changed. Please unlock again.");
        lock("Password changed. Use your new password.");
      });
      $("#clearBtn").addEventListener("click", async () => {
        const pw = await confirmModal({
          title: "Delete all recorded activity?",
          text: "Every website, app and event recorded so far will be permanently deleted. Enter your password to confirm.",
          action: "Delete everything", danger: true, needsPassword: true,
        });
        if (!pw) return;
        const res = await api("clearData", { password: pw === true ? "" : pw });
        toast(res.ok ? "All recorded activity deleted." : res.error, res.ok ? "good" : "bad");
      });
    }
  }

  // Delegated clicks inside views
  $("#view").addEventListener("click", (e) => {
    const row = e.target.closest(".trow");
    const openUrl = e.target.closest("[data-open-url]");
    const goto = e.target.closest("[data-goto]");
    const gotoSite = e.target.closest("[data-goto-site]");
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
  tip.className = "tip"; tip.hidden = true; document.body.append(tip);
  $("#view").addEventListener("mouseover", (e) => {
    const bar = e.target.closest("[data-tip]");
    if (!bar) { tip.hidden = true; return; }
    const r = bar.getBoundingClientRect();
    tip.textContent = bar.dataset.tip;
    tip.style.left = `${r.left + r.width / 2}px`;
    tip.style.top = `${r.top + r.height - bar.firstElementChild.getBoundingClientRect().height}px`;
    tip.hidden = false;
  });
  $("#view").addEventListener("mouseleave", () => { tip.hidden = true; });

  // ---------------------------------------------------------------- chrome wiring
  function applyTheme(theme) {
    document.documentElement.dataset.theme = theme;
    $("#themeBtn use").setAttribute("href", theme === "dark" ? "#i-sun" : "#i-moon");
    $("#themeBtn span").textContent = theme === "dark" ? "Light mode" : "Dark mode";
    try { localStorage.setItem("kinsight-theme", theme); } catch { /* ignore */ }
  }

  function wire() {
    let theme = "dark";
    try { theme = localStorage.getItem("kinsight-theme") || "dark"; } catch { /* ignore */ }
    applyTheme(theme);
    $("#themeBtn").addEventListener("click", () => applyTheme(document.documentElement.dataset.theme === "dark" ? "light" : "dark"));

    $("#lockForm").addEventListener("submit", submitLock);
    $$(".pw-toggle").forEach((b) => b.addEventListener("click", () => {
      const input = $("#" + b.dataset.target);
      input.type = input.type === "password" ? "text" : "password";
      $("#pw2").type = input.type;
    }));
    const updateStrength = () => {
      if (mode !== "setup") return;
      const s = strength($("#pw1").value);
      $("#strength").dataset.s = s;
      $("#strengthText").textContent = ["Use at least 6 characters. Longer is stronger.", "Weak", "Okay", "Good", "Strong"][s];
    };
    $("#pw1").addEventListener("input", updateStrength);

    $("#nav").addEventListener("click", (e) => { const b = e.target.closest("button[data-view]"); if (b) show(b.dataset.view); });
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

    // Keep "today" fresh while the dashboard is open.
    setInterval(() => {
      if (!$("#app").hidden && (state.range === "today") && ["overview"].includes(state.view) && document.hasFocus()) {
        setRange("today");
        show(state.view);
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
      if (demo.theme) applyTheme(demo.theme);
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
