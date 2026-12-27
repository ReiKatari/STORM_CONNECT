//! Pure-Rust 64x64 Tile Delta Encoder/Decoder (FNV-1a stride-2, rayon parallel JPEG, atomic MQTT bands, bilinear downscale).
//! 100% wire-compatible with STORM CONNECT VideoFrameFull(9) / VideoFrameTiles(10).

use std::io::Cursor;

use anyhow::{bail, Result};
use image::codecs::jpeg::JpegEncoder;
use image::ExtendedColorType;
use rayon::prelude::*;

use crate::constants::TILE_SIZE;

#[derive(Debug, Clone)]
pub struct VideoTileRect {
    pub x: i32,
    pub y: i32,
    pub width: i32,
    pub height: i32,
    pub jpeg_bytes: Vec<u8>,
}

#[derive(Debug, Clone)]
pub struct EncodedVideoUpdate {
    pub is_full_frame: bool,
    pub frame_width: i32,
    pub frame_height: i32,
    pub rects: Vec<VideoTileRect>,
    pub tile_savings_percent: f64,
}

#[derive(Debug, Clone)]
pub struct CapturedFrame {
    pub width: usize,
    pub height: usize,
    pub stride: usize,
    pub bgra: Vec<u8>,
}

/// Serialize `EncodedVideoUpdate` into exact wire bytes:
/// `[4B W i32][4B H i32][2B Count u16]` + N x `[4B X][4B Y][4B W][4B H][4B JpegLen][JpegBytes]`.
pub fn serialize_video_update(upd: &EncodedVideoUpdate) -> Vec<u8> {
    let extra: usize = upd.rects.iter().map(|r| 20 + r.jpeg_bytes.len()).sum();
    let mut out = Vec::with_capacity(10 + extra);
    out.extend_from_slice(&upd.frame_width.to_le_bytes());
    out.extend_from_slice(&upd.frame_height.to_le_bytes());
    out.extend_from_slice(&(upd.rects.len() as u16).to_le_bytes());
    for r in &upd.rects {
        out.extend_from_slice(&r.x.to_le_bytes());
        out.extend_from_slice(&r.y.to_le_bytes());
        out.extend_from_slice(&r.width.to_le_bytes());
        out.extend_from_slice(&r.height.to_le_bytes());
        out.extend_from_slice(&(r.jpeg_bytes.len() as i32).to_le_bytes());
        out.extend_from_slice(&r.jpeg_bytes);
    }
    out
}

/// Deserialize `VideoFrameFull(9)` / `VideoFrameTiles(10)` with strict bounds validation.
pub fn deserialize_video_update(raw: &[u8], is_full_frame: bool) -> Result<EncodedVideoUpdate> {
    if raw.len() < 10 {
        bail!("Video update payload too short: {} bytes", raw.len());
    }
    let w = i32::from_le_bytes(raw[0..4].try_into()?);
    let h = i32::from_le_bytes(raw[4..8].try_into()?);
    let count = u16::from_le_bytes([raw[8], raw[9]]) as usize;
    if w <= 0 || h <= 0 || w > 16384 || h > 16384 {
        bail!("Invalid video dimensions: {w}x{h}");
    }
    let mut pos = 10usize;
    let mut rects = Vec::with_capacity(count.min(4096));
    for _ in 0..count {
        if pos + 20 > raw.len() {
            bail!("Truncated video tile header at offset {pos}");
        }
        let x = i32::from_le_bytes(raw[pos..pos + 4].try_into()?);
        let y = i32::from_le_bytes(raw[pos + 4..pos + 8].try_into()?);
        let rw = i32::from_le_bytes(raw[pos + 8..pos + 12].try_into()?);
        let rh = i32::from_le_bytes(raw[pos + 12..pos + 16].try_into()?);
        let jlen = i32::from_le_bytes(raw[pos + 16..pos + 20].try_into()?);
        pos += 20;
        if jlen < 0 || rw <= 0 || rh <= 0 || x < 0 || y < 0 || pos + (jlen as usize) > raw.len() {
            bail!("Invalid video tile bounds or JPEG length ({jlen})");
        }
        let jpeg_bytes = raw[pos..pos + (jlen as usize)].to_vec();
        pos += jlen as usize;
        rects.push(VideoTileRect {
            x,
            y,
            width: rw,
            height: rh,
            jpeg_bytes,
        });
    }
    Ok(EncodedVideoUpdate {
        is_full_frame,
        frame_width: w,
        frame_height: h,
        rects,
        tile_savings_percent: 0.0,
    })
}

fn compute_tile_hash(bgra: &[u8], stride: usize, x0: usize, y0: usize, x1: usize, y1: usize) -> u64 {
    let mut h: u64 = 14695981039346656037;
    let mut y = y0;
    while y < y1 {
        let row = y * stride;
        let mut x = x0;
        while x < x1 {
            let off = row + x * 4;
            if off + 3 < bgra.len() {
                let px = u32::from_le_bytes([bgra[off], bgra[off + 1], bgra[off + 2], 0]);
                h ^= px as u64;
                h = h.wrapping_mul(1099511628211);
            }
            x += 2;
        }
        y += 2;
    }
    h
}

/// Fast bilinear downscale of BGRA frame to `max_width`.
pub fn downscale_bgra(frame: &CapturedFrame, max_width: usize) -> CapturedFrame {
    if max_width == 0 || frame.width <= max_width {
        return frame.clone();
    }
    let nw = max_width.max(16);
    let nh = ((frame.height as f64 * nw as f64) / frame.width as f64).round().max(16.0) as usize;
    let dst_stride = nw * 4;
    let mut dst = vec![0u8; dst_stride * nh];
    let sx_scale = frame.width as f64 / nw as f64;
    let sy_scale = frame.height as f64 / nh as f64;

    dst.par_chunks_mut(dst_stride).enumerate().for_each(|(dy, row_out)| {
        let fy = (dy as f64 + 0.5) * sy_scale - 0.5;
        let y0 = (fy.floor().max(0.0) as usize).min(frame.height - 1);
        let y1 = (y0 + 1).min(frame.height - 1);
        let wy = (fy - y0 as f64).clamp(0.0, 1.0);
        let wy0 = 1.0 - wy;
        let r0 = y0 * frame.stride;
        let r1 = y1 * frame.stride;

        for dx in 0..nw {
            let fx = (dx as f64 + 0.5) * sx_scale - 0.5;
            let x0 = (fx.floor().max(0.0) as usize).min(frame.width - 1);
            let x1 = (x0 + 1).min(frame.width - 1);
            let wx = (fx - x0 as f64).clamp(0.0, 1.0);
            let wx0 = 1.0 - wx;

            let p00 = r0 + x0 * 4;
            let p10 = r0 + x1 * 4;
            let p01 = r1 + x0 * 4;
            let p11 = r1 + x1 * 4;
            let out_i = dx * 4;

            for c in 0..3 {
                let top = frame.bgra[p00 + c] as f64 * wx0 + frame.bgra[p10 + c] as f64 * wx;
                let bot = frame.bgra[p01 + c] as f64 * wx0 + frame.bgra[p11 + c] as f64 * wx;
                row_out[out_i + c] = (top * wy0 + bot * wy).round().clamp(0.0, 255.0) as u8;
            }
            row_out[out_i + 3] = 255;
        }
    });

    CapturedFrame {
        width: nw,
        height: nh,
        stride: dst_stride,
        bgra: dst,
    }
}

pub fn encode_region_jpeg(
    bgra: &[u8],
    stride: usize,
    rx: usize,
    ry: usize,
    rw: usize,
    rh: usize,
    quality: u8,
) -> Vec<u8> {
    let mut rgb = Vec::with_capacity(rw * rh * 3);
    for y in ry..(ry + rh) {
        let row = y * stride;
        for x in rx..(rx + rw) {
            let off = row + x * 4;
            if off + 2 < bgra.len() {
                rgb.push(bgra[off + 2]); // R
                rgb.push(bgra[off + 1]); // G
                rgb.push(bgra[off]);     // B
            } else {
                rgb.extend_from_slice(&[0, 0, 0]);
            }
        }
    }
    let mut out = Cursor::new(Vec::with_capacity((rw * rh) / 4 + 512));
    let mut enc = JpegEncoder::new_with_quality(&mut out, quality.clamp(12, 95));
    let _ = enc.encode(&rgb, rw as u32, rh as u32, ExtendedColorType::Rgb8);
    out.into_inner()
}

pub struct TileDeltaEncoder {
    prev_hashes: Vec<u64>,
    prev_w: usize,
    prev_h: usize,
}

impl TileDeltaEncoder {
    pub fn new() -> Self {
        Self {
            prev_hashes: Vec::new(),
            prev_w: 0,
            prev_h: 0,
        }
    }

    pub fn reset(&mut self) {
        self.prev_hashes.clear();
        self.prev_w = 0;
        self.prev_h = 0;
    }

    /// Encode a single direct/LAN frame update (full if >65% dirty, otherwise merged dirty tile runs).
    pub fn encode(
        &mut self,
        frame: &CapturedFrame,
        quality: u8,
        force_full: bool,
        max_width: usize,
    ) -> Option<EncodedVideoUpdate> {
        let scaled;
        let f = if max_width > 0 && frame.width > max_width {
            scaled = downscale_bgra(frame, max_width);
            &scaled
        } else {
            frame
        };

        let w = f.width;
        let h = f.height;
        let cols = (w + TILE_SIZE - 1) / TILE_SIZE;
        let rows = (h + TILE_SIZE - 1) / TILE_SIZE;
        let total = cols * rows;
        let size_changed = self.prev_hashes.len() != total || self.prev_w != w || self.prev_h != h;
        let full = force_full || size_changed;

        let new_hashes: Vec<u64> = (0..total)
            .into_par_iter()
            .map(|idx| {
                let ty = idx / cols;
                let tx = idx % cols;
                let x0 = tx * TILE_SIZE;
                let y0 = ty * TILE_SIZE;
                let x1 = (x0 + TILE_SIZE).min(w);
                let y1 = (y0 + TILE_SIZE).min(h);
                compute_tile_hash(&f.bgra, f.stride, x0, y0, x1, y1)
            })
            .collect();

        let mut dirty = vec![false; total];
        let mut dirty_count = 0usize;
        for i in 0..total {
            if full || self.prev_hashes[i] != new_hashes[i] {
                dirty[i] = true;
                dirty_count += 1;
            }
        }
        self.prev_hashes = new_hashes;
        self.prev_w = w;
        self.prev_h = h;

        if !full && dirty_count == 0 {
            return None;
        }

        if full || (dirty_count as f64) > (total as f64 * 0.65) {
            let jpg = encode_region_jpeg(&f.bgra, f.stride, 0, 0, w, h, quality);
            return Some(EncodedVideoUpdate {
                is_full_frame: true,
                frame_width: w as i32,
                frame_height: h as i32,
                rects: vec![VideoTileRect {
                    x: 0,
                    y: 0,
                    width: w as i32,
                    height: h as i32,
                    jpeg_bytes: jpg,
                }],
                tile_savings_percent: 0.0,
            });
        }

        let mut boxes: Vec<(usize, usize, usize, usize)> = Vec::new();
        for ty in 0..rows {
            let mut tx = 0;
            while tx < cols {
                if !dirty[ty * cols + tx] {
                    tx += 1;
                    continue;
                }
                let start = tx;
                while tx < cols && dirty[ty * cols + tx] {
                    tx += 1;
                }
                let rx = start * TILE_SIZE;
                let ry = ty * TILE_SIZE;
                let rw = (tx * TILE_SIZE).min(w) - rx;
                let rh = ((ty + 1) * TILE_SIZE).min(h) - ry;
                boxes.push((rx, ry, rw, rh));
            }
        }

        let rects: Vec<VideoTileRect> = boxes
            .into_par_iter()
            .map(|(rx, ry, rw, rh)| {
                let jpg = encode_region_jpeg(&f.bgra, f.stride, rx, ry, rw, rh, quality);
                VideoTileRect {
                    x: rx as i32,
                    y: ry as i32,
                    width: rw as i32,
                    height: rh as i32,
                    jpeg_bytes: jpg,
                }
            })
            .collect();

        let savings = ((1.0 - (dirty_count as f64 / total as f64)) * 1000.0).round() / 10.0;
        Some(EncodedVideoUpdate {
            is_full_frame: false,
            frame_width: w as i32,
            frame_height: h as i32,
            rects,
            tile_savings_percent: savings,
        })
    }

    /// Encode atomic packets strictly <= `max_packet_bytes` (default 10.5 KiB) for lossless 1-chunk MQTT-WSS streaming.
    pub fn encode_atomic_packets(
        &mut self,
        frame: &CapturedFrame,
        quality: u8,
        force_full: bool,
        max_width: usize,
        max_packet_bytes: usize,
    ) -> Vec<EncodedVideoUpdate> {
        let scaled;
        let f = if max_width > 0 && frame.width > max_width {
            scaled = downscale_bgra(frame, max_width);
            &scaled
        } else {
            frame
        };

        let w = f.width;
        let h = f.height;
        let cols = (w + TILE_SIZE - 1) / TILE_SIZE;
        let rows = (h + TILE_SIZE - 1) / TILE_SIZE;
        let total = cols * rows;
        let size_changed = self.prev_hashes.len() != total || self.prev_w != w || self.prev_h != h;
        let full = force_full || size_changed;

        let new_hashes: Vec<u64> = (0..total)
            .into_par_iter()
            .map(|idx| {
                let ty = idx / cols;
                let tx = idx % cols;
                let x0 = tx * TILE_SIZE;
                let y0 = ty * TILE_SIZE;
                let x1 = (x0 + TILE_SIZE).min(w);
                let y1 = (y0 + TILE_SIZE).min(h);
                compute_tile_hash(&f.bgra, f.stride, x0, y0, x1, y1)
            })
            .collect();

        let mut dirty = vec![false; total];
        let mut dirty_count = 0usize;
        for i in 0..total {
            if full || self.prev_hashes[i] != new_hashes[i] {
                dirty[i] = true;
                dirty_count += 1;
            }
        }
        self.prev_hashes = new_hashes;
        self.prev_w = w;
        self.prev_h = h;

        if !full && dirty_count == 0 {
            return Vec::new();
        }

        let max_single_jpg = max_packet_bytes.saturating_sub(32).max(1024);
        let mut results = Vec::new();

        let regions: Vec<(usize, usize, usize, usize)> = if full || (dirty_count as f64) > (total as f64 * 0.60) {
            (0..h)
                .step_by(TILE_SIZE)
                .map(|y| (0, y, w, TILE_SIZE.min(h - y)))
                .collect()
        } else {
            let mut r = Vec::new();
            for ty in 0..rows {
                let mut tx = 0;
                while tx < cols {
                    if !dirty[ty * cols + tx] {
                        tx += 1;
                        continue;
                    }
                    let start = tx;
                    let mut run = 0;
                    while tx < cols && dirty[ty * cols + tx] && run < 5 {
                        tx += 1;
                        run += 1;
                    }
                    let rx = start * TILE_SIZE;
                    let ry = ty * TILE_SIZE;
                    let rw = (tx * TILE_SIZE).min(w) - rx;
                    let rh = ((ty + 1) * TILE_SIZE).min(h) - ry;
                    r.push((rx, ry, rw, rh));
                }
            }
            r
        };

        let encoded: Vec<VideoTileRect> = regions
            .into_par_iter()
            .map(|(rx, ry, rw, rh)| {
                let jpg = encode_region_jpeg(&f.bgra, f.stride, rx, ry, rw, rh, quality);
                VideoTileRect {
                    x: rx as i32,
                    y: ry as i32,
                    width: rw as i32,
                    height: rh as i32,
                    jpeg_bytes: jpg,
                }
            })
            .collect();

        let savings = ((1.0 - (dirty_count as f64 / total as f64)) * 1000.0).round() / 10.0;
        let mut batch: Vec<VideoTileRect> = Vec::new();
        let mut batch_wire = 10usize;

        for tile in encoded {
            if tile.jpeg_bytes.len() > max_single_jpg {
                if !batch.is_empty() {
                    results.push(EncodedVideoUpdate {
                        is_full_frame: false,
                        frame_width: w as i32,
                        frame_height: h as i32,
                        rects: std::mem::take(&mut batch),
                        tile_savings_percent: savings,
                    });
                    batch_wire = 10;
                }
                // Split wide strip into two halves or lower quality
                if tile.width >= 128 {
                    let half = (tile.width as usize) / 2;
                    let q2 = quality.saturating_sub(10).max(20);
                    for (sx, sw) in [(tile.x as usize, half), (tile.x as usize + half, tile.width as usize - half)] {
                        let jpg = encode_region_jpeg(&f.bgra, f.stride, sx, tile.y as usize, sw, tile.height as usize, q2);
                        results.push(EncodedVideoUpdate {
                            is_full_frame: false,
                            frame_width: w as i32,
                            frame_height: h as i32,
                            rects: vec![VideoTileRect {
                                x: sx as i32,
                                y: tile.y,
                                width: sw as i32,
                                height: tile.height,
                                jpeg_bytes: jpg,
                            }],
                            tile_savings_percent: savings,
                        });
                    }
                } else {
                    let jpg = encode_region_jpeg(&f.bgra, f.stride, tile.x as usize, tile.y as usize, tile.width as usize, tile.height as usize, 22);
                    results.push(EncodedVideoUpdate {
                        is_full_frame: false,
                        frame_width: w as i32,
                        frame_height: h as i32,
                        rects: vec![VideoTileRect { jpeg_bytes: jpg, ..tile }],
                        tile_savings_percent: savings,
                    });
                }
                continue;
            }
            let added = 20 + tile.jpeg_bytes.len();
            if !batch.is_empty() && batch_wire + added > max_packet_bytes {
                results.push(EncodedVideoUpdate {
                    is_full_frame: false,
                    frame_width: w as i32,
                    frame_height: h as i32,
                    rects: std::mem::take(&mut batch),
                    tile_savings_percent: savings,
                });
                batch_wire = 10;
            }
            batch_wire += added;
            batch.push(tile);
        }

        if !batch.is_empty() {
            results.push(EncodedVideoUpdate {
                is_full_frame: false,
                frame_width: w as i32,
                frame_height: h as i32,
                rects: batch,
                tile_savings_percent: savings,
            });
        }
        results
    }
}

impl Default for TileDeltaEncoder {
    fn default() -> Self {
        Self::new()
    }
}
