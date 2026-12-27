//! Pure-Rust MQTT 3.1.1 over WebSocket Secure (WSS) client and chunked Make-Before-Break mesh pipe.
//! 100% wire-compatible with STORM CONNECT C# & Android MQTT-WSS peers.

use std::collections::{HashMap, HashSet, VecDeque};
use std::sync::atomic::{AtomicBool, AtomicI32, AtomicU16, Ordering};
use std::sync::Arc;
use std::time::{Duration, Instant};

use anyhow::{bail, Result};
use futures_util::{SinkExt, StreamExt};
use tokio::sync::{mpsc, Mutex};
use tokio_tungstenite::tungstenite::client::IntoClientRequest;
use tokio_tungstenite::tungstenite::http::HeaderValue;
use tokio_tungstenite::tungstenite::Message;

use crate::codec::{decode_wire_frame, encode_packet, SconPacket};
use crate::constants::PacketType;

pub const MAX_MQTT_STREAM_BUFFER: usize = 4 * 1024 * 1024; // 4 MiB
pub const MAX_CHUNK_BODY: usize = 12 * 1024; // 12 KiB
pub const CHUNK_HEADER_BYTES: usize = 12; // [4B msgId i32][2B partIdx u16][2B partCount u16][4B totalLen i32]
const DEDUP_CAP: usize = 1024;
const ASSEMBLY_TTL: Duration = Duration::from_secs(15);

/// Parse an MQTT 3.1.1 variable-length remaining length (1..=4 bytes).
/// Returns `Ok(Some((remaining_len, bytes_consumed)))`, `Ok(None)` if more bytes are needed,
/// or `Err` on malformed >4-byte varint.
pub fn parse_mqtt_remaining_length(buf: &[u8], offset: usize) -> Result<Option<(usize, usize)>> {
    let mut multiplier: usize = 1;
    let mut value: usize = 0;
    let mut i = 0usize;
    loop {
        if offset + i >= buf.len() {
            return Ok(None);
        }
        if i >= 4 {
            bail!("Malformed MQTT remaining length (>4 bytes)");
        }
        let encoded = buf[offset + i];
        value += ((encoded & 0x7F) as usize) * multiplier;
        i += 1;
        if (encoded & 0x80) == 0 {
            return Ok(Some((value, i)));
        }
        multiplier *= 128;
    }
}

pub fn encode_mqtt_remaining_length(mut len: usize, out: &mut Vec<u8>) {
    loop {
        let mut byte = (len % 128) as u8;
        len /= 128;
        if len > 0 {
            byte |= 0x80;
        }
        out.push(byte);
        if len == 0 {
            break;
        }
    }
}

fn encode_mqtt_utf8(s: &str, out: &mut Vec<u8>) {
    let b = s.as_bytes();
    out.extend_from_slice(&(b.len() as u16).to_be_bytes());
    out.extend_from_slice(b);
}

fn build_mqtt_connect(client_id: &str, keepalive_secs: u16) -> Vec<u8> {
    let mut var_and_payload = Vec::with_capacity(12 + client_id.len());
    // Protocol Name "MQTT"
    var_and_payload.extend_from_slice(&[0x00, 0x04, b'M', b'Q', b'T', b'T']);
    var_and_payload.push(0x04); // Protocol Level 4 (3.1.1)
    var_and_payload.push(0x02); // Clean Session
    var_and_payload.extend_from_slice(&keepalive_secs.to_be_bytes());
    encode_mqtt_utf8(client_id, &mut var_and_payload);

    let mut frame = Vec::with_capacity(5 + var_and_payload.len());
    frame.push(0x10); // CONNECT
    encode_mqtt_remaining_length(var_and_payload.len(), &mut frame);
    frame.extend_from_slice(&var_and_payload);
    frame
}

fn build_mqtt_subscribe(packet_id: u16, topic: &str) -> Vec<u8> {
    let mut body = Vec::with_capacity(5 + topic.len());
    body.extend_from_slice(&packet_id.to_be_bytes());
    encode_mqtt_utf8(topic, &mut body);
    body.push(0x00); // QoS 0

    let mut frame = Vec::with_capacity(5 + body.len());
    frame.push(0x82); // SUBSCRIBE
    encode_mqtt_remaining_length(body.len(), &mut frame);
    frame.extend_from_slice(&body);
    frame
}

fn build_mqtt_publish(topic: &str, payload: &[u8]) -> Vec<u8> {
    let mut body = Vec::with_capacity(2 + topic.len() + payload.len());
    encode_mqtt_utf8(topic, &mut body);
    body.extend_from_slice(payload);

    let mut frame = Vec::with_capacity(5 + body.len());
    frame.push(0x30); // PUBLISH QoS 0
    encode_mqtt_remaining_length(body.len(), &mut frame);
    frame.extend_from_slice(&body);
    frame
}

#[derive(Debug, Clone)]
pub struct MqttMessage {
    pub topic: String,
    pub payload: Vec<u8>,
}

pub struct MqttWssClient {
    broker_url: String,
    tx: mpsc::Sender<Vec<u8>>,
    rx: Mutex<mpsc::Receiver<MqttMessage>>,
    connected: Arc<AtomicBool>,
    next_pkt_id: AtomicU16,
    closed: Arc<AtomicBool>,
}

impl MqttWssClient {
    pub async fn connect(broker_url: &str, client_id: &str) -> Result<Self> {
        let mut req = broker_url.into_client_request()?;
        req.headers_mut()
            .insert("Sec-WebSocket-Protocol", HeaderValue::from_static("mqtt"));

        let (ws_stream, _) =
            tokio::time::timeout(Duration::from_secs(8), tokio_tungstenite::connect_async(req))
                .await
                .map_err(|_| anyhow::anyhow!("MQTT-WSS connect timed out: {broker_url}"))??;

        let (mut ws_sink, mut ws_read) = ws_stream.split();
        let (tx, mut tx_rx) = mpsc::channel::<Vec<u8>>(256);
        let (msg_tx, msg_rx) = mpsc::channel::<MqttMessage>(256);
        let connected = Arc::new(AtomicBool::new(false));
        let closed = Arc::new(AtomicBool::new(false));

        // Send CONNECT immediately
        let conn_pkt = build_mqtt_connect(client_id, 15);
        ws_sink.send(Message::Binary(conn_pkt.into())).await?;

        // Wait for CONNACK (0x20)
        let connack_ok = tokio::time::timeout(Duration::from_secs(6), async {
            while let Some(Ok(frame)) = ws_read.next().await {
                if let Message::Binary(b) = frame {
                    if b.len() >= 4 && b[0] == 0x20 && b[3] == 0x00 {
                        return true;
                    }
                }
            }
            false
        })
        .await
        .unwrap_or(false);

        if !connack_ok {
            bail!("MQTT CONNACK rejected or timed out from {broker_url}");
        }
        connected.store(true, Ordering::SeqCst);

        // Writer + keepalive task
        let connected_w = connected.clone();
        let closed_w = closed.clone();
        tokio::spawn(async move {
            let mut ping_iv = tokio::time::interval(Duration::from_secs(12));
            loop {
                tokio::select! {
                    maybe_data = tx_rx.recv() => {
                        match maybe_data {
                            Some(data) => {
                                if ws_sink.send(Message::Binary(data.into())).await.is_err() {
                                    break;
                                }
                            }
                            None => break,
                        }
                    }
                    _ = ping_iv.tick() => {
                        if closed_w.load(Ordering::Relaxed) {
                            break;
                        }
                        if ws_sink.send(Message::Binary(vec![0xC0, 0x00].into())).await.is_err() {
                            break;
                        }
                    }
                }
            }
            connected_w.store(false, Ordering::SeqCst);
            let _ = ws_sink.close().await;
        });

        // Reader task with strict 4 MiB buffer cap and varint validation
        let connected_r = connected.clone();
        let closed_r = closed.clone();
        tokio::spawn(async move {
            let mut stream_buf: Vec<u8> = Vec::with_capacity(64 * 1024);
            while let Some(Ok(msg)) = ws_read.next().await {
                if closed_r.load(Ordering::Relaxed) {
                    break;
                }
                match msg {
                    Message::Binary(b) => {
                        if stream_buf.len().saturating_add(b.len()) > MAX_MQTT_STREAM_BUFFER {
                            break;
                        }
                        stream_buf.extend_from_slice(&b);
                        let mut pos = 0usize;
                        let mut fatal = false;
                        while pos + 2 <= stream_buf.len() {
                            let header = stream_buf[pos];
                            let rem = match parse_mqtt_remaining_length(&stream_buf, pos + 1) {
                                Ok(Some(v)) => v,
                                Ok(None) => break,
                                Err(_) => {
                                    fatal = true;
                                    break;
                                }
                            };
                            let (rem_len, var_bytes) = rem;
                            let total_len = 1 + var_bytes + rem_len;
                            if pos + total_len > stream_buf.len() {
                                break;
                            }
                            let pkt_type = header >> 4;
                            if pkt_type == 3 {
                                // PUBLISH
                                let body_start = pos + 1 + var_bytes;
                                let body_end = pos + total_len;
                                let body = &stream_buf[body_start..body_end];
                                if body.len() >= 2 {
                                    let tlen = u16::from_be_bytes([body[0], body[1]]) as usize;
                                    if 2 + tlen <= body.len() {
                                        let topic = String::from_utf8_lossy(&body[2..2 + tlen]).to_string();
                                        let qos = (header >> 1) & 0x03;
                                        let pay_off = 2 + tlen + if qos > 0 { 2 } else { 0 };
                                        if pay_off <= body.len() {
                                            let payload = body[pay_off..].to_vec();
                                            let _ = msg_tx.try_send(MqttMessage { topic, payload });
                                        }
                                    }
                                }
                            }
                            pos += total_len;
                        }
                        if fatal {
                            break;
                        }
                        if pos > 0 {
                            stream_buf.drain(0..pos);
                        }
                    }
                    Message::Close(_) => break,
                    _ => {}
                }
            }
            connected_r.store(false, Ordering::SeqCst);
        });

        Ok(Self {
            broker_url: broker_url.to_string(),
            tx,
            rx: Mutex::new(msg_rx),
            connected,
            next_pkt_id: AtomicU16::new(1),
            closed,
        })
    }

    pub fn broker_url(&self) -> &str {
        &self.broker_url
    }

    pub fn is_connected(&self) -> bool {
        self.connected.load(Ordering::SeqCst) && !self.closed.load(Ordering::Relaxed)
    }

    pub async fn subscribe(&self, topic: &str) -> Result<()> {
        let pid = self.next_pkt_id.fetch_add(1, Ordering::Relaxed).max(1);
        let pkt = build_mqtt_subscribe(pid, topic);
        self.tx
            .send(pkt)
            .await
            .map_err(|_| anyhow::anyhow!("MQTT-WSS channel closed"))
    }

    pub async fn publish(&self, topic: &str, payload: &[u8]) -> Result<()> {
        let pkt = build_mqtt_publish(topic, payload);
        self.tx
            .send(pkt)
            .await
            .map_err(|_| anyhow::anyhow!("MQTT-WSS channel closed"))
    }

    pub async fn recv(&self) -> Option<MqttMessage> {
        let mut rx = self.rx.lock().await;
        rx.recv().await
    }

    pub fn close(&self) {
        self.closed.store(true, Ordering::SeqCst);
        self.connected.store(false, Ordering::SeqCst);
    }
}

/// Pure-Rust reassembler for 12B LE MQTT mesh chunks (`[4B msgId][2B partIdx][2B partCount][4B totalLen][body]`).
pub struct ChunkReassembler {
    inflight: HashMap<i32, InflightMessage>,
    dedup_set: HashSet<(i32, u16)>,
    dedup_order: VecDeque<(i32, u16)>,
}

struct InflightMessage {
    total_len: usize,
    part_count: u16,
    received: u16,
    parts: Vec<Option<Vec<u8>>>,
    created_at: Instant,
}

impl ChunkReassembler {
    pub fn new() -> Self {
        Self {
            inflight: HashMap::new(),
            dedup_set: HashSet::new(),
            dedup_order: VecDeque::new(),
        }
    }

    pub fn push_chunk(&mut self, chunk: &[u8]) -> Option<Vec<u8>> {
        if chunk.len() < CHUNK_HEADER_BYTES {
            return None;
        }
        let msg_id = i32::from_le_bytes([chunk[0], chunk[1], chunk[2], chunk[3]]);
        let part_idx = u16::from_le_bytes([chunk[4], chunk[5]]);
        let part_count = u16::from_le_bytes([chunk[6], chunk[7]]);
        let total_len = i32::from_le_bytes([chunk[8], chunk[9], chunk[10], chunk[11]]);

        if part_count == 0 || part_idx >= part_count || total_len < 0 || (total_len as usize) > 32 * 1024 * 1024 {
            return None;
        }

        let key = (msg_id, part_idx);
        if self.dedup_set.contains(&key) {
            return None;
        }
        self.dedup_set.insert(key);
        self.dedup_order.push_back(key);
        while self.dedup_order.len() > DEDUP_CAP {
            if let Some(old) = self.dedup_order.pop_front() {
                self.dedup_set.remove(&old);
            }
        }

        let body = &chunk[CHUNK_HEADER_BYTES..];
        if part_count == 1 {
            return Some(body.to_vec());
        }

        // Prune expired assemblies
        let now = Instant::now();
        self.inflight
            .retain(|_, v| now.duration_since(v.created_at) < ASSEMBLY_TTL);

        let entry = self.inflight.entry(msg_id).or_insert_with(|| InflightMessage {
            total_len: total_len as usize,
            part_count,
            received: 0,
            parts: vec![None; part_count as usize],
            created_at: now,
        });

        if entry.part_count != part_count || entry.total_len != total_len as usize {
            self.inflight.remove(&msg_id);
            return None;
        }

        let idx = part_idx as usize;
        if entry.parts[idx].is_none() {
            entry.parts[idx] = Some(body.to_vec());
            entry.received += 1;
        }

        if entry.received == entry.part_count {
            let done = self.inflight.remove(&msg_id)?;
            let mut full = Vec::with_capacity(done.total_len);
            for part in done.parts.into_iter().flatten() {
                full.extend_from_slice(&part);
            }
            return Some(full);
        }
        None
    }
}

impl Default for ChunkReassembler {
    fn default() -> Self {
        Self::new()
    }
}

/// Split an encoded wire frame into 12B-header MQTT mesh chunks (<=12 KiB body each).
pub fn split_into_mqtt_chunks(msg_id: i32, raw_frame: &[u8]) -> Vec<Vec<u8>> {
    let total_len = raw_frame.len();
    let part_count = ((total_len + MAX_CHUNK_BODY - 1) / MAX_CHUNK_BODY).max(1) as u16;
    let mut chunks = Vec::with_capacity(part_count as usize);
    for idx in 0..part_count {
        let start = (idx as usize) * MAX_CHUNK_BODY;
        let end = (start + MAX_CHUNK_BODY).min(total_len);
        let slice = if start < total_len { &raw_frame[start..end] } else { &[] };
        let mut buf = Vec::with_capacity(CHUNK_HEADER_BYTES + slice.len());
        buf.extend_from_slice(&msg_id.to_le_bytes());
        buf.extend_from_slice(&idx.to_le_bytes());
        buf.extend_from_slice(&part_count.to_le_bytes());
        buf.extend_from_slice(&(total_len as i32).to_le_bytes());
        buf.extend_from_slice(slice);
        chunks.push(buf);
    }
    chunks
}

/// High-level MQTT-WSS duplex pipe with Make-Before-Break socket rotation (14s).
pub struct MqttPipeTransportChannel {
    broker_url: String,
    token: String,
    tx_topic: String,
    rx_topic: String,
    client: Arc<Mutex<Arc<MqttWssClient>>>,
    rx_packets: Mutex<mpsc::Receiver<SconPacket>>,
    rx_tx_internal: mpsc::Sender<SconPacket>,
    msg_id: AtomicI32,
    closed: Arc<AtomicBool>,
}

impl MqttPipeTransportChannel {
    pub async fn new(
        initial_client: Arc<MqttWssClient>,
        token: String,
        is_initiator: bool,
    ) -> Result<Arc<Self>> {
        let tx_topic = if is_initiator {
            format!("sc/v1/p/{token}/c2h")
        } else {
            format!("sc/v1/p/{token}/h2c")
        };
        let rx_topic = if is_initiator {
            format!("sc/v1/p/{token}/h2c")
        } else {
            format!("sc/v1/p/{token}/c2h")
        };

        initial_client.subscribe(&rx_topic).await?;

        let (rx_tx, rx_rx) = mpsc::channel::<SconPacket>(256);
        let pipe = Arc::new(Self {
            broker_url: initial_client.broker_url().to_string(),
            token,
            tx_topic,
            rx_topic: rx_topic.clone(),
            client: Arc::new(Mutex::new(initial_client.clone())),
            rx_packets: Mutex::new(rx_rx),
            rx_tx_internal: rx_tx,
            msg_id: AtomicI32::new(1),
            closed: Arc::new(AtomicBool::new(false)),
        });

        let reassembler = Arc::new(Mutex::new(ChunkReassembler::new()));
        Self::spawn_pump(pipe.clone(), initial_client, reassembler.clone());
        Self::spawn_mbb_rotator(pipe.clone(), reassembler);

        Ok(pipe)
    }

    fn spawn_pump(
        pipe: Arc<Self>,
        client: Arc<MqttWssClient>,
        reassembler: Arc<Mutex<ChunkReassembler>>,
    ) {
        let rx_topic = pipe.rx_topic.clone();
        let tx_out = pipe.rx_tx_internal.clone();
        let closed = pipe.closed.clone();
        tokio::spawn(async move {
            while !closed.load(Ordering::Relaxed) {
                let Some(msg) = client.recv().await else {
                    break;
                };
                if msg.topic != rx_topic {
                    continue;
                }
                let maybe_full = {
                    let mut r = reassembler.lock().await;
                    r.push_chunk(&msg.payload)
                };
                if let Some(full) = maybe_full {
                    if let Ok(pkt) = decode_wire_frame(&full) {
                        if tx_out.send(pkt).await.is_err() {
                            break;
                        }
                    }
                }
            }
        });
    }

    /// Proactive Make-Before-Break rotation every 14s to prevent public broker idle throttling.
    fn spawn_mbb_rotator(pipe: Arc<Self>, reassembler: Arc<Mutex<ChunkReassembler>>) {
        tokio::spawn(async move {
            let mut backoff_ms = 500u64;
            loop {
                tokio::time::sleep(Duration::from_secs(14)).await;
                if pipe.closed.load(Ordering::Relaxed) {
                    break;
                }
                let cid = format!("sc_mbb_{}_{:06x}", &pipe.token[..pipe.token.len().min(8)], rand::random::<u32>() & 0xFFFFFF);
                match MqttWssClient::connect(&pipe.broker_url, &cid).await {
                    Ok(fresh) => {
                        let fresh = Arc::new(fresh);
                        if fresh.subscribe(&pipe.rx_topic).await.is_ok() {
                            Self::spawn_pump(pipe.clone(), fresh.clone(), reassembler.clone());
                            let old = {
                                let mut g = pipe.client.lock().await;
                                std::mem::replace(&mut *g, fresh)
                            };
                            // Keep old socket overlapping for 1.5s for in-flight chunks
                            tokio::spawn(async move {
                                tokio::time::sleep(Duration::from_millis(1500)).await;
                                old.close();
                            });
                            backoff_ms = 500;
                        } else {
                            fresh.close();
                        }
                    }
                    Err(_) => {
                        tokio::time::sleep(Duration::from_millis(backoff_ms)).await;
                        backoff_ms = (backoff_ms * 2).min(8000);
                    }
                }
            }
        });
    }

    pub fn is_connected(&self) -> bool {
        !self.closed.load(Ordering::Relaxed)
    }

    pub async fn send_packet(&self, ptype: PacketType, payload: &[u8], compress: bool) -> Result<()> {
        if self.closed.load(Ordering::Relaxed) {
            bail!("MQTT pipe closed");
        }
        let raw = encode_packet(ptype, payload, compress)?;
        let mid = self.msg_id.fetch_add(1, Ordering::Relaxed);
        let chunks = split_into_mqtt_chunks(mid, &raw);
        let client = self.client.lock().await.clone();
        for chunk in chunks {
            client.publish(&self.tx_topic, &chunk).await?;
        }
        Ok(())
    }

    pub async fn recv_packet(&self) -> Option<SconPacket> {
        let mut rx = self.rx_packets.lock().await;
        rx.recv().await
    }

    pub async fn close(&self) {
        self.closed.store(true, Ordering::SeqCst);
        let c = self.client.lock().await.clone();
        c.close();
    }
}
