//! Data models for STORM CONNECT settings, address book, audit logs, telemetry, consent, and UI events.

use chrono::Utc;
use serde::{Deserialize, Serialize};
use storm_connect_protocol::{
    generate_owner_token, generate_storm_id, MonitorInfo, SessionPermissions, DEFAULT_DIRECT_PORT,
    DEFAULT_RELAY_URL, DEFAULT_UDP_SIGNAL_PORT,
};

#[derive(Debug, Clone, Serialize, Deserialize)]
#[serde(default)]
pub struct AddressBookEntry {
    pub id: String,
    pub name: String,
    pub storm_id: String,
    pub direct_host: String,
    pub port: u16,
    pub mac_address: String,
    pub notes: String,
    pub favorite: bool,
    pub unattended_mode: bool,
    #[serde(default, skip_serializing_if = "String::is_empty")]
    pub saved_password_protected_b64: String,
    pub last_connected_utc: String,
}

impl Default for AddressBookEntry {
    fn default() -> Self {
        Self {
            id: format!("{:016x}", rand::random::<u64>()),
            name: String::new(),
            storm_id: String::new(),
            direct_host: String::new(),
            port: DEFAULT_DIRECT_PORT,
            mac_address: String::new(),
            notes: String::new(),
            favorite: false,
            unattended_mode: false,
            saved_password_protected_b64: String::new(),
            last_connected_utc: String::new(),
        }
    }
}

#[derive(Debug, Clone, Serialize, Deserialize)]
pub struct AuditLogEntry {
    pub timestamp_utc: String,
    pub direction: String, // "Incoming" | "Outgoing" | "System"
    pub peer: String,
    pub mode: String,
    pub result: String,
    pub details: String,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
#[serde(default)]
pub struct AppSettings {
    pub storm_id: String,
    pub device_name: String,
    pub relay_owner_token: String,
    pub relay_url: String,
    pub direct_port: u16,
    pub udp_port: u16,
    pub use_relay_fallback: bool,
    pub enable_embedded_relay: bool,
    pub enable_lan_discovery: bool,
    pub allow_pin_consent: bool,
    pub allow_unattended: bool,
    pub unattended_password_hash: String,
    pub unattended_salt_b64: String,
    pub default_permissions: SessionPermissions,

    // STORM HYPER VELVET 2.0.0 Ecosystem Appearance
    pub theme: String,
    pub accent: String,
    pub font: String,
    pub language: String,
    pub ui_scale: String,
    pub reduced_motion: bool,
    pub sidebar_collapsed: bool,

    // System & Laws 68-70
    pub close_to_tray: bool,
    pub sync_ecosystem_profile: bool,
    pub auto_check_updates: bool,
    pub auto_check_update_hours: u32,
    pub window_left: Option<i32>,
    pub window_top: Option<i32>,
    pub window_width: Option<u32>,
    pub window_height: Option<u32>,
    pub window_maximized: bool,

    // Video & Streaming
    pub video_quality: u8,
    pub video_fps: u8,
    pub low_ram_mode: bool,
    pub enable_audio: bool,
    pub download_dir: String,

    pub address_book: Vec<AddressBookEntry>,
    pub audit_logs: Vec<AuditLogEntry>,
}

impl Default for AppSettings {
    fn default() -> Self {
        let host = std::env::var("COMPUTERNAME")
            .or_else(|_| std::env::var("HOSTNAME"))
            .unwrap_or_else(|_| "STORM-DEVICE".to_string());
        Self {
            storm_id: generate_storm_id(),
            device_name: host,
            relay_owner_token: generate_owner_token(),
            relay_url: DEFAULT_RELAY_URL.to_string(),
            direct_port: DEFAULT_DIRECT_PORT,
            udp_port: DEFAULT_UDP_SIGNAL_PORT,
            use_relay_fallback: true,
            enable_embedded_relay: false,
            enable_lan_discovery: true,
            allow_pin_consent: true,
            allow_unattended: false,
            unattended_password_hash: String::new(),
            unattended_salt_b64: String::new(),
            default_permissions: SessionPermissions::default(),
            theme: "MIDNIGHT".to_string(),
            accent: "#8B5CF6".to_string(),
            font: "Century Gothic".to_string(),
            language: "auto".to_string(),
            ui_scale: "auto".to_string(),
            reduced_motion: false,
            sidebar_collapsed: false,
            close_to_tray: true,
            sync_ecosystem_profile: true,
            auto_check_updates: true,
            auto_check_update_hours: 12,
            window_left: None,
            window_top: None,
            window_width: Some(1320),
            window_height: Some(820),
            window_maximized: false,
            video_quality: 72,
            video_fps: 30,
            low_ram_mode: false,
            enable_audio: false,
            download_dir: String::new(),
            address_book: Vec::new(),
            audit_logs: Vec::new(),
        }
    }
}

#[derive(Debug, Clone, Serialize, Deserialize)]
pub struct UpdateInfo {
    pub current_version: String,
    pub latest_version: String,
    pub has_update: bool,
    pub title: String,
    pub notes: String,
    pub download_url: String,
    pub source: String,
    pub asset_name: String,
    pub asset_size: u64,
    pub sha256_expected: String,
    pub release_url: String,
    pub checked_at: String,
    pub published_at: String,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
pub struct LanPeerEntry {
    pub storm_id: String,
    pub host_name: String,
    pub os_name: String,
    pub monitor_count: i32,
    pub direct_port: u16,
    pub local_ip: String,
    pub last_seen_ms: i64,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
pub struct ChatItem {
    pub sender: String,
    pub text: String,
    pub timestamp_utc: String,
    pub outgoing: bool,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
pub struct ConsentPromptSnapshot {
    pub request_id: String,
    pub client_storm_id: String,
    pub client_name: String,
    pub mode: String,
    pub sas_fingerprint: String,
}

#[derive(Debug, Clone, Serialize, Deserialize, Default)]
pub struct ClientSessionSnapshot {
    pub connected: bool,
    pub connecting: bool,
    pub status_text: String,
    pub peer_storm_id: String,
    pub peer_host_name: String,
    pub peer_os_name: String,
    pub connection_mode: String,
    pub sas_fingerprint: String,
    pub monitors: Vec<MonitorInfo>,
    pub active_monitor: i32,
    pub frame_width: i32,
    pub frame_height: i32,
    pub fps: f64,
    pub rtt_ms: i64,
    pub kbps: f64,
    pub tile_savings: f64,
    pub audio_enabled: bool,
    pub auth_required: bool,
    pub auth_allow_pin: bool,
    pub auth_allow_unattended: bool,
    pub permissions: SessionPermissions,
}

#[derive(Debug, Clone, Serialize, Deserialize, Default)]
pub struct HostStatusSnapshot {
    pub supported: bool,
    pub running: bool,
    pub storm_id: String,
    pub current_pin: String,
    pub local_ip: String,
    pub public_udp: String,
    pub mapped_tcp_port: u16,
    pub invite_code: String,
    pub relay_connected: bool,
    pub mesh_connected: bool,
    pub embedded_relay_running: bool,
    pub active_incoming_sessions: usize,
    pub monitor_count: i32,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
pub struct NetworkDiagnostics {
    pub local_ip: String,
    pub global_ipv6: Option<String>,
    pub stun_udp_endpoint: Option<String>,
    pub nat_pmp_external: Option<String>,
    pub nat_pmp_port: u16,
    pub invite_code: String,
    pub relay_url: String,
    pub relay_reachable: bool,
    pub checked_at: String,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
pub struct TransferProgress {
    pub transfer_id: String,
    pub file_name: String,
    pub is_upload: bool,
    pub bytes_done: u64,
    pub total_bytes: u64,
    pub percent: f64,
    pub status: String,
}

#[derive(Debug, Clone)]
pub enum UserEvent {
    PushState(Box<serde_json::Value>),
    Toast { kind: String, text: String },
    ChatMessage(ChatItem),
    TransferProgress(TransferProgress),
    UpdateChecked(UpdateInfo),
    UpdateDownload { downloaded: u64, total: u64, percent: f64, status: String },
    ConsentRequest(ConsentPromptSnapshot),
    ThemeChanged { theme: String, accent: String },
    LanguageChanged(String),
    WindowCommand(String),
    InstallUpdate(String),
    CopyClipboard(String),
    OpenExternal(String),
    PickFiles { mode: String },
    PickFolder { target: String },
    FilesDropped(Vec<String>),
    TrayShow,
    TrayAbout,
    TrayExit,
}

/// Colors for native custom-drawn Win32 tray context menu matching STORM HYPER VELVET 2.0.0.
#[derive(Debug, Clone, Copy)]
pub struct TrayThemeColors {
    pub bg: u32,
    pub border: u32,
    pub hover: u32,
    pub text: u32,
    pub accent: u32,
    pub sep: u32,
}

fn rgb_colorref(hex: &str) -> u32 {
    let clean = hex.trim().trim_start_matches('#');
    if clean.len() < 6 {
        return 0x00301319;
    }
    let r = u32::from_str_radix(&clean[0..2], 16).unwrap_or(0x19);
    let g = u32::from_str_radix(&clean[2..4], 16).unwrap_or(0x13);
    let b = u32::from_str_radix(&clean[4..6], 16).unwrap_or(0x30);
    // Win32 COLORREF is 0x00BBGGRR
    (b << 16) | (g << 8) | r
}

pub fn theme_tray_colors(theme: &str, accent: &str) -> TrayThemeColors {
    let acc = rgb_colorref(accent);
    match theme.trim().to_ascii_uppercase().as_str() {
        "DAY" => TrayThemeColors {
            bg: rgb_colorref("#FFFFFF"),
            border: rgb_colorref("#CBD5E1"),
            hover: rgb_colorref("#E3E9F5"),
            text: rgb_colorref("#0F172A"),
            accent: acc,
            sep: rgb_colorref("#CBD5E1"),
        },
        "NIGHT" => TrayThemeColors {
            bg: rgb_colorref("#101520"),
            border: rgb_colorref("#26314A"),
            hover: rgb_colorref("#1E283E"),
            text: rgb_colorref("#EEF2FA"),
            accent: acc,
            sep: rgb_colorref("#26314A"),
        },
        "DARK" => TrayThemeColors {
            bg: rgb_colorref("#1D2028"),
            border: rgb_colorref("#353B49"),
            hover: rgb_colorref("#2B303C"),
            text: rgb_colorref("#F4F4F6"),
            accent: acc,
            sep: rgb_colorref("#353B49"),
        },
        "FANTASY" => TrayThemeColors {
            bg: rgb_colorref("#1C1836"),
            border: rgb_colorref("#493A73"),
            hover: rgb_colorref("#35295C"),
            text: rgb_colorref("#FEF9C3"),
            accent: acc,
            sep: rgb_colorref("#493A73"),
        },
        "CYBERPUNK" => TrayThemeColors {
            bg: rgb_colorref("#180F2C"),
            border: rgb_colorref("#3D2266"),
            hover: rgb_colorref("#2A1847"),
            text: rgb_colorref("#F8FAFC"),
            accent: acc,
            sep: rgb_colorref("#3D2266"),
        },
        "WARHAMMER 40K" | "WARHAMMER" => TrayThemeColors {
            bg: rgb_colorref("#211A16"),
            border: rgb_colorref("#544332"),
            hover: rgb_colorref("#382C24"),
            text: rgb_colorref("#FEF3C7"),
            accent: acc,
            sep: rgb_colorref("#544332"),
        },
        "ELEMENTAL" => TrayThemeColors {
            bg: rgb_colorref("#11242D"),
            border: rgb_colorref("#264F60"),
            hover: rgb_colorref("#1B3846"),
            text: rgb_colorref("#EFFAFD"),
            accent: acc,
            sep: rgb_colorref("#264F60"),
        },
        "STORM" => TrayThemeColors {
            bg: rgb_colorref("#111E40"),
            border: rgb_colorref("#2C488C"),
            hover: rgb_colorref("#1D3162"),
            text: rgb_colorref("#F1F5FF"),
            accent: acc,
            sep: rgb_colorref("#2C488C"),
        },
        _ => TrayThemeColors {
            // MIDNIGHT default
            bg: rgb_colorref("#191330"),
            border: rgb_colorref("#342A5E"),
            hover: rgb_colorref("#2E2652"),
            text: rgb_colorref("#F8FAFC"),
            accent: acc,
            sep: rgb_colorref("#342A5E"),
        },
    }
}

pub fn now_iso() -> String {
    Utc::now().to_rfc3339()
}
