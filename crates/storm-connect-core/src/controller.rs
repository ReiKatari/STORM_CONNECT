//! AppController & HostBridge unifying Windows Desktop and Android runtimes over storm-connect-core.

use std::collections::HashMap;
use std::path::PathBuf;
use std::sync::{Arc, Mutex};
use std::time::Duration;

use anyhow::Result;
use base64::engine::general_purpose::STANDARD as B64;
use base64::Engine;
use rand::Rng;
use serde_json::{json, Value};
use tokio::sync::{broadcast, oneshot};

use storm_connect_protocol::{
    bind_lan_discovery_listener, detect_global_ipv6, detect_local_ipv4, encode_invite_code,
    format_storm_id, hash_password, probe_stun_endpoint, send_wake_on_lan, try_nat_pmp_tcp_mapping,
    InviteCodePayload, LanBeaconPacket, SessionPermissions,
};

use crate::client_session::{ClientSessionManager, ConnectRequest};
#[cfg(target_os = "windows")]
use crate::host_windows::HostRuntime;
use crate::models::{
    AddressBookEntry, AppSettings, ConsentPromptSnapshot, HostStatusSnapshot, LanPeerEntry,
    NetworkDiagnostics, UpdateInfo, UserEvent,
};
use crate::storage::{
    append_audit_log, dpapi_protect, dpapi_unprotect, export_backup_json, import_backup_json,
    load_settings, log_session_line, resolve_language, save_settings, StoragePaths,
};
use crate::updater;

pub trait HostBridge: Send + Sync {
    fn platform(&self) -> &'static str;
    fn emit_event(&self, event: UserEvent);
    fn pick_files(&self, mode: String);
    fn pick_folder(&self, target: String);
    fn open_external(&self, url: String);
    fn set_clipboard(&self, text: String);
    fn window_cmd(&self, cmd: String);
    fn install_update_file(&self, path: String);
}

#[derive(Clone)]
pub struct AppController {
    pub paths: StoragePaths,
    pub os_lang_hint: Option<String>,
    pub settings: Arc<Mutex<AppSettings>>,
    pub client: Arc<ClientSessionManager>,
    #[cfg(target_os = "windows")]
    pub host_runtime: Arc<HostRuntime>,
    pub lan_peers: Arc<Mutex<HashMap<String, LanPeerEntry>>>,
    pub pending_consents: Arc<Mutex<HashMap<String, (ConsentPromptSnapshot, oneshot::Sender<(bool, SessionPermissions)>)>>>,
    pub last_update: Arc<Mutex<Option<UpdateInfo>>>,
    pub last_diag: Arc<Mutex<Option<NetworkDiagnostics>>>,
    pub downloaded_update_path: Arc<Mutex<Option<PathBuf>>>,
    pub events_tx: broadcast::Sender<String>,
    pub viewer_tx: broadcast::Sender<Vec<u8>>,
    pub host_bridge: Arc<dyn HostBridge>,
    pub http_client: reqwest::Client,
    pub rt: tokio::runtime::Handle,
}

impl AppController {
    pub fn new(
        paths: StoragePaths,
        os_lang_hint: Option<&str>,
        host_bridge: Arc<dyn HostBridge>,
        events_tx: broadcast::Sender<String>,
        viewer_tx: broadcast::Sender<Vec<u8>>,
        rt: tokio::runtime::Handle,
    ) -> Self {
        let loaded = load_settings(&paths);
        let settings = Arc::new(Mutex::new(loaded));
        let lan_peers = Arc::new(Mutex::new(HashMap::new()));
        let pending_consents: Arc<Mutex<HashMap<String, (ConsentPromptSnapshot, oneshot::Sender<(bool, SessionPermissions)>)>>> =
            Arc::new(Mutex::new(HashMap::new()));

        let hb_ev = host_bridge.clone();
        let ev_tx_c = events_tx.clone();
        let client_cb = Arc::new(move |ev: UserEvent| {
            match &ev {
                UserEvent::Toast { kind, text } => {
                    let _ = ev_tx_c.send(json!({ "event": "toast", "payload": { "kind": kind, "text": text } }).to_string());
                }
                UserEvent::ChatMessage(m) => {
                    let _ = ev_tx_c.send(json!({ "event": "chat", "payload": m }).to_string());
                }
                UserEvent::TransferProgress(p) => {
                    let _ = ev_tx_c.send(json!({ "event": "transfer", "payload": p }).to_string());
                }
                UserEvent::CopyClipboard(txt) => {
                    hb_ev.set_clipboard(txt.clone());
                }
                _ => {}
            }
            hb_ev.emit_event(ev);
        });

        let client = ClientSessionManager::new(viewer_tx.clone(), client_cb);

        #[cfg(target_os = "windows")]
        let host_runtime = {
            let pc = pending_consents.clone();
            let ev_c = events_tx.clone();
            let hb_c = host_bridge.clone();
            let on_consent = Arc::new(move |prompt: ConsentPromptSnapshot, tx: oneshot::Sender<(bool, SessionPermissions)>| {
                pc.lock().unwrap_or_else(|e| e.into_inner()).insert(prompt.request_id.clone(), (prompt.clone(), tx));
                let _ = ev_c.send(json!({ "event": "consent", "payload": prompt }).to_string());
                hb_c.emit_event(UserEvent::ConsentRequest(prompt));
            });

            let st_a = settings.clone();
            let p_a = paths.clone();
            let on_audit = Arc::new(move |dir: &str, peer: &str, mode: &str, res: &str, det: &str| {
                if let Ok(mut s) = st_a.lock() {
                    append_audit_log(&mut s, dir, peer, mode, res, det);
                    let _ = save_settings(&p_a, &s);
                }
            });

            HostRuntime::new(settings.clone(), paths.clone(), on_consent, on_audit)
        };

        let http_client = reqwest::Client::builder()
            .timeout(Duration::from_secs(15))
            .build()
            .unwrap_or_default();

        let ctrl = Self {
            paths,
            os_lang_hint: os_lang_hint.map(|s| s.to_string()),
            settings,
            client,
            #[cfg(target_os = "windows")]
            host_runtime,
            lan_peers,
            pending_consents,
            last_update: Arc::new(Mutex::new(None)),
            last_diag: Arc::new(Mutex::new(None)),
            downloaded_update_path: Arc::new(Mutex::new(None)),
            events_tx,
            viewer_tx,
            host_bridge,
            http_client,
            rt: rt.clone(),
        };

        // Start Windows host automatically and LAN discovery listener
        #[cfg(target_os = "windows")]
        ctrl.host_runtime.start(&rt);

        ctrl.spawn_lan_listener();
        ctrl.spawn_state_ticker();
        ctrl
    }

    fn spawn_lan_listener(&self) {
        let peers = self.lan_peers.clone();
        let settings = self.settings.clone();
        self.rt.spawn(async move {
            let Ok(sock) = bind_lan_discovery_listener() else {
                return;
            };
            let mut buf = [0u8; 2048];
            loop {
                match tokio::time::timeout(Duration::from_secs(5), sock.recv_from(&mut buf)).await {
                    Ok(Ok((n, src))) => {
                        if let Ok(pkt) = serde_json::from_slice::<LanBeaconPacket>(&buf[..n]) {
                            let my_id = settings.lock().map(|s| s.storm_id.clone()).unwrap_or_default();
                            if pkt.storm_id == my_id {
                                continue;
                            }
                            let ip = if pkt.local_ip.trim().is_empty() {
                                src.ip().to_string()
                            } else {
                                pkt.local_ip
                            };
                            let mut g = peers.lock().unwrap_or_else(|e| e.into_inner());
                            g.insert(
                                pkt.storm_id.clone(),
                                LanPeerEntry {
                                    storm_id: pkt.storm_id,
                                    host_name: pkt.host_name,
                                    os_name: pkt.os_name,
                                    monitor_count: pkt.monitor_count,
                                    direct_port: pkt.direct_port,
                                    local_ip: ip,
                                    last_seen_ms: chrono::Utc::now().timestamp_millis(),
                                },
                            );
                        }
                    }
                    _ => {
                        let now = chrono::Utc::now().timestamp_millis();
                        let mut g = peers.lock().unwrap_or_else(|e| e.into_inner());
                        g.retain(|_, v| now - v.last_seen_ms < 20_000);
                    }
                }
            }
        });
    }

    fn spawn_state_ticker(&self) {
        let me = self.clone();
        self.rt.spawn(async move {
            let mut iv = tokio::time::interval(Duration::from_millis(900));
            loop {
                iv.tick().await;
                me.push_state();
            }
        });
    }

    pub fn host_snapshot(&self) -> HostStatusSnapshot {
        #[cfg(target_os = "windows")]
        {
            self.host_runtime.snapshot()
        }
        #[cfg(not(target_os = "windows"))]
        {
            let s = self.settings.lock().unwrap_or_else(|e| e.into_inner()).clone();
            HostStatusSnapshot {
                supported: false,
                running: false,
                storm_id: s.storm_id,
                local_ip: detect_local_ipv4(),
                ..Default::default()
            }
        }
    }

    pub fn full_state_json(&self) -> Value {
        let s = self.settings.lock().unwrap_or_else(|e| e.into_inner()).clone();
        let resolved_lang = resolve_language(&s.language, self.os_lang_hint.as_deref());
        let host = self.host_snapshot();
        let client = self.client.snapshot();
        let lan: Vec<LanPeerEntry> = self
            .lan_peers
            .lock()
            .map(|g| g.values().cloned().collect())
            .unwrap_or_default();
        let pending_consents: Vec<ConsentPromptSnapshot> = self
            .pending_consents
            .lock()
            .map(|g| g.values().map(|(p, _)| p.clone()).collect())
            .unwrap_or_default();
        let update = self.last_update.lock().ok().and_then(|g| g.clone());
        let diag = self.last_diag.lock().ok().and_then(|g| g.clone());

        // Sanitize settings for frontend (strip password hashes & DPAPI blobs, expose boolean flags)
        let address_book: Vec<Value> = s
            .address_book
            .iter()
            .map(|e| {
                json!({
                    "id": e.id,
                    "name": e.name,
                    "storm_id": e.storm_id,
                    "storm_id_formatted": format_storm_id(&e.storm_id),
                    "direct_host": e.direct_host,
                    "port": e.port,
                    "mac_address": e.mac_address,
                    "notes": e.notes,
                    "favorite": e.favorite,
                    "unattended_mode": e.unattended_mode,
                    "has_saved_password": !e.saved_password_protected_b64.is_empty(),
                    "last_connected_utc": e.last_connected_utc,
                })
            })
            .collect();

        let mut sys = sysinfo::System::new();
        sys.refresh_memory();
        let ram_gb = (sys.total_memory() as f64) / (1024.0 * 1024.0 * 1024.0);
        let cores = std::thread::available_parallelism().map(|n| n.get()).unwrap_or(4);

        json!({
            "version": env!("CARGO_PKG_VERSION"),
            "platform": self.host_bridge.platform(),
            "portable": self.paths.portable,
            "data_dir": self.paths.data_dir.to_string_lossy(),
            "resolved_language": resolved_lang,
            "storm_id_formatted": format_storm_id(&s.storm_id),
            "has_unattended_password": !s.unattended_password_hash.is_empty(),
            "system": {
                "ram_gb": (ram_gb * 10.0).round() / 10.0,
                "cores": cores,
                "engine": "Rust Pure-Core",
            },
            "settings": {
                "storm_id": s.storm_id,
                "device_name": s.device_name,
                "relay_url": s.relay_url,
                "direct_port": s.direct_port,
                "udp_port": s.udp_port,
                "use_relay_fallback": s.use_relay_fallback,
                "enable_embedded_relay": s.enable_embedded_relay,
                "enable_lan_discovery": s.enable_lan_discovery,
                "allow_pin_consent": s.allow_pin_consent,
                "allow_unattended": s.allow_unattended,
                "default_permissions": s.default_permissions,
                "theme": s.theme,
                "accent": s.accent,
                "font": s.font,
                "language": s.language,
                "ui_scale": s.ui_scale,
                "reduced_motion": s.reduced_motion,
                "sidebar_collapsed": s.sidebar_collapsed,
                "close_to_tray": s.close_to_tray,
                "sync_ecosystem_profile": s.sync_ecosystem_profile,
                "auto_check_updates": s.auto_check_updates,
                "auto_check_update_hours": s.auto_check_update_hours,
                "video_quality": s.video_quality,
                "video_fps": s.video_fps,
                "low_ram_mode": s.low_ram_mode,
                "enable_audio": s.enable_audio,
                "download_dir": s.download_dir,
            },
            "address_book": address_book,
            "audit_logs": s.audit_logs,
            "host": host,
            "client": client,
            "lan_peers": lan,
            "pending_consents": pending_consents,
            "update": update,
            "diagnostics": diag,
        })
    }

    pub fn push_state(&self) {
        let st = self.full_state_json();
        let _ = self.events_tx.send(json!({ "event": "state", "payload": st }).to_string());
    }

    pub fn toast(&self, kind: &str, text: &str) {
        let _ = self.events_tx.send(json!({ "event": "toast", "payload": { "kind": kind, "text": text } }).to_string());
    }

    pub fn update_settings_patch(&self, patch: &Value) -> Result<()> {
        let mut theme_changed = None;
        let mut lang_changed = None;
        let mut toggle_embedded = None;

        {
            let mut s = self.settings.lock().unwrap_or_else(|e| e.into_inner());
            if let Some(v) = patch.get("device_name").and_then(|x| x.as_str()) { s.device_name = v.trim().to_string(); }
            if let Some(v) = patch.get("relay_url").and_then(|x| x.as_str()) { s.relay_url = v.trim().to_string(); }
            if let Some(v) = patch.get("direct_port").and_then(|x| x.as_u64()) { s.direct_port = v.clamp(1024, 65535) as u16; }
            if let Some(v) = patch.get("udp_port").and_then(|x| x.as_u64()) { s.udp_port = v.clamp(1024, 65535) as u16; }
            if let Some(v) = patch.get("use_relay_fallback").and_then(|x| x.as_bool()) { s.use_relay_fallback = v; }
            if let Some(v) = patch.get("enable_embedded_relay").and_then(|x| x.as_bool()) {
                if s.enable_embedded_relay != v {
                    s.enable_embedded_relay = v;
                    toggle_embedded = Some(v);
                }
            }
            if let Some(v) = patch.get("enable_lan_discovery").and_then(|x| x.as_bool()) { s.enable_lan_discovery = v; }
            if let Some(v) = patch.get("allow_pin_consent").and_then(|x| x.as_bool()) { s.allow_pin_consent = v; }
            if let Some(v) = patch.get("allow_unattended").and_then(|x| x.as_bool()) { s.allow_unattended = v; }
            if let Some(pw) = patch.get("new_unattended_password").and_then(|x| x.as_str()) {
                if !pw.is_empty() {
                    let mut salt = [0u8; 16];
                    rand::rng().fill(&mut salt);
                    s.unattended_salt_b64 = B64.encode(salt);
                    s.unattended_password_hash = hash_password(pw, &salt);
                    s.allow_unattended = true;
                }
            }
            if patch.get("clear_unattended_password").and_then(|x| x.as_bool()).unwrap_or(false) {
                s.unattended_password_hash.clear();
                s.unattended_salt_b64.clear();
                s.allow_unattended = false;
            }
            if let Some(p) = patch.get("default_permissions") {
                if let Ok(dp) = serde_json::from_value::<SessionPermissions>(p.clone()) {
                    s.default_permissions = dp;
                }
            }
            if let Some(v) = patch.get("theme").and_then(|x| x.as_str()) {
                s.theme = v.trim().to_ascii_uppercase();
                theme_changed = Some((s.theme.clone(), s.accent.clone()));
            }
            if let Some(v) = patch.get("accent").and_then(|x| x.as_str()) {
                if v.starts_with('#') {
                    s.accent = v.trim().to_ascii_uppercase();
                    theme_changed = Some((s.theme.clone(), s.accent.clone()));
                }
            }
            if let Some(v) = patch.get("font").and_then(|x| x.as_str()) { s.font = v.trim().to_string(); }
            if let Some(v) = patch.get("language").and_then(|x| x.as_str()) {
                s.language = crate::storage::normalize_language_code(v).to_string();
                lang_changed = Some(resolve_language(&s.language, self.os_lang_hint.as_deref()).to_string());
            }
            if let Some(v) = patch.get("ui_scale").and_then(|x| x.as_str()) { s.ui_scale = v.trim().to_string(); }
            if let Some(v) = patch.get("reduced_motion").and_then(|x| x.as_bool()) { s.reduced_motion = v; }
            if let Some(v) = patch.get("sidebar_collapsed").and_then(|x| x.as_bool()) { s.sidebar_collapsed = v; }
            if let Some(v) = patch.get("close_to_tray").and_then(|x| x.as_bool()) { s.close_to_tray = v; }
            if let Some(v) = patch.get("sync_ecosystem_profile").and_then(|x| x.as_bool()) { s.sync_ecosystem_profile = v; }
            if let Some(v) = patch.get("auto_check_updates").and_then(|x| x.as_bool()) { s.auto_check_updates = v; }
            if let Some(v) = patch.get("video_quality").and_then(|x| x.as_u64()) { s.video_quality = v.clamp(25, 95) as u8; }
            if let Some(v) = patch.get("video_fps").and_then(|x| x.as_u64()) { s.video_fps = v.clamp(5, 60) as u8; }
            if let Some(v) = patch.get("low_ram_mode").and_then(|x| x.as_bool()) { s.low_ram_mode = v; }
            if let Some(v) = patch.get("enable_audio").and_then(|x| x.as_bool()) { s.enable_audio = v; }
            if let Some(v) = patch.get("download_dir").and_then(|x| x.as_str()) { if !v.trim().is_empty() { s.download_dir = v.trim().to_string(); } }

            save_settings(&self.paths, &s)?;
        }

        if let Some((t, a)) = theme_changed {
            self.host_bridge.emit_event(UserEvent::ThemeChanged { theme: t, accent: a });
        }
        if let Some(l) = lang_changed {
            self.host_bridge.emit_event(UserEvent::LanguageChanged(l));
        }
        #[cfg(target_os = "windows")]
        if let Some(en) = toggle_embedded {
            if en {
                self.host_runtime.start_embedded_relay(&self.rt);
            } else {
                self.host_runtime.stop_embedded_relay();
            }
        }
        let _ = toggle_embedded;

        self.push_state();
        Ok(())
    }

    pub fn upsert_address_book(&self, body: &Value) -> Result<()> {
        let mut s = self.settings.lock().unwrap_or_else(|e| e.into_inner());
        let id = body.get("id").and_then(|x| x.as_str()).unwrap_or("").trim().to_string();
        let entry = if !id.is_empty() {
            if let Some(pos) = s.address_book.iter().position(|e| e.id == id) {
                &mut s.address_book[pos]
            } else {
                s.address_book.push(AddressBookEntry { id, ..Default::default() });
                s.address_book.last_mut().unwrap()
            }
        } else {
            s.address_book.push(AddressBookEntry::default());
            s.address_book.last_mut().unwrap()
        };

        if let Some(v) = body.get("name").and_then(|x| x.as_str()) { entry.name = v.trim().to_string(); }
        if let Some(v) = body.get("storm_id").and_then(|x| x.as_str()) { entry.storm_id = v.trim().to_string(); }
        if let Some(v) = body.get("direct_host").and_then(|x| x.as_str()) { entry.direct_host = v.trim().to_string(); }
        if let Some(v) = body.get("port").and_then(|x| x.as_u64()) { entry.port = v.clamp(1, 65535) as u16; }
        if let Some(v) = body.get("mac_address").and_then(|x| x.as_str()) { entry.mac_address = v.trim().to_string(); }
        if let Some(v) = body.get("notes").and_then(|x| x.as_str()) { entry.notes = v.trim().to_string(); }
        if let Some(v) = body.get("favorite").and_then(|x| x.as_bool()) { entry.favorite = v; }
        if let Some(v) = body.get("unattended_mode").and_then(|x| x.as_bool()) { entry.unattended_mode = v; }
        if let Some(pw) = body.get("saved_password").and_then(|x| x.as_str()) {
            if !pw.is_empty() {
                entry.saved_password_protected_b64 = dpapi_protect(pw);
            }
        }
        save_settings(&self.paths, &s)?;
        drop(s);
        self.push_state();
        Ok(())
    }

    pub fn delete_address_book(&self, id: &str) -> Result<()> {
        let mut s = self.settings.lock().unwrap_or_else(|e| e.into_inner());
        s.address_book.retain(|e| e.id != id);
        save_settings(&self.paths, &s)?;
        drop(s);
        self.push_state();
        Ok(())
    }

    pub fn decide_consent(&self, request_id: &str, accepted: bool, perms: Option<SessionPermissions>) -> bool {
        let entry = self
            .pending_consents
            .lock()
            .unwrap_or_else(|e| e.into_inner())
            .remove(request_id);
        if let Some((_, tx)) = entry {
            let p = perms.unwrap_or_else(|| {
                self.settings
                    .lock()
                    .map(|s| s.default_permissions.clone())
                    .unwrap_or_default()
            });
            let _ = tx.send((accepted, p));
            self.push_state();
            true
        } else {
            false
        }
    }

    pub fn connect_async(&self, target: String, pin_or_password: Option<String>, unattended: bool, entry_id: Option<String>) {
        let (s, saved_pw) = {
            let s = self.settings.lock().unwrap_or_else(|e| e.into_inner()).clone();
            let spw = entry_id
                .as_deref()
                .and_then(|eid| s.address_book.iter().find(|e| e.id == eid))
                .and_then(|e| dpapi_unprotect(&e.saved_password_protected_b64));
            (s, spw)
        };
        let secret = pin_or_password.filter(|x| !x.is_empty()).or(saved_pw);
        let req = ConnectRequest {
            target: target.clone(),
            relay_url: s.relay_url.clone(),
            local_storm_id: s.storm_id.clone(),
            client_name: s.device_name.clone(),
            pin_or_password: secret,
            unattended,
            download_dir: PathBuf::from(&s.download_dir),
        };

        let me = self.clone();
        self.rt.spawn(async move {
            log_session_line(&me.paths, &format!("Outgoing connect to {target}"));
            match me.client.clone().connect(req).await {
                Ok(_) => {
                    if let Ok(mut st) = me.settings.lock() {
                        append_audit_log(&mut st, "Outgoing", &target, "Connect", "Connected", "E2EE P-256 established");
                        let _ = save_settings(&me.paths, &st);
                    }
                    me.push_state();
                }
                Err(e) => {
                    if let Ok(mut st) = me.settings.lock() {
                        append_audit_log(&mut st, "Outgoing", &target, "Connect", "Failed", &e.to_string());
                        let _ = save_settings(&me.paths, &st);
                    }
                    me.toast("error", &format!("Connect failed: {e}"));
                    me.push_state();
                }
            }
        });
    }

    pub async fn run_network_probe(&self) -> NetworkDiagnostics {
        let s = self.settings.lock().unwrap_or_else(|e| e.into_inner()).clone();
        let local_ip = detect_local_ipv4();
        let global_ipv6 = detect_global_ipv6();
        let stun = probe_stun_endpoint().await;
        let nat = try_nat_pmp_tcp_mapping(s.direct_port, 3600).await;

        let health_url = s
            .relay_url
            .replace("wss://", "https://")
            .replace("ws://", "http://")
            .replace("/connect-relay", "/health")
            .replace("/ws", "/health");
        let relay_ok = self
            .http_client
            .get(&health_url)
            .timeout(Duration::from_secs(5))
            .send()
            .await
            .map(|r| r.status().is_success())
            .unwrap_or(false);

        let inv = InviteCodePayload {
            storm_id: s.storm_id.clone(),
            host_name: s.device_name.clone(),
            direct_port: s.direct_port,
            lan_ip: Some(local_ip.clone()),
            vpn_ip: None,
            public_ipv4: nat
                .as_ref()
                .map(|(ip, _)| ip.clone())
                .or_else(|| stun.as_ref().and_then(|ep| ep.split(':').next().map(|x| x.to_string()))),
            mapped_tcp_port: nat.as_ref().map(|(_, p)| *p).unwrap_or(0),
            stun_udp_endpoint: stun.clone(),
            global_ipv6: global_ipv6.clone(),
        };
        let invite_code = encode_invite_code(&inv).unwrap_or_default();

        let diag = NetworkDiagnostics {
            local_ip,
            global_ipv6,
            stun_udp_endpoint: stun,
            nat_pmp_external: nat.as_ref().map(|(ip, _)| ip.clone()),
            nat_pmp_port: nat.map(|(_, p)| p).unwrap_or(0),
            invite_code,
            relay_url: s.relay_url,
            relay_reachable: relay_ok,
            checked_at: chrono::Utc::now().to_rfc3339(),
        };
        *self.last_diag.lock().unwrap_or_else(|e| e.into_inner()) = Some(diag.clone());
        self.push_state();
        diag
    }

    pub async fn send_wol(&self, mac: &str, broadcast: Option<&str>) -> Result<()> {
        send_wake_on_lan(mac, broadcast).await?;
        self.toast("success", &format!("Wake-on-LAN sent to {mac}"));
        Ok(())
    }

    pub fn export_backup(&self) -> Result<String> {
        let s = self.settings.lock().unwrap_or_else(|e| e.into_inner()).clone();
        export_backup_json(&s)
    }

    pub fn import_backup(&self, raw_json: &str, import_book: bool, import_logs: bool) -> Result<()> {
        let mut s = self.settings.lock().unwrap_or_else(|e| e.into_inner());
        import_backup_json(&mut s, raw_json, import_book, import_logs)?;
        save_settings(&self.paths, &s)?;
        drop(s);
        self.push_state();
        Ok(())
    }

    pub fn check_updates_async(&self) {
        let me = self.clone();
        let is_android = self.host_bridge.platform() == "android";
        self.rt.spawn(async move {
            match updater::check_for_updates(&me.http_client, is_android).await {
                Ok(info) => {
                    *me.last_update.lock().unwrap_or_else(|e| e.into_inner()) = Some(info.clone());
                    let _ = me.events_tx.send(json!({ "event": "update_checked", "payload": info }).to_string());
                    me.host_bridge.emit_event(UserEvent::UpdateChecked(info));
                    me.push_state();
                }
                Err(e) => {
                    me.toast("error", &format!("Update check failed: {e}"));
                }
            }
        });
    }

    pub fn download_update_async(&self) {
        let Some(info) = self.last_update.lock().ok().and_then(|g| g.clone()) else {
            self.toast("error", "No update metadata loaded");
            return;
        };
        let me = self.clone();
        self.rt.spawn(async move {
            let dest_dir = me.paths.data_dir.join("updates");
            let ev_tx = me.events_tx.clone();
            let res = updater::download_and_verify_update(&me.http_client, &info, &dest_dir, |dl, tot, pct, st| {
                let _ = ev_tx.send(json!({
                    "event": "update_download",
                    "payload": { "downloaded": dl, "total": tot, "percent": pct, "status": st }
                }).to_string());
            })
            .await;

            match res {
                Ok(path) => {
                    *me.downloaded_update_path.lock().unwrap_or_else(|e| e.into_inner()) = Some(path.clone());
                    let p_str = path.to_string_lossy().to_string();
                    let _ = me.events_tx.send(json!({
                        "event": "update_download",
                        "payload": { "downloaded": 1, "total": 1, "percent": 100.0, "status": "ready", "path": p_str }
                    }).to_string());
                    me.host_bridge.install_update_file(p_str);
                }
                Err(e) => {
                    let _ = me.events_tx.send(json!({
                        "event": "update_download",
                        "payload": { "downloaded": 0, "total": 0, "percent": 0.0, "status": "error", "error": e.to_string() }
                    }).to_string());
                    me.toast("error", &format!("Update failed: {e}"));
                }
            }
        });
    }

    pub fn active_summary(&self) -> (usize, String) {
        let client_conn = if self.client.is_connected() { 1 } else { 0 };
        let host_conn = self.host_snapshot().active_incoming_sessions;
        let total = client_conn + host_conn;
        let label = if total == 0 {
            "STORM CONNECT Ready".to_string()
        } else {
            format!("STORM CONNECT ({total} active)")
        };
        (total, label)
    }
}
