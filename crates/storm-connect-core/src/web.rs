//! Local Axum HTTP + SSE + Binary Viewer WebSocket server powering both Windows WebView2 and Android WebView.
//! Enforces ephemeral per-session token auth, localhost Host/Origin validation, and strict CSP.

use std::convert::Infallible;
use std::net::SocketAddr;
use std::path::PathBuf;
use std::sync::{Arc, Mutex};
use std::time::Duration;

use axum::extract::ws::{Message, WebSocket, WebSocketUpgrade};
use axum::extract::{Path, Query, Request, State};
use axum::http::header::{CACHE_CONTROL, CONTENT_TYPE, COOKIE, HOST, ORIGIN, SET_COOKIE};
use axum::http::{HeaderValue, StatusCode};
use axum::middleware::{self, Next};
use axum::response::sse::{Event, KeepAlive, Sse};
use axum::response::{IntoResponse, Response};
use axum::routing::{get, post};
use axum::{Json, Router};
use futures_util::{SinkExt, StreamExt};
use rand::Rng;
use serde::Deserialize;
use serde_json::{json, Value};
use tokio::sync::broadcast;

use storm_connect_protocol::{
    FileOperationRequestPayload, KeyboardInputEvent, MouseInputEvent, SessionPermissions,
    SystemActionKind,
};

use crate::controller::AppController;
use crate::embedded_fonts;
use crate::file_handler::{execute_file_operation, list_directory};

const UI_INDEX_HTML: &str = include_str!("../../../ui/index.html");
const UI_STYLES_CSS: &str = include_str!("../../../ui/styles.css");
const UI_I18N_JS: &str = include_str!("../../../ui/i18n.js");
const UI_UNIFORM_GRID_JS: &str = include_str!("../../../ui/storm_uniform_icon_grid.js");
const UI_GUIDE_JS: &str = include_str!("../../../ui/guide.js");
const UI_APP_JS: &str = include_str!("../../../ui/app.js");
const ICON_PNG_BYTES: &[u8] = include_bytes!("../../../Assets/app_icon.png");

const INDEX_CSP: &str = "default-src 'self'; script-src 'self' 'unsafe-inline'; style-src 'self' 'unsafe-inline'; img-src 'self' data: blob:; media-src 'self' data: blob:; font-src 'self' data:; connect-src 'self' ws://127.0.0.1:* ws://localhost:*; object-src 'none'; base-uri 'none'; frame-ancestors 'none';";

#[derive(Clone)]
pub struct WebServerState {
    pub ctrl: Arc<Mutex<Option<AppController>>>,
    pub events_tx: broadcast::Sender<String>,
    pub viewer_tx: broadcast::Sender<Vec<u8>>,
    pub token: String,
}

impl WebServerState {
    fn get_ctrl(&self) -> Option<AppController> {
        self.ctrl.lock().ok().and_then(|g| g.clone())
    }
}

pub fn generate_session_token() -> String {
    let mut b = [0u8; 24];
    rand::rng().fill(&mut b);
    b.iter().map(|x| format!("{x:02x}")).collect()
}

fn is_localhost_authority(val: &str) -> bool {
    let low = val.trim().to_ascii_lowercase();
    let stripped = low
        .strip_prefix("http://")
        .or_else(|| low.strip_prefix("https://"))
        .unwrap_or(&low);
    let host = stripped.split('/').next().unwrap_or("");
    let host_only = host.split(':').next().unwrap_or("");
    matches!(host_only, "127.0.0.1" | "localhost")
}

fn token_matches(req: &Request, expected: &str) -> bool {
    if let Some(h) = req.headers().get("x-storm-token").and_then(|v| v.to_str().ok()) {
        if h.trim() == expected {
            return true;
        }
    }
    if let Some(c) = req.headers().get(COOKIE).and_then(|v| v.to_str().ok()) {
        for part in c.split(';') {
            if let Some(v) = part.trim().strip_prefix("storm_token=") {
                if v.trim() == expected {
                    return true;
                }
            }
        }
    }
    if let Some(q) = req.uri().query() {
        for pair in q.split('&') {
            if let Some(v) = pair.strip_prefix("token=") {
                if v == expected {
                    return true;
                }
            }
        }
    }
    false
}

async fn security_middleware(
    State(st): State<WebServerState>,
    req: Request,
    next: Next,
) -> Response {
    if let Some(host) = req.headers().get(HOST).and_then(|v| v.to_str().ok()) {
        if !is_localhost_authority(host) {
            return (StatusCode::FORBIDDEN, "Forbidden host").into_response();
        }
    }
    if let Some(origin) = req.headers().get(ORIGIN).and_then(|v| v.to_str().ok()) {
        if origin != "null" && !is_localhost_authority(origin) {
            return (StatusCode::FORBIDDEN, "Forbidden origin").into_response();
        }
    }

    let path = req.uri().path();
    let needs_auth = path.starts_with("/api/") || path.starts_with("/ws/");
    if needs_auth && !token_matches(&req, &st.token) {
        return (StatusCode::UNAUTHORIZED, "Unauthorized").into_response();
    }
    next.run(req).await
}

#[derive(Deserialize)]
struct IndexQuery {
    #[serde(default)]
    token: String,
}

async fn index_handler(State(st): State<WebServerState>, Query(q): Query<IndexQuery>) -> Response {
    let mut resp = Response::new(axum::body::Body::from(UI_INDEX_HTML));
    let headers = resp.headers_mut();
    headers.insert(CONTENT_TYPE, HeaderValue::from_static("text/html; charset=utf-8"));
    headers.insert(CACHE_CONTROL, HeaderValue::from_static("no-store"));
    if let Ok(csp) = HeaderValue::from_str(INDEX_CSP) {
        headers.insert("content-security-policy", csp);
    }
    if !st.token.is_empty() && q.token == st.token {
        if let Ok(cookie) = HeaderValue::from_str(&format!(
            "storm_token={}; HttpOnly; SameSite=Strict; Path=/",
            st.token
        )) {
            headers.insert(SET_COOKIE, cookie);
        }
    }
    resp
}

async fn static_css() -> impl IntoResponse {
    ([(CONTENT_TYPE, "text/css; charset=utf-8"), (CACHE_CONTROL, "no-store")], UI_STYLES_CSS)
}

async fn static_fonts_css() -> impl IntoResponse {
    ([(CONTENT_TYPE, "text/css; charset=utf-8"), (CACHE_CONTROL, "public, max-age=3600")], embedded_fonts::UI_FONTS_CSS)
}

async fn static_i18n_js() -> impl IntoResponse {
    ([(CONTENT_TYPE, "application/javascript; charset=utf-8"), (CACHE_CONTROL, "no-store")], UI_I18N_JS)
}

async fn static_grid_js() -> impl IntoResponse {
    ([(CONTENT_TYPE, "application/javascript; charset=utf-8"), (CACHE_CONTROL, "no-store")], UI_UNIFORM_GRID_JS)
}

async fn static_guide_js() -> impl IntoResponse {
    ([(CONTENT_TYPE, "application/javascript; charset=utf-8"), (CACHE_CONTROL, "no-store")], UI_GUIDE_JS)
}

async fn static_app_js() -> impl IntoResponse {
    ([(CONTENT_TYPE, "application/javascript; charset=utf-8"), (CACHE_CONTROL, "no-store")], UI_APP_JS)
}

async fn static_icon() -> impl IntoResponse {
    ([(CONTENT_TYPE, "image/png"), (CACHE_CONTROL, "public, max-age=3600")], ICON_PNG_BYTES)
}

async fn static_font_handler(Path(name): Path<String>) -> Response {
    let key = format!("/fonts/{name}");
    if let Some(bytes) = embedded_fonts::get_font(&key) {
        ([(CONTENT_TYPE, "font/woff2"), (CACHE_CONTROL, "public, max-age=86400")], bytes).into_response()
    } else {
        StatusCode::NOT_FOUND.into_response()
    }
}

async fn api_health() -> impl IntoResponse {
    Json(json!({ "ok": true, "service": "STORM CONNECT", "version": env!("CARGO_PKG_VERSION") }))
}

async fn api_state(State(st): State<WebServerState>) -> impl IntoResponse {
    let Some(c) = st.get_ctrl() else {
        return (StatusCode::SERVICE_UNAVAILABLE, Json(json!({ "error": "initializing" }))).into_response();
    };
    Json(c.full_state_json()).into_response()
}

async fn api_events_sse(
    State(st): State<WebServerState>,
) -> Sse<impl futures_util::Stream<Item = Result<Event, Infallible>>> {
    let rx = st.events_tx.subscribe();
    let stream = futures_util::stream::unfold(rx, |mut rx| async move {
        loop {
            match rx.recv().await {
                Ok(msg) => return Some((Ok(Event::default().data(msg)), rx)),
                Err(broadcast::error::RecvError::Lagged(_)) => continue,
                Err(broadcast::error::RecvError::Closed) => return None,
            }
        }
    });
    Sse::new(stream).keep_alive(KeepAlive::new().interval(Duration::from_secs(15)))
}

async fn ws_viewer_handler(
    ws: WebSocketUpgrade,
    State(st): State<WebServerState>,
) -> impl IntoResponse {
    ws.on_upgrade(move |socket| handle_viewer_ws(socket, st))
}

async fn handle_viewer_ws(socket: WebSocket, st: WebServerState) {
    let (mut sink, mut stream) = socket.split();
    let mut rx = st.viewer_tx.subscribe();
    let ctrl_opt = st.get_ctrl();

    let writer = tokio::spawn(async move {
        loop {
            match rx.recv().await {
                Ok(frame) => {
                    if sink.send(Message::Binary(frame.into())).await.is_err() {
                        break;
                    }
                }
                Err(broadcast::error::RecvError::Lagged(_)) => continue,
                Err(broadcast::error::RecvError::Closed) => break,
            }
        }
    });

    // Receive ultra-low-latency input JSON over the same WS (`{t:"m",x,y,b,a,w}` or `{t:"k",vk,sc,up,ex,u}`)
    while let Some(Ok(msg)) = stream.next().await {
        if let Message::Text(txt) = msg {
            if let Some(ref c) = ctrl_opt {
                if let Ok(v) = serde_json::from_str::<Value>(&txt) {
                    match v.get("t").and_then(|x| x.as_str()).unwrap_or("") {
                        "m" => {
                            let ev = MouseInputEvent {
                                norm_x: v.get("x").and_then(|x| x.as_f64()).unwrap_or(0.0),
                                norm_y: v.get("y").and_then(|x| x.as_f64()).unwrap_or(0.0),
                                button: v.get("b").and_then(|x| x.as_u64()).unwrap_or(0) as u8,
                                action: v.get("a").and_then(|x| x.as_u64()).unwrap_or(0) as u8,
                                wheel_delta: v.get("w").and_then(|x| x.as_i64()).unwrap_or(0) as i16,
                            };
                            let _ = c.client.send_mouse(ev).await;
                        }
                        "k" => {
                            let ev = KeyboardInputEvent {
                                vk: v.get("vk").and_then(|x| x.as_u64()).unwrap_or(0) as u16,
                                scan: v.get("sc").and_then(|x| x.as_u64()).unwrap_or(0) as u16,
                                is_up: v.get("up").and_then(|x| x.as_bool()).unwrap_or(false),
                                is_extended: v.get("ex").and_then(|x| x.as_bool()).unwrap_or(false),
                                unicode_char: v.get("u").and_then(|x| x.as_u64()).unwrap_or(0) as u16,
                            };
                            let _ = c.client.send_keyboard(ev).await;
                        }
                        _ => {}
                    }
                }
            }
        } else if matches!(msg, Message::Close(_)) {
            break;
        }
    }
    writer.abort();
}

async fn api_settings_post(State(st): State<WebServerState>, Json(body): Json<Value>) -> impl IntoResponse {
    let Some(c) = st.get_ctrl() else { return StatusCode::SERVICE_UNAVAILABLE.into_response(); };
    match c.update_settings_patch(&body) {
        Ok(_) => Json(json!({ "ok": true })).into_response(),
        Err(e) => (StatusCode::BAD_REQUEST, Json(json!({ "ok": false, "error": e.to_string() }))).into_response(),
    }
}

async fn api_connect(State(st): State<WebServerState>, Json(body): Json<Value>) -> impl IntoResponse {
    let Some(c) = st.get_ctrl() else { return StatusCode::SERVICE_UNAVAILABLE.into_response(); };
    let target = body.get("target").and_then(|x| x.as_str()).unwrap_or("").trim().to_string();
    let pin = body.get("pin_or_password").and_then(|x| x.as_str()).map(|s| s.to_string());
    let unattended = body.get("unattended").and_then(|x| x.as_bool()).unwrap_or(false);
    let entry_id = body.get("entry_id").and_then(|x| x.as_str()).map(|s| s.to_string());
    c.connect_async(target, pin, unattended, entry_id);
    Json(json!({ "ok": true })).into_response()
}

async fn api_disconnect(State(st): State<WebServerState>) -> impl IntoResponse {
    let Some(c) = st.get_ctrl() else { return StatusCode::SERVICE_UNAVAILABLE.into_response(); };
    c.client.disconnect().await;
    c.push_state();
    Json(json!({ "ok": true })).into_response()
}

async fn api_auth_submit(State(st): State<WebServerState>, Json(body): Json<Value>) -> impl IntoResponse {
    let Some(c) = st.get_ctrl() else { return StatusCode::SERVICE_UNAVAILABLE.into_response(); };
    let secret = body.get("secret").and_then(|x| x.as_str()).unwrap_or("");
    let unattended = body.get("unattended").and_then(|x| x.as_bool()).unwrap_or(false);
    let (sid, name) = {
        let s = c.settings.lock().unwrap_or_else(|e| e.into_inner());
        (s.storm_id.clone(), s.device_name.clone())
    };
    match c.client.submit_auth(&sid, &name, secret, unattended).await {
        Ok(_) => Json(json!({ "ok": true })).into_response(),
        Err(e) => (StatusCode::BAD_REQUEST, Json(json!({ "ok": false, "error": e.to_string() }))).into_response(),
    }
}

async fn api_consent_decide(State(st): State<WebServerState>, Json(body): Json<Value>) -> impl IntoResponse {
    let Some(c) = st.get_ctrl() else { return StatusCode::SERVICE_UNAVAILABLE.into_response(); };
    let req_id = body.get("request_id").and_then(|x| x.as_str()).unwrap_or("");
    let accepted = body.get("accepted").and_then(|x| x.as_bool()).unwrap_or(false);
    let perms = body
        .get("permissions")
        .and_then(|p| serde_json::from_value::<SessionPermissions>(p.clone()).ok());
    let ok = c.decide_consent(req_id, accepted, perms);
    Json(json!({ "ok": ok })).into_response()
}

async fn api_host_toggle(State(st): State<WebServerState>, Json(body): Json<Value>) -> impl IntoResponse {
    let Some(c) = st.get_ctrl() else { return StatusCode::SERVICE_UNAVAILABLE.into_response(); };
    let enable = body.get("enable").and_then(|x| x.as_bool()).unwrap_or(true);
    #[cfg(target_os = "windows")]
    {
        if enable {
            c.host_runtime.start(&c.rt);
        } else {
            c.host_runtime.stop();
        }
    }
    let _ = enable;
    c.push_state();
    Json(json!({ "ok": true })).into_response()
}

async fn api_host_regen_pin(State(st): State<WebServerState>) -> impl IntoResponse {
    let Some(c) = st.get_ctrl() else { return StatusCode::SERVICE_UNAVAILABLE.into_response(); };
    #[cfg(target_os = "windows")]
    let pin = c.host_runtime.regenerate_pin();
    #[cfg(not(target_os = "windows"))]
    let pin = String::new();
    c.push_state();
    Json(json!({ "ok": true, "pin": pin })).into_response()
}

async fn api_host_refresh_invite(State(st): State<WebServerState>) -> impl IntoResponse {
    let Some(c) = st.get_ctrl() else { return StatusCode::SERVICE_UNAVAILABLE.into_response(); };
    #[cfg(target_os = "windows")]
    let code = c.host_runtime.refresh_invite_and_nat().await;
    #[cfg(not(target_os = "windows"))]
    let code = String::new();
    c.push_state();
    Json(json!({ "ok": true, "invite_code": code })).into_response()
}

async fn api_viewer_monitor(State(st): State<WebServerState>, Json(body): Json<Value>) -> impl IntoResponse {
    let Some(c) = st.get_ctrl() else { return StatusCode::SERVICE_UNAVAILABLE.into_response(); };
    let idx = body.get("index").and_then(|x| x.as_i64()).unwrap_or(0) as i32;
    let q = body.get("quality").and_then(|x| x.as_i64()).map(|v| v as i32);
    let _ = c.client.select_monitor(idx, q).await;
    c.push_state();
    Json(json!({ "ok": true })).into_response()
}

async fn api_viewer_action(State(st): State<WebServerState>, Json(body): Json<Value>) -> impl IntoResponse {
    let Some(c) = st.get_ctrl() else { return StatusCode::SERVICE_UNAVAILABLE.into_response(); };
    let kind_u8 = body.get("kind").and_then(|x| x.as_u64()).unwrap_or(0) as u8;
    if let Some(kind) = SystemActionKind::from_u8(kind_u8) {
        let _ = c.client.send_system_action(kind).await;
        return Json(json!({ "ok": true })).into_response();
    }
    (StatusCode::BAD_REQUEST, Json(json!({ "ok": false, "error": "unknown action" }))).into_response()
}

async fn api_chat_send(State(st): State<WebServerState>, Json(body): Json<Value>) -> impl IntoResponse {
    let Some(c) = st.get_ctrl() else { return StatusCode::SERVICE_UNAVAILABLE.into_response(); };
    let text = body.get("text").and_then(|x| x.as_str()).unwrap_or("").trim();
    if text.is_empty() {
        return Json(json!({ "ok": false })).into_response();
    }
    let sender = c.settings.lock().map(|s| s.device_name.clone()).unwrap_or_else(|_| "Client".into());
    match c.client.send_chat(&sender, text).await {
        Ok(_) => Json(json!({ "ok": true })).into_response(),
        Err(e) => (StatusCode::BAD_REQUEST, Json(json!({ "ok": false, "error": e.to_string() }))).into_response(),
    }
}

async fn api_clipboard_send(State(st): State<WebServerState>, Json(body): Json<Value>) -> impl IntoResponse {
    let Some(c) = st.get_ctrl() else { return StatusCode::SERVICE_UNAVAILABLE.into_response(); };
    let text = body.get("text").and_then(|x| x.as_str()).unwrap_or("");
    let copy_local = body.get("local").and_then(|x| x.as_bool()).unwrap_or(false);
    if copy_local {
        c.host_bridge.set_clipboard(text.to_string());
    } else {
        let _ = c.client.send_clipboard(text).await;
    }
    Json(json!({ "ok": true })).into_response()
}

async fn api_files_local(State(_st): State<WebServerState>, Json(body): Json<Value>) -> impl IntoResponse {
    let path = body.get("path").and_then(|x| x.as_str()).unwrap_or("");
    Json(list_directory(path)).into_response()
}

async fn api_files_local_op(State(_st): State<WebServerState>, Json(body): Json<FileOperationRequestPayload>) -> impl IntoResponse {
    Json(execute_file_operation(&body)).into_response()
}

async fn api_files_remote(State(st): State<WebServerState>, Json(body): Json<Value>) -> impl IntoResponse {
    let Some(c) = st.get_ctrl() else { return StatusCode::SERVICE_UNAVAILABLE.into_response(); };
    let path = body.get("path").and_then(|x| x.as_str()).unwrap_or("");
    match c.client.list_remote_files(path).await {
        Ok(r) => Json(r).into_response(),
        Err(e) => (StatusCode::BAD_REQUEST, Json(json!({ "error": e.to_string(), "entries": [] }))).into_response(),
    }
}

async fn api_files_remote_op(State(st): State<WebServerState>, Json(body): Json<FileOperationRequestPayload>) -> impl IntoResponse {
    let Some(c) = st.get_ctrl() else { return StatusCode::SERVICE_UNAVAILABLE.into_response(); };
    match c.client.remote_file_op(body).await {
        Ok(r) => Json(r).into_response(),
        Err(e) => (StatusCode::BAD_REQUEST, Json(json!({ "success": false, "message": e.to_string() }))).into_response(),
    }
}

async fn api_files_upload(State(st): State<WebServerState>, Json(body): Json<Value>) -> impl IntoResponse {
    let Some(c) = st.get_ctrl() else { return StatusCode::SERVICE_UNAVAILABLE.into_response(); };
    let local_paths: Vec<String> = if let Some(arr) = body.get("local_paths").and_then(|x| x.as_array()) {
        arr.iter().filter_map(|x| x.as_str().map(|s| s.to_string())).collect()
    } else if let Some(one) = body.get("local_path").and_then(|x| x.as_str()) {
        vec![one.to_string()]
    } else {
        Vec::new()
    };
    let remote_dir = body.get("remote_dir").and_then(|x| x.as_str()).unwrap_or("").to_string();
    let client = c.client.clone();
    let ctrl = c.clone();
    c.rt.spawn(async move {
        for p in local_paths {
            let pb = PathBuf::from(&p);
            if pb.is_file() {
                if let Err(e) = client.upload_local_file(&pb, &remote_dir).await {
                    ctrl.toast("error", &format!("Upload failed: {e}"));
                }
            }
        }
    });
    Json(json!({ "ok": true })).into_response()
}

async fn api_files_download(State(st): State<WebServerState>, Json(body): Json<Value>) -> impl IntoResponse {
    let Some(c) = st.get_ctrl() else { return StatusCode::SERVICE_UNAVAILABLE.into_response(); };
    let remote_path = body.get("remote_path").and_then(|x| x.as_str()).unwrap_or("");
    match c.client.request_remote_download(remote_path).await {
        Ok(_) => Json(json!({ "ok": true })).into_response(),
        Err(e) => (StatusCode::BAD_REQUEST, Json(json!({ "ok": false, "error": e.to_string() }))).into_response(),
    }
}

async fn api_addressbook_upsert(State(st): State<WebServerState>, Json(body): Json<Value>) -> impl IntoResponse {
    let Some(c) = st.get_ctrl() else { return StatusCode::SERVICE_UNAVAILABLE.into_response(); };
    match c.upsert_address_book(&body) {
        Ok(_) => Json(json!({ "ok": true })).into_response(),
        Err(e) => (StatusCode::BAD_REQUEST, Json(json!({ "ok": false, "error": e.to_string() }))).into_response(),
    }
}

async fn api_addressbook_delete(State(st): State<WebServerState>, Json(body): Json<Value>) -> impl IntoResponse {
    let Some(c) = st.get_ctrl() else { return StatusCode::SERVICE_UNAVAILABLE.into_response(); };
    let id = body.get("id").and_then(|x| x.as_str()).unwrap_or("");
    let _ = c.delete_address_book(id);
    Json(json!({ "ok": true })).into_response()
}

async fn api_wol(State(st): State<WebServerState>, Json(body): Json<Value>) -> impl IntoResponse {
    let Some(c) = st.get_ctrl() else { return StatusCode::SERVICE_UNAVAILABLE.into_response(); };
    let mac = body.get("mac").and_then(|x| x.as_str()).unwrap_or("");
    let bc = body.get("broadcast").and_then(|x| x.as_str());
    match c.send_wol(mac, bc).await {
        Ok(_) => Json(json!({ "ok": true })).into_response(),
        Err(e) => (StatusCode::BAD_REQUEST, Json(json!({ "ok": false, "error": e.to_string() }))).into_response(),
    }
}

async fn api_network_probe(State(st): State<WebServerState>) -> impl IntoResponse {
    let Some(c) = st.get_ctrl() else { return StatusCode::SERVICE_UNAVAILABLE.into_response(); };
    let diag = c.run_network_probe().await;
    Json(diag).into_response()
}

async fn api_backup_export(State(st): State<WebServerState>) -> impl IntoResponse {
    let Some(c) = st.get_ctrl() else { return StatusCode::SERVICE_UNAVAILABLE.into_response(); };
    match c.export_backup() {
        Ok(txt) => Json(json!({ "ok": true, "json": txt })).into_response(),
        Err(e) => (StatusCode::INTERNAL_SERVER_ERROR, Json(json!({ "ok": false, "error": e.to_string() }))).into_response(),
    }
}

async fn api_backup_import(State(st): State<WebServerState>, Json(body): Json<Value>) -> impl IntoResponse {
    let Some(c) = st.get_ctrl() else { return StatusCode::SERVICE_UNAVAILABLE.into_response(); };
    let raw = body.get("json").and_then(|x| x.as_str()).unwrap_or("");
    let book = body.get("import_address_book").and_then(|x| x.as_bool()).unwrap_or(true);
    let logs = body.get("import_audit_logs").and_then(|x| x.as_bool()).unwrap_or(false);
    match c.import_backup(raw, book, logs) {
        Ok(_) => Json(json!({ "ok": true })).into_response(),
        Err(e) => (StatusCode::BAD_REQUEST, Json(json!({ "ok": false, "error": e.to_string() }))).into_response(),
    }
}

async fn api_update_check(State(st): State<WebServerState>) -> impl IntoResponse {
    let Some(c) = st.get_ctrl() else { return StatusCode::SERVICE_UNAVAILABLE.into_response(); };
    c.check_updates_async();
    Json(json!({ "ok": true })).into_response()
}

async fn api_update_download(State(st): State<WebServerState>) -> impl IntoResponse {
    let Some(c) = st.get_ctrl() else { return StatusCode::SERVICE_UNAVAILABLE.into_response(); };
    c.download_update_async();
    Json(json!({ "ok": true })).into_response()
}

async fn api_window_cmd(State(st): State<WebServerState>, Json(body): Json<Value>) -> impl IntoResponse {
    let Some(c) = st.get_ctrl() else { return StatusCode::SERVICE_UNAVAILABLE.into_response(); };
    let cmd = body.get("cmd").and_then(|x| x.as_str()).unwrap_or("").to_string();
    c.host_bridge.window_cmd(cmd);
    Json(json!({ "ok": true })).into_response()
}

async fn api_open_external(State(st): State<WebServerState>, Json(body): Json<Value>) -> impl IntoResponse {
    let Some(c) = st.get_ctrl() else { return StatusCode::SERVICE_UNAVAILABLE.into_response(); };
    let url = body.get("url").and_then(|x| x.as_str()).unwrap_or("").to_string();
    if url.starts_with("https://") || url.starts_with("http://") {
        c.host_bridge.open_external(url);
    }
    Json(json!({ "ok": true })).into_response()
}

async fn api_pick_files(State(st): State<WebServerState>, Json(body): Json<Value>) -> impl IntoResponse {
    let Some(c) = st.get_ctrl() else { return StatusCode::SERVICE_UNAVAILABLE.into_response(); };
    let mode = body.get("mode").and_then(|x| x.as_str()).unwrap_or("upload").to_string();
    c.host_bridge.pick_files(mode);
    Json(json!({ "ok": true })).into_response()
}

async fn api_pick_folder(State(st): State<WebServerState>, Json(body): Json<Value>) -> impl IntoResponse {
    let Some(c) = st.get_ctrl() else { return StatusCode::SERVICE_UNAVAILABLE.into_response(); };
    let target = body.get("target").and_then(|x| x.as_str()).unwrap_or("downloads").to_string();
    c.host_bridge.pick_folder(target);
    Json(json!({ "ok": true })).into_response()
}

pub fn build_router(state: WebServerState) -> Router {
    Router::new()
        .route("/", get(index_handler))
        .route("/icon.png", get(static_icon))
        .route("/ui/styles.css", get(static_css))
        .route("/ui/fonts.css", get(static_fonts_css))
        .route("/ui/i18n.js", get(static_i18n_js))
        .route("/ui/storm_uniform_icon_grid.js", get(static_grid_js))
        .route("/ui/guide.js", get(static_guide_js))
        .route("/ui/app.js", get(static_app_js))
        .route("/fonts/{name}", get(static_font_handler))
        .route("/health", get(api_health))
        .route("/api/state", get(api_state))
        .route("/api/events", get(api_events_sse))
        .route("/ws/viewer", get(ws_viewer_handler))
        .route("/api/settings", post(api_settings_post))
        .route("/api/connect", post(api_connect))
        .route("/api/disconnect", post(api_disconnect))
        .route("/api/auth/submit", post(api_auth_submit))
        .route("/api/consent/decide", post(api_consent_decide))
        .route("/api/host/toggle", post(api_host_toggle))
        .route("/api/host/pin", post(api_host_regen_pin))
        .route("/api/host/invite", post(api_host_refresh_invite))
        .route("/api/viewer/monitor", post(api_viewer_monitor))
        .route("/api/viewer/action", post(api_viewer_action))
        .route("/api/chat/send", post(api_chat_send))
        .route("/api/clipboard/send", post(api_clipboard_send))
        .route("/api/files/local", post(api_files_local))
        .route("/api/files/local/op", post(api_files_local_op))
        .route("/api/files/remote", post(api_files_remote))
        .route("/api/files/remote/op", post(api_files_remote_op))
        .route("/api/files/upload", post(api_files_upload))
        .route("/api/files/download", post(api_files_download))
        .route("/api/addressbook/upsert", post(api_addressbook_upsert))
        .route("/api/addressbook/delete", post(api_addressbook_delete))
        .route("/api/wol", post(api_wol))
        .route("/api/network/probe", post(api_network_probe))
        .route("/api/backup/export", post(api_backup_export))
        .route("/api/backup/import", post(api_backup_import))
        .route("/api/update/check", post(api_update_check))
        .route("/api/update/download", post(api_update_download))
        .route("/api/window", post(api_window_cmd))
        .route("/api/open-external", post(api_open_external))
        .route("/api/pick/files", post(api_pick_files))
        .route("/api/pick/folder", post(api_pick_folder))
        .layer(middleware::from_fn_with_state(state.clone(), security_middleware))
        .with_state(state)
}

/// Bind `127.0.0.1:0` and spawn the local axum server on `rt`, returning `(port, token, WebServerState)`.
pub fn start_local_server(
    rt: &tokio::runtime::Handle,
    events_tx: broadcast::Sender<String>,
    viewer_tx: broadcast::Sender<Vec<u8>>,
) -> (u16, String, WebServerState) {
    let token = generate_session_token();
    let state = WebServerState {
        ctrl: Arc::new(Mutex::new(None)),
        events_tx,
        viewer_tx,
        token: token.clone(),
    };
    let router = build_router(state.clone());

    let std_listener = std::net::TcpListener::bind("127.0.0.1:0").expect("bind 127.0.0.1:0");
    std_listener.set_nonblocking(true).ok();
    let port = std_listener.local_addr().unwrap().port();

    rt.spawn(async move {
        if let Ok(listener) = tokio::net::TcpListener::from_std(std_listener) {
            let _ = axum::serve(
                listener,
                router.into_make_service_with_connect_info::<SocketAddr>(),
            )
            .await;
        }
    });

    (port, token, state)
}
