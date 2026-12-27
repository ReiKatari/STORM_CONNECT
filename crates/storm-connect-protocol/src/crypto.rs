//! Wire-compatible ECDH P-256 + HKDF-SHA256 + AES-256-GCM + 64-seq replay window + SAS + PBKDF2-HMAC-SHA256.
#![allow(deprecated)]

use std::sync::Mutex;

use aes_gcm::aead::{AeadInPlace, KeyInit, OsRng};
use aes_gcm::{Aes256Gcm, Nonce, Tag};
use anyhow::{bail, Result};
use base64::engine::general_purpose::STANDARD as B64;
use base64::Engine;
use hkdf::Hkdf;
use hmac::{Hmac, Mac};
use p256::ecdh::EphemeralSecret;
use p256::elliptic_curve::sec1::ToEncodedPoint;
use p256::PublicKey;
use pbkdf2::pbkdf2_hmac;
use sha2::{Digest, Sha256};
use subtle::ConstantTimeEq;

use crate::constants::PacketType;

type HmacSha256 = Hmac<Sha256>;

const HKDF_SALT: &[u8] = b"STORM-CONNECT-HKDF-SALT-V1";
const HKDF_INFO_C2H: &[u8] = b"STORM-CONNECT-C2H-KEY-V1";
const HKDF_INFO_H2C: &[u8] = b"STORM-CONNECT-H2C-KEY-V1";
const SAS_LABEL: &[u8] = b"STORM-CONNECT-SAS-V1";
const PREFIX_C2H: u32 = 0x4332_4801;
const PREFIX_H2C: u32 = 0x4832_4301;
const PBKDF2_ITERS: u32 = 100_000;

struct DerivedState {
    tx_cipher: Aes256Gcm,
    rx_cipher: Aes256Gcm,
    tx_prefix: [u8; 4],
    rx_prefix: [u8; 4],
    tx_counter: i64,
    rx_max_seq: i64,
    rx_window_mask: u64,
    sas_fingerprint: String,
}

pub struct CryptoSession {
    secret: Mutex<Option<EphemeralSecret>>,
    local_pub_uncompressed: [u8; 65],
    derived: Mutex<Option<DerivedState>>,
}

impl CryptoSession {
    pub fn new() -> Self {
        let secret = EphemeralSecret::random(&mut OsRng);
        let pub_key = PublicKey::from(&secret);
        let point = pub_key.to_encoded_point(false);
        let mut pub_bytes = [0u8; 65];
        pub_bytes.copy_from_slice(point.as_bytes());
        Self {
            secret: Mutex::new(Some(secret)),
            local_pub_uncompressed: pub_bytes,
            derived: Mutex::new(None),
        }
    }

    pub fn local_public_key_uncompressed(&self) -> &[u8; 65] {
        &self.local_pub_uncompressed
    }

    pub fn is_established(&self) -> bool {
        self.derived
            .lock()
            .map(|g| g.is_some())
            .unwrap_or(false)
    }

    pub fn session_fingerprint(&self) -> String {
        self.derived
            .lock()
            .ok()
            .and_then(|g| g.as_ref().map(|d| d.sas_fingerprint.clone()))
            .unwrap_or_default()
    }

    pub fn derive_keys(&self, peer_pub_uncompressed: &[u8], is_initiator: bool) -> Result<String> {
        if peer_pub_uncompressed.len() != 65 || peer_pub_uncompressed[0] != 0x04 {
            bail!("Invalid P-256 uncompressed public key (expected 65 bytes starting with 0x04)");
        }
        let peer_pk = PublicKey::from_sec1_bytes(peer_pub_uncompressed)
            .map_err(|e| anyhow::anyhow!("Invalid peer P-256 point: {e}"))?;

        let secret = self
            .secret
            .lock()
            .unwrap_or_else(|e| e.into_inner())
            .take()
            .ok_or_else(|| anyhow::anyhow!("ECDH secret already consumed"))?;

        let shared = secret.diffie_hellman(&peer_pk);
        let hk = Hkdf::<Sha256>::new(Some(HKDF_SALT), shared.raw_secret_bytes().as_slice());

        let mut key_c2h = [0u8; 32];
        let mut key_h2c = [0u8; 32];
        hk.expand(HKDF_INFO_C2H, &mut key_c2h)
            .map_err(|_| anyhow::anyhow!("HKDF expand C2H failed"))?;
        hk.expand(HKDF_INFO_H2C, &mut key_h2c)
            .map_err(|_| anyhow::anyhow!("HKDF expand H2C failed"))?;

        let (tx_key, rx_key) = if is_initiator {
            (key_c2h, key_h2c)
        } else {
            (key_h2c, key_c2h)
        };
        let (tx_prefix, rx_prefix) = if is_initiator {
            (PREFIX_C2H.to_be_bytes(), PREFIX_H2C.to_be_bytes())
        } else {
            (PREFIX_H2C.to_be_bytes(), PREFIX_C2H.to_be_bytes())
        };

        let sas = compute_sas_fingerprint(&self.local_pub_uncompressed, peer_pub_uncompressed);
        let state = DerivedState {
            tx_cipher: Aes256Gcm::new_from_slice(&tx_key)?,
            rx_cipher: Aes256Gcm::new_from_slice(&rx_key)?,
            tx_prefix,
            rx_prefix,
            tx_counter: 0,
            rx_max_seq: 0,
            rx_window_mask: 0,
            sas_fingerprint: sas.clone(),
        };

        *self.derived.lock().unwrap_or_else(|e| e.into_inner()) = Some(state);
        Ok(sas)
    }

    /// Encrypt plaintext into `[8B seq BE][16B tag][ciphertext]`.
    pub fn encrypt(&self, plaintext: &[u8]) -> Result<Vec<u8>> {
        let mut guard = self.derived.lock().unwrap_or_else(|e| e.into_inner());
        let st = guard
            .as_mut()
            .ok_or_else(|| anyhow::anyhow!("Session keys not derived"))?;

        st.tx_counter = st.tx_counter.checked_add(1).ok_or_else(|| anyhow::anyhow!("TX seq overflow"))?;
        let seq = st.tx_counter;
        let mut nonce_bytes = [0u8; 12];
        nonce_bytes[0..4].copy_from_slice(&st.tx_prefix);
        nonce_bytes[4..12].copy_from_slice(&seq.to_be_bytes());
        let nonce = Nonce::from_slice(&nonce_bytes);

        let mut ct = plaintext.to_vec();
        let tag = st
            .tx_cipher
            .encrypt_in_place_detached(nonce, b"", &mut ct)
            .map_err(|_| anyhow::anyhow!("AES-256-GCM encrypt failed"))?;

        let mut out = Vec::with_capacity(8 + 16 + ct.len());
        out.extend_from_slice(&seq.to_be_bytes());
        out.extend_from_slice(tag.as_slice());
        out.extend_from_slice(&ct);
        Ok(out)
    }

    /// Decrypt `[8B seq BE][16B tag][ciphertext]` enforcing a 64-packet sliding replay window.
    pub fn decrypt(&self, encrypted_frame: &[u8]) -> Result<Vec<u8>> {
        if encrypted_frame.len() < 24 {
            bail!("Encrypted frame too short ({} bytes)", encrypted_frame.len());
        }
        let mut guard = self.derived.lock().unwrap_or_else(|e| e.into_inner());
        let st = guard
            .as_mut()
            .ok_or_else(|| anyhow::anyhow!("Session keys not derived"))?;

        let seq = i64::from_be_bytes(encrypted_frame[0..8].try_into()?);
        if seq <= 0 {
            bail!("Invalid encrypted sequence number: {seq}");
        }
        if seq <= st.rx_max_seq {
            let diff = st.rx_max_seq - seq;
            if diff >= 64 || (st.rx_window_mask & (1u64 << (diff as u32))) != 0 {
                bail!("Replay or out-of-window sequence detected (seq={seq}, max={})", st.rx_max_seq);
            }
        }

        let mut nonce_bytes = [0u8; 12];
        nonce_bytes[0..4].copy_from_slice(&st.rx_prefix);
        nonce_bytes[4..12].copy_from_slice(&seq.to_be_bytes());
        let nonce = Nonce::from_slice(&nonce_bytes);
        let tag = Tag::from_slice(&encrypted_frame[8..24]);
        let mut pt = encrypted_frame[24..].to_vec();

        st.rx_cipher
            .decrypt_in_place_detached(nonce, b"", &mut pt, tag)
            .map_err(|_| anyhow::anyhow!("AES-256-GCM authentication failed"))?;

        if seq > st.rx_max_seq {
            let shift = seq - st.rx_max_seq;
            st.rx_window_mask = if shift >= 64 {
                1u64
            } else {
                (st.rx_window_mask << (shift as u32)) | 1u64
            };
            st.rx_max_seq = seq;
        } else {
            let diff = st.rx_max_seq - seq;
            st.rx_window_mask |= 1u64 << (diff as u32);
        }

        Ok(pt)
    }

    /// Wrap an inner `(PacketType, flags, body)` envelope into an encrypted payload.
    pub fn seal_envelope(&self, ptype: PacketType, flags: u8, body: &[u8]) -> Result<Vec<u8>> {
        let mut plain = Vec::with_capacity(2 + body.len());
        plain.push(ptype as u8);
        plain.push(flags);
        plain.extend_from_slice(body);
        self.encrypt(&plain)
    }

    /// Unwrap an encrypted envelope back into `(PacketType, flags, body)`.
    pub fn open_envelope(&self, encrypted_frame: &[u8]) -> Result<(PacketType, u8, Vec<u8>)> {
        let plain = self.decrypt(encrypted_frame)?;
        if plain.len() < 2 {
            bail!("Decrypted envelope too short");
        }
        let ptype = PacketType::from_u8(plain[0])
            .ok_or_else(|| anyhow::anyhow!("Unknown inner PacketType: {}", plain[0]))?;
        let flags = plain[1];
        Ok((ptype, flags, plain[2..].to_vec()))
    }
}

impl Default for CryptoSession {
    fn default() -> Self {
        Self::new()
    }
}

pub fn compute_sas_fingerprint(pub_a: &[u8], pub_b: &[u8]) -> String {
    let (min_pub, max_pub) = if pub_a <= pub_b {
        (pub_a, pub_b)
    } else {
        (pub_b, pub_a)
    };
    let mut hasher = Sha256::new();
    hasher.update(SAS_LABEL);
    hasher.update(min_pub);
    hasher.update(max_pub);
    let digest = hasher.finalize();
    format!(
        "{:02X}{:02X}-{:02X}{:02X}-{:02X}{:02X}",
        digest[0], digest[1], digest[2], digest[3], digest[4], digest[5]
    )
}

pub fn hash_password(password: &str, salt: &[u8]) -> String {
    let mut dk = [0u8; 32];
    pbkdf2_hmac::<Sha256>(password.as_bytes(), salt, PBKDF2_ITERS, &mut dk);
    B64.encode(dk)
}

pub fn compute_challenge_proof(password_or_pin: &str, salt: &[u8], challenge_nonce: &[u8]) -> String {
    let mut dk = [0u8; 32];
    pbkdf2_hmac::<Sha256>(password_or_pin.as_bytes(), salt, PBKDF2_ITERS, &mut dk);
    let mut mac = <HmacSha256 as Mac>::new_from_slice(&dk).expect("HMAC accepts any key");
    mac.update(challenge_nonce);
    let tag = mac.finalize().into_bytes();
    B64.encode(tag)
}

pub fn verify_challenge_proof(
    stored_hash_b64: &str,
    challenge_nonce: &[u8],
    provided_proof_b64: &str,
) -> bool {
    if stored_hash_b64.trim().is_empty() || provided_proof_b64.trim().is_empty() {
        return false;
    }
    let Ok(key) = B64.decode(stored_hash_b64.trim()) else {
        return false;
    };
    let Ok(provided) = B64.decode(provided_proof_b64.trim()) else {
        return false;
    };
    let Ok(mut mac) = <HmacSha256 as Mac>::new_from_slice(&key) else {
        return false;
    };
    mac.update(challenge_nonce);
    let expected = mac.finalize().into_bytes();
    expected.as_slice().ct_eq(provided.as_slice()).into()
}

pub fn constant_time_eq_str(a: &str, b: &str) -> bool {
    a.as_bytes().ct_eq(b.as_bytes()).into()
}
