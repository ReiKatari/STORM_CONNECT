//! Cross-platform Remote Client Session Engine (identical on Windows Desktop & Android!).
//! Supports Direct IP, SC1 InviteCode, WSS Relay, and Parallel Serverless MQTT-WSS Mesh racing,
//! P-256 E2EE + SAS, 60 FPS zero-reencode binary JPEG tile streaming to WebUI `<canvas>`,
//! input/clipboard/chat/file-manager/system-actions.

use std::collections::HashMap;
use std::fs::File;
use std::io::{Read, Write};
use std::path::{Path, PathBuf};
use std::sync::atomic::{AtomicBool, Ordering};
use std::sync::{Arc, Mutex};
use std::time::{Duration, Instant};

use anyhow::{bail, Result};
use base64::engine::general_purpose::STANDARD as B64;
use base64::Engine;
use rand::Rng;
use sha2::{Digest, Sha256};
use tokio::sync::{broadcast, oneshot, Mutex as AsyncMutex};

use storm_connect_protocol::{
    build_relay_session_url, compute_challenge_proof, decode_file_chunk, decode_invite_code,
    decode_ping_pong, deserialize_video_update, encode_file_chunk, encode_monitor_select,
    encode_ping_pong, normalize_storm_id, sanitize_file_name, AuthChallengePayload, AuthMode,
    AuthRequestPayload, AuthResponsePayload, ChatMessagePayload, ClipboardPayload, ConnectionMode,
    ConsentDecisionPayload, CryptoSession, FileListResponsePayload, FileOperationRequestPayload,
    FileOperationResponsePayload, FileTransferAckPayload, FileTransferInitPayload, HelloPayload,
    KeyboardInputEvent, MonitorInfo, MouseInputEvent, MqttPipeTransportChannel, MqttWssClient,
    PacketType, RelayConnectPayload, RelayPairedPayload, SystemActionKind, TransportChannel,
    DEFAULT_DIRECT_PORT, FILE_CHUNK_SIZE, PUBLIC_MQTT_BROKERS,
};

use crate::models::{ChatItem, ClientSessionSnapshot, TransferProgress, UserEvent};

pub struct ConnectRequest {
    pub target: String, // StormId ("123 456 789"), IP:Port, or SC1-... InviteCode
    pub relay_url: String,
    pub local_storm_id: String,
    pub client_name: String,
    pub pin_or_password: Option<String>,
    pub unattended: bool,
    pub download_dir: PathBuf,
}

struct ActiveSessionInner {
    ch: Arc<TransportChannel>,
    crypto: Arc<CryptoSession>,
    stop: Arc<AtomicBool>,
    pending_file_list: AsyncMutex<Option<oneshot::Sender<FileListResponsePayload>>>,
    pending_file_op: AsyncMutex<Option<oneshot::Sender<FileOperationResponsePayload>>>,
    auth_challenge: Mutex<Option<AuthChallengePayload>>,
    download_dir: PathBuf,
}

pub struct ClientSessionManager {
    snapshot: Arc<Mutex<ClientSessionSnapshot>>,
    active: Arc<AsyncMutex<Option<Arc<ActiveSessionInner>>>>,
    viewer_tx: broadcast::Sender<Vec<u8>>,
    event_cb: Arc<dyn Fn(UserEvent) + Send + Sync>,
    connect_lock: Arc<AsyncMutex<()>>,
}

impl ClientSessionManager {
    pub fn new(
        viewer_tx: broadcast::Sender<Vec<u8>>,
        event_cb: Arc<dyn Fn(UserEvent) + Send + Sync>,
    ) -> Arc<Self> {
        Arc::new(Self {
            snapshot: Arc::new(Mutex::new(ClientSessionSnapshot::default())),
            active: Arc::new(AsyncMutex::new(None)),
            viewer_tx,
            event_cb,
            connect_lock: Arc::new(AsyncMutex::new(())),
        })
    }

    pub fn snapshot(&self) -> ClientSessionSnapshot {
        self.snapshot.lock().unwrap_or_else(|e| e.into_inner()).clone()
    }

    pub fn is_connected(&self) -> bool {
        self.snapshot.lock().map(|s| s.connected).unwrap_or(false)
    }

    fn set_status(&self, msg: &str) {
        if let Ok(mut s) = self.snapshot.lock() {
            s.status_text = msg.to_string();
        }
    }

    pub async fn disconnect(&self) {
        let prev = self.active.lock().await.take();
        if let Some(sess) = prev {
            sess.stop.store(true, Ordering::SeqCst);
            let _ = sess.ch.send_encrypted(&sess.crypto, PacketType::Disconnect, &[], false).await;
            sess.ch.close().await;
        }
        if let Ok(mut s) = self.snapshot.lock() {
            *s = ClientSessionSnapshot {
                status_text: "Disconnected".into(),
                ..Default::default()
            };
        }
    }

    pub async fn connect(self: Arc<Self>, req: ConnectRequest) -> Result<()> {
        let _guard = self.connect_lock.lock().await;
        self.disconnect().await;

        {
            let mut s = self.snapshot.lock().unwrap_or_else(|e| e.into_inner());
            s.connecting = true;
            s.status_text = "Resolving peer endpoint...".into();
        }

        let (ch, early_key_pkt) = match self.establish_transport(&req).await {
            Ok(pair) => pair,
            Err(e) => {
                if let Ok(mut s) = self.snapshot.lock() {
                    s.connecting = false;
                    s.status_text = format!("Connection failed: {e}");
                }
                return Err(e);
            }
        };

        let ch = Arc::new(ch);
        let crypto = Arc::new(CryptoSession::new());

        // 1. ECDH P-256 Handshake
        self.set_status("Performing E2EE P-256 key exchange...");
        let host_pub = match early_key_pkt {
            Some(p) if p.packet_type == PacketType::KeyExchange => p.payload,
            _ => {
                match tokio::time::timeout(Duration::from_secs(10), ch.recv_packet()).await {
                    Ok(Ok(Some(p))) if p.packet_type == PacketType::KeyExchange => p.payload,
                    _ => {
                        ch.close().await;
                        bail!("Timed out waiting for host KeyExchange");
                    }
                }
            }
        };
        let sas = crypto.derive_keys(&host_pub, true)?;
        ch.send_packet(PacketType::KeyExchange, crypto.local_public_key_uncompressed(), false).await?;

        let stop = Arc::new(AtomicBool::new(false));
        let inner = Arc::new(ActiveSessionInner {
            ch: ch.clone(),
            crypto: crypto.clone(),
            stop: stop.clone(),
            pending_file_list: AsyncMutex::new(None),
            pending_file_op: AsyncMutex::new(None),
            auth_challenge: Mutex::new(None),
            download_dir: req.download_dir.clone(),
        });
        *self.active.lock().await = Some(inner.clone());

        {
            let mut s = self.snapshot.lock().unwrap_or_else(|e| e.into_inner());
            s.connecting = false;
            s.connected = true;
            s.connection_mode = ch.mode().as_label().to_string();
            s.sas_fingerprint = sas;
            s.status_text = "Encrypted tunnel established".into();
        }

        // Spawn ping keepalive loop
        let p_inner = inner.clone();
        tokio::spawn(async move {
            let mut iv = tokio::time::interval(Duration::from_secs(4));
            while !p_inner.stop.load(Ordering::Relaxed) && p_inner.ch.is_connected() {
                iv.tick().await;
                let now_ms = chrono::Utc::now().timestamp_millis();
                let _ = p_inner
                    .ch
                    .send_encrypted(&p_inner.crypto, PacketType::Ping, &encode_ping_pong(now_ms), false)
                    .await;
            }
        });

        // Spawn RX pump task
        let mgr = self.clone();
        let initial_secret = req.pin_or_password.clone();
        let initial_unattended = req.unattended;
        let local_sid = req.local_storm_id.clone();
        let client_name = req.client_name.clone();
        tokio::spawn(async move {
            mgr.run_rx_loop(inner, local_sid, client_name, initial_secret, initial_unattended).await;
        });

        Ok(())
    }

    async fn establish_transport(&self, req: &ConnectRequest) -> Result<(TransportChannel, Option<storm_connect_protocol::SconPacket>)> {
        let target = req.target.trim();
        if target.is_empty() {
            bail!("Target Storm ID, IP address, or SC1 invite code is empty");
        }

        // 1. InviteCode SC1-...
        if target.starts_with("SC1-") || target.starts_with("sc1-") {
            let inv = decode_invite_code(target)?;
            for cand in [
                inv.lan_ip.as_deref().map(|ip| (ip, inv.direct_port, ConnectionMode::LanDirect)),
                inv.vpn_ip.as_deref().map(|ip| (ip, inv.direct_port, ConnectionMode::DirectIp)),
                inv.public_ipv4.as_deref().filter(|_| inv.mapped_tcp_port > 0).map(|ip| (ip, inv.mapped_tcp_port, ConnectionMode::DirectIp)),
                inv.global_ipv6.as_deref().map(|ip| (ip, inv.direct_port, ConnectionMode::DirectIp)),
            ]
            .into_iter()
            .flatten()
            {
                self.set_status(&format!("Trying direct {}:{}...", cand.0, cand.1));
                if let Ok(ch) = TransportChannel::connect_tcp(cand.0, cand.1, cand.2, Duration::from_millis(1800)).await {
                    return Ok((ch, None));
                }
            }
            return self.connect_via_relay_or_mesh(&inv.storm_id, &req.local_storm_id, &req.relay_url).await;
        }

        // 2. StormId (9 digits)
        let digits = normalize_storm_id(target);
        if digits.len() == 9 && !target.contains('.') && !target.contains(':') {
            return self.connect_via_relay_or_mesh(&digits, &req.local_storm_id, &req.relay_url).await;
        }

        // 3. Direct IP[:Port] or hostname
        let (host, port) = if let Some((h, p)) = target.rsplit_once(':') {
            if let Ok(port_num) = p.parse::<u16>() {
                (h.trim_matches(['[', ']']), port_num)
            } else {
                (target, DEFAULT_DIRECT_PORT)
            }
        } else {
            (target, DEFAULT_DIRECT_PORT)
        };
        self.set_status(&format!("Connecting directly to {host}:{port}..."));
        let ch = TransportChannel::connect_tcp(host, port, ConnectionMode::DirectIp, Duration::from_secs(5)).await?;
        Ok((ch, None))
    }

    async fn connect_via_relay_or_mesh(
        &self,
        target_id: &str,
        local_id: &str,
        relay_url: &str,
    ) -> Result<(TransportChannel, Option<storm_connect_protocol::SconPacket>)> {
        // Primary: STORM CONNECT WSS Relay
        if !relay_url.trim().is_empty() {
            self.set_status("Connecting via STORM CONNECT Relay...");
            if let Ok(ctrl) = TransportChannel::connect_ws(relay_url, ConnectionMode::WssRelay, Duration::from_secs(6)).await {
                let creq = RelayConnectPayload {
                    from_storm_id: local_id.to_string(),
                    target_storm_id: target_id.to_string(),
                };
                if let Ok(raw) = serde_json::to_vec(&creq) {
                    if ctrl.send_packet(PacketType::RelayConnect, &raw, false).await.is_ok() {
                        let paired = tokio::time::timeout(Duration::from_secs(10), async {
                            while let Ok(Some(pkt)) = ctrl.recv_packet().await {
                                if pkt.packet_type == PacketType::RelayError {
                                    return None;
                                }
                                if pkt.packet_type == PacketType::RelayPaired {
                                    return serde_json::from_slice::<RelayPairedPayload>(&pkt.payload).ok();
                                }
                            }
                            None
                        })
                        .await
                        .ok()
                        .flatten();
                        ctrl.close().await;

                        if let Some(p) = paired {
                            let pipe_url = build_relay_session_url(relay_url, &p.session_token, "initiator");
                            if let Ok(pipe) = TransportChannel::connect_ws(&pipe_url, ConnectionMode::WssRelay, Duration::from_secs(8)).await {
                                return Ok((pipe, None));
                            }
                        }
                    }
                }
                ctrl.close().await;
            }
        }

        // Fallback: Parallel Serverless Public MQTT-WSS Mesh race
        self.set_status("Connecting via Serverless MQTT-WSS Mesh...");
        let (win_tx, mut win_rx) = tokio::sync::mpsc::channel::<(Arc<MqttPipeTransportChannel>, storm_connect_protocol::SconPacket)>(2);
        let mut handles = Vec::new();
        for &broker in PUBLIC_MQTT_BROKERS {
            let tid = target_id.to_string();
            let lid = local_id.to_string();
            let tx = win_tx.clone();
            handles.push(tokio::spawn(async move {
                let cid = format!("sc_c_{}_{:06x}", lid, rand::random::<u32>() & 0xFFFFFF);
                let Ok(mqtt) = MqttWssClient::connect(broker, &cid).await else { return; };
                let mqtt = Arc::new(mqtt);
                let mut tok_b = [0u8; 16];
                rand::rng().fill(&mut tok_b);
                let token: String = tok_b.iter().map(|b| format!("{b:02x}")).collect();
                let Ok(pipe) = MqttPipeTransportChannel::new(mqtt.clone(), token.clone(), true).await else {
                    mqtt.close();
                    return;
                };
                let invite = serde_json::json!({
                    "Token": token,
                    "FromStormId": lid
                })
                .to_string();

                let p_rx = pipe.clone();
                let key_task = tokio::spawn(async move {
                    while let Some(pkt) = p_rx.recv_packet().await {
                        if pkt.packet_type == PacketType::KeyExchange {
                            return Some(pkt);
                        }
                    }
                    None
                });

                for _ in 0..4 {
                    let _ = mqtt.publish(&format!("sc/v1/s/{tid}"), invite.as_bytes()).await;
                    tokio::time::sleep(Duration::from_millis(1400)).await;
                    if key_task.is_finished() {
                        break;
                    }
                }

                if let Ok(Ok(Some(host_key))) = tokio::time::timeout(Duration::from_secs(4), key_task).await {
                    if tx.send((pipe.clone(), host_key)).await.is_ok() {
                        return;
                    }
                }
                pipe.close().await;
            }));
        }
        drop(win_tx);

        let winner = tokio::time::timeout(Duration::from_secs(12), win_rx.recv()).await.ok().flatten();
        for h in handles {
            h.abort();
        }
        match winner {
            Some((pipe, key_pkt)) => Ok((TransportChannel::from_mqtt_pipe(pipe), Some(key_pkt))),
            None => bail!("Peer unreachable on Relay and Serverless MQTT-WSS Mesh"),
        }
    }

    async fn run_rx_loop(
        self: Arc<Self>,
        inner: Arc<ActiveSessionInner>,
        local_sid: String,
        client_name: String,
        initial_secret: Option<String>,
        initial_unattended: bool,
    ) {
        struct ActiveDownload {
            file: File,
            path: PathBuf,
            name: String,
            total: i64,
            received: i64,
            expected_sha: String,
            hasher: Sha256,
        }
        let mut downloads: HashMap<String, ActiveDownload> = HashMap::new();
        let mut fps_frames = 0u32;
        let mut fps_bytes = 0usize;
        let mut fps_clock = Instant::now();

        while !inner.stop.load(Ordering::Relaxed) && inner.ch.is_connected() {
            let pkt = match inner.ch.recv_encrypted(&inner.crypto).await {
                Ok(Some(p)) => p,
                _ => break,
            };

            match pkt.packet_type {
                PacketType::Disconnect => break,
                PacketType::Hello => {
                    if let Ok(h) = serde_json::from_slice::<HelloPayload>(&pkt.payload) {
                        if let Ok(mut s) = self.snapshot.lock() {
                            s.peer_storm_id = h.storm_id;
                            s.peer_host_name = h.host_name;
                            s.peer_os_name = h.os_name;
                        }
                    }
                }
                PacketType::AuthRequest => {
                    if let Ok(ch) = serde_json::from_slice::<AuthChallengePayload>(&pkt.payload) {
                        *inner.auth_challenge.lock().unwrap_or_else(|e| e.into_inner()) = Some(ch.clone());
                        if let Some(ref secret) = initial_secret {
                            let _ = self.send_auth_proof(&inner, &ch, &local_sid, &client_name, secret, initial_unattended).await;
                        } else {
                            if let Ok(mut s) = self.snapshot.lock() {
                                s.auth_required = true;
                                s.auth_allow_pin = ch.allow_pin_consent;
                                s.auth_allow_unattended = ch.allow_unattended;
                                s.status_text = "Authentication required".into();
                            }
                        }
                    }
                }
                PacketType::AuthResponse => {
                    if let Ok(r) = serde_json::from_slice::<AuthResponsePayload>(&pkt.payload) {
                        if let Ok(mut s) = self.snapshot.lock() {
                            if r.accepted {
                                s.auth_required = false;
                                s.permissions = r.permissions;
                                s.status_text = "Connected".into();
                            } else if r.pending_consent {
                                s.auth_required = false;
                                s.status_text = "Waiting for remote host approval...".into();
                            } else {
                                s.auth_required = true;
                                s.status_text = format!("Auth rejected: {}", r.reason);
                            }
                        }
                    }
                }
                PacketType::ConsentDecision => {
                    if let Ok(d) = serde_json::from_slice::<ConsentDecisionPayload>(&pkt.payload) {
                        if let Ok(mut s) = self.snapshot.lock() {
                            if d.accepted {
                                s.permissions = d.permissions;
                                s.status_text = "Connected (host approved)".into();
                            } else {
                                s.status_text = "Connection declined by remote user".into();
                                inner.stop.store(true, Ordering::SeqCst);
                            }
                        }
                    }
                }
                PacketType::MonitorList => {
                    if let Ok(mons) = serde_json::from_slice::<Vec<MonitorInfo>>(&pkt.payload) {
                        if let Ok(mut s) = self.snapshot.lock() {
                            s.monitors = mons;
                        }
                    }
                }
                PacketType::VideoFrameFull | PacketType::VideoFrameTiles => {
                    let is_full = pkt.packet_type == PacketType::VideoFrameFull;
                    if let Ok(upd) = deserialize_video_update(&pkt.payload, is_full) {
                        fps_frames += 1;
                        fps_bytes += pkt.payload.len();
                        let elapsed = fps_clock.elapsed().as_secs_f64();
                        if let Ok(mut s) = self.snapshot.lock() {
                            s.frame_width = upd.frame_width;
                            s.frame_height = upd.frame_height;
                            if elapsed >= 1.0 {
                                s.fps = ((fps_frames as f64 / elapsed) * 10.0).round() / 10.0;
                                s.kbps = (((fps_bytes as f64 * 8.0) / 1000.0) / elapsed).round();
                                fps_frames = 0;
                                fps_bytes = 0;
                                fps_clock = Instant::now();
                            }
                        }
                        // Forward raw binary tile update directly to WebUI `<canvas>` over `/ws/viewer`!
                        // Binary format: [1B isFull] + original wire payload (`[4B W][4B H][2B cnt][rects...]`)
                        let mut ws_msg = Vec::with_capacity(1 + pkt.payload.len());
                        ws_msg.push(if is_full { 1 } else { 0 });
                        ws_msg.extend_from_slice(&pkt.payload);
                        let _ = self.viewer_tx.send(ws_msg);
                    }
                }
                PacketType::Pong => {
                    let sent = decode_ping_pong(&pkt.payload);
                    if sent > 0 {
                        let rtt = (chrono::Utc::now().timestamp_millis() - sent).max(0);
                        if let Ok(mut s) = self.snapshot.lock() {
                            s.rtt_ms = rtt;
                        }
                    }
                }
                PacketType::ClipboardData => {
                    if let Ok(cp) = serde_json::from_slice::<ClipboardPayload>(&pkt.payload) {
                        if let Some(txt) = cp.text {
                            (self.event_cb)(UserEvent::CopyClipboard(txt));
                        }
                    }
                }
                PacketType::ChatMessage => {
                    if let Ok(msg) = serde_json::from_slice::<ChatMessagePayload>(&pkt.payload) {
                        (self.event_cb)(UserEvent::ChatMessage(ChatItem {
                            sender: msg.sender_name,
                            text: msg.text,
                            timestamp_utc: msg.timestamp_utc,
                            outgoing: false,
                        }));
                    }
                }
                PacketType::FileListResp => {
                    if let Ok(resp) = serde_json::from_slice::<FileListResponsePayload>(&pkt.payload) {
                        if let Some(tx) = inner.pending_file_list.lock().await.take() {
                            let _ = tx.send(resp);
                        }
                    }
                }
                PacketType::FileOperationResp => {
                    if let Ok(resp) = serde_json::from_slice::<FileOperationResponsePayload>(&pkt.payload) {
                        if let Some(tx) = inner.pending_file_op.lock().await.take() {
                            let _ = tx.send(resp);
                        }
                    }
                }
                PacketType::FileTransferInit => {
                    if let Ok(init) = serde_json::from_slice::<FileTransferInitPayload>(&pkt.payload) {
                        if !init.is_upload_to_remote {
                            let tid = init.transfer_id.trim().to_string();
                            let safe_name = sanitize_file_name(&init.file_name);
                            let _ = std::fs::create_dir_all(&inner.download_dir);
                            let dst = inner.download_dir.join(&safe_name);
                            if let Ok(file) = File::create(&dst) {
                                downloads.insert(
                                    tid,
                                    ActiveDownload {
                                        file,
                                        path: dst,
                                        name: safe_name,
                                        total: init.total_bytes,
                                        received: 0,
                                        expected_sha: init.sha256_hex,
                                        hasher: Sha256::new(),
                                    },
                                );
                            }
                        }
                    }
                }
                PacketType::FileTransferChunk => {
                    if let Ok((tid, data)) = decode_file_chunk(&pkt.payload) {
                        if let Some(dl) = downloads.get_mut(&tid) {
                            if dl.file.write_all(data).is_ok() {
                                dl.hasher.update(data);
                                dl.received += data.len() as i64;
                                let pct = if dl.total > 0 {
                                    ((dl.received as f64 / dl.total as f64) * 100.0).min(100.0)
                                } else {
                                    100.0
                                };
                                (self.event_cb)(UserEvent::TransferProgress(TransferProgress {
                                    transfer_id: tid.clone(),
                                    file_name: dl.name.clone(),
                                    is_upload: false,
                                    bytes_done: dl.received as u64,
                                    total_bytes: dl.total as u64,
                                    percent: pct,
                                    status: "downloading".into(),
                                }));
                                if dl.received >= dl.total {
                                    let done = downloads.remove(&tid).unwrap();
                                    drop(done.file);
                                    let actual = format!("{:X}", done.hasher.finalize());
                                    let ok = done.expected_sha.is_empty()
                                        || actual.eq_ignore_ascii_case(&done.expected_sha);
                                    if !ok {
                                        let _ = std::fs::remove_file(&done.path);
                                    }
                                    (self.event_cb)(UserEvent::Toast {
                                        kind: if ok { "success".into() } else { "error".into() },
                                        text: if ok {
                                            format!("Downloaded: {}", done.path.display())
                                        } else {
                                            format!("SHA-256 mismatch: {}", done.name)
                                        },
                                    });
                                }
                            }
                        }
                    }
                }
                PacketType::FileTransferAck => {
                    if let Ok(ack) = serde_json::from_slice::<FileTransferAckPayload>(&pkt.payload) {
                        (self.event_cb)(UserEvent::Toast {
                            kind: if ack.success { "success".into() } else { "error".into() },
                            text: ack.message,
                        });
                    }
                }
                _ => {}
            }
        }

        inner.stop.store(true, Ordering::SeqCst);
        inner.ch.close().await;
        if let Ok(mut s) = self.snapshot.lock() {
            s.connected = false;
            s.connecting = false;
            if s.status_text == "Connected" || s.status_text == "Encrypted tunnel established" {
                s.status_text = "Disconnected".into();
            }
        }
    }

    async fn send_auth_proof(
        &self,
        inner: &ActiveSessionInner,
        ch: &AuthChallengePayload,
        local_sid: &str,
        client_name: &str,
        secret: &str,
        unattended: bool,
    ) -> Result<()> {
        let salt = B64.decode(&ch.salt)?;
        let nonce = B64.decode(&ch.nonce_challenge)?;
        let proof = if secret.trim().is_empty() {
            String::new()
        } else {
            compute_challenge_proof(secret.trim(), &salt, &nonce)
        };
        let mut cnonce = [0u8; 16];
        rand::rng().fill(&mut cnonce);
        let req = AuthRequestPayload {
            client_storm_id: local_sid.to_string(),
            client_name: client_name.to_string(),
            mode: if unattended {
                AuthMode::UnattendedPassword as u8
            } else {
                AuthMode::PinOrConsent as u8
            },
            pin_or_password_proof: proof,
            client_nonce: B64.encode(cnonce),
        };
        inner
            .ch
            .send_encrypted(&inner.crypto, PacketType::AuthRequest, &serde_json::to_vec(&req)?, false)
            .await
    }

    pub async fn submit_auth(&self, local_sid: &str, client_name: &str, secret: &str, unattended: bool) -> Result<()> {
        let inner = self
            .active
            .lock()
            .await
            .clone()
            .ok_or_else(|| anyhow::anyhow!("No active session"))?;
        let ch = inner
            .auth_challenge
            .lock()
            .unwrap_or_else(|e| e.into_inner())
            .clone()
            .ok_or_else(|| anyhow::anyhow!("No pending auth challenge"))?;
        self.send_auth_proof(&inner, &ch, local_sid, client_name, secret, unattended).await
    }

    pub async fn send_mouse(&self, ev: MouseInputEvent) -> Result<()> {
        let Some(inner) = self.active.lock().await.clone() else { return Ok(()); };
        inner.ch.send_encrypted(&inner.crypto, PacketType::InputMouse, &ev.to_bytes(), false).await
    }

    pub async fn send_keyboard(&self, ev: KeyboardInputEvent) -> Result<()> {
        let Some(inner) = self.active.lock().await.clone() else { return Ok(()); };
        inner.ch.send_encrypted(&inner.crypto, PacketType::InputKeyboard, &ev.to_bytes(), false).await
    }

    pub async fn send_system_action(&self, kind: SystemActionKind) -> Result<()> {
        let Some(inner) = self.active.lock().await.clone() else { return Ok(()); };
        inner.ch.send_encrypted(&inner.crypto, PacketType::SessionAction, &[kind as u8], false).await
    }

    pub async fn select_monitor(&self, monitor_index: i32, quality: Option<i32>) -> Result<()> {
        let Some(inner) = self.active.lock().await.clone() else { return Ok(()); };
        if let Ok(mut s) = self.snapshot.lock() {
            s.active_monitor = monitor_index;
        }
        let body = encode_monitor_select(monitor_index, quality);
        inner.ch.send_encrypted(&inner.crypto, PacketType::MonitorSelect, &body, false).await
    }

    pub async fn send_chat(&self, sender: &str, text: &str) -> Result<()> {
        let Some(inner) = self.active.lock().await.clone() else { bail!("Not connected"); };
        let payload = ChatMessagePayload {
            sender_name: sender.to_string(),
            text: text.to_string(),
            timestamp_utc: chrono::Utc::now().to_rfc3339(),
        };
        inner.ch.send_encrypted(&inner.crypto, PacketType::ChatMessage, &serde_json::to_vec(&payload)?, false).await?;
        (self.event_cb)(UserEvent::ChatMessage(ChatItem {
            sender: payload.sender_name,
            text: payload.text,
            timestamp_utc: payload.timestamp_utc,
            outgoing: true,
        }));
        Ok(())
    }

    pub async fn send_clipboard(&self, text: &str) -> Result<()> {
        let Some(inner) = self.active.lock().await.clone() else { return Ok(()); };
        let h = format!("{:x}", Sha256::digest(text.as_bytes()));
        let cp = ClipboardPayload {
            is_image: false,
            text: Some(text.to_string()),
            png_bytes: None,
            content_hash: h,
        };
        inner.ch.send_encrypted(&inner.crypto, PacketType::ClipboardData, &serde_json::to_vec(&cp)?, true).await
    }

    pub async fn list_remote_files(&self, path: &str) -> Result<FileListResponsePayload> {
        let inner = self.active.lock().await.clone().ok_or_else(|| anyhow::anyhow!("Not connected"))?;
        let (tx, rx) = oneshot::channel();
        *inner.pending_file_list.lock().await = Some(tx);
        inner.ch.send_encrypted(&inner.crypto, PacketType::FileListReq, path.as_bytes(), false).await?;
        tokio::time::timeout(Duration::from_secs(12), rx)
            .await
            .map_err(|_| anyhow::anyhow!("Remote directory listing timed out"))?
            .map_err(|_| anyhow::anyhow!("File list channel closed"))
    }

    pub async fn remote_file_op(&self, req: FileOperationRequestPayload) -> Result<FileOperationResponsePayload> {
        let inner = self.active.lock().await.clone().ok_or_else(|| anyhow::anyhow!("Not connected"))?;
        let (tx, rx) = oneshot::channel();
        *inner.pending_file_op.lock().await = Some(tx);
        inner.ch.send_encrypted(&inner.crypto, PacketType::FileOperationReq, &serde_json::to_vec(&req)?, false).await?;
        tokio::time::timeout(Duration::from_secs(12), rx)
            .await
            .map_err(|_| anyhow::anyhow!("Remote file operation timed out"))?
            .map_err(|_| anyhow::anyhow!("File op channel closed"))
    }

    pub async fn request_remote_download(&self, remote_path: &str) -> Result<()> {
        let inner = self.active.lock().await.clone().ok_or_else(|| anyhow::anyhow!("Not connected"))?;
        let tid = format!("{:016x}", rand::random::<u64>());
        let init = FileTransferInitPayload {
            transfer_id: tid,
            is_upload_to_remote: false,
            remote_path: remote_path.to_string(),
            file_name: sanitize_file_name(remote_path),
            total_bytes: 0,
            sha256_hex: String::new(),
        };
        inner.ch.send_encrypted(&inner.crypto, PacketType::FileTransferInit, &serde_json::to_vec(&init)?, false).await
    }

    pub async fn upload_local_file(&self, local_path: &Path, remote_dir: &str) -> Result<()> {
        let inner = self.active.lock().await.clone().ok_or_else(|| anyhow::anyhow!("Not connected"))?;
        let mut f = File::open(local_path)?;
        let total = f.metadata()?.len();
        let file_name = local_path
            .file_name()
            .map(|s| s.to_string_lossy().to_string())
            .unwrap_or_else(|| "upload.bin".to_string());
        let tid = format!("{:016x}", rand::random::<u64>());

        // Precompute SHA-256
        let mut hasher = Sha256::new();
        let mut buf = vec![0u8; FILE_CHUNK_SIZE];
        loop {
            let n = f.read(&mut buf)?;
            if n == 0 { break; }
            hasher.update(&buf[..n]);
        }
        let sha_hex = format!("{:X}", hasher.finalize());

        let init = FileTransferInitPayload {
            transfer_id: tid.clone(),
            is_upload_to_remote: true,
            remote_path: remote_dir.to_string(),
            file_name: file_name.clone(),
            total_bytes: total as i64,
            sha256_hex: sha_hex,
        };
        inner.ch.send_encrypted(&inner.crypto, PacketType::FileTransferInit, &serde_json::to_vec(&init)?, false).await?;

        let mut f2 = File::open(local_path)?;
        let mut sent = 0u64;
        loop {
            let n = f2.read(&mut buf)?;
            if n == 0 { break; }
            let payload = encode_file_chunk(&tid, &buf[..n]);
            inner.ch.send_encrypted(&inner.crypto, PacketType::FileTransferChunk, &payload, false).await?;
            sent += n as u64;
            let pct = if total > 0 { ((sent as f64 / total as f64) * 100.0).min(100.0) } else { 100.0 };
            (self.event_cb)(UserEvent::TransferProgress(TransferProgress {
                transfer_id: tid.clone(),
                file_name: file_name.clone(),
                is_upload: true,
                bytes_done: sent,
                total_bytes: total,
                percent: pct,
                status: "uploading".into(),
            }));
        }
        Ok(())
    }
}
