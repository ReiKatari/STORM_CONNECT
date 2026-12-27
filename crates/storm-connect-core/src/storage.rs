//! Persistent settings, Windows DPAPI secret vault, non-destructive %AppData%\STORM\ecosystem_profile.json sync,
//! JSON backup export/import, and 64 KiB rotating session logger.

use std::fs;
use std::io::Write;
use std::path::{Path, PathBuf};
use std::sync::{Mutex, OnceLock};

use anyhow::Result;
use chrono::Utc;
use serde_json::{json, Value};

use crate::models::{AppSettings, AuditLogEntry};
use storm_connect_protocol::{generate_owner_token, generate_storm_id, is_valid_storm_id};

static SETTINGS_LOCK: OnceLock<Mutex<()>> = OnceLock::new();
static LOG_LOCK: OnceLock<Mutex<()>> = OnceLock::new();
const MAX_LOG_BYTES: u64 = 64 * 1024;
const MAX_AUDIT_LOGS: usize = 200;

#[derive(Debug, Clone)]
pub struct StoragePaths {
    pub data_dir: PathBuf,
    pub downloads_dir: PathBuf,
    pub portable: bool,
}

impl StoragePaths {
    pub fn resolve(override_dir: Option<&Path>) -> Self {
        if let Some(d) = override_dir {
            let _ = fs::create_dir_all(d);
            let dl = d.join("Downloads");
            let _ = fs::create_dir_all(&dl);
            return Self {
                data_dir: d.to_path_buf(),
                downloads_dir: dl,
                portable: false,
            };
        }

        let exe_dir = std::env::current_exe()
            .ok()
            .and_then(|p| p.parent().map(|d| d.to_path_buf()))
            .unwrap_or_else(|| PathBuf::from("."));

        let portable = exe_dir.join("portable.marker").exists()
            || exe_dir.join(".portable").exists()
            || exe_dir.join("STORM_PORTABLE.txt").exists();

        let data_dir = if portable {
            exe_dir.join("Data")
        } else if let Some(appdata) = std::env::var_os("APPDATA") {
            PathBuf::from(appdata).join("STORM CONNECT")
        } else if let Some(home) = std::env::var_os("HOME") {
            PathBuf::from(home).join(".config").join("storm-connect")
        } else {
            exe_dir.join("Data")
        };

        let _ = fs::create_dir_all(&data_dir);
        let downloads_dir = if let Some(up) = std::env::var_os("USERPROFILE") {
            PathBuf::from(up).join("Downloads").join("STORM CONNECT")
        } else {
            data_dir.join("Downloads")
        };
        let _ = fs::create_dir_all(&downloads_dir);

        Self {
            data_dir,
            downloads_dir,
            portable,
        }
    }

    pub fn settings_path(&self) -> PathBuf {
        self.data_dir.join("settings.json")
    }

    pub fn log_path(&self) -> PathBuf {
        self.data_dir.join("session.log")
    }
}

pub fn ecosystem_profile_path() -> Option<PathBuf> {
    let appdata = std::env::var_os("APPDATA")?;
    Some(PathBuf::from(appdata).join("STORM").join("ecosystem_profile.json"))
}

pub fn canonical_theme_to_css_key(theme: &str) -> &'static str {
    match theme.trim().to_ascii_uppercase().as_str() {
        "NIGHT" => "night",
        "DARK" => "dark",
        "DAY" => "day",
        "FANTASY" => "fantasy",
        "CYBERPUNK" => "cyberpunk",
        "WARHAMMER 40K" | "WARHAMMER" => "warhammer",
        "ELEMENTAL" => "elemental",
        "STORM" => "storm",
        _ => "midnight",
    }
}

pub fn css_key_to_canonical_theme(key: &str) -> &'static str {
    match key.trim().to_ascii_lowercase().as_str() {
        "night" => "NIGHT",
        "dark" => "DARK",
        "day" => "DAY",
        "fantasy" => "FANTASY",
        "cyberpunk" => "CYBERPUNK",
        "warhammer" | "warhammer 40k" => "WARHAMMER 40K",
        "elemental" => "ELEMENTAL",
        "storm" => "STORM",
        _ => "MIDNIGHT",
    }
}

pub fn normalize_language_code(raw: &str) -> &'static str {
    let t = raw.trim();
    if t.is_empty() || t.eq_ignore_ascii_case("auto") {
        return "auto";
    }
    let low = t.to_ascii_lowercase().replace('_', "-");
    match low.as_str() {
        "de" | "de-de" | "de-at" | "de-ch" => "de",
        "en" | "en-us" | "en-gb" | "en-au" | "en-ca" => "en",
        "es" | "es-es" | "es-mx" => "es",
        "fr" | "fr-fr" | "fr-ca" => "fr",
        "it" | "it-it" => "it",
        "pt" | "pt-br" | "pt-pt" => "pt-BR",
        "vi" | "vi-vn" => "vi",
        "be" | "be-by" => "be",
        "ru" | "ru-ru" => "ru",
        "uk" | "uk-ua" => "uk",
        "ur" | "ur-pk" | "ur-in" => "ur",
        "ar" | "ar-sa" | "ar-eg" | "ar-ae" => "ar",
        "hi" | "hi-in" => "hi",
        "bn" | "bn-bd" | "bn-in" => "bn",
        "ja" | "ja-jp" => "ja",
        "zh" | "zh-cn" | "zh-tw" | "zh-hans" | "zh-hant" => "zh",
        _ => "en",
    }
}

pub fn detect_os_language(hint: Option<&str>) -> &'static str {
    if let Some(h) = hint {
        let norm = normalize_language_code(h);
        if norm != "auto" {
            return norm;
        }
    }
    #[cfg(target_os = "windows")]
    {
        let lang_id = unsafe { windows_sys::Win32::Globalization::GetUserDefaultUILanguage() };
        let primary = lang_id & 0x03FF;
        return match primary {
            0x07 => "de",
            0x09 => "en",
            0x0A => "es",
            0x0C => "fr",
            0x10 => "it",
            0x16 => "pt-BR",
            0x2A => "vi",
            0x23 => "be",
            0x19 => "ru",
            0x22 => "uk",
            0x20 => "ur",
            0x01 => "ar",
            0x39 => "hi",
            0x45 => "bn",
            0x11 => "ja",
            0x04 => "zh",
            _ => "en",
        };
    }
    #[cfg(not(target_os = "windows"))]
    {
        if let Ok(lang) = std::env::var("LANG") {
            let norm = normalize_language_code(lang.split('.').next().unwrap_or("en"));
            if norm != "auto" {
                return norm;
            }
        }
        "en"
    }
}

pub fn resolve_language(configured: &str, os_hint: Option<&str>) -> &'static str {
    let norm = normalize_language_code(configured);
    if norm == "auto" {
        detect_os_language(os_hint)
    } else {
        norm
    }
}

fn atomic_write(path: &Path, bytes: &[u8]) -> Result<()> {
    if let Some(parent) = path.parent() {
        let _ = fs::create_dir_all(parent);
    }
    let tmp = path.with_extension("tmp");
    {
        let mut f = fs::File::create(&tmp)?;
        f.write_all(bytes)?;
        f.sync_all()?;
    }
    let _ = fs::rename(&tmp, path).or_else(|_| {
        fs::copy(&tmp, path)?;
        let _ = fs::remove_file(&tmp);
        Ok::<(), std::io::Error>(())
    });
    Ok(())
}

/// Load settings from disk, migrating defaults and merging `%AppData%\STORM\ecosystem_profile.json` if enabled.
pub fn load_settings(paths: &StoragePaths) -> AppSettings {
    let path = paths.settings_path();
    let mut s = if let Ok(raw) = fs::read_to_string(&path) {
        serde_json::from_str::<AppSettings>(&raw).unwrap_or_default()
    } else {
        AppSettings::default()
    };

    if !is_valid_storm_id(&s.storm_id) {
        s.storm_id = generate_storm_id();
    }
    if s.relay_owner_token.trim().is_empty() {
        s.relay_owner_token = generate_owner_token();
    }
    if s.download_dir.trim().is_empty() {
        s.download_dir = paths.downloads_dir.to_string_lossy().to_string();
    }
    if s.audit_logs.len() > MAX_AUDIT_LOGS {
        s.audit_logs.truncate(MAX_AUDIT_LOGS);
    }

    if s.sync_ecosystem_profile {
        apply_ecosystem_profile_into(&mut s);
    }

    let _ = save_settings_internal(paths, &s, false);
    s
}

pub fn save_settings(paths: &StoragePaths, settings: &AppSettings) -> Result<()> {
    save_settings_internal(paths, settings, settings.sync_ecosystem_profile)
}

fn save_settings_internal(paths: &StoragePaths, settings: &AppSettings, sync_eco: bool) -> Result<()> {
    let _g = SETTINGS_LOCK.get_or_init(|| Mutex::new(())).lock().unwrap_or_else(|e| e.into_inner());
    let mut clean = settings.clone();
    if clean.audit_logs.len() > MAX_AUDIT_LOGS {
        clean.audit_logs.truncate(MAX_AUDIT_LOGS);
    }
    let bytes = serde_json::to_vec_pretty(&clean)?;
    atomic_write(&paths.settings_path(), &bytes)?;
    if sync_eco {
        let _ = write_ecosystem_profile(&clean);
    }
    Ok(())
}

/// Non-destructive merge read of `%AppData%\STORM\ecosystem_profile.json`.
pub fn apply_ecosystem_profile_into(s: &mut AppSettings) {
    let Some(p) = ecosystem_profile_path() else { return; };
    let Ok(raw) = fs::read_to_string(p) else { return; };
    let Ok(v) = serde_json::from_str::<Value>(&raw) else { return; };
    if let Some(t) = v.get("theme").and_then(|x| x.as_str()) {
        s.theme = css_key_to_canonical_theme(t).to_string();
    }
    if let Some(a) = v.get("accent").and_then(|x| x.as_str()) {
        if a.starts_with('#') && a.len() == 7 {
            s.accent = a.to_ascii_uppercase();
        }
    }
    if let Some(f) = v.get("font").and_then(|x| x.as_str()) {
        if !f.trim().is_empty() {
            s.font = f.trim().to_string();
        }
    }
    if let Some(l) = v.get("language").and_then(|x| x.as_str()) {
        s.language = normalize_language_code(l).to_string();
    }
    if let Some(sc) = v.get("scale").and_then(|x| x.as_str()) {
        if !sc.trim().is_empty() {
            s.ui_scale = sc.trim().to_string();
        }
    }
    if let Some(rm) = v.get("reduced_motion").and_then(|x| x.as_bool()) {
        s.reduced_motion = rm;
    }
}

/// Non-destructive atomic write to `%AppData%\STORM\ecosystem_profile.json` preserving sibling keys.
pub fn write_ecosystem_profile(s: &AppSettings) -> Result<()> {
    let Some(p) = ecosystem_profile_path() else { return Ok(()); };
    let mut obj = fs::read_to_string(&p)
        .ok()
        .and_then(|r| serde_json::from_str::<serde_json::Map<String, Value>>(&r).ok())
        .unwrap_or_default();

    obj.insert("theme".into(), json!(canonical_theme_to_css_key(&s.theme)));
    obj.insert("accent".into(), json!(s.accent.to_ascii_uppercase()));
    obj.insert("font".into(), json!(s.font));
    obj.insert("language".into(), json!(s.language));
    obj.insert("scale".into(), json!(s.ui_scale));
    obj.insert("reduced_motion".into(), json!(s.reduced_motion));
    obj.insert("updated_by".into(), json!("STORM CONNECT"));
    obj.insert("updated_at".into(), json!(Utc::now().to_rfc3339()));

    let bytes = serde_json::to_vec_pretty(&Value::Object(obj))?;
    atomic_write(&p, &bytes)
}

/// Export sanitized `storm.connect.backup/1` JSON (stripping DPAPI blobs & password hashes).
pub fn export_backup_json(s: &AppSettings) -> Result<String> {
    let mut sanitized_book = s.address_book.clone();
    for entry in &mut sanitized_book {
        entry.saved_password_protected_b64.clear();
    }
    let payload = json!({
        "schema": "storm.connect.backup/1",
        "exported_at": Utc::now().to_rfc3339(),
        "app_version": env!("CARGO_PKG_VERSION"),
        "settings": {
            "device_name": s.device_name,
            "relay_url": s.relay_url,
            "direct_port": s.direct_port,
            "udp_port": s.udp_port,
            "use_relay_fallback": s.use_relay_fallback,
            "enable_lan_discovery": s.enable_lan_discovery,
            "allow_pin_consent": s.allow_pin_consent,
            "default_permissions": s.default_permissions,
            "theme": s.theme,
            "accent": s.accent,
            "font": s.font,
            "language": s.language,
            "ui_scale": s.ui_scale,
            "reduced_motion": s.reduced_motion,
            "close_to_tray": s.close_to_tray,
            "sync_ecosystem_profile": s.sync_ecosystem_profile,
            "video_quality": s.video_quality,
            "video_fps": s.video_fps,
            "low_ram_mode": s.low_ram_mode,
        },
        "address_book": sanitized_book,
        "audit_logs": s.audit_logs,
    });
    Ok(serde_json::to_string_pretty(&payload)?)
}

/// Import `storm.connect.backup/1` JSON safely without overwriting StormId or auth hashes.
pub fn import_backup_json(
    s: &mut AppSettings,
    raw_json: &str,
    import_address_book: bool,
    import_audit_logs: bool,
) -> Result<()> {
    let v: Value = serde_json::from_str(raw_json)?;
    if let Some(cfg) = v.get("settings") {
        if let Some(x) = cfg.get("device_name").and_then(|x| x.as_str()) { s.device_name = x.to_string(); }
        if let Some(x) = cfg.get("relay_url").and_then(|x| x.as_str()) { s.relay_url = x.to_string(); }
        if let Some(x) = cfg.get("direct_port").and_then(|x| x.as_u64()) { s.direct_port = x.clamp(1024, 65535) as u16; }
        if let Some(x) = cfg.get("theme").and_then(|x| x.as_str()) { s.theme = css_key_to_canonical_theme(x).to_string(); }
        if let Some(x) = cfg.get("accent").and_then(|x| x.as_str()) { if x.starts_with('#') { s.accent = x.to_ascii_uppercase(); } }
        if let Some(x) = cfg.get("font").and_then(|x| x.as_str()) { s.font = x.to_string(); }
        if let Some(x) = cfg.get("language").and_then(|x| x.as_str()) { s.language = normalize_language_code(x).to_string(); }
        if let Some(x) = cfg.get("ui_scale").and_then(|x| x.as_str()) { s.ui_scale = x.to_string(); }
        if let Some(x) = cfg.get("reduced_motion").and_then(|x| x.as_bool()) { s.reduced_motion = x; }
        if let Some(x) = cfg.get("close_to_tray").and_then(|x| x.as_bool()) { s.close_to_tray = x; }
        if let Some(x) = cfg.get("sync_ecosystem_profile").and_then(|x| x.as_bool()) { s.sync_ecosystem_profile = x; }
        if let Some(x) = cfg.get("video_quality").and_then(|x| x.as_u64()) { s.video_quality = x.clamp(25, 95) as u8; }
        if let Some(x) = cfg.get("video_fps").and_then(|x| x.as_u64()) { s.video_fps = x.clamp(5, 60) as u8; }
        if let Some(x) = cfg.get("low_ram_mode").and_then(|x| x.as_bool()) { s.low_ram_mode = x; }
    }
    if import_address_book {
        if let Some(arr) = v.get("address_book") {
            if let Ok(mut list) = serde_json::from_value::<Vec<crate::models::AddressBookEntry>>(arr.clone()) {
                for e in &mut list {
                    e.saved_password_protected_b64.clear();
                }
                s.address_book = list;
            }
        }
    }
    if import_audit_logs {
        if let Some(arr) = v.get("audit_logs") {
            if let Ok(mut list) = serde_json::from_value::<Vec<AuditLogEntry>>(arr.clone()) {
                list.truncate(MAX_AUDIT_LOGS);
                s.audit_logs = list;
            }
        }
    }
    Ok(())
}

pub fn append_audit_log(s: &mut AppSettings, direction: &str, peer: &str, mode: &str, result: &str, details: &str) {
    s.audit_logs.insert(
        0,
        AuditLogEntry {
            timestamp_utc: Utc::now().to_rfc3339(),
            direction: direction.to_string(),
            peer: peer.to_string(),
            mode: mode.to_string(),
            result: result.to_string(),
            details: details.to_string(),
        },
    );
    if s.audit_logs.len() > MAX_AUDIT_LOGS {
        s.audit_logs.truncate(MAX_AUDIT_LOGS);
    }
}

/// Append a line to `session.log` rotating cleanly to `session.log.1` when >64 KiB.
pub fn log_session_line(paths: &StoragePaths, line: &str) {
    let _g = LOG_LOCK.get_or_init(|| Mutex::new(())).lock().unwrap_or_else(|e| e.into_inner());
    let p = paths.log_path();
    if let Ok(meta) = fs::metadata(&p) {
        if meta.len() >= MAX_LOG_BYTES {
            let rot = paths.data_dir.join("session.log.1");
            let _ = fs::remove_file(&rot);
            let _ = fs::rename(&p, &rot);
        }
    }
    if let Ok(mut f) = fs::OpenOptions::new().create(true).append(true).open(&p) {
        let _ = writeln!(f, "[{}] {}", Utc::now().to_rfc3339(), line);
    }
}

/// Protect a secret string using Windows DPAPI (`CryptProtectData`); no-op empty on non-Windows.
#[cfg(target_os = "windows")]
pub fn dpapi_protect(plain: &str) -> String {
    use base64::engine::general_purpose::STANDARD as B64;
    use base64::Engine;
    use std::ptr;
    use windows_sys::Win32::Foundation::LocalFree;
    use windows_sys::Win32::Security::Cryptography::{CryptProtectData, CRYPT_INTEGER_BLOB};

    if plain.is_empty() {
        return String::new();
    }
    let bytes = plain.as_bytes();
    let in_blob = CRYPT_INTEGER_BLOB {
        cbData: bytes.len() as u32,
        pbData: bytes.as_ptr() as *mut u8,
    };
    let mut out_blob = CRYPT_INTEGER_BLOB {
        cbData: 0,
        pbData: ptr::null_mut(),
    };
    let ok = unsafe {
        CryptProtectData(
            &in_blob,
            ptr::null(),
            ptr::null(),
            ptr::null_mut(),
            ptr::null(),
            0x1, // CRYPTPROTECT_UI_FORBIDDEN
            &mut out_blob,
        )
    };
    if ok != 0 && !out_blob.pbData.is_null() && out_blob.cbData > 0 {
        let slice = unsafe { std::slice::from_raw_parts(out_blob.pbData, out_blob.cbData as usize) };
        let encoded = B64.encode(slice);
        unsafe { LocalFree(out_blob.pbData as *mut _); }
        encoded
    } else {
        String::new()
    }
}

#[cfg(not(target_os = "windows"))]
pub fn dpapi_protect(_plain: &str) -> String {
    String::new()
}

#[cfg(target_os = "windows")]
pub fn dpapi_unprotect(b64: &str) -> Option<String> {
    use base64::engine::general_purpose::STANDARD as B64;
    use base64::Engine;
    use std::ptr;
    use windows_sys::Win32::Foundation::LocalFree;
    use windows_sys::Win32::Security::Cryptography::{CryptUnprotectData, CRYPT_INTEGER_BLOB};

    if b64.trim().is_empty() {
        return None;
    }
    let raw = B64.decode(b64.trim()).ok()?;
    let in_blob = CRYPT_INTEGER_BLOB {
        cbData: raw.len() as u32,
        pbData: raw.as_ptr() as *mut u8,
    };
    let mut out_blob = CRYPT_INTEGER_BLOB {
        cbData: 0,
        pbData: ptr::null_mut(),
    };
    let ok = unsafe {
        CryptUnprotectData(
            &in_blob,
            ptr::null_mut(),
            ptr::null(),
            ptr::null_mut(),
            ptr::null(),
            0x1,
            &mut out_blob,
        )
    };
    if ok != 0 && !out_blob.pbData.is_null() && out_blob.cbData > 0 {
        let slice = unsafe { std::slice::from_raw_parts(out_blob.pbData, out_blob.cbData as usize) };
        let s = String::from_utf8(slice.to_vec()).ok();
        unsafe { LocalFree(out_blob.pbData as *mut _); }
        s
    } else {
        None
    }
}

#[cfg(not(target_os = "windows"))]
pub fn dpapi_unprotect(_b64: &str) -> Option<String> {
    None
}
