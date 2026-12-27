//! Android JNI bridge exposing storm_connect_core + local axum HTTP/WS/SSE server to Kotlin WebView shell.

#![cfg(target_os = "android")]

use std::path::PathBuf;
use std::sync::{Arc, OnceLock};

use jni::objects::{JClass, JString};
use jni::sys::{jint, jstring};
use jni::JNIEnv;
use serde_json::json;
use tokio::sync::broadcast;

use crate::controller::{AppController, HostBridge};
use crate::models::UserEvent;
use crate::storage::StoragePaths;
use crate::web;

struct AndroidHandle {
    endpoint: String,
    ctrl: AppController,
    _rt: Arc<tokio::runtime::Runtime>,
}

static SERVER: OnceLock<AndroidHandle> = OnceLock::new();

struct AndroidHostBridge {
    events_tx: broadcast::Sender<String>,
}

impl AndroidHostBridge {
    fn emit(&self, kind: &str, payload: serde_json::Value) {
        let _ = self.events_tx.send(json!({ "event": kind, "payload": payload }).to_string());
    }
}

impl HostBridge for AndroidHostBridge {
    fn platform(&self) -> &'static str {
        "android"
    }

    fn emit_event(&self, event: UserEvent) {
        match event {
            UserEvent::ThemeChanged { theme, accent } => {
                self.emit("action", json!({ "action": "themeChanged", "theme": theme, "accent": accent }));
            }
            UserEvent::TrayExit => {
                self.emit("action", json!({ "action": "exitApp" }));
            }
            _ => {}
        }
    }

    fn pick_files(&self, mode: String) {
        self.emit("action", json!({ "action": "pickFiles", "mode": mode }));
    }

    fn pick_folder(&self, target: String) {
        self.emit("action", json!({ "action": "pickFolder", "target": target }));
    }

    fn open_external(&self, url: String) {
        self.emit("action", json!({ "action": "openExternal", "url": url }));
    }

    fn set_clipboard(&self, text: String) {
        self.emit("action", json!({ "action": "copyText", "text": text }));
    }

    fn window_cmd(&self, cmd: String) {
        if cmd == "close" || cmd == "exit" {
            self.emit("action", json!({ "action": "exitApp" }));
        }
    }

    fn install_update_file(&self, path: String) {
        self.emit("action", json!({ "action": "installApk", "path": path }));
    }
}

fn jstr(env: &mut JNIEnv, s: JString) -> String {
    env.get_string(&s).map(|v| v.into()).unwrap_or_default()
}

#[no_mangle]
pub extern "system" fn Java_com_storm_connect_RustCore_startServer(
    mut env: JNIEnv,
    _class: JClass,
    data_dir: JString,
    os_lang: JString,
) -> jstring {
    let ddir = jstr(&mut env, data_dir);
    let lang = jstr(&mut env, os_lang);

    let handle = SERVER.get_or_init(|| {
        let rt = Arc::new(tokio::runtime::Runtime::new().expect("tokio runtime"));
        let (events_tx, _) = broadcast::channel::<String>(256);
        let (viewer_tx, _) = broadcast::channel::<Vec<u8>>(64);
        let (port, token, web_state) = web::start_local_server(rt.handle(), events_tx.clone(), viewer_tx.clone());
        let paths = StoragePaths::resolve(Some(&PathBuf::from(&ddir)));
        let host: Arc<dyn HostBridge> = Arc::new(AndroidHostBridge { events_tx: events_tx.clone() });
        let ctrl = AppController::new(paths, Some(&lang), host, events_tx, viewer_tx, rt.handle().clone());
        *web_state.ctrl.lock().unwrap_or_else(|e| e.into_inner()) = Some(ctrl.clone());
        AndroidHandle {
            endpoint: format!("{port}:{token}"),
            ctrl,
            _rt: rt,
        }
    });

    env.new_string(&handle.endpoint)
        .map(|s| s.into_raw())
        .unwrap_or(std::ptr::null_mut())
}

#[no_mangle]
pub extern "system" fn Java_com_storm_connect_RustCore_onFilesPicked(
    mut env: JNIEnv,
    _class: JClass,
    paths_json: JString,
    mode: JString,
) {
    let Some(h) = SERVER.get() else { return; };
    let raw = jstr(&mut env, paths_json);
    let m = jstr(&mut env, mode);
    if let Ok(paths) = serde_json::from_str::<Vec<String>>(&raw) {
        let _ = h.ctrl.events_tx.send(json!({
            "event": "picked_files",
            "payload": { "mode": m, "paths": paths }
        }).to_string());
    }
}

#[no_mangle]
pub extern "system" fn Java_com_storm_connect_RustCore_onFolderPicked(
    mut env: JNIEnv,
    _class: JClass,
    path: JString,
    target: JString,
) {
    let Some(h) = SERVER.get() else { return; };
    let p = jstr(&mut env, path);
    let t = jstr(&mut env, target);
    if p.is_empty() {
        return;
    }
    if t == "downloads" {
        let _ = h.ctrl.update_settings_patch(&json!({ "download_dir": p }));
    }
}

#[no_mangle]
pub extern "system" fn Java_com_storm_connect_RustCore_getActiveSessionCount(
    _env: JNIEnv,
    _class: JClass,
) -> jint {
    SERVER.get().map(|h| h.ctrl.active_summary().0 as jint).unwrap_or(0)
}

#[no_mangle]
pub extern "system" fn Java_com_storm_connect_RustCore_getActiveSessionLabel(
    env: JNIEnv,
    _class: JClass,
) -> jstring {
    let label = SERVER.get().map(|h| h.ctrl.active_summary().1).unwrap_or_default();
    env.new_string(&label)
        .map(|s| s.into_raw())
        .unwrap_or(std::ptr::null_mut())
}
