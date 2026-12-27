//! Native Windows Host Engine: DXGI Desktop Duplication + GDI fallback, Win32 SendInput,
//! Clipboard sync, TCP/Relay/MQTT-WSS mesh listeners, Embedded Relay, LAN beacon, and E2EE session handler.

#![cfg(target_os = "windows")]

use std::collections::{HashMap, HashSet};
use std::ffi::OsStr;
use std::fs::File;
use std::io::{Read, Write};
use std::net::SocketAddr;
use std::os::windows::ffi::OsStrExt;
use std::path::PathBuf;
use std::sync::atomic::{AtomicBool, AtomicI32, AtomicU8, AtomicUsize, Ordering};
use std::sync::{Arc, Mutex};
use std::time::{Duration, Instant};

use anyhow::Result;
use base64::engine::general_purpose::STANDARD as B64;
use base64::Engine;
use rand::Rng;
use sha2::{Digest, Sha256};
use tokio::net::TcpListener;
use tokio::sync::{oneshot, Semaphore};

use windows::core::{Interface, BOOL};
use windows::Win32::Foundation::{HANDLE, HWND, LPARAM, RECT};
use windows::Win32::Graphics::Direct3D::D3D_DRIVER_TYPE_UNKNOWN;
use windows::Win32::Graphics::Direct3D11::{
    D3D11CreateDevice, ID3D11Device, ID3D11DeviceContext, ID3D11Texture2D, D3D11_CPU_ACCESS_READ,
    D3D11_CREATE_DEVICE_BGRA_SUPPORT, D3D11_MAPPED_SUBRESOURCE, D3D11_MAP_READ, D3D11_SDK_VERSION,
    D3D11_TEXTURE2D_DESC, D3D11_USAGE_STAGING,
};
use windows::Win32::Graphics::Dxgi::Common::DXGI_FORMAT_B8G8R8A8_UNORM;
use windows::Win32::Graphics::Dxgi::{
    CreateDXGIFactory1, IDXGIAdapter1, IDXGIFactory1, IDXGIOutput1, IDXGIOutputDuplication,
    DXGI_OUTDUPL_FRAME_INFO,
};
use windows::Win32::Graphics::Gdi::{
    BitBlt, CreateCompatibleBitmap, CreateCompatibleDC, DeleteDC, DeleteObject,
    EnumDisplayMonitors, GetDC, GetDIBits, GetMonitorInfoW, ReleaseDC, SelectObject, BITMAPINFO,
    BITMAPINFOHEADER, BI_RGB, CAPTUREBLT, DIB_RGB_COLORS, HDC, HMONITOR, MONITORINFO, SRCCOPY,
};
use windows::Win32::System::DataExchange::{
    CloseClipboard, EmptyClipboard, GetClipboardData, OpenClipboard, SetClipboardData,
};
use windows::Win32::System::Memory::{GlobalAlloc, GlobalLock, GlobalSize, GlobalUnlock, GMEM_MOVEABLE};
use windows::Win32::System::StationsAndDesktops::{
    CloseDesktop, OpenInputDesktop, SetThreadDesktop, DESKTOP_ACCESS_FLAGS,
};
use windows::Win32::UI::Input::KeyboardAndMouse::{
    SendInput, INPUT, INPUT_0, INPUT_KEYBOARD, INPUT_MOUSE, KEYBDINPUT, KEYBD_EVENT_FLAGS,
    KEYEVENTF_EXTENDEDKEY, KEYEVENTF_KEYUP, KEYEVENTF_UNICODE, MOUSEEVENTF_ABSOLUTE,
    MOUSEEVENTF_HWHEEL, MOUSEEVENTF_LEFTDOWN, MOUSEEVENTF_LEFTUP, MOUSEEVENTF_MIDDLEDOWN,
    MOUSEEVENTF_MIDDLEUP, MOUSEEVENTF_MOVE, MOUSEEVENTF_RIGHTDOWN, MOUSEEVENTF_RIGHTUP,
    MOUSEEVENTF_VIRTUALDESK, MOUSEEVENTF_WHEEL, MOUSEEVENTF_XDOWN, MOUSEEVENTF_XUP, MOUSEINPUT,
    VIRTUAL_KEY, VK_LWIN, VK_MENU, VK_R, VK_SNAPSHOT, VK_TAB,
};
use windows::Win32::UI::WindowsAndMessaging::{
    DrawIconEx, GetCursorInfo, GetForegroundWindow, GetSystemMetrics, GetWindowRect, SetWindowPos,
    CURSORINFO, CURSOR_SHOWING, DI_NORMAL, SM_CXVIRTUALSCREEN,
    SM_CYVIRTUALSCREEN, SM_XVIRTUALSCREEN, SM_YVIRTUALSCREEN, SWP_NOACTIVATE, SWP_NOSIZE,
    SWP_NOZORDER,
};

use storm_connect_protocol::{
    broadcast_lan_beacon, build_relay_session_url, decode_file_chunk, decode_monitor_select,
    detect_global_ipv6, detect_local_ipv4, encode_file_chunk, encode_invite_code, generate_pin,
    hash_password, probe_stun_endpoint, sanitize_file_name, serialize_video_update,
    try_nat_pmp_tcp_mapping, verify_challenge_proof, AuthChallengePayload, AuthMode,
    AuthRequestPayload, AuthResponsePayload, CapturedFrame, ChatMessagePayload, ClipboardPayload,
    ConnectionMode, ConsentDecisionPayload, CryptoSession, FileOperationRequestPayload,
    FileTransferAckPayload, FileTransferInitPayload, HelloPayload, InviteCodePayload,
    KeyboardInputEvent, LanBeaconPacket, MonitorInfo, MouseInputEvent, MqttPipeTransportChannel,
    MqttWssClient, PacketType, RelayPairedPayload, RelayRegisterPayload, SessionPermissions,
    SystemActionKind, TileDeltaEncoder, TransportChannel, FILE_CHUNK_SIZE, PUBLIC_MQTT_BROKERS,
};
use storm_connect_relay::{build_relay_router, run_udp_signaling, RelayHub};

use crate::file_handler::{execute_file_operation, list_directory};
use crate::models::{AppSettings, ConsentPromptSnapshot, HostStatusSnapshot};
use crate::storage::{log_session_line, StoragePaths};

const CF_UNICODETEXT: u32 = 13;

// =========================================================================
// Monitor Enumeration & DXGI + GDI Screen Capturer
// =========================================================================

pub fn enumerate_monitors() -> Vec<MonitorInfo> {
    let mut list: Vec<MonitorInfo> = Vec::new();
    unsafe extern "system" fn cb(
        hmon: HMONITOR,
        _hdc: HDC,
        _rect: *mut RECT,
        data: LPARAM,
    ) -> BOOL {
        let out = &mut *(data.0 as *mut Vec<MonitorInfo>);
        let mut info = MONITORINFO {
            cbSize: std::mem::size_of::<MONITORINFO>() as u32,
            ..Default::default()
        };
        if GetMonitorInfoW(hmon, &mut info).as_bool() {
            let idx = out.len() as i32;
            let r = info.rcMonitor;
            let primary = (info.dwFlags & 1) != 0;
            out.push(MonitorInfo {
                index: idx,
                name: format!(
                    "Monitor {} ({}x{}){}",
                    idx + 1,
                    r.right - r.left,
                    r.bottom - r.top,
                    if primary { " [Primary]" } else { "" }
                ),
                x: r.left,
                y: r.top,
                width: (r.right - r.left).max(1),
                height: (r.bottom - r.top).max(1),
                is_primary: primary,
            });
        }
        BOOL(1)
    }

    unsafe {
        let _ = EnumDisplayMonitors(None, None, Some(cb), LPARAM(&mut list as *mut _ as isize));
    }

    if list.is_empty() {
        let (vx, vy, vw, vh) = virtual_desktop_bounds();
        list.push(MonitorInfo {
            index: 0,
            name: format!("Primary ({vw}x{vh})"),
            x: vx,
            y: vy,
            width: vw.max(640),
            height: vh.max(480),
            is_primary: true,
        });
    }
    list
}

pub fn virtual_desktop_bounds() -> (i32, i32, i32, i32) {
    unsafe {
        let x = GetSystemMetrics(SM_XVIRTUALSCREEN);
        let y = GetSystemMetrics(SM_YVIRTUALSCREEN);
        let w = GetSystemMetrics(SM_CXVIRTUALSCREEN).max(640);
        let h = GetSystemMetrics(SM_CYVIRTUALSCREEN).max(480);
        (x, y, w, h)
    }
}

/// Attach the current capture thread to the active input desktop (supports UAC / Lock screen).
fn attach_input_desktop() {
    unsafe {
        if let Ok(desk) = OpenInputDesktop(
            windows::Win32::System::StationsAndDesktops::DESKTOP_CONTROL_FLAGS(0),
            false,
            DESKTOP_ACCESS_FLAGS(0x01FF),
        ) {
            let _ = SetThreadDesktop(desk);
            let _ = CloseDesktop(desk);
        }
    }
}

struct DxgiState {
    device: ID3D11Device,
    context: ID3D11DeviceContext,
    dupl: IDXGIOutputDuplication,
    staging: ID3D11Texture2D,
    width: u32,
    height: u32,
    target_x: i32,
    target_y: i32,
    monitor_index: i32,
}

pub struct ScreenCapturer {
    dxgi: Option<DxgiState>,
    dxgi_failed_until: Option<Instant>,
}

impl ScreenCapturer {
    pub fn new() -> Self {
        Self {
            dxgi: None,
            dxgi_failed_until: None,
        }
    }

    fn init_dxgi(&mut self, mon: &MonitorInfo) -> bool {
        if let Some(until) = self.dxgi_failed_until {
            if Instant::now() < until {
                return false;
            }
        }
        unsafe {
            let Ok(factory) = CreateDXGIFactory1::<IDXGIFactory1>() else {
                self.dxgi_failed_until = Some(Instant::now() + Duration::from_secs(5));
                return false;
            };
            let mut adapter_idx = 0u32;
            while let Ok(adapter) = factory.EnumAdapters1(adapter_idx) {
                let adapter1: IDXGIAdapter1 = adapter;
                let mut out_idx = 0u32;
                while let Ok(output) = adapter1.EnumOutputs(out_idx) {
                    if let Ok(desc) = output.GetDesc() {
                        let r = desc.DesktopCoordinates;
                        if r.left == mon.x
                            && r.top == mon.y
                            && (r.right - r.left) == mon.width
                            && (r.bottom - r.top) == mon.height
                        {
                            let mut device: Option<ID3D11Device> = None;
                            let mut ctx: Option<ID3D11DeviceContext> = None;
                            let hr = D3D11CreateDevice(
                                &adapter1,
                                D3D_DRIVER_TYPE_UNKNOWN,
                                windows::Win32::Foundation::HMODULE::default(),
                                D3D11_CREATE_DEVICE_BGRA_SUPPORT,
                                None,
                                D3D11_SDK_VERSION,
                                Some(&mut device),
                                None,
                                Some(&mut ctx),
                            );
                            if hr.is_ok() {
                                if let (Some(dev), Some(dc)) = (device, ctx) {
                                    if let Ok(out1) = output.cast::<IDXGIOutput1>() {
                                        if let Ok(dupl) = out1.DuplicateOutput(&dev) {
                                            let w = mon.width as u32;
                                            let h = mon.height as u32;
                                            let tex_desc = D3D11_TEXTURE2D_DESC {
                                                Width: w,
                                                Height: h,
                                                MipLevels: 1,
                                                ArraySize: 1,
                                                Format: DXGI_FORMAT_B8G8R8A8_UNORM,
                                                SampleDesc: windows::Win32::Graphics::Dxgi::Common::DXGI_SAMPLE_DESC {
                                                    Count: 1,
                                                    Quality: 0,
                                                },
                                                Usage: D3D11_USAGE_STAGING,
                                                BindFlags: 0,
                                                CPUAccessFlags: D3D11_CPU_ACCESS_READ.0 as u32,
                                                MiscFlags: 0,
                                            };
                                            let mut staging: Option<ID3D11Texture2D> = None;
                                            if dev.CreateTexture2D(&tex_desc, None, Some(&mut staging)).is_ok() {
                                                if let Some(st) = staging {
                                                    self.dxgi = Some(DxgiState {
                                                        device: dev,
                                                        context: dc,
                                                        dupl,
                                                        staging: st,
                                                        width: w,
                                                        height: h,
                                                        target_x: mon.x,
                                                        target_y: mon.y,
                                                        monitor_index: mon.index,
                                                    });
                                                    return true;
                                                }
                                            }
                                        }
                                    }
                                }
                            }
                        }
                    }
                    out_idx += 1;
                }
                adapter_idx += 1;
            }
        }
        self.dxgi_failed_until = Some(Instant::now() + Duration::from_secs(5));
        false
    }

    pub fn capture(&mut self, monitor_index: i32) -> Option<CapturedFrame> {
        attach_input_desktop();
        let monitors = enumerate_monitors();

        // All monitors (-1): use GDI virtual desktop directly
        if monitor_index < 0 {
            self.dxgi = None;
            let (vx, vy, vw, vh) = virtual_desktop_bounds();
            return capture_gdi_region(vx, vy, vw, vh);
        }

        let mon = monitors
            .iter()
            .find(|m| m.index == monitor_index)
            .or_else(|| monitors.first())?
            .clone();

        // Try DXGI Desktop Duplication first
        let need_reinit = match &self.dxgi {
            Some(st) => {
                st.monitor_index != mon.index
                    || st.width != mon.width as u32
                    || st.height != mon.height as u32
                    || st.target_x != mon.x
                    || st.target_y != mon.y
            }
            None => true,
        };
        if need_reinit {
            self.dxgi = None;
            let _ = self.init_dxgi(&mon);
        }

        if let Some(st) = &self.dxgi {
            if let Some(frame) = capture_dxgi_frame(st) {
                return Some(frame);
            }
            // Drop DXGI on access lost and fall through to GDI seamlessly
            self.dxgi = None;
            self.dxgi_failed_until = Some(Instant::now() + Duration::from_secs(3));
        }

        capture_gdi_region(mon.x, mon.y, mon.width, mon.height)
    }
}

fn capture_dxgi_frame(st: &DxgiState) -> Option<CapturedFrame> {
    unsafe {
        let mut info = DXGI_OUTDUPL_FRAME_INFO::default();
        let mut resource = None;
        if st.dupl.AcquireNextFrame(25, &mut info, &mut resource).is_err() {
            return None;
        }
        let Some(res) = resource else {
            let _ = st.dupl.ReleaseFrame();
            return None;
        };
        let Ok(tex) = res.cast::<ID3D11Texture2D>() else {
            let _ = st.dupl.ReleaseFrame();
            return None;
        };
        st.context.CopyResource(&st.staging, &tex);
        let _ = st.dupl.ReleaseFrame();

        let mut mapped = D3D11_MAPPED_SUBRESOURCE::default();
        if st.context.Map(&st.staging, 0, D3D11_MAP_READ, 0, Some(&mut mapped)).is_err() {
            return None;
        }
        let w = st.width as usize;
        let h = st.height as usize;
        let dst_stride = w * 4;
        let src_pitch = mapped.RowPitch as usize;
        let mut bgra = vec![0u8; dst_stride * h];
        let src_ptr = mapped.pData as *const u8;
        for y in 0..h {
            let src_row = std::slice::from_raw_parts(src_ptr.add(y * src_pitch), dst_stride);
            bgra[y * dst_stride..(y + 1) * dst_stride].copy_from_slice(src_row);
        }
        st.context.Unmap(&st.staging, 0);

        let _ = st.device.GetFeatureLevel(); // keep device alive
        Some(CapturedFrame {
            width: w,
            height: h,
            stride: dst_stride,
            bgra,
        })
    }
}

fn capture_gdi_region(x: i32, y: i32, width: i32, height: i32) -> Option<CapturedFrame> {
    if width <= 0 || height <= 0 {
        return None;
    }
    unsafe {
        let screen_dc = GetDC(None);
        if screen_dc.is_invalid() {
            return None;
        }
        let mem_dc = CreateCompatibleDC(Some(screen_dc));
        let bmp = CreateCompatibleBitmap(screen_dc, width, height);
        let old = SelectObject(mem_dc, bmp.into());

        let _ = BitBlt(mem_dc, 0, 0, width, height, Some(screen_dc), x, y, SRCCOPY | CAPTUREBLT);

        // Draw cursor onto GDI bitmap
        let mut ci = CURSORINFO {
            cbSize: std::mem::size_of::<CURSORINFO>() as u32,
            ..Default::default()
        };
        if GetCursorInfo(&mut ci).is_ok() && (ci.flags.0 & CURSOR_SHOWING.0) != 0 && !ci.hCursor.is_invalid() {
            let cx = ci.ptScreenPos.x - x;
            let cy = ci.ptScreenPos.y - y;
            if cx >= -32 && cy >= -32 && cx < width + 32 && cy < height + 32 {
                let _ = DrawIconEx(mem_dc, cx, cy, ci.hCursor.into(), 0, 0, 0, None, DI_NORMAL);
            }
        }

        let mut bmi = BITMAPINFO {
            bmiHeader: BITMAPINFOHEADER {
                biSize: std::mem::size_of::<BITMAPINFOHEADER>() as u32,
                biWidth: width,
                biHeight: -height, // top-down BGRA
                biPlanes: 1,
                biBitCount: 32,
                biCompression: BI_RGB.0,
                ..Default::default()
            },
            ..Default::default()
        };
        let stride = (width as usize) * 4;
        let mut bgra = vec![0u8; stride * (height as usize)];
        let lines = GetDIBits(
            mem_dc,
            bmp,
            0,
            height as u32,
            Some(bgra.as_mut_ptr() as *mut _),
            &mut bmi,
            DIB_RGB_COLORS,
        );

        let _ = SelectObject(mem_dc, old);
        let _ = DeleteObject(bmp.into());
        let _ = DeleteDC(mem_dc);
        let _ = ReleaseDC(None, screen_dc);

        if lines == 0 {
            return None;
        }
        Some(CapturedFrame {
            width: width as usize,
            height: height as usize,
            stride,
            bgra,
        })
    }
}

// =========================================================================
// Native Win32 SendInput & System Actions
// =========================================================================

pub struct NativeInputState {
    held_vks: Mutex<HashSet<u16>>,
}

impl NativeInputState {
    pub fn new() -> Self {
        Self {
            held_vks: Mutex::new(HashSet::new()),
        }
    }

    pub fn inject_mouse(&self, ev: &MouseInputEvent, monitor_index: i32) {
        attach_input_desktop();
        let (vx, vy, vw, vh) = virtual_desktop_bounds();
        let (tx, ty, tw, th) = if monitor_index < 0 {
            (vx, vy, vw, vh)
        } else {
            let mons = enumerate_monitors();
            if let Some(m) = mons.iter().find(|m| m.index == monitor_index).or_else(|| mons.first()) {
                (m.x, m.y, m.width, m.height)
            } else {
                (vx, vy, vw, vh)
            }
        };

        let screen_x = tx as f64 + ev.norm_x.clamp(0.0, 1.0) * (tw as f64);
        let screen_y = ty as f64 + ev.norm_y.clamp(0.0, 1.0) * (th as f64);
        let abs_x = (((screen_x - vx as f64) * 65535.0) / (vw.max(1) as f64)).round() as i32;
        let abs_y = (((screen_y - vy as f64) * 65535.0) / (vh.max(1) as f64)).round() as i32;

        let mut flags = MOUSEEVENTF_ABSOLUTE | MOUSEEVENTF_VIRTUALDESK | MOUSEEVENTF_MOVE;
        let mut mouse_data = 0u32;

        match ev.action {
            1 => match ev.button {
                1 => flags |= MOUSEEVENTF_LEFTDOWN,
                2 => flags |= MOUSEEVENTF_RIGHTDOWN,
                3 => flags |= MOUSEEVENTF_MIDDLEDOWN,
                4 => { flags |= MOUSEEVENTF_XDOWN; mouse_data = 1; }
                5 => { flags |= MOUSEEVENTF_XDOWN; mouse_data = 2; }
                _ => {}
            },
            2 => match ev.button {
                1 => flags |= MOUSEEVENTF_LEFTUP,
                2 => flags |= MOUSEEVENTF_RIGHTUP,
                3 => flags |= MOUSEEVENTF_MIDDLEUP,
                4 => { flags |= MOUSEEVENTF_XUP; mouse_data = 1; }
                5 => { flags |= MOUSEEVENTF_XUP; mouse_data = 2; }
                _ => {}
            },
            3 => {
                flags |= MOUSEEVENTF_WHEEL;
                mouse_data = ev.wheel_delta as i32 as u32;
            }
            4 => {
                flags |= MOUSEEVENTF_HWHEEL;
                mouse_data = ev.wheel_delta as i32 as u32;
            }
            _ => {}
        }

        let input = INPUT {
            r#type: INPUT_MOUSE,
            Anonymous: INPUT_0 {
                mi: MOUSEINPUT {
                    dx: abs_x,
                    dy: abs_y,
                    mouseData: mouse_data,
                    dwFlags: flags,
                    time: 0,
                    dwExtraInfo: 0,
                },
            },
        };
        unsafe {
            SendInput(&[input], std::mem::size_of::<INPUT>() as i32);
        }
    }

    pub fn inject_keyboard(&self, ev: &KeyboardInputEvent) {
        attach_input_desktop();
        if ev.unicode_char != 0 && ev.vk == 0 {
            let mut flags = KEYEVENTF_UNICODE;
            if ev.is_up {
                flags |= KEYEVENTF_KEYUP;
            }
            let inp = INPUT {
                r#type: INPUT_KEYBOARD,
                Anonymous: INPUT_0 {
                    ki: KEYBDINPUT {
                        wVk: VIRTUAL_KEY(0),
                        wScan: ev.unicode_char,
                        dwFlags: flags,
                        time: 0,
                        dwExtraInfo: 0,
                    },
                },
            };
            unsafe { SendInput(&[inp], std::mem::size_of::<INPUT>() as i32); }
            return;
        }

        if let Ok(mut held) = self.held_vks.lock() {
            if ev.is_up {
                held.remove(&ev.vk);
            } else {
                held.insert(ev.vk);
            }
        }

        let mut flags = KEYBD_EVENT_FLAGS(0);
        if ev.is_up {
            flags |= KEYEVENTF_KEYUP;
        }
        if ev.is_extended {
            flags |= KEYEVENTF_EXTENDEDKEY;
        }

        let inp = INPUT {
            r#type: INPUT_KEYBOARD,
            Anonymous: INPUT_0 {
                ki: KEYBDINPUT {
                    wVk: VIRTUAL_KEY(ev.vk),
                    wScan: ev.scan,
                    dwFlags: flags,
                    time: 0,
                    dwExtraInfo: 0,
                },
            },
        };
        unsafe { SendInput(&[inp], std::mem::size_of::<INPUT>() as i32); }
    }

    pub fn release_all_held_keys(&self) {
        let keys: Vec<u16> = self
            .held_vks
            .lock()
            .map(|mut g| g.drain().collect())
            .unwrap_or_default();
        for vk in keys {
            let inp = INPUT {
                r#type: INPUT_KEYBOARD,
                Anonymous: INPUT_0 {
                    ki: KEYBDINPUT {
                        wVk: VIRTUAL_KEY(vk),
                        wScan: 0,
                        dwFlags: KEYEVENTF_KEYUP,
                        time: 0,
                        dwExtraInfo: 0,
                    },
                },
            };
            unsafe { SendInput(&[inp], std::mem::size_of::<INPUT>() as i32); }
        }
    }

    pub fn execute_system_action(&self, kind: SystemActionKind) {
        attach_input_desktop();
        match kind {
            SystemActionKind::LockWorkstation => {
                unsafe { let _ = windows::Win32::System::Shutdown::LockWorkStation(); }
            }
            SystemActionKind::OpenTaskManager | SystemActionKind::CtrlAltDelHint => {
                let _ = std::process::Command::new("taskmgr.exe").spawn();
            }
            SystemActionKind::OpenRunDialog => send_key_chord(&[VK_LWIN.0, VK_R.0]),
            SystemActionKind::SendWinKey => send_key_chord(&[VK_LWIN.0]),
            SystemActionKind::SendAltTab => send_key_chord(&[VK_MENU.0, VK_TAB.0]),
            SystemActionKind::SendPrintScreen => send_key_chord(&[VK_SNAPSHOT.0]),
            SystemActionKind::MoveWindowNextMonitor => move_foreground_window_monitor(1),
            SystemActionKind::MoveWindowPrevMonitor => move_foreground_window_monitor(-1),
            _ => {}
        }
    }
}

fn send_key_chord(vks: &[u16]) {
    let mut inputs = Vec::with_capacity(vks.len() * 2);
    for &vk in vks {
        inputs.push(INPUT {
            r#type: INPUT_KEYBOARD,
            Anonymous: INPUT_0 {
                ki: KEYBDINPUT {
                    wVk: VIRTUAL_KEY(vk),
                    wScan: 0,
                    dwFlags: KEYBD_EVENT_FLAGS(0),
                    time: 0,
                    dwExtraInfo: 0,
                },
            },
        });
    }
    for &vk in vks.iter().rev() {
        inputs.push(INPUT {
            r#type: INPUT_KEYBOARD,
            Anonymous: INPUT_0 {
                ki: KEYBDINPUT {
                    wVk: VIRTUAL_KEY(vk),
                    wScan: 0,
                    dwFlags: KEYEVENTF_KEYUP,
                    time: 0,
                    dwExtraInfo: 0,
                },
            },
        });
    }
    unsafe { SendInput(&inputs, std::mem::size_of::<INPUT>() as i32); }
}

fn move_foreground_window_monitor(delta: i32) {
    let mons = enumerate_monitors();
    if mons.len() < 2 {
        return;
    }
    unsafe {
        let hwnd = GetForegroundWindow();
        if hwnd.is_invalid() {
            return;
        }
        let mut rect = RECT::default();
        if GetWindowRect(hwnd, &mut rect).is_err() {
            return;
        }
        let cx = (rect.left + rect.right) / 2;
        let cy = (rect.top + rect.bottom) / 2;
        let cur_idx = mons
            .iter()
            .position(|m| cx >= m.x && cx < m.x + m.width && cy >= m.y && cy < m.y + m.height)
            .unwrap_or(0) as i32;
        let next_idx = ((cur_idx + delta).rem_euclid(mons.len() as i32)) as usize;
        let cur = &mons[cur_idx as usize];
        let dst = &mons[next_idx];
        let nx = dst.x + (rect.left - cur.x).clamp(0, (dst.width - 120).max(0));
        let ny = dst.y + (rect.top - cur.y).clamp(0, (dst.height - 80).max(0));
        let _ = SetWindowPos(hwnd, None, nx, ny, 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);
    }
}

// =========================================================================
// Win32 Clipboard Text Read / Write
// =========================================================================

pub fn read_clipboard_text() -> Option<String> {
    unsafe {
        if OpenClipboard(Some(HWND::default())).is_err() {
            return None;
        }
        let res = (|| {
            let h = GetClipboardData(CF_UNICODETEXT).ok()?;
            let hglob = windows::Win32::Foundation::HGLOBAL(h.0);
            let ptr = GlobalLock(hglob) as *const u16;
            if ptr.is_null() {
                return None;
            }
            let max_u16 = GlobalSize(hglob) / 2;
            let slice = std::slice::from_raw_parts(ptr, max_u16);
            let len = slice.iter().position(|&c| c == 0).unwrap_or(slice.len());
            let text = String::from_utf16_lossy(&slice[..len]);
            let _ = GlobalUnlock(hglob);
            Some(text)
        })();
        let _ = CloseClipboard();
        res
    }
}

pub fn write_clipboard_text(text: &str) -> bool {
    let wide: Vec<u16> = OsStr::new(text).encode_wide().chain(std::iter::once(0)).collect();
    let byte_len = wide.len() * 2;
    unsafe {
        if OpenClipboard(Some(HWND::default())).is_err() {
            return false;
        }
        let ok = (|| {
            let _ = EmptyClipboard();
            let Ok(hglob) = GlobalAlloc(GMEM_MOVEABLE, byte_len) else {
                return false;
            };
            let ptr = GlobalLock(hglob) as *mut u16;
            if ptr.is_null() {
                return false;
            }
            std::ptr::copy_nonoverlapping(wide.as_ptr(), ptr, wide.len());
            let _ = GlobalUnlock(hglob);
            SetClipboardData(CF_UNICODETEXT, Some(HANDLE(hglob.0))).is_ok()
        })();
        let _ = CloseClipboard();
        ok
    }
}

// =========================================================================
// HostRuntime (Direct TCP + Relay + MQTT-WSS Mesh + LAN Beacon + Embedded Relay)
// =========================================================================

pub type ConsentCallback = Arc<
    dyn Fn(ConsentPromptSnapshot, oneshot::Sender<(bool, SessionPermissions)>) + Send + Sync,
>;
pub type AuditCallback = Arc<dyn Fn(&str, &str, &str, &str, &str) + Send + Sync>;

pub struct HostRuntime {
    running: Arc<AtomicBool>,
    relay_connected: Arc<AtomicBool>,
    mesh_connected: Arc<AtomicBool>,
    embedded_relay_running: Arc<AtomicBool>,
    active_sessions: Arc<AtomicUsize>,
    current_pin: Arc<Mutex<String>>,
    pin_cache: Arc<Mutex<(String, Vec<u8>, String)>>, // (pin, salt, pbkdf2_hash_b64)
    invite_code: Arc<Mutex<String>>,
    public_udp: Arc<Mutex<String>>,
    mapped_tcp_port: Arc<AtomicI32>,
    settings: Arc<Mutex<AppSettings>>,
    paths: StoragePaths,
    on_consent: ConsentCallback,
    on_audit: AuditCallback,
    embedded_hub: Mutex<Option<Arc<RelayHub>>>,
    mesh_semaphore: Arc<Semaphore>,
}

impl HostRuntime {
    pub fn new(
        settings: Arc<Mutex<AppSettings>>,
        paths: StoragePaths,
        on_consent: ConsentCallback,
        on_audit: AuditCallback,
    ) -> Arc<Self> {
        let pin = generate_pin();
        let mut salt = [0u8; 16];
        rand::rng().fill(&mut salt);
        let pin_hash = hash_password(&pin, &salt);

        Arc::new(Self {
            running: Arc::new(AtomicBool::new(false)),
            relay_connected: Arc::new(AtomicBool::new(false)),
            mesh_connected: Arc::new(AtomicBool::new(false)),
            embedded_relay_running: Arc::new(AtomicBool::new(false)),
            active_sessions: Arc::new(AtomicUsize::new(0)),
            current_pin: Arc::new(Mutex::new(pin.clone())),
            pin_cache: Arc::new(Mutex::new((pin, salt.to_vec(), pin_hash))),
            invite_code: Arc::new(Mutex::new(String::new())),
            public_udp: Arc::new(Mutex::new(String::new())),
            mapped_tcp_port: Arc::new(AtomicI32::new(0)),
            settings,
            paths,
            on_consent,
            on_audit,
            embedded_hub: Mutex::new(None),
            mesh_semaphore: Arc::new(Semaphore::new(8)),
        })
    }

    pub fn regenerate_pin(&self) -> String {
        let pin = generate_pin();
        let mut salt = [0u8; 16];
        rand::rng().fill(&mut salt);
        let h = hash_password(&pin, &salt);
        *self.current_pin.lock().unwrap_or_else(|e| e.into_inner()) = pin.clone();
        *self.pin_cache.lock().unwrap_or_else(|e| e.into_inner()) = (pin.clone(), salt.to_vec(), h);
        pin
    }

    pub fn snapshot(&self) -> HostStatusSnapshot {
        let s = self.settings.lock().unwrap_or_else(|e| e.into_inner()).clone();
        HostStatusSnapshot {
            supported: true,
            running: self.running.load(Ordering::SeqCst),
            storm_id: s.storm_id,
            current_pin: self.current_pin.lock().unwrap_or_else(|e| e.into_inner()).clone(),
            local_ip: detect_local_ipv4(),
            public_udp: self.public_udp.lock().unwrap_or_else(|e| e.into_inner()).clone(),
            mapped_tcp_port: self.mapped_tcp_port.load(Ordering::Relaxed).max(0) as u16,
            invite_code: self.invite_code.lock().unwrap_or_else(|e| e.into_inner()).clone(),
            relay_connected: self.relay_connected.load(Ordering::Relaxed),
            mesh_connected: self.mesh_connected.load(Ordering::Relaxed),
            embedded_relay_running: self.embedded_relay_running.load(Ordering::Relaxed),
            active_incoming_sessions: self.active_sessions.load(Ordering::Relaxed),
            monitor_count: enumerate_monitors().len() as i32,
        }
    }

    pub fn start(self: &Arc<Self>, rt: &tokio::runtime::Handle) {
        if self.running.swap(true, Ordering::SeqCst) {
            return;
        }
        let s = self.settings.lock().unwrap_or_else(|e| e.into_inner()).clone();
        log_session_line(&self.paths, &format!("Host starting (StormId={}, DirectPort={})", s.storm_id, s.direct_port));

        // 1. Direct TCP listener
        let me = self.clone();
        rt.spawn(async move { me.run_tcp_listener().await; });

        // 2. NAT probe + InviteCode builder
        let me = self.clone();
        rt.spawn(async move { me.refresh_invite_and_nat().await; });

        // 3. LAN Discovery broadcaster
        let me = self.clone();
        rt.spawn(async move { me.run_lan_broadcaster().await; });

        // 4. Relay control loop (if configured)
        let me = self.clone();
        rt.spawn(async move { me.run_relay_loop().await; });

        // 5. Public MQTT-WSS Mesh signaling listeners (both brokers)
        for &broker in PUBLIC_MQTT_BROKERS {
            let me = self.clone();
            rt.spawn(async move { me.run_public_mesh_listener(broker).await; });
        }

        // 6. Optional Embedded Relay Server
        if s.enable_embedded_relay {
            self.start_embedded_relay(rt);
        }
    }

    pub fn stop(&self) {
        self.running.store(false, Ordering::SeqCst);
        self.relay_connected.store(false, Ordering::SeqCst);
        self.mesh_connected.store(false, Ordering::SeqCst);
        self.stop_embedded_relay();
    }

    pub fn start_embedded_relay(self: &Arc<Self>, rt: &tokio::runtime::Handle) {
        if self.embedded_relay_running.swap(true, Ordering::SeqCst) {
            return;
        }
        let hub = RelayHub::new();
        *self.embedded_hub.lock().unwrap_or_else(|e| e.into_inner()) = Some(hub.clone());
        let flag = self.embedded_relay_running.clone();
        let udp_port = self.settings.lock().unwrap_or_else(|e| e.into_inner()).udp_port;
        let relay_port = storm_connect_protocol::DEFAULT_RELAY_PORT;

        rt.spawn(async move {
            let router = build_relay_router(hub.clone());
            let sd_udp = Arc::new(AtomicBool::new(false));
            let sd2 = sd_udp.clone();
            tokio::spawn(async move {
                let _ = run_udp_signaling(SocketAddr::from(([0, 0, 0, 0], udp_port)), sd2).await;
            });
            if let Ok(listener) = TcpListener::bind(SocketAddr::from(([0, 0, 0, 0], relay_port))).await {
                let _ = axum::serve(
                    listener,
                    router.into_make_service_with_connect_info::<SocketAddr>(),
                )
                .with_graceful_shutdown(async move {
                    while flag.load(Ordering::Relaxed) {
                        tokio::time::sleep(Duration::from_millis(400)).await;
                    }
                    sd_udp.store(true, Ordering::SeqCst);
                    hub.stop();
                })
                .await;
            }
        });
    }

    pub fn stop_embedded_relay(&self) {
        self.embedded_relay_running.store(false, Ordering::SeqCst);
        if let Some(hub) = self.embedded_hub.lock().unwrap_or_else(|e| e.into_inner()).take() {
            hub.stop();
        }
    }

    pub async fn refresh_invite_and_nat(&self) -> String {
        let s = self.settings.lock().unwrap_or_else(|e| e.into_inner()).clone();
        let local_ip = detect_local_ipv4();
        let global_v6 = detect_global_ipv6();
        let stun = probe_stun_endpoint().await;
        let nat = try_nat_pmp_tcp_mapping(s.direct_port, 3600).await;

        let public_ipv4 = nat
            .as_ref()
            .map(|(ip, _)| ip.clone())
            .or_else(|| stun.as_ref().and_then(|ep| ep.split(':').next().map(|x| x.to_string())));
        let mapped_port = nat.as_ref().map(|(_, p)| *p).unwrap_or(0);

        if let Some(ref ep) = stun {
            *self.public_udp.lock().unwrap_or_else(|e| e.into_inner()) = ep.clone();
        }
        self.mapped_tcp_port.store(mapped_port as i32, Ordering::Relaxed);

        let inv = InviteCodePayload {
            storm_id: s.storm_id,
            host_name: s.device_name,
            direct_port: s.direct_port,
            lan_ip: Some(local_ip),
            vpn_ip: None,
            public_ipv4,
            mapped_tcp_port: mapped_port,
            stun_udp_endpoint: stun,
            global_ipv6: global_v6,
        };
        let code = encode_invite_code(&inv).unwrap_or_default();
        *self.invite_code.lock().unwrap_or_else(|e| e.into_inner()) = code.clone();
        code
    }

    async fn run_tcp_listener(self: Arc<Self>) {
        let port = self.settings.lock().unwrap_or_else(|e| e.into_inner()).direct_port;
        let Ok(listener) = TcpListener::bind(SocketAddr::from(([0, 0, 0, 0], port))).await else {
            log_session_line(&self.paths, &format!("TCP listener bind failed on port {port}"));
            return;
        };
        while self.running.load(Ordering::Relaxed) {
            match tokio::time::timeout(Duration::from_secs(1), listener.accept()).await {
                Ok(Ok((stream, peer))) => {
                    let ch = Arc::new(TransportChannel::from_tcp(stream, ConnectionMode::LanDirect));
                    let me = self.clone();
                    let label = peer.ip().to_string();
                    tokio::spawn(async move { me.handle_incoming_channel(ch, label).await; });
                }
                _ => continue,
            }
        }
    }

    async fn run_lan_broadcaster(self: Arc<Self>) {
        while self.running.load(Ordering::Relaxed) {
            let s = self.settings.lock().unwrap_or_else(|e| e.into_inner()).clone();
            if s.enable_lan_discovery {
                let beacon = LanBeaconPacket {
                    storm_id: s.storm_id,
                    host_name: s.device_name,
                    os_name: "Windows".to_string(),
                    monitor_count: enumerate_monitors().len() as i32,
                    direct_port: s.direct_port,
                    local_ip: detect_local_ipv4(),
                    timestamp_unix_ms: chrono::Utc::now().timestamp_millis(),
                };
                let _ = broadcast_lan_beacon(&beacon).await;
            }
            tokio::time::sleep(Duration::from_secs(3)).await;
        }
    }

    async fn run_relay_loop(self: Arc<Self>) {
        while self.running.load(Ordering::Relaxed) {
            let s = self.settings.lock().unwrap_or_else(|e| e.into_inner()).clone();
            if !s.use_relay_fallback || s.relay_url.trim().is_empty() {
                self.relay_connected.store(false, Ordering::Relaxed);
                tokio::time::sleep(Duration::from_secs(3)).await;
                continue;
            }

            let Ok(ctrl) = TransportChannel::connect_ws(&s.relay_url, ConnectionMode::WssRelay, Duration::from_secs(8)).await else {
                self.relay_connected.store(false, Ordering::Relaxed);
                tokio::time::sleep(Duration::from_secs(5)).await;
                continue;
            };

            let reg = RelayRegisterPayload {
                storm_id: s.storm_id.clone(),
                host_name: s.device_name.clone(),
                os_name: "Windows".to_string(),
                monitor_count: enumerate_monitors().len() as i32,
                direct_port: s.direct_port,
                public_udp_endpoint: self.public_udp.lock().unwrap_or_else(|e| e.into_inner()).clone(),
                owner_token: s.relay_owner_token.clone(),
            };
            if let Ok(raw) = serde_json::to_vec(&reg) {
                if ctrl.send_packet(PacketType::RelayRegister, &raw, false).await.is_err() {
                    tokio::time::sleep(Duration::from_secs(5)).await;
                    continue;
                }
            }

            self.relay_connected.store(true, Ordering::Relaxed);
            let mut ping_iv = tokio::time::interval(Duration::from_secs(20));

            while self.running.load(Ordering::Relaxed) && ctrl.is_connected() {
                tokio::select! {
                    pkt_res = ctrl.recv_packet() => {
                        match pkt_res {
                            Ok(Some(pkt)) => {
                                match pkt.packet_type {
                                    PacketType::RelayPaired => {
                                        if let Ok(paired) = serde_json::from_slice::<RelayPairedPayload>(&pkt.payload) {
                                            let pipe_url = build_relay_session_url(&s.relay_url, &paired.session_token, "target");
                                            let me = self.clone();
                                            let peer = paired.peer_storm_id;
                                            tokio::spawn(async move {
                                                if let Ok(pipe) = TransportChannel::connect_ws(&pipe_url, ConnectionMode::WssRelay, Duration::from_secs(8)).await {
                                                    me.handle_incoming_channel(Arc::new(pipe), format!("Relay:{peer}")).await;
                                                }
                                            });
                                        }
                                    }
                                    PacketType::RelayError => {
                                        let reason = String::from_utf8_lossy(&pkt.payload);
                                        log_session_line(&self.paths, &format!("RelayError: {reason}"));
                                        break;
                                    }
                                    _ => {}
                                }
                            }
                            _ => break,
                        }
                    }
                    _ = ping_iv.tick() => {
                        let _ = ctrl.send_packet(PacketType::Ping, &[], false).await;
                    }
                }
            }
            ctrl.close().await;
            self.relay_connected.store(false, Ordering::Relaxed);
            tokio::time::sleep(Duration::from_secs(4)).await;
        }
    }

    async fn run_public_mesh_listener(self: Arc<Self>, broker: &'static str) {
        let mut seen_tokens: HashSet<String> = HashSet::new();
        while self.running.load(Ordering::Relaxed) {
            let s = self.settings.lock().unwrap_or_else(|e| e.into_inner()).clone();
            if !s.use_relay_fallback {
                tokio::time::sleep(Duration::from_secs(4)).await;
                continue;
            }
            let cid = format!("sc_h_{}_{:06x}", s.storm_id, rand::random::<u32>() & 0xFFFFFF);
            let Ok(client) = MqttWssClient::connect(broker, &cid).await else {
                tokio::time::sleep(Duration::from_secs(5)).await;
                continue;
            };
            let topic = format!("sc/v1/s/{}", s.storm_id);
            if client.subscribe(&topic).await.is_err() {
                client.close();
                tokio::time::sleep(Duration::from_secs(5)).await;
                continue;
            }
            self.mesh_connected.store(true, Ordering::Relaxed);

            while self.running.load(Ordering::Relaxed) && client.is_connected() {
                let Some(msg) = client.recv().await else { break; };
                if msg.topic != topic {
                    continue;
                }
                let Ok(val) = serde_json::from_slice::<serde_json::Value>(&msg.payload) else {
                    continue;
                };
                let token = val.get("Token").and_then(|x| x.as_str()).unwrap_or("").trim().to_string();
                let from_id = val.get("FromStormId").and_then(|x| x.as_str()).unwrap_or("").trim().to_string();
                if token.len() < 8 || !seen_tokens.insert(token.clone()) {
                    continue;
                }
                if seen_tokens.len() > 256 {
                    seen_tokens.clear();
                }

                let Ok(permit) = self.mesh_semaphore.clone().try_acquire_owned() else {
                    continue;
                };
                let me = self.clone();
                tokio::spawn(async move {
                    let _permit = permit;
                    let pipe_cid = format!("sc_hp_{}_{:04x}", &token[..token.len().min(8)], rand::random::<u16>());
                    if let Ok(c2) = MqttWssClient::connect(broker, &pipe_cid).await {
                        let c2 = Arc::new(c2);
                        match MqttPipeTransportChannel::new(c2.clone(), token, false).await {
                            Ok(pipe) => {
                                let ch = Arc::new(TransportChannel::from_mqtt_pipe(pipe));
                                me.handle_incoming_channel(ch, format!("Mesh:{from_id}")).await;
                            }
                            Err(_) => c2.close(),
                        }
                    }
                });
            }
            client.close();
            tokio::time::sleep(Duration::from_secs(4)).await;
        }
    }

    async fn handle_incoming_channel(self: Arc<Self>, ch: Arc<TransportChannel>, peer_label: String) {
        self.active_sessions.fetch_add(1, Ordering::SeqCst);
        let res = self.run_host_session(ch.clone(), &peer_label).await;
        ch.close().await;
        self.active_sessions.fetch_sub(1, Ordering::SeqCst);
        if let Err(e) = res {
            log_session_line(&self.paths, &format!("Host session [{peer_label}] ended: {e}"));
        }
    }

    async fn run_host_session(&self, ch: Arc<TransportChannel>, peer_label: &str) -> Result<()> {
        // 1. ECDH P-256 KeyExchange (Host sends first; retransmit once at 1.5s on WSS)
        let crypto = Arc::new(CryptoSession::new());
        let pub_key = *crypto.local_public_key_uncompressed();
        ch.send_packet(PacketType::KeyExchange, &pub_key, false).await?;

        let peer_pub = {
            let mut got = None;
            for attempt in 0..2 {
                match tokio::time::timeout(Duration::from_millis(1800), ch.recv_packet()).await {
                    Ok(Ok(Some(pkt))) if pkt.packet_type == PacketType::KeyExchange => {
                        got = Some(pkt.payload);
                        break;
                    }
                    Err(_) if attempt == 0 && ch.mode() == ConnectionMode::WssRelay => {
                        let _ = ch.send_packet(PacketType::KeyExchange, &pub_key, false).await;
                    }
                    _ => break,
                }
            }
            got.ok_or_else(|| anyhow::anyhow!("Peer KeyExchange timed out"))?
        };
        let sas = crypto.derive_keys(&peer_pub, false)?;

        // 2. Send Hello & AuthChallenge
        let s = self.settings.lock().unwrap_or_else(|e| e.into_inner()).clone();
        let monitors = enumerate_monitors();
        let hello = HelloPayload {
            storm_id: s.storm_id.clone(),
            host_name: s.device_name.clone(),
            os_name: "Windows".to_string(),
            app_version: env!("CARGO_PKG_VERSION").to_string(),
            monitor_count: monitors.len() as i32,
            requires_auth: true,
        };
        ch.send_encrypted(&crypto, PacketType::Hello, &serde_json::to_vec(&hello)?, false).await?;

        let mut challenge_nonce = [0u8; 32];
        rand::rng().fill(&mut challenge_nonce);
        let (_, pin_salt, pin_hash) = self.pin_cache.lock().unwrap_or_else(|e| e.into_inner()).clone();
        let active_salt = if s.allow_unattended && !s.unattended_salt_b64.is_empty() {
            B64.decode(&s.unattended_salt_b64).unwrap_or(pin_salt.clone())
        } else {
            pin_salt.clone()
        };

        let challenge = AuthChallengePayload {
            salt: B64.encode(&active_salt),
            nonce_challenge: B64.encode(challenge_nonce),
            allow_pin_consent: s.allow_pin_consent,
            allow_unattended: s.allow_unattended && !s.unattended_password_hash.is_empty(),
        };
        ch.send_encrypted(&crypto, PacketType::AuthRequest, &serde_json::to_vec(&challenge)?, false).await?;

        // 3. Authenticate (max 5 attempts)
        let mut permissions = s.default_permissions.clone();
        let mut authed = false;
        for _ in 0..5 {
            let Ok(Ok(Some(pkt))) = tokio::time::timeout(Duration::from_secs(60), ch.recv_encrypted(&crypto)).await else {
                return Ok(());
            };
            if pkt.packet_type != PacketType::AuthRequest {
                continue;
            }
            let Ok(req) = serde_json::from_slice::<AuthRequestPayload>(&pkt.payload) else {
                continue;
            };
            let mode = AuthMode::from_u8(req.mode);
            if mode == AuthMode::UnattendedPassword && s.allow_unattended && !s.unattended_password_hash.is_empty() {
                if verify_challenge_proof(&s.unattended_password_hash, &challenge_nonce, &req.pin_or_password_proof) {
                    authed = true;
                    let resp = AuthResponsePayload {
                        accepted: true,
                        pending_consent: false,
                        reason: "Unattended authenticated".into(),
                        permissions: permissions.clone(),
                    };
                    ch.send_encrypted(&crypto, PacketType::AuthResponse, &serde_json::to_vec(&resp)?, false).await?;
                    (self.on_audit)("Incoming", &req.client_name, ch.mode().as_label(), "Accepted", "Unattended");
                    break;
                }
            } else if s.allow_pin_consent {
                // Check PIN match first (against pin_salt or active_salt)
                let pin_ok = verify_challenge_proof(&pin_hash, &challenge_nonce, &req.pin_or_password_proof) || {
                    let cur_pin = self.current_pin.lock().unwrap_or_else(|e| e.into_inner()).clone();
                    let expected_hash = hash_password(&cur_pin, &active_salt);
                    verify_challenge_proof(&expected_hash, &challenge_nonce, &req.pin_or_password_proof)
                };
                if pin_ok {
                    authed = true;
                    let resp = AuthResponsePayload {
                        accepted: true,
                        pending_consent: false,
                        reason: "PIN verified".into(),
                        permissions: permissions.clone(),
                    };
                    ch.send_encrypted(&crypto, PacketType::AuthResponse, &serde_json::to_vec(&resp)?, false).await?;
                    (self.on_audit)("Incoming", &req.client_name, ch.mode().as_label(), "Accepted", "PIN");
                    break;
                } else if req.pin_or_password_proof.trim().is_empty() {
                    // Interactive user consent prompt
                    let pending = AuthResponsePayload {
                        accepted: false,
                        pending_consent: true,
                        reason: "Waiting for host consent".into(),
                        permissions: permissions.clone(),
                    };
                    ch.send_encrypted(&crypto, PacketType::AuthResponse, &serde_json::to_vec(&pending)?, false).await?;

                    let (dtx, drx) = oneshot::channel();
                    let prompt = ConsentPromptSnapshot {
                        request_id: format!("{:016x}", rand::random::<u64>()),
                        client_storm_id: req.client_storm_id.clone(),
                        client_name: req.client_name.clone(),
                        mode: ch.mode().as_label().to_string(),
                        sas_fingerprint: sas.clone(),
                    };
                    (self.on_consent)(prompt, dtx);

                    let decision = tokio::time::timeout(Duration::from_secs(45), drx)
                        .await
                        .ok()
                        .and_then(|r| r.ok())
                        .unwrap_or((false, permissions.clone()));
                    permissions = decision.1;
                    let cdec = ConsentDecisionPayload {
                        accepted: decision.0,
                        permissions: permissions.clone(),
                    };
                    ch.send_encrypted(&crypto, PacketType::ConsentDecision, &serde_json::to_vec(&cdec)?, false).await?;
                    if decision.0 {
                        authed = true;
                        (self.on_audit)("Incoming", &req.client_name, ch.mode().as_label(), "Accepted", "Consent");
                        break;
                    } else {
                        (self.on_audit)("Incoming", &req.client_name, ch.mode().as_label(), "Rejected", "Consent denied");
                        return Ok(());
                    }
                }
            }

            let rej = AuthResponsePayload {
                accepted: false,
                pending_consent: false,
                reason: "Invalid PIN or password".into(),
                permissions: SessionPermissions::default(),
            };
            ch.send_encrypted(&crypto, PacketType::AuthResponse, &serde_json::to_vec(&rej)?, false).await?;
        }

        if !authed {
            (self.on_audit)("Incoming", peer_label, ch.mode().as_label(), "Denied", "Auth failed");
            return Ok(());
        }

        // 4. Send MonitorList
        ch.send_encrypted(&crypto, PacketType::MonitorList, &serde_json::to_vec(&monitors)?, false).await?;

        // 5. Launch video streaming task
        let stop_flag = Arc::new(AtomicBool::new(false));
        let active_mon = Arc::new(AtomicI32::new(0));
        let quality = Arc::new(AtomicU8::new(s.video_quality.clamp(30, 92)));
        let force_keyframe = Arc::new(AtomicBool::new(true));

        let v_stop = stop_flag.clone();
        let v_mon = active_mon.clone();
        let v_qual = quality.clone();
        let v_kf = force_keyframe.clone();
        let v_ch = ch.clone();
        let v_crypto = crypto.clone();
        let target_fps = s.video_fps.clamp(5, 60) as u64;
        let is_relay = ch.mode() == ConnectionMode::WssRelay;

        let video_task = tokio::spawn(async move {
            let mut capturer = ScreenCapturer::new();
            let mut encoder = TileDeltaEncoder::new();
            let frame_iv = Duration::from_millis((1000 / target_fps).max(16));

            while !v_stop.load(Ordering::Relaxed) && v_ch.is_connected() {
                let t0 = Instant::now();
                let mon_idx = v_mon.load(Ordering::Relaxed);
                let q = v_qual.load(Ordering::Relaxed);
                let kf = v_kf.swap(false, Ordering::SeqCst);

                let frame_opt = tokio::task::block_in_place(|| capturer.capture(mon_idx));
                if let Some(frame) = frame_opt {
                    if is_relay {
                        let packets = tokio::task::block_in_place(|| {
                            encoder.encode_atomic_packets(&frame, q.min(68), kf, 1280, 10_500)
                        });
                        for upd in packets {
                            let body = serialize_video_update(&upd);
                            if v_ch.send_encrypted(&v_crypto, PacketType::VideoFrameTiles, &body, false).await.is_err() {
                                v_stop.store(true, Ordering::SeqCst);
                                break;
                            }
                        }
                    } else {
                        let upd_opt = tokio::task::block_in_place(|| encoder.encode(&frame, q, kf, 1920));
                        if let Some(upd) = upd_opt {
                            let ptype = if upd.is_full_frame {
                                PacketType::VideoFrameFull
                            } else {
                                PacketType::VideoFrameTiles
                            };
                            let body = serialize_video_update(&upd);
                            if v_ch.send_encrypted(&v_crypto, ptype, &body, false).await.is_err() {
                                v_stop.store(true, Ordering::SeqCst);
                                break;
                            }
                        }
                    }
                }
                let elapsed = t0.elapsed();
                if elapsed < frame_iv {
                    tokio::time::sleep(frame_iv - elapsed).await;
                }
            }
        });

        // 6. Clipboard watcher task (Host -> Client)
        let last_clip_hash = Arc::new(Mutex::new(String::new()));
        let c_stop = stop_flag.clone();
        let c_ch = ch.clone();
        let c_crypto = crypto.clone();
        let c_hash = last_clip_hash.clone();
        let allow_clip = permissions.allow_clipboard;
        let clip_task = tokio::spawn(async move {
            if !allow_clip {
                return;
            }
            while !c_stop.load(Ordering::Relaxed) && c_ch.is_connected() {
                tokio::time::sleep(Duration::from_millis(800)).await;
                if let Some(txt) = read_clipboard_text() {
                    if !txt.is_empty() && txt.len() <= 512 * 1024 {
                        let h = format!("{:x}", Sha256::digest(txt.as_bytes()));
                        let changed = {
                            let mut g = c_hash.lock().unwrap_or_else(|e| e.into_inner());
                            if *g != h {
                                *g = h.clone();
                                true
                            } else {
                                false
                            }
                        };
                        if changed {
                            let payload = ClipboardPayload {
                                is_image: false,
                                text: Some(txt),
                                png_bytes: None,
                                content_hash: h,
                            };
                            if let Ok(raw) = serde_json::to_vec(&payload) {
                                let _ = c_ch.send_encrypted(&c_crypto, PacketType::ClipboardData, &raw, true).await;
                            }
                        }
                    }
                }
            }
        });

        // 7. Incoming packet loop
        let input = NativeInputState::new();
        struct ActiveUpload {
            file: File,
            path: PathBuf,
            received: i64,
            total: i64,
            expected_sha: String,
            hasher: Sha256,
        }
        let mut uploads: HashMap<String, ActiveUpload> = HashMap::new();

        while !stop_flag.load(Ordering::Relaxed) && ch.is_connected() {
            let pkt = match ch.recv_encrypted(&crypto).await {
                Ok(Some(p)) => p,
                _ => break,
            };
            match pkt.packet_type {
                PacketType::Disconnect => break,
                PacketType::Ping => {
                    let _ = ch.send_encrypted(&crypto, PacketType::Pong, &pkt.payload, false).await;
                }
                PacketType::MonitorSelect => {
                    if let Ok((idx, q)) = decode_monitor_select(&pkt.payload) {
                        active_mon.store(idx, Ordering::Relaxed);
                        if let Some(qv) = q {
                            quality.store(qv.clamp(25, 95) as u8, Ordering::Relaxed);
                        }
                        force_keyframe.store(true, Ordering::SeqCst);
                    }
                }
                PacketType::InputMouse if permissions.allow_control => {
                    if let Ok(ev) = MouseInputEvent::from_bytes(&pkt.payload) {
                        input.inject_mouse(&ev, active_mon.load(Ordering::Relaxed));
                    }
                }
                PacketType::InputKeyboard if permissions.allow_control => {
                    if let Ok(ev) = KeyboardInputEvent::from_bytes(&pkt.payload) {
                        input.inject_keyboard(&ev);
                    }
                }
                PacketType::SessionAction if permissions.allow_system_actions => {
                    if let Some(&b) = pkt.payload.first() {
                        if let Some(kind) = SystemActionKind::from_u8(b) {
                            if kind == SystemActionKind::RequestKeyFrame {
                                force_keyframe.store(true, Ordering::SeqCst);
                            } else {
                                input.execute_system_action(kind);
                            }
                        }
                    }
                }
                PacketType::ClipboardData if permissions.allow_clipboard => {
                    if let Ok(cp) = serde_json::from_slice::<ClipboardPayload>(&pkt.payload) {
                        if let Some(txt) = cp.text {
                            let h = format!("{:x}", Sha256::digest(txt.as_bytes()));
                            *last_clip_hash.lock().unwrap_or_else(|e| e.into_inner()) = h;
                            write_clipboard_text(&txt);
                        }
                    }
                }
                PacketType::ChatMessage => {
                    if let Ok(msg) = serde_json::from_slice::<ChatMessagePayload>(&pkt.payload) {
                        log_session_line(&self.paths, &format!("Chat from {}: {}", msg.sender_name, msg.text));
                    }
                }
                PacketType::FileListReq if permissions.allow_file_transfer => {
                    let req_path = String::from_utf8_lossy(&pkt.payload).to_string();
                    let resp = list_directory(&req_path);
                    let _ = ch.send_encrypted(&crypto, PacketType::FileListResp, &serde_json::to_vec(&resp)?, true).await;
                }
                PacketType::FileOperationReq if permissions.allow_file_transfer => {
                    if let Ok(op) = serde_json::from_slice::<FileOperationRequestPayload>(&pkt.payload) {
                        let resp = execute_file_operation(&op);
                        let _ = ch.send_encrypted(&crypto, PacketType::FileOperationResp, &serde_json::to_vec(&resp)?, false).await;
                    }
                }
                PacketType::FileTransferInit if permissions.allow_file_transfer => {
                    if let Ok(init) = serde_json::from_slice::<FileTransferInitPayload>(&pkt.payload) {
                        let tid = init.transfer_id.trim().to_string();
                        if init.is_upload_to_remote {
                            let safe_name = sanitize_file_name(&init.file_name);
                            let req_dir = init.remote_path.trim();
                            let has_traversal = PathBuf::from(req_dir)
                                .components()
                                .any(|c| matches!(c, std::path::Component::ParentDir));
                            let dst_dir = if req_dir.is_empty() || has_traversal {
                                self.paths.downloads_dir.clone()
                            } else {
                                PathBuf::from(req_dir)
                            };
                            let _ = std::fs::create_dir_all(&dst_dir);
                            let dst_path = dst_dir.join(&safe_name);
                            match File::create(&dst_path) {
                                Ok(f) => {
                                    uploads.insert(
                                        tid,
                                        ActiveUpload {
                                            file: f,
                                            path: dst_path,
                                            received: 0,
                                            total: init.total_bytes,
                                            expected_sha: init.sha256_hex,
                                            hasher: Sha256::new(),
                                        },
                                    );
                                }
                                Err(e) => {
                                    let ack = FileTransferAckPayload {
                                        transfer_id: tid,
                                        success: false,
                                        bytes_received: 0,
                                        message: format!("Cannot create file: {e}"),
                                    };
                                    let _ = ch.send_encrypted(&crypto, PacketType::FileTransferAck, &serde_json::to_vec(&ack)?, false).await;
                                }
                            }
                        } else {
                            // Client requested download from host
                            let src_path = PathBuf::from(init.remote_path.trim());
                            let ch_dl = ch.clone();
                            let cr_dl = crypto.clone();
                            tokio::spawn(async move {
                                let _ = stream_file_to_peer(ch_dl, cr_dl, tid, src_path).await;
                            });
                        }
                    }
                }
                PacketType::FileTransferChunk if permissions.allow_file_transfer => {
                    if let Ok((tid, data)) = decode_file_chunk(&pkt.payload) {
                        if let Some(up) = uploads.get_mut(&tid) {
                            if up.file.write_all(data).is_ok() {
                                up.hasher.update(data);
                                up.received += data.len() as i64;
                                if up.received >= up.total {
                                    let done = uploads.remove(&tid).unwrap();
                                    drop(done.file);
                                    let actual = format!("{:X}", done.hasher.finalize());
                                    let ok = done.expected_sha.is_empty()
                                        || actual.eq_ignore_ascii_case(&done.expected_sha);
                                    if !ok {
                                        let _ = std::fs::remove_file(&done.path);
                                    }
                                    let ack = FileTransferAckPayload {
                                        transfer_id: tid,
                                        success: ok,
                                        bytes_received: done.received,
                                        message: if ok { "Upload verified (SHA-256 OK)".into() } else { "SHA-256 mismatch".into() },
                                    };
                                    let _ = ch.send_encrypted(&crypto, PacketType::FileTransferAck, &serde_json::to_vec(&ack)?, false).await;
                                }
                            }
                        }
                    }
                }
                _ => {}
            }
        }

        stop_flag.store(true, Ordering::SeqCst);
        input.release_all_held_keys();
        video_task.abort();
        clip_task.abort();
        Ok(())
    }
}

async fn stream_file_to_peer(
    ch: Arc<TransportChannel>,
    crypto: Arc<CryptoSession>,
    tid: String,
    src_path: PathBuf,
) -> Result<()> {
    let mut f = File::open(&src_path)?;
    let meta = f.metadata()?;
    let total = meta.len() as i64;
    let file_name = src_path
        .file_name()
        .map(|s| s.to_string_lossy().to_string())
        .unwrap_or_else(|| "file.bin".to_string());

    // Precompute SHA-256
    let mut hasher = Sha256::new();
    let mut buf = vec![0u8; FILE_CHUNK_SIZE];
    loop {
        let n = f.read(&mut buf)?;
        if n == 0 {
            break;
        }
        hasher.update(&buf[..n]);
    }
    let sha_hex = format!("{:X}", hasher.finalize());

    let init = FileTransferInitPayload {
        transfer_id: tid.clone(),
        is_upload_to_remote: false,
        remote_path: src_path.to_string_lossy().to_string(),
        file_name,
        total_bytes: total,
        sha256_hex: sha_hex,
    };
    ch.send_encrypted(&crypto, PacketType::FileTransferInit, &serde_json::to_vec(&init)?, false).await?;

    let mut f2 = File::open(&src_path)?;
    loop {
        let n = f2.read(&mut buf)?;
        if n == 0 {
            break;
        }
        let chunk_payload = encode_file_chunk(&tid, &buf[..n]);
        ch.send_encrypted(&crypto, PacketType::FileTransferChunk, &chunk_payload, false).await?;
    }
    Ok(())
}
