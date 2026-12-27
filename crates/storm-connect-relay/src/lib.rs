//! Pure-Rust Zero-Knowledge RelayHub (`/health`, `/connect-relay`, `/ws`, `/session/{token}`) + UDP Signaling (`:7444`).
//! Enforces OwnerToken constant-time anti-hijack, per-IP and per-target rate limits, 2048 session cap, and 60s unpaired TTL cleanup.

use std::collections::{HashMap, VecDeque};
use std::net::SocketAddr;
use std::sync::atomic::{AtomicBool, AtomicU64, Ordering};
use std::sync::Arc;
use std::time::{Duration, Instant};

use axum::extract::ws::{Message, WebSocket, WebSocketUpgrade};
use axum::extract::{ConnectInfo, Path, Query, State};
use axum::http::HeaderMap;
use axum::response::IntoResponse;
use axum::routing::get;
use axum::{Json, Router};
use chrono::Utc;
use futures_util::{SinkExt, StreamExt};
use rand::Rng;
use serde::Deserialize;
use serde_json::json;
use tokio::net::UdpSocket;
use tokio::sync::{mpsc, oneshot, Mutex};

use storm_connect_protocol::{
    constant_time_eq_str, decode_wire_frame, encode_packet, normalize_storm_id, PacketType,
    RelayConnectPayload, RelayPairedPayload, RelayRegisterPayload,
};

pub const MAX_ACTIVE_SESSIONS: usize = 2048;
pub const MAX_CONNECTS_PER_IP_PER_MIN: usize = 30;
pub const MAX_PENDING_PER_TARGET: usize = 6;
pub const UNPAIRED_SESSION_TTL: Duration = Duration::from_secs(60);
pub const PAIR_WAIT_TIMEOUT: Duration = Duration::from_secs(20);

struct RegisteredPeer {
    _storm_id: String,
    _host_name: String,
    _os_name: String,
    public_udp: String,
    owner_token: String,
    ctrl_tx: mpsc::Sender<Vec<u8>>,
    conn_id: u64,
}

struct RelayPipeSession {
    created_at: Instant,
    target_storm_id: String,
    initiator_slot: Option<oneshot::Sender<WebSocket>>,
    target_slot: Option<oneshot::Sender<WebSocket>>,
    initiator_ws: Option<WebSocket>,
    target_ws: Option<WebSocket>,
}

pub struct RelayHub {
    peers: Mutex<HashMap<String, RegisteredPeer>>,
    sessions: Mutex<HashMap<String, RelayPipeSession>>,
    ip_hits: Mutex<HashMap<String, VecDeque<Instant>>>,
    relayed_bytes: AtomicU64,
    next_conn_id: AtomicU64,
    shutdown: AtomicBool,
}

impl RelayHub {
    pub fn new() -> Arc<Self> {
        let hub = Arc::new(Self {
            peers: Mutex::new(HashMap::new()),
            sessions: Mutex::new(HashMap::new()),
            ip_hits: Mutex::new(HashMap::new()),
            relayed_bytes: AtomicU64::new(0),
            next_conn_id: AtomicU64::new(1),
            shutdown: AtomicBool::new(false),
        });

        // Background 30s janitor pruning expired unpaired sessions (>60s) and stale rate-limit windows
        let h = hub.clone();
        tokio::spawn(async move {
            let mut iv = tokio::time::interval(Duration::from_secs(30));
            loop {
                iv.tick().await;
                if h.shutdown.load(Ordering::Relaxed) {
                    break;
                }
                h.cleanup_expired().await;
            }
        });

        hub
    }

    pub fn stop(&self) {
        self.shutdown.store(true, Ordering::SeqCst);
    }

    pub async fn cleanup_expired(&self) {
        let now = Instant::now();
        {
            let mut s = self.sessions.lock().await;
            s.retain(|_, sess| now.duration_since(sess.created_at) < UNPAIRED_SESSION_TTL);
        }
        {
            let mut ipm = self.ip_hits.lock().await;
            let cutoff = now.checked_sub(Duration::from_secs(60)).unwrap_or(now);
            ipm.retain(|_, q| {
                while q.front().is_some_and(|t| *t < cutoff) {
                    q.pop_front();
                }
                !q.is_empty()
            });
        }
    }

    pub async fn stats(&self) -> (usize, usize, u64) {
        let peers_online = self.peers.lock().await.len();
        let active_sessions = self.sessions.lock().await.len();
        let bytes = self.relayed_bytes.load(Ordering::Relaxed);
        (peers_online, active_sessions, bytes)
    }

    async fn check_ip_rate_limit(&self, ip: &str) -> bool {
        let now = Instant::now();
        let cutoff = now.checked_sub(Duration::from_secs(60)).unwrap_or(now);
        let mut guard = self.ip_hits.lock().await;
        let q = guard.entry(ip.to_string()).or_default();
        while q.front().is_some_and(|t| *t < cutoff) {
            q.pop_front();
        }
        if q.len() >= MAX_CONNECTS_PER_IP_PER_MIN {
            return false;
        }
        q.push_back(now);
        true
    }

    fn gen_session_token() -> String {
        let mut b = [0u8; 16];
        rand::rng().fill(&mut b);
        b.iter().map(|x| format!("{x:02x}")).collect()
    }

    pub async fn handle_control_ws(self: Arc<Self>, ws: WebSocket, client_ip: String) {
        let (mut sink, mut stream) = ws.split();
        let (tx, mut rx) = mpsc::channel::<Vec<u8>>(64);
        let conn_id = self.next_conn_id.fetch_add(1, Ordering::Relaxed);

        let writer = tokio::spawn(async move {
            while let Some(raw) = rx.recv().await {
                if sink.send(Message::Binary(raw.into())).await.is_err() {
                    break;
                }
            }
            let _ = sink.close().await;
        });

        let mut registered_id: Option<String> = None;

        while let Some(Ok(msg)) = stream.next().await {
            let Message::Binary(data) = msg else {
                if matches!(msg, Message::Close(_)) {
                    break;
                }
                continue;
            };
            let Ok(pkt) = decode_wire_frame(&data) else {
                continue;
            };
            match pkt.packet_type {
                PacketType::RelayRegister => {
                    let Ok(reg) = serde_json::from_slice::<RelayRegisterPayload>(&pkt.payload) else {
                        continue;
                    };
                    let sid = normalize_storm_id(&reg.storm_id);
                    if sid.len() != 9 {
                        let _ = Self::send_err(&tx, "Invalid StormId").await;
                        continue;
                    }
                    let mut peers = self.peers.lock().await;
                    if let Some(existing) = peers.get(&sid) {
                        if !existing.owner_token.is_empty()
                            && !constant_time_eq_str(&existing.owner_token, &reg.owner_token)
                        {
                            drop(peers);
                            let _ = Self::send_err(&tx, "StormId owned by another host (OwnerToken mismatch)").await;
                            continue;
                        }
                    }
                    peers.insert(
                        sid.clone(),
                        RegisteredPeer {
                            _storm_id: sid.clone(),
                            _host_name: reg.host_name,
                            _os_name: reg.os_name,
                            public_udp: reg.public_udp_endpoint,
                            owner_token: reg.owner_token,
                            ctrl_tx: tx.clone(),
                            conn_id,
                        },
                    );
                    registered_id = Some(sid.clone());
                    drop(peers);
                    let ack = json!({ "StormId": sid, "Status": "Registered" }).to_string();
                    if let Ok(frame) = encode_packet(PacketType::RelayRegistered, ack.as_bytes(), false) {
                        let _ = tx.send(frame).await;
                    }
                }
                PacketType::RelayConnect => {
                    if !self.check_ip_rate_limit(&client_ip).await {
                        let _ = Self::send_err(&tx, "Rate limit exceeded").await;
                        continue;
                    }
                    let Ok(req) = serde_json::from_slice::<RelayConnectPayload>(&pkt.payload) else {
                        let _ = Self::send_err(&tx, "Invalid RelayConnect payload").await;
                        continue;
                    };
                    let target_id = normalize_storm_id(&req.target_storm_id);
                    let from_id = normalize_storm_id(&req.from_storm_id);

                    let target_peer = {
                        let peers = self.peers.lock().await;
                        peers.get(&target_id).map(|p| (p.ctrl_tx.clone(), p.public_udp.clone()))
                    };
                    let Some((target_tx, target_udp)) = target_peer else {
                        let _ = Self::send_err(&tx, &format!("Peer {target_id} is offline")).await;
                        continue;
                    };

                    let token = {
                        let mut sess = self.sessions.lock().await;
                        if sess.len() >= MAX_ACTIVE_SESSIONS {
                            drop(sess);
                            let _ = Self::send_err(&tx, "Relay capacity reached").await;
                            continue;
                        }
                        let pending_for_target = sess
                            .values()
                            .filter(|s| s.target_storm_id == target_id)
                            .count();
                        if pending_for_target >= MAX_PENDING_PER_TARGET {
                            drop(sess);
                            let _ = Self::send_err(&tx, "Too many pending sessions for target").await;
                            continue;
                        }
                        let tok = Self::gen_session_token();
                        sess.insert(
                            tok.clone(),
                            RelayPipeSession {
                                created_at: Instant::now(),
                                target_storm_id: target_id.clone(),
                                initiator_slot: None,
                                target_slot: None,
                                initiator_ws: None,
                                target_ws: None,
                            },
                        );
                        tok
                    };

                    let paired_initiator = RelayPairedPayload {
                        session_token: token.clone(),
                        peer_storm_id: target_id.clone(),
                        peer_public_udp: target_udp,
                        is_initiator: true,
                    };
                    let paired_target = RelayPairedPayload {
                        session_token: token,
                        peer_storm_id: from_id,
                        peer_public_udp: String::new(),
                        is_initiator: false,
                    };
                    if let (Ok(f_i), Ok(f_t)) = (
                        serde_json::to_vec(&paired_initiator).and_then(|b| Ok(encode_packet(PacketType::RelayPaired, &b, false).unwrap_or_default())),
                        serde_json::to_vec(&paired_target).and_then(|b| Ok(encode_packet(PacketType::RelayPaired, &b, false).unwrap_or_default())),
                    ) {
                        let _ = target_tx.send(f_t).await;
                        let _ = tx.send(f_i).await;
                    }
                }
                PacketType::Ping => {
                    if let Ok(frame) = encode_packet(PacketType::Pong, &pkt.payload, false) {
                        let _ = tx.send(frame).await;
                    }
                }
                _ => {}
            }
        }

        if let Some(sid) = registered_id {
            let mut peers = self.peers.lock().await;
            if peers.get(&sid).is_some_and(|p| p.conn_id == conn_id) {
                peers.remove(&sid);
            }
        }
        writer.abort();
    }

    async fn send_err(tx: &mpsc::Sender<Vec<u8>>, msg: &str) -> Result<(), ()> {
        if let Ok(frame) = encode_packet(PacketType::RelayError, msg.as_bytes(), false) {
            let _ = tx.send(frame).await;
        }
        Ok(())
    }

    pub async fn handle_session_ws(self: Arc<Self>, token: String, role: String, ws: WebSocket) {
        let is_initiator = role.eq_ignore_ascii_case("initiator");

        enum PairAction {
            BridgeNow(WebSocket, WebSocket),
            WaitForPeer(oneshot::Receiver<WebSocket>),
        }

        let action = {
            let mut sess = self.sessions.lock().await;
            let Some(entry) = sess.get_mut(&token) else {
                return;
            };
            if is_initiator {
                if let Some(peer_ws) = entry.target_ws.take() {
                    sess.remove(&token);
                    PairAction::BridgeNow(ws, peer_ws)
                } else if let Some(tx_peer) = entry.target_slot.take() {
                    sess.remove(&token);
                    let _ = tx_peer.send(ws);
                    return;
                } else {
                    let (otx, orx) = oneshot::channel();
                    entry.initiator_slot = Some(otx);
                    entry.initiator_ws = Some(ws);
                    PairAction::WaitForPeer(orx)
                }
            } else if let Some(peer_ws) = entry.initiator_ws.take() {
                sess.remove(&token);
                PairAction::BridgeNow(peer_ws, ws)
            } else if let Some(tx_peer) = entry.initiator_slot.take() {
                sess.remove(&token);
                let _ = tx_peer.send(ws);
                return;
            } else {
                let (otx, orx) = oneshot::channel();
                entry.target_slot = Some(otx);
                entry.target_ws = Some(ws);
                PairAction::WaitForPeer(orx)
            }
        };

        let (ws_a, ws_b) = match action {
            PairAction::BridgeNow(a, b) => (a, b),
            PairAction::WaitForPeer(rx) => {
                // Wait up to PAIR_WAIT_TIMEOUT for the counterpart socket
                let peer_res = tokio::time::timeout(PAIR_WAIT_TIMEOUT, rx).await;
                let mut sess = self.sessions.lock().await;
                let mine = sess.remove(&token).and_then(|mut e| {
                    if is_initiator { e.initiator_ws.take() } else { e.target_ws.take() }
                });
                drop(sess);
                match (mine, peer_res) {
                    (Some(m), Ok(Ok(p))) => (m, p),
                    _ => return,
                }
            }
        };

        self.bridge_websockets(ws_a, ws_b).await;
    }

    async fn bridge_websockets(&self, ws_a: WebSocket, ws_b: WebSocket) {
        let (mut sink_a, mut read_a) = ws_a.split();
        let (mut sink_b, mut read_b) = ws_b.split();

        let a_to_b = async {
            while let Some(Ok(msg)) = read_a.next().await {
                match msg {
                    Message::Binary(b) => {
                        self.relayed_bytes.fetch_add(b.len() as u64, Ordering::Relaxed);
                        if sink_b.send(Message::Binary(b)).await.is_err() {
                            break;
                        }
                    }
                    Message::Close(_) => break,
                    _ => {}
                }
            }
            let _ = sink_b.close().await;
        };

        let b_to_a = async {
            while let Some(Ok(msg)) = read_b.next().await {
                match msg {
                    Message::Binary(b) => {
                        self.relayed_bytes.fetch_add(b.len() as u64, Ordering::Relaxed);
                        if sink_a.send(Message::Binary(b)).await.is_err() {
                            break;
                        }
                    }
                    Message::Close(_) => break,
                    _ => {}
                }
            }
            let _ = sink_a.close().await;
        };

        tokio::select! {
            _ = a_to_b => {}
            _ = b_to_a => {}
        }
    }
}

#[derive(Deserialize)]
struct RoleQuery {
    #[serde(default)]
    role: String,
}

fn extract_client_ip(headers: &HeaderMap, peer: SocketAddr) -> String {
    if let Some(xff) = headers.get("x-forwarded-for").and_then(|v| v.to_str().ok()) {
        if let Some(first) = xff.split(',').next().map(|s| s.trim()).filter(|s| !s.is_empty()) {
            return first.to_string();
        }
    }
    if let Some(xri) = headers.get("x-real-ip").and_then(|v| v.to_str().ok()) {
        let t = xri.trim();
        if !t.is_empty() {
            return t.to_string();
        }
    }
    peer.ip().to_string()
}

async fn health_handler(State(hub): State<Arc<RelayHub>>) -> impl IntoResponse {
    let (peers, sessions, bytes) = hub.stats().await;
    Json(json!({
        "service": "STORM CONNECT Relay",
        "version": env!("CARGO_PKG_VERSION"),
        "engine": "rust-axum",
        "peersOnline": peers,
        "activeSessions": sessions,
        "relayedBytes": bytes,
        "utc": Utc::now().to_rfc3339()
    }))
}

async fn control_ws_handler(
    ws: WebSocketUpgrade,
    headers: HeaderMap,
    ConnectInfo(addr): ConnectInfo<SocketAddr>,
    State(hub): State<Arc<RelayHub>>,
) -> impl IntoResponse {
    let ip = extract_client_ip(&headers, addr);
    ws.on_upgrade(move |socket| hub.handle_control_ws(socket, ip))
}

async fn session_ws_handler(
    ws: WebSocketUpgrade,
    Path(token): Path<String>,
    Query(q): Query<RoleQuery>,
    State(hub): State<Arc<RelayHub>>,
) -> impl IntoResponse {
    ws.on_upgrade(move |socket| hub.handle_session_ws(token, q.role, socket))
}

pub fn build_relay_router(hub: Arc<RelayHub>) -> Router {
    Router::new()
        .route("/health", get(health_handler))
        .route("/connect-relay", get(control_ws_handler))
        .route("/ws", get(control_ws_handler))
        .route("/session/{token}", get(session_ws_handler))
        .with_state(hub)
}

/// Start the UDP hole-punching echo responder (`SCON_PROBE*` -> `SCON_ENDPOINT|<ip>:<port>`).
pub async fn run_udp_signaling(bind_addr: SocketAddr, shutdown: Arc<AtomicBool>) -> anyhow::Result<()> {
    let sock = UdpSocket::bind(bind_addr).await?;
    run_udp_signaling_socket(sock, shutdown).await
}

pub fn format_udp_probe_reply(msg: &[u8], src: SocketAddr) -> Option<String> {
    let text = std::str::from_utf8(msg).ok()?;
    if text.starts_with("SCON_PROBE") {
        Some(format!("SCON_ENDPOINT|{src}"))
    } else {
        None
    }
}

pub async fn run_udp_signaling_socket(sock: UdpSocket, shutdown: Arc<AtomicBool>) -> anyhow::Result<()> {
    let mut buf = [0u8; 512];
    loop {
        if shutdown.load(Ordering::Relaxed) {
            break;
        }
        match tokio::time::timeout(Duration::from_secs(2), sock.recv_from(&mut buf)).await {
            Ok(Ok((n, src))) => {
                if let Some(reply) = format_udp_probe_reply(&buf[..n], src) {
                    let _ = sock.send_to(reply.as_bytes(), src).await;
                }
            }
            Ok(Err(_)) => break,
            Err(_) => continue,
        }
    }
    Ok(())
}

#[cfg(test)]
mod tests {
    use super::*;
    use storm_connect_protocol::{build_relay_session_url, ConnectionMode, TransportChannel};

    #[tokio::test]
    async fn relay_register_owner_token_anti_hijack_and_opaque_bridge() {
        let hub = RelayHub::new();
        let app = build_relay_router(hub.clone());
        let listener = tokio::net::TcpListener::bind("127.0.0.1:0").await.unwrap();
        let addr = listener.local_addr().unwrap();
        let srv = tokio::spawn(async move {
            let _ = axum::serve(
                listener,
                app.into_make_service_with_connect_info::<SocketAddr>(),
            )
            .await;
        });

        let ctrl_url = format!("ws://127.0.0.1:{}/connect-relay", addr.port());
        let host_ctrl = TransportChannel::connect_ws(&ctrl_url, ConnectionMode::WssRelay, Duration::from_secs(5))
            .await
            .unwrap();

        // 1. Host registers with OwnerToken
        let reg = RelayRegisterPayload {
            storm_id: "123456789".into(),
            host_name: "HOST-A".into(),
            os_name: "Windows".into(),
            monitor_count: 1,
            direct_port: 7440,
            public_udp_endpoint: String::new(),
            owner_token: "secret-owner-token-1".into(),
        };
        host_ctrl
            .send_packet(PacketType::RelayRegister, &serde_json::to_vec(&reg).unwrap(), false)
            .await
            .unwrap();
        let ack = host_ctrl.recv_packet().await.unwrap().unwrap();
        assert_eq!(ack.packet_type, PacketType::RelayRegistered);

        // 2. Attacker tries to hijack same StormId with wrong OwnerToken -> RelayError
        let evil_ctrl = TransportChannel::connect_ws(&ctrl_url, ConnectionMode::WssRelay, Duration::from_secs(5))
            .await
            .unwrap();
        let hijack = RelayRegisterPayload {
            owner_token: "wrong-token".into(),
            ..reg.clone()
        };
        evil_ctrl
            .send_packet(PacketType::RelayRegister, &serde_json::to_vec(&hijack).unwrap(), false)
            .await
            .unwrap();
        let err_pkt = evil_ctrl.recv_packet().await.unwrap().unwrap();
        assert_eq!(err_pkt.packet_type, PacketType::RelayError);

        // 3. Legit client requests RelayConnect -> both get RelayPaired with matching SessionToken
        let client_ctrl = TransportChannel::connect_ws(&ctrl_url, ConnectionMode::WssRelay, Duration::from_secs(5))
            .await
            .unwrap();
        let creq = RelayConnectPayload {
            from_storm_id: "987654321".into(),
            target_storm_id: "123456789".into(),
        };
        client_ctrl
            .send_packet(PacketType::RelayConnect, &serde_json::to_vec(&creq).unwrap(), false)
            .await
            .unwrap();

        let p_c = client_ctrl.recv_packet().await.unwrap().unwrap();
        let p_h = host_ctrl.recv_packet().await.unwrap().unwrap();
        assert_eq!(p_c.packet_type, PacketType::RelayPaired);
        assert_eq!(p_h.packet_type, PacketType::RelayPaired);

        let paired_c: RelayPairedPayload = serde_json::from_slice(&p_c.payload).unwrap();
        let paired_h: RelayPairedPayload = serde_json::from_slice(&p_h.payload).unwrap();
        assert_eq!(paired_c.session_token, paired_h.session_token);
        assert!(paired_c.is_initiator);
        assert!(!paired_h.is_initiator);

        // 4. Both open /session/{token} and exchange opaque SCON packets
        let init_url = build_relay_session_url(&ctrl_url, &paired_c.session_token, "initiator");
        let targ_url = build_relay_session_url(&ctrl_url, &paired_h.session_token, "target");
        let (c_pipe, h_pipe) = tokio::join!(
            TransportChannel::connect_ws(&init_url, ConnectionMode::WssRelay, Duration::from_secs(5)),
            TransportChannel::connect_ws(&targ_url, ConnectionMode::WssRelay, Duration::from_secs(5)),
        );
        let c_pipe = c_pipe.unwrap();
        let h_pipe = h_pipe.unwrap();

        c_pipe.send_packet(PacketType::ChatMessage, b"hello-rust-relay", false).await.unwrap();
        let got = h_pipe.recv_packet().await.unwrap().unwrap();
        assert_eq!(got.packet_type, PacketType::ChatMessage);
        assert_eq!(got.payload, b"hello-rust-relay");

        hub.stop();
        srv.abort();
    }

    #[test]
    fn udp_signaling_probe_reply_formats_endpoint_and_rejects_noise() {
        let src: SocketAddr = "203.0.113.42:51820".parse().unwrap();
        assert_eq!(
            format_udp_probe_reply(b"SCON_PROBE", src).as_deref(),
            Some("SCON_ENDPOINT|203.0.113.42:51820")
        );
        assert_eq!(
            format_udp_probe_reply(b"SCON_PROBE|123456789", src).as_deref(),
            Some("SCON_ENDPOINT|203.0.113.42:51820")
        );
        assert!(format_udp_probe_reply(b"RANDOM_NOISE", src).is_none());
    }
}
