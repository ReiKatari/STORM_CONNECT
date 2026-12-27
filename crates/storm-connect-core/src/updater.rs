//! Dual-channel auto-updater (SGW + GitHub Releases) with HTTPS allowlist, SHA-256 verification,
//! PE header check, and Windows WinVerifyTrust Authenticode verification.

use std::io::Write;
use std::path::{Path, PathBuf};
use std::time::Duration;

use anyhow::{bail, Result};
use chrono::Utc;
use futures_util::StreamExt;
use serde_json::Value;
use sha2::{Digest, Sha256};

use crate::models::UpdateInfo;

const SGW_LATEST_URL: &str = "https://stormgamesworld.ru/api/programs/releases?repo=STORM_CONNECT&latest=1";
const GITHUB_LATEST_URL: &str = "https://api.github.com/repos/ReiKatari/STORM_CONNECT/releases/latest";

const ALLOWED_DOWNLOAD_HOSTS: &[&str] = &[
    "stormgamesworld.ru",
    "github.com",
    "objects.githubusercontent.com",
    "release-assets.githubusercontent.com",
];

pub fn current_version() -> &'static str {
    env!("CARGO_PKG_VERSION")
}

pub fn normalize_semver(raw: &str) -> Option<(u32, u32, u32)> {
    let cleaned = raw.trim().trim_start_matches(['v', 'V']);
    let core = cleaned.split(['-', '+', ' ']).next().unwrap_or(cleaned).trim();
    let mut parts = core.split('.').filter(|s| !s.is_empty());
    let major = parts.next()?.parse::<u32>().ok()?;
    let minor = parts.next().and_then(|s| s.parse::<u32>().ok()).unwrap_or(0);
    let patch = parts.next().and_then(|s| s.parse::<u32>().ok()).unwrap_or(0);
    Some((major, minor, patch))
}

pub fn is_newer_version(remote: &str, current: &str) -> bool {
    match (normalize_semver(remote), normalize_semver(current)) {
        (Some(r), Some(c)) => r > c,
        _ => false,
    }
}

pub fn is_allowed_download_url(raw_url: &str) -> bool {
    let Ok(u) = url::Url::parse(raw_url.trim()) else {
        return false;
    };
    if u.scheme() != "https" {
        return false;
    }
    let Some(host) = u.host_str() else {
        return false;
    };
    let low = host.to_ascii_lowercase();
    ALLOWED_DOWNLOAD_HOSTS
        .iter()
        .any(|allowed| low == *allowed || low.ends_with(&format!(".{allowed}")))
}

fn find_platform_asset(assets: &[Value], android: bool) -> (String, String, u64, String) {
    let mut fallback = (String::new(), String::new(), 0u64, String::new());
    for a in assets {
        let name = a.get("name").or_else(|| a.get("fileName")).and_then(|v| v.as_str()).unwrap_or("").to_string();
        let url = a
            .get("browser_download_url")
            .or_else(|| a.get("download_url"))
            .or_else(|| a.get("url"))
            .and_then(|v| v.as_str())
            .unwrap_or("")
            .to_string();
        let size = a
            .get("size")
            .or_else(|| a.get("sizeBytes"))
            .and_then(|v| v.as_u64())
            .unwrap_or(0);
        let sha = a
            .get("sha256")
            .or_else(|| a.get("digest"))
            .and_then(|v| v.as_str())
            .unwrap_or("")
            .trim()
            .trim_start_matches("sha256:")
            .to_ascii_uppercase();
        if name.is_empty() || url.is_empty() {
            continue;
        }
        let lower = name.to_ascii_lowercase();
        if android {
            if lower.ends_with(".apk") {
                return (name, url, size, sha);
            }
        } else {
            if lower.ends_with("_setup.exe") || lower.ends_with("setup.exe") {
                return (name, url, size, sha);
            }
            if fallback.0.is_empty() && lower.ends_with(".exe") {
                fallback = (name, url, size, sha);
            }
        }
    }
    fallback
}

fn parse_release_json(json: &Value, source: &str, android: bool) -> Option<UpdateInfo> {
    let rel = json.get("release").unwrap_or(json);
    let tag = rel
        .get("tag_name")
        .or_else(|| rel.get("version"))
        .and_then(|v| v.as_str())
        .unwrap_or("")
        .trim()
        .trim_start_matches(['v', 'V'])
        .to_string();
    if tag.is_empty() {
        return None;
    }
    let current = current_version().to_string();
    let has_update = is_newer_version(&tag, &current);
    let title = rel
        .get("name")
        .or_else(|| rel.get("title"))
        .and_then(|v| v.as_str())
        .map(|s| s.to_string())
        .unwrap_or_else(|| format!("STORM CONNECT {tag}"));
    let notes = rel
        .get("body")
        .or_else(|| rel.get("notes"))
        .and_then(|v| v.as_str())
        .unwrap_or("")
        .to_string();
    let published_at = rel
        .get("published_at")
        .or_else(|| rel.get("createdAt"))
        .and_then(|v| v.as_str())
        .unwrap_or("")
        .to_string();
    let default_url = if source == "github" {
        format!("https://github.com/ReiKatari/STORM_CONNECT/releases/tag/{tag}")
    } else {
        "https://stormgamesworld.ru/programs/STORM_CONNECT?tab=releases".to_string()
    };
    let release_url = rel
        .get("html_url")
        .and_then(|v| v.as_str())
        .filter(|s| s.starts_with("https://"))
        .map(|s| s.to_string())
        .unwrap_or(default_url);
    let assets = rel.get("assets").and_then(|v| v.as_array()).map(|v| v.as_slice()).unwrap_or(&[]);
    let (asset_name, download_url, asset_size, sha256_expected) = find_platform_asset(assets, android);

    Some(UpdateInfo {
        current_version: current,
        latest_version: tag,
        has_update,
        title,
        notes,
        download_url,
        source: source.to_string(),
        asset_name,
        asset_size,
        sha256_expected,
        release_url,
        checked_at: Utc::now().to_rfc3339(),
        published_at,
    })
}

pub async fn check_for_updates(client: &reqwest::Client, android: bool) -> Result<UpdateInfo> {
    let endpoints = [
        ("stormgamesworld", SGW_LATEST_URL),
        ("github", GITHUB_LATEST_URL),
    ];
    let mut best: Option<UpdateInfo> = None;
    for (src, url) in endpoints {
        let Ok(resp) = client
            .get(url)
            .header("User-Agent", format!("STORM-CONNECT/{}", current_version()))
            .timeout(Duration::from_secs(10))
            .send()
            .await
        else {
            continue;
        };
        if !resp.status().is_success() {
            continue;
        }
        let Ok(json) = resp.json::<Value>().await else {
            continue;
        };
        if let Some(info) = parse_release_json(&json, src, android) {
            let replace = match &best {
                None => true,
                Some(prev) => is_newer_version(&info.latest_version, &prev.latest_version)
                    || (prev.download_url.is_empty() && !info.download_url.is_empty()),
            };
            if replace {
                best = Some(info);
            }
        }
    }
    best.ok_or_else(|| anyhow::anyhow!("Unable to reach SGW or GitHub release API"))
}

pub async fn download_and_verify_update<F>(
    client: &reqwest::Client,
    info: &UpdateInfo,
    dest_dir: &Path,
    mut on_progress: F,
) -> Result<PathBuf>
where
    F: FnMut(u64, u64, f64, &str),
{
    if !is_allowed_download_url(&info.download_url) {
        bail!("Rejected untrusted update download URL: {}", info.download_url);
    }
    let fname = storm_connect_protocol::sanitize_file_name(&info.asset_name);
    let _ = std::fs::create_dir_all(dest_dir);
    let dest = dest_dir.join(&fname);
    let tmp = dest.with_extension("part");

    on_progress(0, info.asset_size, 0.0, "downloading");
    let resp = client
        .get(&info.download_url)
        .header("User-Agent", format!("STORM-CONNECT/{}", current_version()))
        .timeout(Duration::from_secs(300))
        .send()
        .await?;
    if !resp.status().is_success() {
        bail!("Update download failed with HTTP {}", resp.status());
    }
    let total = resp.content_length().unwrap_or(info.asset_size);
    let mut file = std::fs::File::create(&tmp)?;
    let mut hasher = Sha256::new();
    let mut downloaded = 0u64;
    let mut stream = resp.bytes_stream();
    while let Some(chunk_res) = stream.next().await {
        let chunk = chunk_res?;
        file.write_all(&chunk)?;
        hasher.update(&chunk);
        downloaded += chunk.len() as u64;
        let pct = if total > 0 {
            ((downloaded as f64 / total as f64) * 100.0).min(100.0)
        } else {
            0.0
        };
        on_progress(downloaded, total, pct, "downloading");
    }
    file.flush()?;
    drop(file);

    on_progress(downloaded, total, 100.0, "verifying");
    let actual_sha = format!("{:X}", hasher.finalize());
    if !info.sha256_expected.is_empty() && !actual_sha.eq_ignore_ascii_case(&info.sha256_expected) {
        let _ = std::fs::remove_file(&tmp);
        bail!("Update SHA-256 mismatch: expected {}, got {}", info.sha256_expected, actual_sha);
    }

    if fname.to_ascii_lowercase().ends_with(".exe") {
        let head = std::fs::read(&tmp)?;
        if head.len() < 2 || &head[0..2] != b"MZ" {
            let _ = std::fs::remove_file(&tmp);
            bail!("Downloaded Windows installer is not a valid PE executable");
        }
        #[cfg(target_os = "windows")]
        if !verify_windows_authenticode(&tmp) {
            let _ = std::fs::remove_file(&tmp);
            bail!("Windows Authenticode WinVerifyTrust check failed for installer");
        }
    }

    let _ = std::fs::remove_file(&dest);
    std::fs::rename(&tmp, &dest)?;
    on_progress(downloaded, total, 100.0, "ready");
    Ok(dest)
}

#[cfg(target_os = "windows")]
pub fn verify_windows_authenticode(path: &Path) -> bool {
    use std::ffi::OsStr;
    use std::os::windows::ffi::OsStrExt;
    use std::ptr;
    use windows_sys::core::GUID;
    use windows_sys::Win32::Security::WinTrust::{
        WinVerifyTrust, WINTRUST_ACTION_GENERIC_VERIFY_V2, WINTRUST_DATA, WINTRUST_DATA_0,
        WINTRUST_FILE_INFO, WTD_CHOICE_FILE, WTD_REVOKE_NONE, WTD_STATEACTION_CLOSE,
        WTD_STATEACTION_VERIFY, WTD_UI_NONE,
    };

    let wide: Vec<u16> = OsStr::new(path).encode_wide().chain(std::iter::once(0)).collect();
    let mut file_info = WINTRUST_FILE_INFO {
        cbStruct: std::mem::size_of::<WINTRUST_FILE_INFO>() as u32,
        pcwszFilePath: wide.as_ptr(),
        hFile: ptr::null_mut(),
        pgKnownSubject: ptr::null_mut(),
    };
    let mut data: WINTRUST_DATA = unsafe { std::mem::zeroed() };
    data.cbStruct = std::mem::size_of::<WINTRUST_DATA>() as u32;
    data.dwUIChoice = WTD_UI_NONE;
    data.fdwRevocationChecks = WTD_REVOKE_NONE;
    data.dwUnionChoice = WTD_CHOICE_FILE;
    data.Anonymous = WINTRUST_DATA_0 { pFile: &mut file_info };
    data.dwStateAction = WTD_STATEACTION_VERIFY;

    let mut action: GUID = WINTRUST_ACTION_GENERIC_VERIFY_V2;
    let status = unsafe { WinVerifyTrust(ptr::null_mut(), &mut action, &mut data as *mut _ as *mut _) };
    data.dwStateAction = WTD_STATEACTION_CLOSE;
    unsafe { WinVerifyTrust(ptr::null_mut(), &mut action, &mut data as *mut _ as *mut _) };
    status == 0
}
