//! PascalCase wire-compatible JSON payload structs, StormId, InviteCode, and PathUtils.

use base64::engine::general_purpose::{URL_SAFE_NO_PAD};
use base64::Engine;
use rand::Rng;
use serde::{Deserialize, Serialize};

use crate::constants::DEFAULT_DIRECT_PORT;

#[derive(Debug, Clone, Serialize, Deserialize)]
#[serde(rename_all = "PascalCase")]
pub struct HelloPayload {
    pub storm_id: String,
    pub host_name: String,
    pub os_name: String,
    pub app_version: String,
    pub monitor_count: i32,
    pub requires_auth: bool,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
#[serde(rename_all = "PascalCase")]
pub struct AuthChallengePayload {
    pub salt: String,
    pub nonce_challenge: String,
    pub allow_pin_consent: bool,
    pub allow_unattended: bool,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
#[serde(rename_all = "PascalCase")]
pub struct AuthRequestPayload {
    pub client_storm_id: String,
    pub client_name: String,
    pub mode: u8, // 0 = PinOrConsent, 1 = UnattendedPassword
    pub pin_or_password_proof: String,
    pub client_nonce: String,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
#[serde(rename_all = "PascalCase")]
pub struct SessionPermissions {
    #[serde(default = "default_true")]
    pub allow_control: bool,
    #[serde(default = "default_true")]
    pub allow_clipboard: bool,
    #[serde(default = "default_true")]
    pub allow_file_transfer: bool,
    #[serde(default = "default_true")]
    pub allow_audio: bool,
    #[serde(default = "default_true")]
    pub allow_system_actions: bool,
}

fn default_true() -> bool {
    true
}

impl Default for SessionPermissions {
    fn default() -> Self {
        Self {
            allow_control: true,
            allow_clipboard: true,
            allow_file_transfer: true,
            allow_audio: true,
            allow_system_actions: true,
        }
    }
}

#[derive(Debug, Clone, Serialize, Deserialize)]
#[serde(rename_all = "PascalCase")]
pub struct AuthResponsePayload {
    pub accepted: bool,
    #[serde(default)]
    pub pending_consent: bool,
    #[serde(default)]
    pub reason: String,
    #[serde(default)]
    pub permissions: SessionPermissions,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
#[serde(rename_all = "PascalCase")]
pub struct ConsentDecisionPayload {
    pub accepted: bool,
    #[serde(default)]
    pub permissions: SessionPermissions,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
#[serde(rename_all = "PascalCase")]
pub struct MonitorInfo {
    pub index: i32,
    pub name: String,
    pub x: i32,
    pub y: i32,
    pub width: i32,
    pub height: i32,
    pub is_primary: bool,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
#[serde(rename_all = "PascalCase")]
pub struct ClipboardPayload {
    #[serde(default)]
    pub is_image: bool,
    #[serde(default)]
    pub text: Option<String>,
    #[serde(default)]
    pub png_bytes: Option<String>, // standard base64
    #[serde(default)]
    pub content_hash: String,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
#[serde(rename_all = "PascalCase")]
pub struct RemoteFileEntry {
    pub name: String,
    pub full_path: String,
    pub is_directory: bool,
    pub size_bytes: i64,
    pub last_modified_utc: String,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
#[serde(rename_all = "PascalCase")]
pub struct FileListResponsePayload {
    #[serde(default)]
    pub current_path: String,
    #[serde(default)]
    pub parent_path: String,
    #[serde(default)]
    pub entries: Vec<RemoteFileEntry>,
    #[serde(default)]
    pub error: Option<String>,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
#[serde(rename_all = "PascalCase")]
pub struct FileTransferInitPayload {
    pub transfer_id: String,
    pub is_upload_to_remote: bool,
    pub remote_path: String,
    pub file_name: String,
    pub total_bytes: i64,
    #[serde(default)]
    pub sha256_hex: String,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
#[serde(rename_all = "PascalCase")]
pub struct FileTransferAckPayload {
    pub transfer_id: String,
    pub success: bool,
    pub bytes_received: i64,
    #[serde(default)]
    pub message: String,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
#[serde(rename_all = "PascalCase")]
pub struct FileOperationRequestPayload {
    pub kind: u8, // 1=CreateDirectory, 2=DeletePath, 3=RenamePath
    pub path: String,
    #[serde(default)]
    pub target_path: Option<String>,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
#[serde(rename_all = "PascalCase")]
pub struct FileOperationResponsePayload {
    pub success: bool,
    #[serde(default)]
    pub message: String,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
#[serde(rename_all = "PascalCase")]
pub struct ChatMessagePayload {
    pub sender_name: String,
    pub text: String,
    pub timestamp_utc: String,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
#[serde(rename_all = "PascalCase")]
pub struct LanBeaconPacket {
    pub storm_id: String,
    pub host_name: String,
    pub os_name: String,
    pub monitor_count: i32,
    pub direct_port: u16,
    pub local_ip: String,
    pub timestamp_unix_ms: i64,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
#[serde(rename_all = "PascalCase")]
pub struct RelayRegisterPayload {
    pub storm_id: String,
    pub host_name: String,
    pub os_name: String,
    pub monitor_count: i32,
    pub direct_port: u16,
    #[serde(default)]
    pub public_udp_endpoint: String,
    #[serde(default)]
    pub owner_token: String,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
#[serde(rename_all = "PascalCase")]
pub struct RelayConnectPayload {
    pub from_storm_id: String,
    pub target_storm_id: String,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
#[serde(rename_all = "PascalCase")]
pub struct RelayPairedPayload {
    pub session_token: String,
    pub peer_storm_id: String,
    #[serde(default)]
    pub peer_public_udp: String,
    pub is_initiator: bool,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
#[serde(rename_all = "PascalCase")]
pub struct InviteCodePayload {
    pub storm_id: String,
    #[serde(default)]
    pub host_name: String,
    #[serde(default = "default_direct_port")]
    pub direct_port: u16,
    #[serde(default)]
    pub lan_ip: Option<String>,
    #[serde(default)]
    pub vpn_ip: Option<String>,
    #[serde(default)]
    pub public_ipv4: Option<String>,
    #[serde(default)]
    pub mapped_tcp_port: u16,
    #[serde(default)]
    pub stun_udp_endpoint: Option<String>,
    #[serde(default)]
    pub global_ipv6: Option<String>,
}

fn default_direct_port() -> u16 {
    DEFAULT_DIRECT_PORT
}

/// Generate a random 9-digit StormId (`100..999` x 3).
pub fn generate_storm_id() -> String {
    let mut rng = rand::rng();
    let a: u16 = rng.random_range(100..1000);
    let b: u16 = rng.random_range(100..1000);
    let c: u16 = rng.random_range(100..1000);
    format!("{a:03}{b:03}{c:03}")
}

/// Normalize a StormId by keeping only ASCII digits.
pub fn normalize_storm_id(raw: &str) -> String {
    raw.chars().filter(|c| c.is_ascii_digit()).collect()
}

/// Validate a 9-digit StormId.
pub fn is_valid_storm_id(raw: &str) -> bool {
    let clean = normalize_storm_id(raw);
    clean.len() == 9
}

/// Format a 9-digit StormId as `"XXX XXX XXX"`.
pub fn format_storm_id(raw: &str) -> String {
    let clean = normalize_storm_id(raw);
    if clean.len() == 9 {
        format!("{} {} {}", &clean[0..3], &clean[3..6], &clean[6..9])
    } else {
        raw.trim().to_string()
    }
}

/// Generate a random 32-byte URL-safe base64 RelayOwnerToken.
pub fn generate_owner_token() -> String {
    let mut buf = [0u8; 32];
    rand::rng().fill(&mut buf);
    URL_SAFE_NO_PAD.encode(buf)
}

/// Generate a random 6-digit temporary session PIN.
pub fn generate_pin() -> String {
    let mut rng = rand::rng();
    let pin: u32 = rng.random_range(100_000..1_000_000);
    format!("{pin:06}")
}

/// Encode `InviteCodePayload` into `"SC1-<base64url>"`.
pub fn encode_invite_code(payload: &InviteCodePayload) -> anyhow::Result<String> {
    let json = serde_json::to_vec(payload)?;
    Ok(format!("SC1-{}", URL_SAFE_NO_PAD.encode(json)))
}

/// Decode `"SC1-<base64url>"` into `InviteCodePayload`.
pub fn decode_invite_code(code: &str) -> anyhow::Result<InviteCodePayload> {
    let trimmed = code.trim();
    let b64 = trimmed
        .strip_prefix("SC1-")
        .or_else(|| trimmed.strip_prefix("sc1-"))
        .ok_or_else(|| anyhow::anyhow!("Invalid invite code prefix (expected SC1-)"))?;
    let raw = URL_SAFE_NO_PAD
        .decode(b64.trim())
        .map_err(|e| anyhow::anyhow!("Invalid invite code base64: {e}"))?;
    let payload: InviteCodePayload = serde_json::from_slice(&raw)?;
    Ok(payload)
}

/// Cross-platform path & URL helpers (strict parity with Desktop & Android).
pub fn sanitize_file_name(raw: &str) -> String {
    let normalized = raw.replace('\\', "/");
    let base = normalized.rsplit('/').next().unwrap_or("").trim();
    let clean: String = base
        .chars()
        .map(|c| {
            if matches!(c, '<' | '>' | ':' | '"' | '/' | '\\' | '|' | '?' | '*') || (c as u32) < 0x20 {
                '_'
            } else {
                c
            }
        })
        .collect();
    let clean = clean.trim();
    if clean.is_empty() || clean == "." || clean == ".." {
        "download.bin".to_string()
    } else {
        clean.to_string()
    }
}

pub fn compute_parent_remote_path(path: &str) -> String {
    let trimmed = path.trim();
    if trimmed.is_empty() || trimmed == "/" {
        return String::new();
    }
    let bytes = trimmed.as_bytes();
    let is_win = trimmed.contains('\\')
        || (bytes.len() >= 2 && bytes[0].is_ascii_alphabetic() && bytes[1] == b':');
    if is_win {
        let clean = trimmed.trim_end_matches('\\');
        if clean.len() == 2 && clean.as_bytes()[1] == b':' {
            return String::new();
        }
        if let Some(idx) = clean.rfind('\\') {
            let parent = &clean[..idx];
            if parent.len() == 2 && parent.as_bytes()[1] == b':' {
                return format!("{parent}\\");
            }
            return parent.to_string();
        }
        return String::new();
    }
    let clean = trimmed.trim_end_matches('/');
    match clean.rfind('/') {
        Some(idx) if idx > 0 => clean[..idx].to_string(),
        _ => "/".to_string(),
    }
}

pub fn join_remote_path(base: &str, name: &str) -> String {
    let clean_name = name.trim().trim_start_matches(['/', '\\']);
    let trimmed = base.trim();
    if trimmed.is_empty() {
        return clean_name.to_string();
    }
    let bytes = trimmed.as_bytes();
    let is_win = trimmed.contains('\\')
        || (bytes.len() >= 2 && bytes[0].is_ascii_alphabetic() && bytes[1] == b':');
    if is_win {
        let b = trimmed.trim_end_matches('\\');
        format!("{b}\\{clean_name}")
    } else {
        let b = trimmed.trim_end_matches('/');
        format!("{b}/{clean_name}")
    }
}

/// Build `wss://host[/prefix]/session/{token}?role={role}` from a relay control URL.
pub fn build_relay_session_url(relay_url: &str, token: &str, role: &str) -> String {
    let trimmed = relay_url.trim().trim_end_matches('/');
    let base = if let Some(stripped) = trimmed.strip_suffix("/connect-relay") {
        stripped
    } else if let Some(stripped) = trimmed.strip_suffix("/ws") {
        stripped
    } else {
        trimmed
    };
    format!("{base}/session/{token}?role={role}")
}
