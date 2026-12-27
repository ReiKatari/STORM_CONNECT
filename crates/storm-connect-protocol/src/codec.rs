//! Wire-level SCON v1 frame encoder/decoder, bounded Raw Deflate (RFC 1951), and binary payloads.

use std::io::{Read, Write};

use anyhow::{bail, Result};
use flate2::read::DeflateDecoder;
use flate2::write::DeflateEncoder;
use flate2::Compression;

use crate::constants::{
    PacketType, FLAG_COMPRESSED, MAGIC, MAX_PACKET_PAYLOAD_BYTES, PROTOCOL_VERSION,
    WIRE_HEADER_BYTES,
};

#[derive(Debug, Clone)]
pub struct SconPacket {
    pub packet_type: PacketType,
    pub flags: u8,
    pub payload: Vec<u8>,
}

impl SconPacket {
    pub fn new(packet_type: PacketType, payload: Vec<u8>) -> Self {
        Self {
            packet_type,
            flags: 0,
            payload,
        }
    }

    pub fn json<T: serde::Serialize>(packet_type: PacketType, val: &T) -> Result<Self> {
        Ok(Self::new(packet_type, serde_json::to_vec(val)?))
    }
}

/// Encode a wire frame `[4B Magic LE][1B Ver][1B Type][1B Flags][4B Len LE][Payload]`.
pub fn encode_wire_frame(packet_type: PacketType, payload: &[u8], flags: u8) -> Vec<u8> {
    let mut out = Vec::with_capacity(WIRE_HEADER_BYTES + payload.len());
    out.extend_from_slice(&MAGIC.to_le_bytes());
    out.push(PROTOCOL_VERSION);
    out.push(packet_type as u8);
    out.push(flags);
    out.extend_from_slice(&(payload.len() as i32).to_le_bytes());
    out.extend_from_slice(payload);
    out
}

/// Encode a packet with optional RFC-1951 Raw Deflate compression when >256 bytes.
pub fn encode_packet(packet_type: PacketType, payload: &[u8], compress: bool) -> Result<Vec<u8>> {
    if compress && payload.len() > 256 {
        let compressed = compress_raw_deflate(payload)?;
        Ok(encode_wire_frame(packet_type, &compressed, FLAG_COMPRESSED))
    } else {
        Ok(encode_wire_frame(packet_type, payload, 0))
    }
}

/// Decode a complete wire frame from a byte slice (used by WS/MQTT transports & unit tests).
pub fn decode_wire_frame(raw: &[u8]) -> Result<SconPacket> {
    if raw.len() < WIRE_HEADER_BYTES {
        bail!("SCON frame too short: {} bytes", raw.len());
    }
    let magic = u32::from_le_bytes([raw[0], raw[1], raw[2], raw[3]]);
    if magic != MAGIC {
        bail!("Invalid SCON magic: 0x{magic:08X}");
    }
    if raw[4] != PROTOCOL_VERSION {
        bail!("Unsupported SCON protocol version: {}", raw[4]);
    }
    let ptype = PacketType::from_u8(raw[5])
        .ok_or_else(|| anyhow::anyhow!("Unknown PacketType: {}", raw[5]))?;
    let mut flags = raw[6];
    let len = i32::from_le_bytes([raw[7], raw[8], raw[9], raw[10]]);
    if len < 0 || (len as usize) > MAX_PACKET_PAYLOAD_BYTES {
        bail!("Invalid SCON payload length: {len}");
    }
    let end = WIRE_HEADER_BYTES + len as usize;
    if raw.len() < end {
        bail!("Truncated SCON payload: have {}, need {}", raw.len() - WIRE_HEADER_BYTES, len);
    }
    let body = &raw[WIRE_HEADER_BYTES..end];
    let payload = if (flags & FLAG_COMPRESSED) != 0 {
        flags &= !FLAG_COMPRESSED;
        decompress_raw_deflate(body, MAX_PACKET_PAYLOAD_BYTES)?
    } else {
        body.to_vec()
    };
    Ok(SconPacket {
        packet_type: ptype,
        flags,
        payload,
    })
}

pub fn compress_raw_deflate(raw: &[u8]) -> Result<Vec<u8>> {
    let mut enc = DeflateEncoder::new(Vec::new(), Compression::fast());
    enc.write_all(raw)?;
    Ok(enc.finish()?)
}

pub fn decompress_raw_deflate(compressed: &[u8], max_output_bytes: usize) -> Result<Vec<u8>> {
    let mut dec = DeflateDecoder::new(compressed);
    let mut out = Vec::new();
    let mut buf = [0u8; 16 * 1024];
    loop {
        let n = dec.read(&mut buf)?;
        if n == 0 {
            break;
        }
        if out.len().saturating_add(n) > max_output_bytes {
            bail!("Decompressed payload exceeded limit ({max_output_bytes} bytes)");
        }
        out.extend_from_slice(&buf[..n]);
    }
    Ok(out)
}

// =========================================================================
// Binary Payloads (strict little-endian wire parity with C# & Android)
// =========================================================================

#[derive(Debug, Clone, Copy, PartialEq)]
pub struct MouseInputEvent {
    pub norm_x: f64,
    pub norm_y: f64,
    pub button: u8,     // 0=none, 1=left, 2=right, 3=middle, 4=x1, 5=x2
    pub action: u8,     // 0=move, 1=down, 2=up, 3=wheel, 4=hwheel
    pub wheel_delta: i16,
}

impl MouseInputEvent {
    pub fn to_bytes(&self) -> [u8; 20] {
        let mut buf = [0u8; 20];
        buf[0..8].copy_from_slice(&self.norm_x.to_le_bytes());
        buf[8..16].copy_from_slice(&self.norm_y.to_le_bytes());
        buf[16] = self.button;
        buf[17] = self.action;
        buf[18..20].copy_from_slice(&self.wheel_delta.to_le_bytes());
        buf
    }

    pub fn from_bytes(raw: &[u8]) -> Result<Self> {
        if raw.len() < 20 {
            bail!("MouseInputEvent too short: {}", raw.len());
        }
        Ok(Self {
            norm_x: f64::from_le_bytes(raw[0..8].try_into()?),
            norm_y: f64::from_le_bytes(raw[8..16].try_into()?),
            button: raw[16],
            action: raw[17],
            wheel_delta: i16::from_le_bytes([raw[18], raw[19]]),
        })
    }
}

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub struct KeyboardInputEvent {
    pub vk: u16,
    pub scan: u16,
    pub is_up: bool,
    pub is_extended: bool,
    pub unicode_char: u16,
}

impl KeyboardInputEvent {
    pub fn to_bytes(&self) -> [u8; 8] {
        let mut buf = [0u8; 8];
        buf[0..2].copy_from_slice(&self.vk.to_le_bytes());
        buf[2..4].copy_from_slice(&self.scan.to_le_bytes());
        buf[4] = if self.is_up { 1 } else { 0 };
        buf[5] = if self.is_extended { 1 } else { 0 };
        buf[6..8].copy_from_slice(&self.unicode_char.to_le_bytes());
        buf
    }

    pub fn from_bytes(raw: &[u8]) -> Result<Self> {
        if raw.len() < 8 {
            bail!("KeyboardInputEvent too short: {}", raw.len());
        }
        Ok(Self {
            vk: u16::from_le_bytes([raw[0], raw[1]]),
            scan: u16::from_le_bytes([raw[2], raw[3]]),
            is_up: raw[4] != 0,
            is_extended: raw[5] != 0,
            unicode_char: u16::from_le_bytes([raw[6], raw[7]]),
        })
    }
}

pub fn encode_monitor_select(monitor_index: i32, quality: Option<i32>) -> Vec<u8> {
    let mut out = Vec::with_capacity(8);
    out.extend_from_slice(&monitor_index.to_le_bytes());
    if let Some(q) = quality {
        out.extend_from_slice(&q.clamp(25, 95).to_le_bytes());
    }
    out
}

pub fn decode_monitor_select(raw: &[u8]) -> Result<(i32, Option<i32>)> {
    if raw.len() < 4 {
        bail!("MonitorSelect too short");
    }
    let idx = i32::from_le_bytes(raw[0..4].try_into()?);
    let q = if raw.len() >= 8 {
        Some(i32::from_le_bytes(raw[4..8].try_into()?).clamp(25, 95))
    } else {
        None
    };
    Ok((idx, q))
}

pub fn encode_file_chunk(transfer_id: &str, data: &[u8]) -> Vec<u8> {
    let mut out = Vec::with_capacity(36 + data.len());
    let mut tid = [b' '; 32];
    let bytes = transfer_id.as_bytes();
    let n = bytes.len().min(32);
    tid[..n].copy_from_slice(&bytes[..n]);
    out.extend_from_slice(&tid);
    out.extend_from_slice(&(data.len() as i32).to_le_bytes());
    out.extend_from_slice(data);
    out
}

pub fn decode_file_chunk(raw: &[u8]) -> Result<(String, &[u8])> {
    if raw.len() < 36 {
        bail!("FileTransferChunk too short: {}", raw.len());
    }
    let tid = String::from_utf8_lossy(&raw[0..32]).trim().to_string();
    let len = i32::from_le_bytes(raw[32..36].try_into()?);
    if len < 0 || (len as usize) > raw.len() - 36 {
        bail!("FileTransferChunk length out of bounds: {len}");
    }
    Ok((tid, &raw[36..36 + len as usize]))
}

pub fn encode_ping_pong(timestamp_ms: i64) -> [u8; 8] {
    timestamp_ms.to_le_bytes()
}

pub fn decode_ping_pong(raw: &[u8]) -> i64 {
    if raw.len() >= 8 {
        i64::from_le_bytes([raw[0], raw[1], raw[2], raw[3], raw[4], raw[5], raw[6], raw[7]])
    } else {
        0
    }
}
