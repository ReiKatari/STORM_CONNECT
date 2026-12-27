//! Unified async transport abstraction over TCP Direct, WebSocket Relay, and Serverless MQTT-WSS Mesh.

use std::sync::atomic::{AtomicBool, Ordering};
use std::sync::Arc;
use std::time::Duration;

use anyhow::{bail, Result};
use futures_util::{SinkExt, StreamExt};
use tokio::io::{AsyncReadExt, AsyncWriteExt};
use tokio::net::tcp::{OwnedReadHalf, OwnedWriteHalf};
use tokio::net::TcpStream;
use tokio::sync::{mpsc, Mutex};
use tokio_tungstenite::tungstenite::Message;

use crate::codec::{decode_wire_frame, decompress_raw_deflate, encode_packet, SconPacket};
use crate::constants::{
    ConnectionMode, PacketType, FLAG_COMPRESSED, MAGIC, MAX_PACKET_PAYLOAD_BYTES,
    WIRE_HEADER_BYTES,
};
use crate::crypto::CryptoSession;
use crate::mqtt_mesh::MqttPipeTransportChannel;

pub enum TransportChannel {
    Tcp {
        mode: ConnectionMode,
        reader: Mutex<OwnedReadHalf>,
        writer: Mutex<OwnedWriteHalf>,
        connected: AtomicBool,
    },
    Ws {
        mode: ConnectionMode,
        tx: mpsc::Sender<Vec<u8>>,
        rx: Mutex<mpsc::Receiver<SconPacket>>,
        connected: Arc<AtomicBool>,
    },
    Mqtt {
        pipe: Arc<MqttPipeTransportChannel>,
    },
}

impl TransportChannel {
    pub fn from_tcp(stream: TcpStream, mode: ConnectionMode) -> Self {
        let _ = stream.set_nodelay(true);
        let (r, w) = stream.into_split();
        Self::Tcp {
            mode,
            reader: Mutex::new(r),
            writer: Mutex::new(w),
            connected: AtomicBool::new(true),
        }
    }

    pub async fn connect_tcp(host: &str, port: u16, mode: ConnectionMode, timeout: Duration) -> Result<Self> {
        let addr = if host.contains(':') && !host.starts_with('[') {
            format!("[{host}]:{port}")
        } else {
            format!("{host}:{port}")
        };
        let stream = tokio::time::timeout(timeout, TcpStream::connect(&addr))
            .await
            .map_err(|_| anyhow::anyhow!("TCP connect timed out: {addr}"))??;
        Ok(Self::from_tcp(stream, mode))
    }

    pub async fn connect_ws(ws_url: &str, mode: ConnectionMode, timeout: Duration) -> Result<Self> {
        let (ws_stream, _) = tokio::time::timeout(timeout, tokio_tungstenite::connect_async(ws_url))
            .await
            .map_err(|_| anyhow::anyhow!("WebSocket connect timed out: {ws_url}"))??;
        let (mut sink, mut read) = ws_stream.split();
        let (tx, mut tx_rx) = mpsc::channel::<Vec<u8>>(256);
        let (pkt_tx, pkt_rx) = mpsc::channel::<SconPacket>(256);
        let connected = Arc::new(AtomicBool::new(true));

        let c_w = connected.clone();
        tokio::spawn(async move {
            while let Some(raw) = tx_rx.recv().await {
                if sink.send(Message::Binary(raw.into())).await.is_err() {
                    break;
                }
            }
            c_w.store(false, Ordering::SeqCst);
            let _ = sink.close().await;
        });

        let c_r = connected.clone();
        tokio::spawn(async move {
            while let Some(Ok(msg)) = read.next().await {
                match msg {
                    Message::Binary(b) => {
                        if let Ok(pkt) = decode_wire_frame(&b) {
                            if pkt_tx.send(pkt).await.is_err() {
                                break;
                            }
                        }
                    }
                    Message::Close(_) => break,
                    _ => {}
                }
            }
            c_r.store(false, Ordering::SeqCst);
        });

        Ok(Self::Ws {
            mode,
            tx,
            rx: Mutex::new(pkt_rx),
            connected,
        })
    }

    pub fn from_mqtt_pipe(pipe: Arc<MqttPipeTransportChannel>) -> Self {
        Self::Mqtt { pipe }
    }

    pub fn mode(&self) -> ConnectionMode {
        match self {
            Self::Tcp { mode, .. } => *mode,
            Self::Ws { mode, .. } => *mode,
            Self::Mqtt { .. } => ConnectionMode::WssRelay,
        }
    }

    pub fn is_connected(&self) -> bool {
        match self {
            Self::Tcp { connected, .. } => connected.load(Ordering::SeqCst),
            Self::Ws { connected, .. } => connected.load(Ordering::SeqCst),
            Self::Mqtt { pipe } => pipe.is_connected(),
        }
    }

    pub async fn send_packet(&self, ptype: PacketType, payload: &[u8], compress: bool) -> Result<()> {
        match self {
            Self::Tcp { writer, connected, .. } => {
                if !connected.load(Ordering::SeqCst) {
                    bail!("TCP channel closed");
                }
                let raw = encode_packet(ptype, payload, compress)?;
                let mut w = writer.lock().await;
                if let Err(e) = w.write_all(&raw).await {
                    connected.store(false, Ordering::SeqCst);
                    return Err(e.into());
                }
                Ok(())
            }
            Self::Ws { tx, connected, .. } => {
                if !connected.load(Ordering::SeqCst) {
                    bail!("WS channel closed");
                }
                let raw = encode_packet(ptype, payload, compress)?;
                tx.send(raw)
                    .await
                    .map_err(|_| anyhow::anyhow!("WS writer closed"))
            }
            Self::Mqtt { pipe } => pipe.send_packet(ptype, payload, compress).await,
        }
    }

    pub async fn recv_packet(&self) -> Result<Option<SconPacket>> {
        match self {
            Self::Tcp { reader, connected, .. } => {
                let mut r = reader.lock().await;
                let mut header = [0u8; WIRE_HEADER_BYTES];
                match r.read_exact(&mut header).await {
                    Ok(_) => {}
                    Err(e) if e.kind() == std::io::ErrorKind::UnexpectedEof => {
                        connected.store(false, Ordering::SeqCst);
                        return Ok(None);
                    }
                    Err(e) => {
                        connected.store(false, Ordering::SeqCst);
                        return Err(e.into());
                    }
                }
                let magic = u32::from_le_bytes([header[0], header[1], header[2], header[3]]);
                if magic != MAGIC {
                    connected.store(false, Ordering::SeqCst);
                    bail!("Invalid SCON magic: 0x{magic:08X}");
                }
                if header[4] != crate::constants::PROTOCOL_VERSION {
                    connected.store(false, Ordering::SeqCst);
                    bail!("Unsupported SCON protocol version: {}", header[4]);
                }
                let ptype = PacketType::from_u8(header[5])
                    .ok_or_else(|| anyhow::anyhow!("Unknown PacketType: {}", header[5]))?;
                let mut flags = header[6];
                let len = i32::from_le_bytes([header[7], header[8], header[9], header[10]]);
                if len < 0 || (len as usize) > MAX_PACKET_PAYLOAD_BYTES {
                    connected.store(false, Ordering::SeqCst);
                    bail!("Invalid SCON payload length: {len}");
                }
                let mut payload = vec![0u8; len as usize];
                if len > 0 {
                    if let Err(e) = r.read_exact(&mut payload).await {
                        connected.store(false, Ordering::SeqCst);
                        if e.kind() == std::io::ErrorKind::UnexpectedEof {
                            return Ok(None);
                        }
                        return Err(e.into());
                    }
                }
                if (flags & FLAG_COMPRESSED) != 0 {
                    payload = decompress_raw_deflate(&payload, MAX_PACKET_PAYLOAD_BYTES)?;
                    flags &= !FLAG_COMPRESSED;
                }
                Ok(Some(SconPacket {
                    packet_type: ptype,
                    flags,
                    payload,
                }))
            }
            Self::Ws { rx, connected, .. } => {
                let mut g = rx.lock().await;
                let res = g.recv().await;
                if res.is_none() {
                    connected.store(false, Ordering::SeqCst);
                }
                Ok(res)
            }
            Self::Mqtt { pipe } => Ok(pipe.recv_packet().await),
        }
    }

    pub async fn close(&self) {
        match self {
            Self::Tcp { writer, connected, .. } => {
                connected.store(false, Ordering::SeqCst);
                let mut w = writer.lock().await;
                let _ = w.shutdown().await;
            }
            Self::Ws { connected, .. } => {
                connected.store(false, Ordering::SeqCst);
            }
            Self::Mqtt { pipe } => pipe.close().await,
        }
    }

    /// Send an encrypted packet using an established `CryptoSession` (bit-for-bit parity with C#/Android `EncryptedTransportChannel`).
    pub async fn send_encrypted(
        &self,
        crypto: &CryptoSession,
        ptype: PacketType,
        payload: &[u8],
        compress: bool,
    ) -> Result<()> {
        let (body, inner_flags) = if compress && payload.len() > 256 {
            (crate::codec::compress_raw_deflate(payload)?, FLAG_COMPRESSED)
        } else {
            (payload.to_vec(), 0u8)
        };
        let sealed = crypto.seal_envelope(ptype, inner_flags, &body)?;
        self.send_packet(ptype, &sealed, false).await
    }

    /// Receive the next decrypted packet (bit-for-bit parity with C#/Android `EncryptedTransportChannel`).
    pub async fn recv_encrypted(&self, crypto: &CryptoSession) -> Result<Option<SconPacket>> {
        loop {
            let Some(pkt) = self.recv_packet().await? else {
                return Ok(None);
            };
            if pkt.packet_type == PacketType::Disconnect && pkt.payload.is_empty() {
                return Ok(Some(pkt));
            }
            if pkt.packet_type == PacketType::KeyExchange
                && pkt.payload.len() == 65
                && pkt.payload[0] == 0x04
            {
                // Ignore duplicate pre-handshake KeyExchange retransmission after ECDH completed
                continue;
            }
            match crypto.open_envelope(&pkt.payload) {
                Ok((inner_type, inner_flags, mut body)) => {
                    if (inner_flags & FLAG_COMPRESSED) != 0 {
                        body = decompress_raw_deflate(&body, MAX_PACKET_PAYLOAD_BYTES)?;
                    }
                    return Ok(Some(SconPacket {
                        packet_type: inner_type,
                        flags: 0,
                        payload: body,
                    }));
                }
                Err(e) => {
                    let msg = e.to_string();
                    if msg.contains("Replay") || msg.contains("out-of-window") {
                        // Harmless duplicate delivery during Make-Before-Break socket rotation overlap
                        continue;
                    }
                    return Err(e);
                }
            }
        }
    }
}
