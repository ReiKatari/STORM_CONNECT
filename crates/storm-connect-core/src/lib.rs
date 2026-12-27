pub mod client_session;
pub mod controller;
pub mod embedded_fonts;
pub mod file_handler;
#[cfg(target_os = "windows")]
pub mod host_windows;
pub mod models;
pub mod storage;
pub mod updater;
pub mod web;

#[cfg(target_os = "android")]
pub mod android_jni;

pub fn version() -> &'static str {
    env!("CARGO_PKG_VERSION")
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn offline_woff2_fonts_embedded_and_valid() {
        let samples = [
            "/fonts/inter_0.woff2",
            "/fonts/geist_0.woff2",
            "/fonts/jakarta_0.woff2",
            "/fonts/manrope_0.woff2",
            "/fonts/outfit_0.woff2",
            "/fonts/montserrat_0.woff2",
            "/fonts/rubik_0.woff2",
            "/fonts/rajdhani_0.woff2",
            "/fonts/jetbrains_0.woff2",
        ];
        for s in samples {
            let b = embedded_fonts::get_font(s).expect("font bytes");
            assert!(b.len() > 1000 && &b[..4] == b"wOF2", "Invalid WOFF2 for {s}");
        }
    }

    #[test]
    fn updater_semver_and_https_allowlist() {
        assert!(updater::is_newer_version("2.0.1", "2.0.0"));
        assert!(updater::is_newer_version("v2.1.0", "2.0.0"));
        assert!(!updater::is_newer_version("2.0.0", "2.0.0"));
        assert!(!updater::is_newer_version("1.5.0", "2.0.0"));

        assert!(updater::is_allowed_download_url("https://stormgamesworld.ru/releases/a.exe"));
        assert!(updater::is_allowed_download_url("https://github.com/ReiKatari/STORM_CONNECT/releases/download/2.0.0/a.exe"));
        assert!(!updater::is_allowed_download_url("http://stormgamesworld.ru/releases/a.exe"));
        assert!(!updater::is_allowed_download_url("https://evil.example.com/a.exe"));
    }

    #[test]
    fn backup_export_strips_secrets_and_roundtrips() {
        let mut s = models::AppSettings::default();
        s.device_name = "TEST-RIG".into();
        s.theme = "CYBERPUNK".into();
        s.accent = "#06B6D4".into();
        s.unattended_password_hash = "TOP_SECRET_HASH".into();
        s.address_book.push(models::AddressBookEntry {
            name: "Office".into(),
            storm_id: "123456789".into(),
            saved_password_protected_b64: "DPAPI_SECRET_BLOB".into(),
            ..Default::default()
        });

        let json = storage::export_backup_json(&s).unwrap();
        assert!(!json.contains("TOP_SECRET_HASH"));
        assert!(!json.contains("DPAPI_SECRET_BLOB"));
        assert!(json.contains("storm.connect.backup/1"));

        let mut s2 = models::AppSettings::default();
        let orig_id = s2.storm_id.clone();
        storage::import_backup_json(&mut s2, &json, true, false).unwrap();
        assert_eq!(s2.storm_id, orig_id); // StormId never overwritten by backup
        assert_eq!(s2.device_name, "TEST-RIG");
        assert_eq!(s2.theme, "CYBERPUNK");
        assert_eq!(s2.address_book.len(), 1);
        assert!(s2.address_book[0].saved_password_protected_b64.is_empty());
    }

    #[test]
    fn language_and_theme_canonical_normalization() {
        assert_eq!(storage::normalize_language_code("pt_BR"), "pt-BR");
        assert_eq!(storage::normalize_language_code("ru-RU"), "ru");
        assert_eq!(storage::normalize_language_code("auto"), "auto");
        assert_eq!(storage::canonical_theme_to_css_key("WARHAMMER 40K"), "warhammer");
        assert_eq!(storage::css_key_to_canonical_theme("warhammer"), "WARHAMMER 40K");
    }

    #[cfg(target_os = "windows")]
    #[test]
    fn dpapi_roundtrip_on_windows() {
        let enc = storage::dpapi_protect("StormDPAPITest!2026");
        assert!(!enc.is_empty());
        assert_ne!(enc, "StormDPAPITest!2026");
        let dec = storage::dpapi_unprotect(&enc).unwrap();
        assert_eq!(dec, "StormDPAPITest!2026");
    }

    #[tokio::test]
    async fn web_root_does_not_leak_session_cookie_without_token() {
        let (ev_tx, _) = tokio::sync::broadcast::channel::<String>(16);
        let (vw_tx, _) = tokio::sync::broadcast::channel::<Vec<u8>>(16);
        let (port, token, _ws) = web::start_local_server(&tokio::runtime::Handle::current(), ev_tx, vw_tx);
        let client = reqwest::Client::new();

        // 1. Unauthenticated GET / MUST NOT receive Set-Cookie
        let r_unauth = client.get(format!("http://127.0.0.1:{port}/")).send().await.unwrap();
        assert!(r_unauth.status().is_success());
        assert!(r_unauth.headers().get("set-cookie").is_none(), "Unauthenticated GET / leaked session cookie!");

        // 2. Unauthenticated GET /api/state MUST return 401
        let r_api = client.get(format!("http://127.0.0.1:{port}/api/state")).send().await.unwrap();
        assert_eq!(r_api.status(), reqwest::StatusCode::UNAUTHORIZED);

        // 3. Authenticated GET /?token=<tok> MUST issue HttpOnly storm_token cookie
        let r_auth = client.get(format!("http://127.0.0.1:{port}/?token={token}")).send().await.unwrap();
        let cookie = r_auth.headers().get("set-cookie").and_then(|v| v.to_str().ok()).unwrap_or("");
        assert!(cookie.contains(&format!("storm_token={token}")));
    }
}
