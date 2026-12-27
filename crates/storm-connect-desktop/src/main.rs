//! Native Windows Desktop Shell for STORM CONNECT 2.0.0 (Pure Rust + tao + wry WebView2).
//! Implements Law 68 Single-Instance Mutex/Wake, Law 69 Configurable Close-to-Tray,
//! Law 70 Window Geometry Memory, Law 71 Dual-Path Drag-and-Drop (OLE + WM_DROPFILES UIPI bypass).

#![cfg_attr(not(debug_assertions), windows_subsystem = "windows")]

#[cfg(target_os = "windows")]
mod tray;

#[cfg(not(target_os = "windows"))]
fn main() {
    eprintln!("storm-connect-desktop targets Windows. Use storm-connect-relay on Linux.");
}

#[cfg(target_os = "windows")]
fn main() {
    windows_app::run();
}

#[cfg(target_os = "windows")]
mod windows_app {
    use std::ffi::OsStr;
    use std::os::windows::ffi::OsStrExt;
    use std::path::PathBuf;
    use std::ptr;
    use std::sync::Arc;
    use std::time::Duration;

    use serde_json::json;
    use storm_connect_core::controller::{AppController, HostBridge};
    use storm_connect_core::models::UserEvent;
    use storm_connect_core::storage::{resolve_language, save_settings, StoragePaths};
    use storm_connect_core::web;
    use tao::dpi::{LogicalPosition, LogicalSize};
    use tao::event::{Event, WindowEvent};
    use tao::event_loop::{ControlFlow, EventLoopBuilder, EventLoopProxy};
    use tao::platform::windows::WindowExtWindows;
    use tao::window::{Icon, ResizeDirection, WindowBuilder};
    use tokio::sync::broadcast;
    use windows_sys::Win32::Foundation::{CloseHandle, GetLastError, ERROR_ALREADY_EXISTS, HWND};
    use windows_sys::Win32::Graphics::Dwm::DwmSetWindowAttribute;
    use windows_sys::Win32::System::Threading::{
        CreateEventW, CreateMutexW, OpenEventW, SetEvent, WaitForSingleObject, EVENT_MODIFY_STATE,
        INFINITE,
    };
    use windows_sys::Win32::UI::HiDpi::{
        SetProcessDpiAwarenessContext, DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2,
    };
    use windows_sys::Win32::UI::Shell::{DragAcceptFiles, SetCurrentProcessExplicitAppUserModelID};
    use windows_sys::Win32::UI::WindowsAndMessaging::{
        ChangeWindowMessageFilterEx, IsIconic, SetForegroundWindow, ShowWindow, MSGFLT_ALLOW,
        SW_RESTORE, SW_SHOW,
    };
    use wry::{DragDropEvent, WebContext, WebViewBuilder};

    use crate::tray::{spawn_tray, TrayAction};

    const ICON_PNG_BYTES: &[u8] = include_bytes!("../../../Assets/app_icon.png");
    const DWMWA_USE_IMMERSIVE_DARK_MODE: u32 = 20;
    const WM_COPYGLOBALDATA_MSG: u32 = 0x0049;
    const WM_COPYDATA_MSG: u32 = 0x004A;
    const WM_DROPFILES_MSG: u32 = 0x0233;
    const MUTEX_NAME: &str = "Local\\STORM_CONNECT_SingleInstanceMutex";
    const WAKE_EVENT_NAME: &str = "Local\\STORM_CONNECT_WakeEvent";

    fn to_wide(s: &str) -> Vec<u16> {
        OsStr::new(s).encode_wide().chain(std::iter::once(0)).collect()
    }

    fn load_window_icon() -> Option<Icon> {
        let img = image::load_from_memory(ICON_PNG_BYTES).ok()?.to_rgba8();
        let (w, h) = img.dimensions();
        Icon::from_rgba(img.into_raw(), w, h).ok()
    }

    fn parse_resize_dir(s: &str) -> Option<ResizeDirection> {
        match s {
            "n" => Some(ResizeDirection::North),
            "s" => Some(ResizeDirection::South),
            "e" => Some(ResizeDirection::East),
            "w" => Some(ResizeDirection::West),
            "ne" => Some(ResizeDirection::NorthEast),
            "nw" => Some(ResizeDirection::NorthWest),
            "se" => Some(ResizeDirection::SouthEast),
            "sw" => Some(ResizeDirection::SouthWest),
            _ => None,
        }
    }

    struct DesktopHostBridge {
        proxy: EventLoopProxy<UserEvent>,
    }

    impl HostBridge for DesktopHostBridge {
        fn platform(&self) -> &'static str {
            "windows"
        }

        fn emit_event(&self, event: UserEvent) {
            let _ = self.proxy.send_event(event);
        }

        fn pick_files(&self, mode: String) {
            let _ = self.proxy.send_event(UserEvent::PickFiles { mode });
        }

        fn pick_folder(&self, target: String) {
            let _ = self.proxy.send_event(UserEvent::PickFolder { target });
        }

        fn open_external(&self, url: String) {
            let _ = open::that(url);
        }

        fn set_clipboard(&self, text: String) {
            storm_connect_core::host_windows::write_clipboard_text(&text);
        }

        fn window_cmd(&self, cmd: String) {
            let _ = self.proxy.send_event(UserEvent::WindowCommand(cmd));
        }

        fn install_update_file(&self, path: String) {
            let _ = self.proxy.send_event(UserEvent::InstallUpdate(path));
        }
    }

    pub fn run() {
        let args: Vec<String> = std::env::args().skip(1).collect();
        if args.iter().any(|a| a == "--version" || a == "-v") {
            println!("{}", storm_connect_core::version());
            return;
        }

        let start_minimized = args.iter().any(|a| a == "--minimized" || a == "--tray");
        let headless_check = args.iter().any(|a| a == "--headless-check");

        // Headless silent verification mode for automated Phase 3 QA (zero windows, zero focus steal)
        if headless_check {
            let rt = tokio::runtime::Runtime::new().expect("tokio runtime");
            let (events_tx, _) = broadcast::channel::<String>(64);
            let (viewer_tx, _) = broadcast::channel::<Vec<u8>>(16);
            let (port, token, web_state) =
                web::start_local_server(rt.handle(), events_tx.clone(), viewer_tx.clone());
            let paths = StoragePaths::resolve(None);
            struct NullBridge;
            impl HostBridge for NullBridge {
                fn platform(&self) -> &'static str { "windows" }
                fn emit_event(&self, _: UserEvent) {}
                fn pick_files(&self, _: String) {}
                fn pick_folder(&self, _: String) {}
                fn open_external(&self, _: String) {}
                fn set_clipboard(&self, _: String) {}
                fn window_cmd(&self, _: String) {}
                fn install_update_file(&self, _: String) {}
            }
            let ctrl = AppController::new(
                paths,
                None,
                Arc::new(NullBridge),
                events_tx,
                viewer_tx,
                rt.handle().clone(),
            );
            *web_state.ctrl.lock().unwrap_or_else(|e| e.into_inner()) = Some(ctrl.clone());
            let ok = rt.block_on(async move {
                let c = reqwest::Client::new();
                let h = c.get(format!("http://127.0.0.1:{port}/health")).send().await.ok()?;
                let st = c
                    .get(format!("http://127.0.0.1:{port}/api/state"))
                    .header("X-Storm-Token", &token)
                    .send()
                    .await
                    .ok()?;
                let h_txt = h.text().await.ok()?;
                let st_json: serde_json::Value = st.json().await.ok()?;
                Some((h_txt, st_json))
            });
            ctrl.host_runtime.stop();
            match ok {
                Some((h_txt, st_json)) => {
                    println!("HEADLESS_HEALTH={h_txt}");
                    println!(
                        "HEADLESS_STATE_OK version={} theme={} accent={} storm_id={}",
                        st_json["version"],
                        st_json["settings"]["theme"],
                        st_json["settings"]["accent"],
                        st_json["settings"]["storm_id"]
                    );
                }
                None => {
                    eprintln!("HEADLESS_CHECK_FAILED");
                    std::process::exit(1);
                }
            }
            return;
        }

        unsafe {
            let _ = SetProcessDpiAwarenessContext(DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);
            let _ = SetCurrentProcessExplicitAppUserModelID(to_wide("STORM.CONNECT").as_ptr());
        }

        // Law 68: Single-Instance Mutex + Wake Event
        let mutex_w = to_wide(MUTEX_NAME);
        let mutex_handle = unsafe { CreateMutexW(ptr::null(), 1, mutex_w.as_ptr()) };
        if unsafe { GetLastError() } == ERROR_ALREADY_EXISTS {
            unsafe {
                let wake_w = to_wide(WAKE_EVENT_NAME);
                let ev = OpenEventW(EVENT_MODIFY_STATE, 0, wake_w.as_ptr());
                if !ev.is_null() {
                    SetEvent(ev);
                    CloseHandle(ev);
                }
                if !mutex_handle.is_null() {
                    CloseHandle(mutex_handle);
                }
            }
            return;
        }

        let wake_w = to_wide(WAKE_EVENT_NAME);
        let wake_handle = unsafe { CreateEventW(ptr::null(), 0, 0, wake_w.as_ptr()) };

        let rt = tokio::runtime::Runtime::new().expect("tokio runtime");
        let (events_tx, _) = broadcast::channel::<String>(256);
        let (viewer_tx, _) = broadcast::channel::<Vec<u8>>(64);
        let (port, token, web_state) =
            web::start_local_server(rt.handle(), events_tx.clone(), viewer_tx.clone());

        let event_loop = EventLoopBuilder::<UserEvent>::with_user_event().build();
        let proxy = event_loop.create_proxy();

        // Background wake watcher thread for Law 68 second-instance restore
        if !wake_handle.is_null() {
            let wake_raw = wake_handle as isize;
            let p_wake = proxy.clone();
            std::thread::spawn(move || loop {
                let res = unsafe { WaitForSingleObject(wake_raw as _, INFINITE) };
                if res == 0 {
                    let _ = p_wake.send_event(UserEvent::TrayShow);
                } else {
                    break;
                }
            });
        }

        let paths = StoragePaths::resolve(None);
        let bridge: Arc<dyn HostBridge> = Arc::new(DesktopHostBridge { proxy: proxy.clone() });
        let ctrl = AppController::new(
            paths.clone(),
            None,
            bridge,
            events_tx,
            viewer_tx,
            rt.handle().clone(),
        );
        *web_state.ctrl.lock().unwrap_or_else(|e| e.into_inner()) = Some(ctrl.clone());

        let init_s = ctrl.settings.lock().unwrap_or_else(|e| e.into_inner()).clone();
        let init_lang = resolve_language(&init_s.language, None);

        // Law 70: Restore saved window dimensions
        let w_width = init_s.window_width.unwrap_or(1320).clamp(960, 3840) as f64;
        let w_height = init_s.window_height.unwrap_or(820).clamp(620, 2160) as f64;

        let mut wb = WindowBuilder::new()
            .with_title("STORM CONNECT")
            .with_decorations(false)
            .with_inner_size(LogicalSize::new(w_width, w_height))
            .with_min_inner_size(LogicalSize::new(920.0, 600.0))
            .with_visible(!start_minimized);

        if let (Some(lx), Some(ly)) = (init_s.window_left, init_s.window_top) {
            if lx > -3000 && lx < 7000 && ly > -2000 && ly < 4000 {
                wb = wb.with_position(LogicalPosition::new(lx as f64, ly as f64));
            }
        }
        if let Some(icon) = load_window_icon() {
            wb = wb.with_window_icon(Some(icon));
        }

        let window = wb.build(&event_loop).expect("create STORM CONNECT window");
        if init_s.window_maximized && !start_minimized {
            window.set_maximized(true);
        }

        let hwnd = window.hwnd() as HWND;
        unsafe {
            let dark: i32 = 1;
            let _ = DwmSetWindowAttribute(
                hwnd,
                DWMWA_USE_IMMERSIVE_DARK_MODE,
                &dark as *const _ as *const _,
                std::mem::size_of::<i32>() as u32,
            );
            // Law 71: Allow WM_DROPFILES / WM_COPYGLOBALDATA across UIPI boundaries
            let _ = ChangeWindowMessageFilterEx(hwnd, WM_DROPFILES_MSG, MSGFLT_ALLOW, ptr::null_mut());
            let _ = ChangeWindowMessageFilterEx(hwnd, WM_COPYDATA_MSG, MSGFLT_ALLOW, ptr::null_mut());
            let _ = ChangeWindowMessageFilterEx(hwnd, WM_COPYGLOBALDATA_MSG, MSGFLT_ALLOW, ptr::null_mut());
            DragAcceptFiles(hwnd, 1);
        }

        // Law 69: Custom-themed Win32 System Tray
        let p_tray = proxy.clone();
        let tray = spawn_tray(&init_s.theme, &init_s.accent, init_lang, move |act| match act {
            TrayAction::ShowWindow => { let _ = p_tray.send_event(UserEvent::TrayShow); }
            TrayAction::About => { let _ = p_tray.send_event(UserEvent::TrayAbout); }
            TrayAction::Exit => { let _ = p_tray.send_event(UserEvent::TrayExit); }
        });

        let wv_data_dir = paths.data_dir.join("WebView2");
        let _ = std::fs::create_dir_all(&wv_data_dir);
        let mut web_ctx = WebContext::new(Some(wv_data_dir));
        let start_url = format!("http://127.0.0.1:{port}/?token={token}");

        let p_dnd = proxy.clone();
        let webview = WebViewBuilder::new_with_web_context(&mut web_ctx)
            .with_url(&start_url)
            .with_drag_drop_handler(move |ev| {
                if let DragDropEvent::Drop { paths, .. } = ev {
                    let list: Vec<String> = paths
                        .into_iter()
                        .map(|p| p.to_string_lossy().to_string())
                        .collect();
                    if !list.is_empty() {
                        let _ = p_dnd.send_event(UserEvent::FilesDropped(list));
                    }
                }
                true
            })
            .build(&window)
            .expect("create WebView2");

        // Auto-check updates shortly after launch if enabled
        if init_s.auto_check_updates {
            let c_upd = ctrl.clone();
            rt.spawn(async move {
                tokio::time::sleep(Duration::from_secs(6)).await;
                c_upd.check_updates_async();
            });
        }

        let ctrl_loop = ctrl.clone();
        let paths_loop = paths.clone();
        let proxy_loop = proxy.clone();
        let mut exiting = false;

        event_loop.run(move |event, _, control_flow| {
            *control_flow = ControlFlow::Wait;

            match event {
                Event::WindowEvent { event: WindowEvent::CloseRequested, .. } => {
                    let close_to_tray = ctrl_loop
                        .settings
                        .lock()
                        .map(|s| s.close_to_tray)
                        .unwrap_or(true);
                    persist_window_geometry(&window, &ctrl_loop, &paths_loop);
                    if close_to_tray && !exiting {
                        window.set_visible(false);
                    } else {
                        exiting = true;
                        ctrl_loop.host_runtime.stop();
                        tray.destroy();
                        *control_flow = ControlFlow::Exit;
                    }
                }
                Event::WindowEvent { event: WindowEvent::Resized(_) | WindowEvent::Moved(_), .. } => {
                    persist_window_geometry(&window, &ctrl_loop, &paths_loop);
                }
                Event::UserEvent(uev) => match uev {
                    UserEvent::ThemeChanged { theme, accent } => {
                        tray.update_theme(&theme, &accent);
                    }
                    UserEvent::LanguageChanged(lang) => {
                        tray.update_language(&lang);
                    }
                    UserEvent::WindowCommand(cmd) => match cmd.as_str() {
                        "minimize" => window.set_minimized(true),
                        "maximize" => window.set_maximized(!window.is_maximized()),
                        "drag" => { let _ = window.drag_window(); }
                        "close" => {
                            let close_to_tray = ctrl_loop
                                .settings
                                .lock()
                                .map(|s| s.close_to_tray)
                                .unwrap_or(true);
                            persist_window_geometry(&window, &ctrl_loop, &paths_loop);
                            if close_to_tray {
                                window.set_visible(false);
                            } else {
                                exiting = true;
                                ctrl_loop.host_runtime.stop();
                                tray.destroy();
                                *control_flow = ControlFlow::Exit;
                            }
                        }
                        "exit" => {
                            exiting = true;
                            persist_window_geometry(&window, &ctrl_loop, &paths_loop);
                            ctrl_loop.host_runtime.stop();
                            tray.destroy();
                            *control_flow = ControlFlow::Exit;
                        }
                        other => {
                            if let Some(dir) = other.strip_prefix("resize:").and_then(parse_resize_dir) {
                                let _ = window.drag_resize_window(dir);
                            }
                        }
                    },
                    UserEvent::TrayShow => {
                        window.set_visible(true);
                        window.set_minimized(false);
                        unsafe {
                            let h = window.hwnd() as HWND;
                            if IsIconic(h) != 0 {
                                ShowWindow(h, SW_RESTORE);
                            } else {
                                ShowWindow(h, SW_SHOW);
                            }
                            SetForegroundWindow(h);
                        }
                    }
                    UserEvent::TrayAbout => {
                        let _ = proxy_loop.send_event(UserEvent::TrayShow);
                        let _ = webview.evaluate_script(
                            "document.querySelector('[data-view=\"settings\"]')?.click(); document.querySelector('[data-subtab=\"about\"]')?.click();"
                        );
                    }
                    UserEvent::TrayExit => {
                        exiting = true;
                        persist_window_geometry(&window, &ctrl_loop, &paths_loop);
                        ctrl_loop.host_runtime.stop();
                        tray.destroy();
                        *control_flow = ControlFlow::Exit;
                    }
                    UserEvent::FilesDropped(list) => {
                        let js = format!(
                            "window.__stormDroppedFiles && window.__stormDroppedFiles({});",
                            serde_json::to_string(&list).unwrap_or_else(|_| "[]".to_string())
                        );
                        let _ = webview.evaluate_script(&js);
                    }
                    UserEvent::PickFiles { mode } => {
                        let p = proxy_loop.clone();
                        std::thread::spawn(move || {
                            if let Some(files) = rfd::FileDialog::new().pick_files() {
                                let list: Vec<String> = files
                                    .into_iter()
                                    .map(|f| f.to_string_lossy().to_string())
                                    .collect();
                                if !list.is_empty() && mode == "upload" {
                                    let _ = p.send_event(UserEvent::FilesDropped(list));
                                }
                            }
                        });
                    }
                    UserEvent::PickFolder { target } => {
                        let c = ctrl_loop.clone();
                        std::thread::spawn(move || {
                            if let Some(dir) = rfd::FileDialog::new().pick_folder() {
                                if target == "downloads" {
                                    let _ = c.update_settings_patch(&json!({
                                        "download_dir": dir.to_string_lossy()
                                    }));
                                }
                            }
                        });
                    }
                    UserEvent::InstallUpdate(path_str) => {
                        let pb = PathBuf::from(&path_str);
                        if pb.exists() {
                            let _ = std::process::Command::new(&pb)
                                .arg("--auto")
                                .spawn();
                            exiting = true;
                            ctrl_loop.host_runtime.stop();
                            tray.destroy();
                            *control_flow = ControlFlow::Exit;
                        }
                    }
                    _ => {}
                },
                _ => {}
            }
        });
    }

    fn persist_window_geometry(window: &tao::window::Window, ctrl: &AppController, paths: &StoragePaths) {
        let max = window.is_maximized();
        let min = window.is_minimized();
        if min {
            return;
        }
        let scale = window.scale_factor();
        let size = window.inner_size().to_logical::<u32>(scale);
        let pos = window.outer_position().ok().map(|p| p.to_logical::<i32>(scale));
        if let Ok(mut s) = ctrl.settings.lock() {
            s.window_maximized = max;
            if !max && size.width >= 800 && size.height >= 500 {
                s.window_width = Some(size.width);
                s.window_height = Some(size.height);
                if let Some(lp) = pos {
                    s.window_left = Some(lp.x);
                    s.window_top = Some(lp.y);
                }
            }
            let _ = save_settings(paths, &s);
        }
    }
}
