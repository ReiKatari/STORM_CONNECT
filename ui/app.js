// STORM CONNECT 2.0.0 - Unified Pure-Rust STORM HYPER VELVET 2.0.0 WebUI Controller (Windows & Android)
(function () {
  "use strict";

  const THEMES = [
    { name: "MIDNIGHT", key: "midnight", bg: "#0D0B18", card: "#191330", text: "#F8FAFC" },
    { name: "NIGHT", key: "night", bg: "#040508", card: "#101520", text: "#EEF2FA" },
    { name: "DARK", key: "dark", bg: "#111318", card: "#1D2028", text: "#F4F4F6" },
    { name: "DAY", key: "day", bg: "#F4F6FB", card: "#FFFFFF", text: "#0F172A" },
    { name: "FANTASY", key: "fantasy", bg: "#0E1324", card: "#1C1836", text: "#FEF9C3" },
    { name: "CYBERPUNK", key: "cyberpunk", bg: "#0B0A10", card: "#180F2C", text: "#F8FAFC" },
    { name: "WARHAMMER 40K", key: "warhammer", bg: "#0C0A08", card: "#211A16", text: "#FEF3C7" },
    { name: "ELEMENTAL", key: "elemental", bg: "#091318", card: "#11242D", text: "#EFFAFD" },
    { name: "STORM", key: "storm", bg: "#070B1A", card: "#111E40", text: "#F1F5FF" }
  ];

  const ACCENTS = [
    { name: "Violet", hex: "#8B5CF6", top: "#7C3AED", bot: "#6D28D9" },
    { name: "Cyan", hex: "#06B6D4", top: "#0E7490", bot: "#155E75" },
    { name: "Blue", hex: "#3B82F6", top: "#2563EB", bot: "#1D4ED8" },
    { name: "Indigo", hex: "#6366F1", top: "#4F46E5", bot: "#4338CA" },
    { name: "Teal", hex: "#14B8A6", top: "#0F766E", bot: "#115E59" },
    { name: "Emerald", hex: "#10B981", top: "#047857", bot: "#065F46" },
    { name: "Lime", hex: "#84CC16", top: "#4D7C0F", bot: "#3F6212" },
    { name: "Amber", hex: "#F59E0B", top: "#B45309", bot: "#92400E" },
    { name: "Orange", hex: "#F97316", top: "#C2410C", bot: "#9A3412" },
    { name: "Crimson", hex: "#EF4444", top: "#DC2626", bot: "#B91C1C" },
    { name: "Rose", hex: "#F43F5E", top: "#E11D48", bot: "#BE123C" },
    { name: "Pink", hex: "#EC4899", top: "#DB2777", bot: "#BE185D" },
    { name: "Platinum", hex: "#E2E8F0", top: "#475569", bot: "#334155" }
  ];

  const FONTS = [
    { name: "Century Gothic", css: "'Century Gothic', 'Inter', sans-serif" },
    { name: "Inter Variable", css: "'Inter', sans-serif" },
    { name: "Plus Jakarta Sans", css: "'Plus Jakarta Sans', 'Inter', sans-serif" },
    { name: "Geist Sans", css: "'Geist', 'Inter', sans-serif" },
    { name: "Manrope", css: "'Manrope', 'Inter', sans-serif" },
    { name: "Outfit", css: "'Outfit', 'Inter', sans-serif" },
    { name: "Montserrat", css: "'Montserrat', 'Inter', sans-serif" },
    { name: "Rubik", css: "'Rubik', 'Inter', sans-serif" },
    { name: "Orbitron", css: "'Rajdhani', 'Geist', sans-serif" },
    { name: "JetBrains Mono", css: "'JetBrains Mono', monospace" },
    { name: "Fira Code", css: "'JetBrains Mono', monospace" }
  ];

  const urlParams = new URLSearchParams(window.location.search);
  const TOKEN = urlParams.get("token") || "";
  const $ = (id) => document.getElementById(id);

  let state = null;
  let currentView = "dashboard";
  let localPath = "";
  let remotePath = "";
  let zoomMode = "fit";
  let zoomLevel = 1.0;
  let viewerWs = null;
  let activeConsentId = null;
  let authModalDismissed = false;
  let lastMouseMoveMs = 0;

  async function api(path, body) {
    const opts = {
      method: body !== undefined ? "POST" : "GET",
      headers: { "X-Storm-Token": TOKEN }
    };
    if (body !== undefined) {
      opts.headers["Content-Type"] = "application/json";
      opts.body = JSON.stringify(body);
    }
    const res = await fetch(path, opts);
    return res.json().catch(() => ({}));
  }

  function toast(kind, text) {
    const stack = $("toastStack");
    if (!stack || !text) return;
    const el = document.createElement("div");
    el.className = "toast-item " + (kind || "info");
    el.textContent = text;
    stack.appendChild(el);
    setTimeout(() => { el.classList.add("fade"); setTimeout(() => el.remove(), 300); }, 3600);
  }

  function t(key, fallback) {
    const lang = (state && state.resolved_language) || "en";
    return (window.StormI18n && window.StormI18n.t(lang, key, fallback)) || fallback || key;
  }

  function applyI18n() {
    const lang = (state && state.resolved_language) || "en";
    const rtl = window.StormI18n && window.StormI18n.isRtl(lang);
    document.documentElement.lang = lang;
    document.documentElement.dir = rtl ? "rtl" : "ltr";
    document.querySelectorAll("[data-i18n]").forEach((el) => {
      const k = el.getAttribute("data-i18n");
      const val = t(k, el.textContent);
      if (val) el.textContent = val;
    });
    document.querySelectorAll("[data-i18n-placeholder]").forEach((el) => {
      const k = el.getAttribute("data-i18n-placeholder");
      el.setAttribute("placeholder", t(k, el.getAttribute("placeholder")));
    });
    renderGuide();
  }

  function applyAppearance(s) {
    if (!s) return;
    const themeObj = THEMES.find((x) => x.name === (s.theme || "").toUpperCase() || x.key === (s.theme || "").toLowerCase()) || THEMES[0];
    document.body.className = "theme-" + themeObj.key + (s.reduced_motion ? " reduced-motion" : "");
    if (state && state.platform === "android") {
      document.body.classList.add("platform-android");
    }

    const acc = ACCENTS.find((a) => a.hex.toUpperCase() === (s.accent || "").toUpperCase()) || ACCENTS[0];
    const hexClean = acc.hex.replace("#", "");
    const r = parseInt(hexClean.slice(0, 2), 16) || 139;
    const g = parseInt(hexClean.slice(2, 4), 16) || 92;
    const b = parseInt(hexClean.slice(4, 6), 16) || 246;
    const root = document.documentElement.style;
    root.setProperty("--accent", acc.hex);
    root.setProperty("--accent-rgb", `${r}, ${g}, ${b}`);
    root.setProperty("--s-btn-top", acc.top);
    root.setProperty("--s-btn-bot", acc.bot);

    const fontObj = FONTS.find((f) => f.name === s.font) || FONTS[0];
    root.setProperty("--font-family", fontObj.css);

    let scaleNum = 1.0;
    if (s.ui_scale && s.ui_scale !== "auto") {
      const parsed = parseFloat(String(s.ui_scale).replace("%", ""));
      if (!isNaN(parsed)) scaleNum = Math.min(2.0, Math.max(0.75, parsed / 100));
    }
    document.documentElement.style.fontSize = Math.round(13 * scaleNum) + "px";

    const sb = $("sidebar");
    if (sb) sb.classList.toggle("collapsed", !!s.sidebar_collapsed);
  }

  function switchView(view) {
    currentView = view;
    document.querySelectorAll(".view-pane").forEach((p) => p.classList.add("hidden"));
    const pane = $("view-" + view);
    if (pane) pane.classList.remove("hidden");
    document.querySelectorAll(".nav-pill").forEach((b) => b.classList.toggle("active", b.getAttribute("data-view") === view));
    if (view === "files") {
      loadLocalFiles(localPath);
      if (state && state.client && state.client.connected) loadRemoteFiles(remotePath);
    }
    if (view === "viewer") {
      const host = $("viewerCanvasHost");
      if (host) host.focus();
    }
  }

  function buildAppearanceControls() {
    const tg = $("themeSwatches");
    if (tg) {
      tg.innerHTML = "";
      THEMES.forEach((th) => {
        const b = document.createElement("button");
        b.type = "button";
        b.className = "swatch-btn hv-facet-field";
        b.dataset.theme = th.name;
        b.innerHTML = `<span class="swatch-dot" style="background:${th.bg};border-color:${th.card}"></span><span>${th.name}</span>`;
        b.onclick = () => api("/api/settings", { theme: th.name });
        tg.appendChild(b);
      });
    }

    const ag = $("accentSwatches");
    if (ag) {
      ag.innerHTML = "";
      ACCENTS.forEach((ac) => {
        const b = document.createElement("button");
        b.type = "button";
        b.className = "accent-pill";
        b.dataset.accent = ac.hex;
        b.style.background = `linear-gradient(180deg, ${ac.top}, ${ac.bot})`;
        b.textContent = ac.name;
        b.onclick = () => api("/api/settings", { accent: ac.hex });
        ag.appendChild(b);
      });
    }

    const sf = $("selFont");
    if (sf) {
      sf.innerHTML = FONTS.map((f) => `<option value="${f.name}">${f.name}</option>`).join("");
      sf.onchange = () => api("/api/settings", { font: sf.value });
    }

    const sl = $("selLanguage");
    if (sl && window.StormI18n) {
      sl.innerHTML = `<option value="auto">Auto (OS)</option>` +
        window.StormI18n.LANGUAGES.map((l) => `<option value="${l.code}">${l.name}</option>`).join("");
      sl.onchange = () => api("/api/settings", { language: sl.value });
    }

    const su = $("selUiScale");
    if (su) su.onchange = () => api("/api/settings", { ui_scale: su.value });

    const rm = $("chkReducedMotion");
    if (rm) rm.onchange = () => api("/api/settings", { reduced_motion: rm.checked });
  }

  function renderState(next) {
    state = next;
    const s = state.settings || {};
    const host = state.host || {};
    const cl = state.client || {};

    applyAppearance(s);
    applyI18n();

    // Hide desktop-only window controls on Android
    if (state.platform === "android") {
      const wc = $("winControls");
      if (wc) wc.classList.add("hidden");
    }

    // Sidebar telemetry
    $("statStormId").textContent = state.storm_id_formatted || "-";
    $("statEngine").textContent = (state.system && state.system.engine) || "Rust";
    $("statHw").textContent = state.system ? `${state.system.ram_gb} GB / ${state.system.cores}T` : "-";
    $("statRelay").textContent = host.relay_connected ? "Relay OK" : (host.mesh_connected ? "Mesh OK" : "Direct");

    // Dashboard host card
    $("lblHostStormId").textContent = state.storm_id_formatted || "-";
    if (host.supported) {
      $("hostRunningPill").textContent = host.running ? "HOST READY" : "STOPPED";
      $("lblHostPin").textContent = host.current_pin || "------";
      $("btnToggleHost").textContent = host.running ? t("StopHost", "Stop Host") : t("StartHost", "Start Host");
      $("lblHostMeta").textContent = `LAN: ${host.local_ip || "-"} | Relay: ${host.relay_connected ? "ON" : "OFF"} | Mesh: ${host.mesh_connected ? "ON" : "OFF"} | Clients: ${host.active_incoming_sessions || 0}`;
    } else {
      $("hostRunningPill").textContent = "CLIENT MODE";
      $("hostPinRow").classList.add("hidden");
      $("hostActionsRow").classList.add("hidden");
    }

    // Client status
    $("dashClientStatus").textContent = cl.status_text || "Ready";
    $("btnDisconnectDash").classList.toggle("hidden", !cl.connected && !cl.connecting);
    $("btnOpenViewerDash").classList.toggle("hidden", !cl.connected);
    $("viewerLiveBadge").classList.toggle("hidden", !cl.connected);
    $("liveStatusText").textContent = cl.connected ? "SESSION LIVE" : (host.running ? "HOST READY" : "READY");

    // Viewer header & monitors
    $("lblViewerPeer").textContent = cl.connected ? `${cl.peer_host_name || cl.peer_storm_id} (${cl.connection_mode})` : "Not connected";
    $("lblViewerSas").textContent = `SAS: ${cl.sas_fingerprint || "-"}`;
    $("lblViewerTelemetry").textContent = `${cl.fps || 0} FPS | ${cl.rtt_ms || 0} ms | ${cl.kbps || 0} kbps`;
    $("viewerEmptyOverlay").classList.toggle("hidden", !!(cl.connected && cl.frame_width > 0));
    if (!cl.connected) {
      $("viewerOverlayMsg").textContent = cl.status_text || "Connect to a device from the Connect tab.";
    }

    const selMon = $("selMonitor");
    if (selMon && Array.isArray(cl.monitors)) {
      const wantOpts = [{ index: -1, name: "All Monitors" }, ...cl.monitors];
      if (selMon.options.length !== wantOpts.length) {
        selMon.innerHTML = wantOpts.map((m) => `<option value="${m.index}">${m.name}</option>`).join("");
      }
      selMon.value = String(cl.active_monitor ?? 0);
    }

    // Auth modal trigger
    if (cl.auth_required && !authModalDismissed) {
      $("modalAuth").classList.remove("hidden");
    } else if (!cl.auth_required) {
      $("modalAuth").classList.add("hidden");
      authModalDismissed = false;
    }

    // Consent modal
    if (Array.isArray(state.pending_consents) && state.pending_consents.length > 0) {
      const c = state.pending_consents[0];
      activeConsentId = c.request_id;
      $("consentDetails").textContent = `${c.client_name} (${c.client_storm_id}) wants to connect via ${c.mode}.`;
      $("consentSas").textContent = `SAS: ${c.sas_fingerprint}`;
      $("modalConsent").classList.remove("hidden");
    } else {
      activeConsentId = null;
      $("modalConsent").classList.add("hidden");
    }

    // LAN peers
    renderLanPeers(state.lan_peers || []);

    // Address book
    renderAddressBook(state.address_book || []);

    // Network inputs (sync only if not focused)
    syncInput("inpRelayUrl", s.relay_url || "");
    syncInput("inpDirectPort", s.direct_port || 7440);
    syncInput("inpUdpPort", s.udp_port || 7444);
    $("chkRelayFallback").checked = !!s.use_relay_fallback;
    $("chkLanDiscovery").checked = !!s.enable_lan_discovery;
    $("chkEmbeddedRelay").checked = !!s.enable_embedded_relay;
    $("txtInviteCode").value = (state.diagnostics && state.diagnostics.invite_code) || host.invite_code || "";
    renderNetworkDiag(state.diagnostics, host);

    // Settings controls
    document.querySelectorAll(".swatch-btn").forEach((b) => b.classList.toggle("active", b.dataset.theme === (s.theme || "").toUpperCase()));
    document.querySelectorAll(".accent-pill").forEach((b) => b.classList.toggle("active", b.dataset.accent === (s.accent || "").toUpperCase()));
    if ($("selFont") && document.activeElement !== $("selFont")) $("selFont").value = s.font || "Century Gothic";
    if ($("selLanguage") && document.activeElement !== $("selLanguage")) $("selLanguage").value = s.language || "auto";
    if ($("selUiScale") && document.activeElement !== $("selUiScale")) $("selUiScale").value = s.ui_scale || "auto";
    $("chkReducedMotion").checked = !!s.reduced_motion;

    syncInput("inpDeviceName", s.device_name || "");
    syncInput("inpDownloadDir", s.download_dir || "");
    $("chkCloseToTray").checked = !!s.close_to_tray;
    $("chkSyncEco").checked = !!s.sync_ecosystem_profile;
    $("chkLowRam").checked = !!s.low_ram_mode;
    $("chkAllowPinConsent").checked = !!s.allow_pin_consent;
    $("chkAllowUnattended").checked = !!s.allow_unattended;
    const dp = s.default_permissions || {};
    $("permControl").checked = dp.AllowControl !== false;
    $("permClipboard").checked = dp.AllowClipboard !== false;
    $("permFiles").checked = dp.AllowFileTransfer !== false;
    $("permActions").checked = dp.AllowSystemActions !== false;

    // Audit logs
    renderAuditLogs(state.audit_logs || []);

    // About & statusbar
    $("lblAboutVersion").textContent = state.version || "2.0.0";
    $("sbVersion").textContent = `${state.version || "2.0.0"} | Pure Rust${state.portable ? " Portable" : ""}`;
    $("sbStatus").textContent = host.running ? `Host ${state.storm_id_formatted} | LAN ${host.local_ip}` : `Client ${state.storm_id_formatted}`;
    $("sbSession").textContent = cl.connected ? `${cl.peer_host_name || cl.peer_storm_id} (${cl.fps || 0} FPS, ${cl.rtt_ms || 0} ms)` : "Idle";

    // Update badge
    const upd = state.update;
    const pill = $("btnUpdatePill");
    if (upd && upd.has_update) {
      pill.textContent = `Update ${upd.latest_version}`;
      pill.classList.remove("hidden");
    } else {
      pill.classList.add("hidden");
    }
  }

  function syncInput(id, val) {
    const el = $(id);
    if (el && document.activeElement !== el) el.value = val;
  }

  function renderLanPeers(peers) {
    const grid = $("lanPeersGrid");
    $("lblLanCount").textContent = String(peers.length);
    if (!peers.length) {
      grid.innerHTML = `<div class="empty-hint">${t("NoLanPeers", "No LAN peers discovered yet.")}</div>`;
      return;
    }
    grid.innerHTML = "";
    peers.forEach((p) => {
      const card = document.createElement("div");
      card.className = "device-card hv-facet-field";
      card.innerHTML = `
        <div class="device-title">${esc(p.host_name)}</div>
        <div class="device-meta">${esc(p.local_ip)}:${p.direct_port} | ID ${esc(p.storm_id)} | ${p.monitor_count} display(s)</div>
        <div class="toolbar mt-8">
          <button class="btn-3d primary sm" type="button">Connect Direct</button>
        </div>`;
      card.querySelector("button").onclick = () => {
        $("inpTarget").value = `${p.local_ip}:${p.direct_port}`;
        doConnect(`${p.local_ip}:${p.direct_port}`);
      };
      grid.appendChild(card);
    });
  }

  function renderAddressBook(list) {
    const q = ($("inpBookSearch") && $("inpBookSearch").value || "").trim().toLowerCase();
    const filtered = list.filter((e) => !q || (e.name || "").toLowerCase().includes(q) || (e.storm_id || "").includes(q) || (e.direct_host || "").toLowerCase().includes(q));
    const grid = $("addressBookGrid");
    if (!filtered.length) {
      grid.innerHTML = `<div class="empty-hint">${t("NoDevicesYet", "No saved devices yet.")}</div>`;
      return;
    }
    grid.innerHTML = "";
    filtered.forEach((e) => {
      const card = document.createElement("div");
      card.className = "device-card hv-facet-field";
      card.innerHTML = `
        <div class="device-title">${esc(e.name || e.storm_id_formatted)}</div>
        <div class="device-meta">ID: ${esc(e.storm_id_formatted || "-")} | Host: ${esc(e.direct_host || "-")}:${e.port || 7440}</div>
        <div class="device-meta">MAC: ${esc(e.mac_address || "-")} ${e.has_saved_password ? "| DPAPI Vault" : ""}</div>
        <div class="toolbar mt-8">
          <button class="btn-3d primary sm act-conn" type="button">Connect</button>
          ${e.mac_address ? `<button class="btn-3d emerald sm act-wol" type="button">Wake-on-LAN</button>` : ""}
          <button class="btn-3d sm act-edit" type="button">Edit</button>
          <button class="btn-3d danger sm act-del" type="button">Delete</button>
        </div>`;
      card.querySelector(".act-conn").onclick = () => {
        const tgt = e.direct_host ? `${e.direct_host}:${e.port || 7440}` : e.storm_id;
        doConnect(tgt, null, !!e.unattended_mode, e.id);
      };
      const wolBtn = card.querySelector(".act-wol");
      if (wolBtn) wolBtn.onclick = () => api("/api/wol", { mac: e.mac_address });
      card.querySelector(".act-edit").onclick = () => openDeviceModal(e);
      card.querySelector(".act-del").onclick = () => api("/api/addressbook/delete", { id: e.id });
      grid.appendChild(card);
    });
  }

  function renderNetworkDiag(diag, host) {
    const el = $("netDiagList");
    if (!el) return;
    const rows = [
      ["Local IPv4", (diag && diag.local_ip) || (host && host.local_ip) || "-"],
      ["Global IPv6", (diag && diag.global_ipv6) || "-"],
      ["STUN UDP Endpoint", (diag && diag.stun_udp_endpoint) || (host && host.public_udp) || "-"],
      ["NAT-PMP Mapped TCP", (diag && diag.nat_pmp_port) ? `${diag.nat_pmp_external}:${diag.nat_pmp_port}` : "-"],
      ["Relay Health", diag ? (diag.relay_reachable ? "REACHABLE" : "OFFLINE") : (host && host.relay_connected ? "CONNECTED" : "-")],
      ["Embedded Relay Hub", (host && host.embedded_relay_running) ? "ACTIVE (:7443 / :7444)" : "STOPPED"]
    ];
    el.innerHTML = rows.map(([k, v]) => `<div class="kv-row"><span class="hv-field-label">${esc(k)}</span><strong class="tabular">${esc(String(v))}</strong></div>`).join("");
  }

  function renderAuditLogs(logs) {
    const el = $("auditLogList");
    if (!el) return;
    if (!logs.length) {
      el.innerHTML = `<div class="empty-hint">No audit events recorded yet.</div>`;
      return;
    }
    el.innerHTML = logs.slice(0, 60).map((l) => `
      <div class="audit-row">
        <span class="pill-tag">${esc(l.direction)}</span>
        <strong>${esc(l.peer)}</strong>
        <span>${esc(l.result)} - ${esc(l.details)}</span>
        <span class="muted-meta">${esc((l.timestamp_utc || "").slice(0, 19).replace("T", " "))}</span>
      </div>`).join("");
  }

  function renderGuide() {
    const q = ($("inpGuideSearch") && $("inpGuideSearch").value || "").trim().toLowerCase();
    const lang = (state && state.resolved_language) || "en";
    const topics = (window.StormGuide && window.StormGuide.getTopics(lang)) || [];
    const filtered = topics.filter((x) => !q || x.title.toLowerCase().includes(q) || x.body.toLowerCase().includes(q) || x.tag.toLowerCase().includes(q));
    const el = $("guideCards");
    if (!el) return;
    el.innerHTML = filtered.map((tp) => `
      <div class="hv-card hv-facet-field">
        <div class="card-head"><span class="card-title">${esc(tp.title)}</span><span class="pill-tag">${esc(tp.tag)}</span></div>
        <p class="muted-body mt-6">${esc(tp.body)}</p>
      </div>`).join("");
  }

  // =========================================================================
  // 60 FPS GPU Binary JPEG Tile Viewer + Mouse/Touch/Keyboard Forwarding
  // =========================================================================
  function initViewerWebSocket() {
    const proto = window.location.protocol === "https:" ? "wss:" : "ws:";
    const wsUrl = `${proto}//${window.location.host}/ws/viewer?token=${encodeURIComponent(TOKEN)}`;
    const ws = new WebSocket(wsUrl);
    ws.binaryType = "arraybuffer";
    viewerWs = ws;

    const canvas = $("remoteCanvas");
    const ctx = canvas.getContext("2d", { alpha: false });

    ws.onmessage = async (ev) => {
      if (!(ev.data instanceof ArrayBuffer)) return;
      const dv = new DataView(ev.data);
      if (dv.byteLength < 11) return;
      const fw = dv.getInt32(1, true);
      const fh = dv.getInt32(5, true);
      const count = dv.getUint16(9, true);
      if (fw > 0 && fh > 0 && (canvas.width !== fw || canvas.height !== fh)) {
        canvas.width = fw;
        canvas.height = fh;
        applyCanvasZoom();
      }
      $("viewerEmptyOverlay").classList.add("hidden");

      let pos = 11;
      for (let i = 0; i < count; i++) {
        if (pos + 20 > dv.byteLength) break;
        const x = dv.getInt32(pos, true);
        const y = dv.getInt32(pos + 4, true);
        const w = dv.getInt32(pos + 8, true);
        const h = dv.getInt32(pos + 12, true);
        const jlen = dv.getInt32(pos + 16, true);
        pos += 20;
        if (jlen <= 0 || pos + jlen > dv.byteLength) break;
        const slice = ev.data.slice(pos, pos + jlen);
        pos += jlen;
        try {
          const bmp = await createImageBitmap(new Blob([slice], { type: "image/jpeg" }));
          ctx.drawImage(bmp, x, y, w, h);
          bmp.close();
        } catch (_) {}
      }
    };

    ws.onclose = () => {
      setTimeout(initViewerWebSocket, 1500);
    };
  }

  function sendWsInput(obj) {
    if (viewerWs && viewerWs.readyState === WebSocket.OPEN && state && state.client && state.client.connected) {
      viewerWs.send(JSON.stringify(obj));
    }
  }

  function applyCanvasZoom() {
    const canvas = $("remoteCanvas");
    if (!canvas) return;
    if (zoomMode === "fit") {
      canvas.style.width = "100%";
      canvas.style.height = "100%";
      canvas.style.objectFit = "contain";
    } else {
      canvas.style.width = Math.round(canvas.width * zoomLevel) + "px";
      canvas.style.height = Math.round(canvas.height * zoomLevel) + "px";
      canvas.style.objectFit = "fill";
    }
  }

  function canvasNormCoords(e) {
    const canvas = $("remoteCanvas");
    const rect = canvas.getBoundingClientRect();
    let effX = rect.left, effY = rect.top, effW = rect.width, effH = rect.height;
    if (zoomMode === "fit" && canvas.width > 0 && canvas.height > 0) {
      const aspect = canvas.width / canvas.height;
      const boxAspect = rect.width / rect.height;
      if (boxAspect > aspect) {
        effW = rect.height * aspect;
        effX = rect.left + (rect.width - effW) / 2;
      } else {
        effH = rect.width / aspect;
        effY = rect.top + (rect.height - effH) / 2;
      }
    }
    const nx = Math.min(1, Math.max(0, (e.clientX - effX) / Math.max(1, effW)));
    const ny = Math.min(1, Math.max(0, (e.clientY - effY) / Math.max(1, effH)));
    return [nx, ny];
  }

  function mapMouseButton(btn) {
    if (btn === 0) return 1;
    if (btn === 2) return 2;
    if (btn === 1) return 3;
    if (btn === 3) return 4;
    if (btn === 4) return 5;
    return 1;
  }

  function bindViewerInput() {
    const canvas = $("remoteCanvas");
    const host = $("viewerCanvasHost");
    canvas.addEventListener("contextmenu", (e) => e.preventDefault());
    canvas.addEventListener("mousemove", (e) => {
      const now = performance.now();
      if (now - lastMouseMoveMs < 14) return;
      lastMouseMoveMs = now;
      const [x, y] = canvasNormCoords(e);
      sendWsInput({ t: "m", x, y, b: 0, a: 0, w: 0 });
    });
    canvas.addEventListener("mousedown", (e) => {
      host.focus();
      const [x, y] = canvasNormCoords(e);
      sendWsInput({ t: "m", x, y, b: mapMouseButton(e.button), a: 1, w: 0 });
    });
    canvas.addEventListener("mouseup", (e) => {
      const [x, y] = canvasNormCoords(e);
      sendWsInput({ t: "m", x, y, b: mapMouseButton(e.button), a: 2, w: 0 });
    });
    canvas.addEventListener("wheel", (e) => {
      e.preventDefault();
      const [x, y] = canvasNormCoords(e);
      const delta = e.deltaY < 0 ? 120 : -120;
      sendWsInput({ t: "m", x, y, b: 0, a: 3, w: delta });
    }, { passive: false });

    // Touch controls (tap = LMB, long-press = RMB, 2-finger drag = scroll)
    let lpTimer = null;
    canvas.addEventListener("touchstart", (e) => {
      if (e.touches.length === 1) {
        const touch = e.touches[0];
        const [x, y] = canvasNormCoords(touch);
        sendWsInput({ t: "m", x, y, b: 0, a: 0, w: 0 });
        lpTimer = setTimeout(() => {
          sendWsInput({ t: "m", x, y, b: 2, a: 1, w: 0 });
          sendWsInput({ t: "m", x, y, b: 2, a: 2, w: 0 });
          lpTimer = null;
        }, 520);
      }
    }, { passive: true });
    canvas.addEventListener("touchend", (e) => {
      if (lpTimer) {
        clearTimeout(lpTimer);
        lpTimer = null;
        const touch = e.changedTouches[0];
        if (touch) {
          const [x, y] = canvasNormCoords(touch);
          sendWsInput({ t: "m", x, y, b: 1, a: 1, w: 0 });
          sendWsInput({ t: "m", x, y, b: 1, a: 2, w: 0 });
        }
      }
    }, { passive: true });

    host.addEventListener("keydown", (e) => {
      if (currentView !== "viewer" || !state || !state.client || !state.client.connected) return;
      if (document.activeElement && (document.activeElement.tagName === "INPUT" || document.activeElement.tagName === "TEXTAREA")) return;
      e.preventDefault();
      const vk = e.keyCode || 0;
      if (e.key && e.key.length === 1 && !e.ctrlKey && !e.altKey && !e.metaKey) {
        const u = e.key.charCodeAt(0);
        sendWsInput({ t: "k", vk: 0, sc: 0, up: false, ex: false, u });
        sendWsInput({ t: "k", vk: 0, sc: 0, up: true, ex: false, u });
      } else if (vk > 0) {
        sendWsInput({ t: "k", vk, sc: 0, up: false, ex: e.location === 2, u: 0 });
      }
    });
    host.addEventListener("keyup", (e) => {
      if (currentView !== "viewer" || !state || !state.client || !state.client.connected) return;
      if (document.activeElement && (document.activeElement.tagName === "INPUT" || document.activeElement.tagName === "TEXTAREA")) return;
      const vk = e.keyCode || 0;
      if (vk > 0 && !(e.key && e.key.length === 1 && !e.ctrlKey && !e.altKey && !e.metaKey)) {
        sendWsInput({ t: "k", vk, sc: 0, up: true, ex: e.location === 2, u: 0 });
      }
    });
  }

  // =========================================================================
  // Dual-Pane File Manager + Live Drag-and-Drop (Law 71)
  // =========================================================================
  async function loadLocalFiles(path) {
    const r = await api("/api/files/local", { path: path || "" });
    localPath = r.CurrentPath || "";
    $("inpLocalPath").value = localPath;
    renderFilePane("localFileList", r, true);
  }

  async function loadRemoteFiles(path) {
    const r = await api("/api/files/remote", { path: path || "" });
    const errMsg = r.Error || r.error;
    if (errMsg) {
      $("remoteFileList").innerHTML = `<div class="empty-hint">${esc(errMsg)}</div>`;
      return;
    }
    remotePath = r.CurrentPath || "";
    $("inpRemotePath").value = remotePath;
    renderFilePane("remoteFileList", r, false);
  }

  function renderFilePane(containerId, resp, isLocal) {
    const el = $(containerId);
    const entries = resp.Entries || [];
    if (!entries.length) {
      el.innerHTML = `<div class="empty-hint">Empty directory</div>`;
      return;
    }
    el.innerHTML = "";
    entries.forEach((f) => {
      const row = document.createElement("div");
      row.className = "file-row";
      const icon = f.IsDirectory ? "[DIR]" : formatBytes(f.SizeBytes || 0);
      row.innerHTML = `
        <span class="file-name">${esc(f.Name)}</span>
        <span class="file-meta tabular">${esc(icon)}</span>
        <div class="toolbar">
          ${!f.IsDirectory ? `<button class="btn-3d sm act-xfer" type="button">${isLocal ? "Upload" : "Download"}</button>` : ""}
          <button class="btn-3d danger sm act-del" type="button">Del</button>
        </div>`;
      row.querySelector(".file-name").onclick = () => {
        if (f.IsDirectory) {
          if (isLocal) loadLocalFiles(f.FullPath); else loadRemoteFiles(f.FullPath);
        }
      };
      const xfer = row.querySelector(".act-xfer");
      if (xfer) {
        xfer.onclick = async () => {
          if (isLocal) {
            await api("/api/files/upload", { local_path: f.FullPath, remote_dir: remotePath });
            toast("info", `Uploading ${f.Name}...`);
          } else {
            await api("/api/files/download", { remote_path: f.FullPath });
            toast("info", `Downloading ${f.Name}...`);
          }
        };
      }
      row.querySelector(".act-del").onclick = async () => {
        await api(isLocal ? "/api/files/local/op" : "/api/files/remote/op", { Kind: 2, Path: f.FullPath });
        if (isLocal) loadLocalFiles(localPath); else loadRemoteFiles(remotePath);
      };
      el.appendChild(row);
    });
  }

  // Called by native Windows tao/wry/WM_DROPFILES (Law 71) or Android picker
  window.__stormDroppedFiles = async function (paths) {
    if (!Array.isArray(paths) || !paths.length) return;
    if (!state || !state.client || !state.client.connected) {
      toast("error", "Connect to a remote host first before dropping files to upload.");
      return;
    }
    switchView("files");
    await api("/api/files/upload", { local_paths: paths, remote_dir: remotePath });
    toast("info", `Uploading ${paths.length} dropped file(s) to ${remotePath || "remote Downloads"}...`);
  };

  window.__stormBack = function () {
    if (currentView !== "dashboard") {
      switchView("dashboard");
      return true;
    }
    return false;
  };

  function doConnect(target, pin, unattended, entryId) {
    if (!target || !target.trim()) {
      toast("error", "Enter a Storm ID, IP:Port, or SC1 Invite Code");
      return;
    }
    api("/api/connect", {
      target: target.trim(),
      pin_or_password: pin || "",
      unattended: !!unattended,
      entry_id: entryId || ""
    });
    switchView("viewer");
  }

  function openDeviceModal(entry) {
    $("modalDeviceTitle").textContent = entry ? "Edit Device" : "Add Device";
    $("devId").value = (entry && entry.id) || "";
    $("devName").value = (entry && entry.name) || "";
    $("devStormId").value = (entry && entry.storm_id) || "";
    $("devHost").value = (entry && entry.direct_host) || "";
    $("devPort").value = (entry && entry.port) || 7440;
    $("devMac").value = (entry && entry.mac_address) || "";
    $("devPass").value = "";
    $("devNotes").value = (entry && entry.notes) || "";
    $("modalDevice").classList.remove("hidden");
  }

  function openUpdateModal(info) {
    if (!info) return;
    $("updateModalTitle").textContent = info.title || `STORM CONNECT ${info.latest_version}`;
    $("updateVersionBadge").textContent = `${info.current_version} -> ${info.latest_version} (${info.source})`;
    $("updateNotesPre").textContent = info.notes || t("UpToDate", "You are running the latest version.");
    $("btnDownloadUpdate").classList.toggle("hidden", !info.has_update || !info.download_url);
    $("modalUpdate").classList.remove("hidden");
  }

  function initSse() {
    const es = new EventSource(`/api/events?token=${encodeURIComponent(TOKEN)}`);
    es.onmessage = (ev) => {
      try {
        const msg = JSON.parse(ev.data);
        if (msg.event === "state" && msg.payload) renderState(msg.payload);
        else if (msg.event === "toast" && msg.payload) toast(msg.payload.kind, msg.payload.text);
        else if (msg.event === "chat" && msg.payload) appendChatMessage(msg.payload);
        else if (msg.event === "transfer" && msg.payload) updateTransferBar(msg.payload);
        else if (msg.event === "update_checked" && msg.payload) openUpdateModal(msg.payload);
        else if (msg.event === "update_download" && msg.payload) {
          $("updateProgressWrap").classList.remove("hidden");
          $("updateProgressFill").style.width = Math.round(msg.payload.percent || 0) + "%";
        } else if (msg.event === "picked_files" && msg.payload) {
          window.__stormDroppedFiles(msg.payload.paths || []);
        } else if (msg.event === "action" && msg.payload && window.StormAndroid) {
          handleAndroidAction(msg.payload);
        }
      } catch (_) {}
    };
  }

  function handleAndroidAction(a) {
    if (!window.StormAndroid) return;
    try {
      if (a.action === "pickFiles") window.StormAndroid.pickFiles(a.mode || "upload");
      else if (a.action === "pickFolder") window.StormAndroid.pickFolder(a.target || "downloads");
      else if (a.action === "openExternal") window.StormAndroid.openExternal(a.url || "");
      else if (a.action === "copyText") window.StormAndroid.copyText(a.text || "");
      else if (a.action === "installApk") window.StormAndroid.installApk(a.path || "");
      else if (a.action === "exitApp") window.StormAndroid.exitApp();
    } catch (_) {}
  }

  function appendChatMessage(m) {
    const box = $("chatMessages");
    if (!box) return;
    const row = document.createElement("div");
    row.className = "chat-bubble " + (m.outgoing ? "out" : "in");
    row.innerHTML = `<div class="chat-sender">${esc(m.sender)}</div><div>${esc(m.text)}</div>`;
    box.appendChild(row);
    box.scrollTop = box.scrollHeight;
  }

  function updateTransferBar(p) {
    const bar = $("transferBar");
    bar.classList.remove("hidden");
    $("transferText").textContent = `${p.is_upload ? "Uploading" : "Downloading"} ${p.file_name} (${Math.round(p.percent)}%)`;
    $("transferFill").style.width = `${Math.round(p.percent)}%`;
    if (p.percent >= 100) {
      setTimeout(() => bar.classList.add("hidden"), 2500);
    }
  }

  function copyLocalText(text) {
    if (!text) return;
    api("/api/clipboard/send", { text, local: true });
    if (navigator.clipboard && navigator.clipboard.writeText) {
      navigator.clipboard.writeText(text).catch(() => {});
    }
    toast("success", t("CopiedToast", "Copied to clipboard"));
  }

  function formatBytes(b) {
    if (b < 1024) return b + " B";
    if (b < 1024 * 1024) return (b / 1024).toFixed(1) + " KB";
    if (b < 1024 * 1024 * 1024) return (b / (1024 * 1024)).toFixed(1) + " MB";
    return (b / (1024 * 1024 * 1024)).toFixed(2) + " GB";
  }

  function esc(s) {
    return String(s || "").replace(/[&<>"']/g, (c) => ({ "&": "&amp;", "<": "&lt;", ">": "&gt;", "\"": "&quot;", "'": "&#39;" }[c]));
  }

  function bindAllEvents() {
    // Navigation
    document.querySelectorAll(".nav-pill").forEach((b) => {
      b.onclick = () => switchView(b.getAttribute("data-view"));
    });
    $("btnTopGuide").onclick = () => switchView("guide");
    $("btnTopSettings").onclick = () => switchView("settings");
    $("btnToggleSidebar").onclick = () => {
      const next = !(state && state.settings && state.settings.sidebar_collapsed);
      api("/api/settings", { sidebar_collapsed: next });
    };

    // Frameless window controls & drag/resize (Windows Desktop)
    $("btnWinMin").onclick = () => api("/api/window", { cmd: "minimize" });
    $("btnWinMax").onclick = () => api("/api/window", { cmd: "maximize" });
    $("btnWinClose").onclick = () => api("/api/window", { cmd: "close" });
    $("titlebarDrag").addEventListener("mousedown", (e) => {
      if (e.button === 0) api("/api/window", { cmd: "drag" });
    });
    $("titlebarDrag").addEventListener("dblclick", () => api("/api/window", { cmd: "maximize" }));
    document.querySelectorAll(".resize-grip").forEach((g) => {
      g.addEventListener("mousedown", (e) => {
        if (e.button === 0) api("/api/window", { cmd: "resize:" + g.getAttribute("data-resize") });
      });
    });

    // Dashboard actions
    $("btnConnectNow").onclick = () => doConnect($("inpTarget").value, $("inpPinOrPass").value, $("chkUnattended").checked);
    $("btnDisconnectDash").onclick = () => api("/api/disconnect", {});
    $("btnOpenViewerDash").onclick = () => switchView("viewer");
    $("btnCopyStormId").onclick = () => copyLocalText(state && state.storm_id_formatted);
    $("btnCopyPin").onclick = () => copyLocalText(state && state.host && state.host.current_pin);
    $("btnRegenPin").onclick = () => api("/api/host/pin", {});
    $("btnCopyInvite").onclick = () => copyLocalText((state && state.host && state.host.invite_code) || $("txtInviteCode").value);
    $("btnToggleHost").onclick = () => api("/api/host/toggle", { enable: !(state && state.host && state.host.running) });
    $("btnDashScanLan").onclick = () => { api("/api/network/probe", {}); toast("info", "Scanning network & LAN..."); };
    $("btnDashNewDevice").onclick = () => openDeviceModal(null);

    // Viewer actions
    $("selMonitor").onchange = () => api("/api/viewer/monitor", { index: parseInt($("selMonitor").value, 10), quality: parseInt($("selQuality").value, 10) });
    $("selQuality").onchange = () => api("/api/viewer/monitor", { index: parseInt($("selMonitor").value || "0", 10), quality: parseInt($("selQuality").value, 10) });
    $("btnZoomFit").onclick = () => { zoomMode = "fit"; applyCanvasZoom(); };
    $("btnZoom100").onclick = () => { zoomMode = "fixed"; zoomLevel = 1.0; applyCanvasZoom(); };
    $("btnZoomPlus").onclick = () => { zoomMode = "fixed"; zoomLevel = Math.min(2.5, zoomLevel + 0.25); applyCanvasZoom(); };
    $("btnZoomMinus").onclick = () => { zoomMode = "fixed"; zoomLevel = Math.max(0.5, zoomLevel - 0.25); applyCanvasZoom(); };
    $("btnActKeyFrame").onclick = () => api("/api/viewer/action", { kind: 8 });
    $("btnActTaskMgr").onclick = () => api("/api/viewer/action", { kind: 3 });
    $("btnActLock").onclick = () => api("/api/viewer/action", { kind: 2 });
    $("btnActAltTab").onclick = () => api("/api/viewer/action", { kind: 6 });
    $("btnActNextMon").onclick = () => api("/api/viewer/action", { kind: 9 });
    $("btnToggleChat").onclick = () => $("chatDrawer").classList.toggle("hidden");
    $("btnCloseChat").onclick = () => $("chatDrawer").classList.add("hidden");
    $("btnFullscreen").onclick = () => {
      if (!document.fullscreenElement) $("view-viewer").requestFullscreen().catch(() => {});
      else document.exitFullscreen().catch(() => {});
    };
    $("btnViewerDisconnect").onclick = () => api("/api/disconnect", {});
    $("btnSendChat").onclick = () => {
      const txt = $("inpChatMsg").value.trim();
      if (!txt) return;
      api("/api/chat/send", { text: txt });
      $("inpChatMsg").value = "";
    };
    $("btnSendClip").onclick = () => {
      const txt = $("inpClipText").value;
      if (!txt) return;
      api("/api/clipboard/send", { text: txt, local: false });
      toast("success", "Clipboard pushed to remote host");
      $("inpClipText").value = "";
    };

    // File manager
    $("btnPickUpload").onclick = () => api("/api/pick/files", { mode: "upload" });
    $("btnRefreshFiles").onclick = () => { loadLocalFiles(localPath); loadRemoteFiles(remotePath); };
    $("btnLocalUp").onclick = () => {
      const p = localPath.replace(/[\\/]+$/, "");
      const idx = Math.max(p.lastIndexOf("\\"), p.lastIndexOf("/"));
      loadLocalFiles(idx <= 2 ? "" : p.slice(0, idx));
    };
    $("btnRemoteUp").onclick = () => {
      const p = remotePath.replace(/[\\/]+$/, "");
      const idx = Math.max(p.lastIndexOf("\\"), p.lastIndexOf("/"));
      loadRemoteFiles(idx <= 2 ? "" : p.slice(0, idx));
    };
    $("btnLocalMkdir").onclick = async () => {
      const n = prompt("New local folder name:");
      if (!n) return;
      const sep = localPath.includes("\\") ? "\\" : "/";
      await api("/api/files/local/op", { Kind: 1, Path: (localPath ? localPath.replace(/[\\/]+$/, "") + sep : "") + n });
      loadLocalFiles(localPath);
    };
    $("btnRemoteMkdir").onclick = async () => {
      const n = prompt("New remote folder name:");
      if (!n) return;
      const sep = remotePath.includes("\\") ? "\\" : "/";
      await api("/api/files/remote/op", { Kind: 1, Path: (remotePath ? remotePath.replace(/[\\/]+$/, "") + sep : "") + n });
      loadRemoteFiles(remotePath);
    };
    $("inpLocalPath").addEventListener("keydown", (e) => { if (e.key === "Enter") loadLocalFiles($("inpLocalPath").value); });
    $("inpRemotePath").addEventListener("keydown", (e) => { if (e.key === "Enter") loadRemoteFiles($("inpRemotePath").value); });

    // Visual DnD feedback on remote dropzone
    const dz = $("remoteDropZone");
    ["dragenter", "dragover"].forEach((ev) => dz.addEventListener(ev, (e) => { e.preventDefault(); dz.classList.add("drag-over"); }));
    ["dragleave", "drop"].forEach((ev) => dz.addEventListener(ev, (e) => { e.preventDefault(); dz.classList.remove("drag-over"); }));

    // Address book
    $("btnAddDevice").onclick = () => openDeviceModal(null);
    $("inpBookSearch").oninput = () => renderAddressBook((state && state.address_book) || []);
    $("btnSaveDevice").onclick = async () => {
      await api("/api/addressbook/upsert", {
        id: $("devId").value,
        name: $("devName").value,
        storm_id: $("devStormId").value,
        direct_host: $("devHost").value,
        port: parseInt($("devPort").value || "7440", 10),
        mac_address: $("devMac").value,
        saved_password: $("devPass").value,
        notes: $("devNotes").value
      });
      $("modalDevice").classList.add("hidden");
    };
    $("btnCancelDevice").onclick = () => $("modalDevice").classList.add("hidden");

    // Network
    $("btnProbeNet").onclick = () => api("/api/network/probe", {});
    $("btnRefreshInvite").onclick = () => api("/api/host/invite", {});
    $("btnCopyInviteNet").onclick = () => copyLocalText($("txtInviteCode").value);
    $("btnSaveNetCfg").onclick = async () => {
      await api("/api/settings", {
        relay_url: $("inpRelayUrl").value,
        direct_port: parseInt($("inpDirectPort").value || "7440", 10),
        udp_port: parseInt($("inpUdpPort").value || "7444", 10),
        use_relay_fallback: $("chkRelayFallback").checked,
        enable_lan_discovery: $("chkLanDiscovery").checked,
        enable_embedded_relay: $("chkEmbeddedRelay").checked
      });
      toast("success", "Network settings saved");
    };

    // Guide search
    $("inpGuideSearch").oninput = renderGuide;

    // Settings subtabs
    document.querySelectorAll(".subtab-btn").forEach((b) => {
      b.onclick = () => {
        const sub = b.getAttribute("data-subtab");
        document.querySelectorAll(".subtab-btn").forEach((x) => x.classList.toggle("active", x === b));
        document.querySelectorAll(".subtab-pane").forEach((p) => p.classList.toggle("hidden", p.id !== "subtab-" + sub));
      };
    });

    $("btnPickDownloadDir").onclick = () => api("/api/pick/folder", { target: "downloads" });
    $("btnSaveGeneral").onclick = async () => {
      await api("/api/settings", {
        device_name: $("inpDeviceName").value,
        download_dir: $("inpDownloadDir").value,
        close_to_tray: $("chkCloseToTray").checked,
        sync_ecosystem_profile: $("chkSyncEco").checked,
        low_ram_mode: $("chkLowRam").checked
      });
      toast("success", "General settings saved");
    };
    $("btnSetUnattendedPw").onclick = async () => {
      const pw = $("inpNewUnattendedPw").value;
      if (pw.length < 4) { toast("error", "Password must be at least 4 characters"); return; }
      await api("/api/settings", { new_unattended_password: pw, allow_unattended: true });
      $("inpNewUnattendedPw").value = "";
      toast("success", "Unattended password updated (PBKDF2-HMAC-SHA256)");
    };
    $("btnClearUnattendedPw").onclick = async () => {
      await api("/api/settings", { clear_unattended_password: true });
      toast("info", "Unattended password cleared");
    };
    $("btnSaveSecurity").onclick = async () => {
      await api("/api/settings", {
        allow_pin_consent: $("chkAllowPinConsent").checked,
        allow_unattended: $("chkAllowUnattended").checked,
        default_permissions: {
          AllowControl: $("permControl").checked,
          AllowClipboard: $("permClipboard").checked,
          AllowFileTransfer: $("permFiles").checked,
          AllowAudio: false,
          AllowSystemActions: $("permActions").checked
        }
      });
      toast("success", "Security settings saved");
    };

    // Backup
    $("btnExportBackup").onclick = async () => {
      const r = await api("/api/backup/export", {});
      if (r.ok) {
        $("txtBackupJson").value = r.json;
        toast("success", t("BackupExported", "Backup exported"));
      }
    };
    $("btnImportBackup").onclick = async () => {
      const r = await api("/api/backup/import", { json: $("txtBackupJson").value, import_address_book: true, import_audit_logs: false });
      toast(r.ok ? "success" : "error", r.ok ? t("BackupImported", "Backup imported") : (r.error || "Import failed"));
    };

    // About & Updates
    $("btnCheckUpdates").onclick = () => api("/api/update/check", {});
    $("btnUpdatePill").onclick = () => openUpdateModal(state && state.update);
    $("btnDownloadUpdate").onclick = () => api("/api/update/download", {});
    $("btnUpdateOpenPage").onclick = () => {
      const u = (state && state.update && state.update.release_url) || "https://stormgamesworld.ru/programs/STORM_CONNECT?tab=releases";
      api("/api/open-external", { url: u });
    };
    $("btnCloseUpdate").onclick = () => $("modalUpdate").classList.add("hidden");
    $("btnOpenSgw").onclick = () => api("/api/open-external", { url: "https://stormgamesworld.ru/programs/STORM_CONNECT" });
    $("btnOpenGithub").onclick = () => api("/api/open-external", { url: "https://github.com/ReiKatari/STORM_CONNECT" });

    // Modals: Auth & Consent
    $("btnAuthSubmit").onclick = async () => {
      const r = await api("/api/auth/submit", { secret: $("inpModalSecret").value, unattended: $("chkModalUnattended").checked });
      if (r.ok) { $("modalAuth").classList.add("hidden"); $("inpModalSecret").value = ""; }
      else toast("error", r.error || "Authentication failed");
    };
    $("btnAuthCancel").onclick = () => { authModalDismissed = true; $("modalAuth").classList.add("hidden"); api("/api/disconnect", {}); };
    $("btnConsentAccept").onclick = () => { if (activeConsentId) api("/api/consent/decide", { request_id: activeConsentId, accepted: true }); };
    $("btnConsentDecline").onclick = () => { if (activeConsentId) api("/api/consent/decide", { request_id: activeConsentId, accepted: false }); };
  }

  async function boot() {
    buildAppearanceControls();
    bindAllEvents();
    bindViewerInput();
    initSse();
    initViewerWebSocket();
    const initial = await api("/api/state");
    if (initial && initial.settings) renderState(initial);
  }

  document.addEventListener("DOMContentLoaded", boot);
})();
