//! Custom-drawn Win32 System Tray icon and HYPER VELVET themed popup menu (Law 69).

#![cfg(target_os = "windows")]

use std::ffi::OsStr;
use std::os::windows::ffi::OsStrExt;
use std::ptr;
use std::sync::{Arc, Mutex};

use storm_connect_core::models::{theme_tray_colors, TrayThemeColors};
use windows_sys::Win32::Foundation::{HWND, LPARAM, LRESULT, POINT, RECT, WPARAM};
use windows_sys::Win32::Graphics::Gdi::{
    BeginPaint, CreateFontW, CreatePen, CreateSolidBrush, DeleteObject, DrawTextW, EndPaint,
    FillRect, GetMonitorInfoW, InvalidateRect, LineTo, MonitorFromPoint, MoveToEx, SelectObject,
    SetBkMode, SetTextColor, CLEARTYPE_QUALITY, CLIP_DEFAULT_PRECIS, DEFAULT_CHARSET,
    DEFAULT_PITCH, DT_LEFT, DT_SINGLELINE, DT_VCENTER, FF_SWISS, FW_BOLD, FW_NORMAL, MONITORINFO,
    MONITOR_DEFAULTTONEAREST, OUT_DEFAULT_PRECIS, PAINTSTRUCT, PS_SOLID, TRANSPARENT,
};
use windows_sys::Win32::System::LibraryLoader::GetModuleHandleW;
use windows_sys::Win32::UI::Shell::{
    Shell_NotifyIconW, NIF_ICON, NIF_MESSAGE, NIF_TIP, NIM_ADD, NIM_DELETE, NIM_MODIFY,
    NOTIFYICONDATAW,
};
use windows_sys::Win32::UI::WindowsAndMessaging::{
    CreateWindowExW, DefWindowProcW, DestroyWindow, DispatchMessageW, GetClientRect, GetCursorPos,
    GetMessageW, GetWindowLongPtrW, LoadCursorW, LoadIconW, LoadImageW, PostMessageW,
    PostQuitMessage, RegisterClassW, SetForegroundWindow, SetWindowLongPtrW, SetWindowPos,
    ShowWindow, TranslateMessage, CW_USEDEFAULT, GWLP_USERDATA, HICON, HWND_TOPMOST, IDC_ARROW,
    IDI_APPLICATION, IMAGE_ICON, LR_DEFAULTSIZE, LR_LOADFROMFILE, MSG,
    SWP_SHOWWINDOW, SW_HIDE, WA_INACTIVE, WM_ACTIVATE, WM_APP, WM_CONTEXTMENU, WM_DESTROY,
    WM_ERASEBKGND, WM_KEYDOWN, WM_KILLFOCUS, WM_LBUTTONDBLCLK, WM_LBUTTONUP, WM_MOUSEMOVE,
    WM_PAINT, WM_RBUTTONUP, WNDCLASSW, WS_CLIPSIBLINGS, WS_EX_TOOLWINDOW, WS_EX_TOPMOST, WS_POPUP,
};

const WM_TRAY_ICON: u32 = WM_APP + 42;
const WM_UPDATE_TOOLTIP: u32 = WM_APP + 43;
const WM_EXIT_TRAY_THREAD: u32 = WM_APP + 44;
const WM_REFRESH_MENU: u32 = WM_APP + 45;
const VK_ESCAPE: u16 = 0x001B;

const MENU_WIDTH: i32 = 248;
const ITEM_HEIGHT: i32 = 34;
const SEP_HEIGHT: i32 = 9;
const PAD_V: i32 = 5;
const MENU_HEIGHT: i32 = PAD_V * 2 + ITEM_HEIGHT * 3 + SEP_HEIGHT;

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum TrayAction {
    ShowWindow,
    About,
    Exit,
}

#[derive(Clone)]
struct TrayShared {
    colors: TrayThemeColors,
    lang: String,
    tooltip: String,
}

pub struct TrayHandle {
    hwnd: isize,
    shared: Arc<Mutex<TrayShared>>,
}

impl TrayHandle {
    pub fn update_theme(&self, theme: &str, accent: &str) {
        if let Ok(mut s) = self.shared.lock() {
            s.colors = theme_tray_colors(theme, accent);
        }
        if self.hwnd != 0 {
            unsafe { PostMessageW(self.hwnd as HWND, WM_REFRESH_MENU, 0, 0); }
        }
    }

    pub fn update_language(&self, lang: &str) {
        if let Ok(mut s) = self.shared.lock() {
            s.lang = lang.to_string();
        }
        if self.hwnd != 0 {
            unsafe { PostMessageW(self.hwnd as HWND, WM_REFRESH_MENU, 0, 0); }
        }
    }

    pub fn destroy(&self) {
        if self.hwnd != 0 {
            unsafe { PostMessageW(self.hwnd as HWND, WM_EXIT_TRAY_THREAD, 0, 0); }
        }
    }
}

struct ThreadCtx {
    on_action: Box<dyn Fn(TrayAction) + Send + Sync>,
    shared: Arc<Mutex<TrayShared>>,
    nid: NOTIFYICONDATAW,
    menu_hwnd: HWND,
    hovered_idx: i32,
}

fn to_wide(s: &str) -> Vec<u16> {
    OsStr::new(s).encode_wide().chain(std::iter::once(0)).collect()
}

fn menu_labels(lang: &str) -> (&'static str, &'static str, &'static str) {
    if lang.eq_ignore_ascii_case("ru") || lang.eq_ignore_ascii_case("be") || lang.eq_ignore_ascii_case("uk") {
        ("Открыть STORM CONNECT", "О программе", "Выход")
    } else {
        ("Open STORM CONNECT", "About STORM CONNECT", "Exit")
    }
}

fn item_rect(idx: i32) -> RECT {
    let top = match idx {
        0 => PAD_V,
        1 => PAD_V + ITEM_HEIGHT,
        _ => PAD_V + ITEM_HEIGHT * 2 + SEP_HEIGHT,
    };
    RECT {
        left: 4,
        top,
        right: MENU_WIDTH - 4,
        bottom: top + ITEM_HEIGHT,
    }
}

fn hit_test(y: i32) -> i32 {
    for idx in 0..3 {
        let r = item_rect(idx);
        if y >= r.top && y < r.bottom {
            return idx;
        }
    }
    -1
}

pub fn spawn_tray(
    theme: &str,
    accent: &str,
    lang: &str,
    on_action: impl Fn(TrayAction) + Send + Sync + 'static,
) -> TrayHandle {
    let shared = Arc::new(Mutex::new(TrayShared {
        colors: theme_tray_colors(theme, accent),
        lang: lang.to_string(),
        tooltip: "STORM CONNECT".to_string(),
    }));
    let shared_t = shared.clone();
    let (tx, rx) = std::sync::mpsc::channel::<isize>();

    std::thread::spawn(move || unsafe {
        let hinst = GetModuleHandleW(ptr::null());
        let host_cls = to_wide("StormConnectTrayHostCls");
        let menu_cls = to_wide("StormConnectTrayMenuCls");

        let wc_host = WNDCLASSW {
            lpfnWndProc: Some(host_wnd_proc),
            hInstance: hinst,
            lpszClassName: host_cls.as_ptr(),
            ..std::mem::zeroed()
        };
        RegisterClassW(&wc_host);

        let wc_menu = WNDCLASSW {
            lpfnWndProc: Some(menu_wnd_proc),
            hInstance: hinst,
            hCursor: LoadCursorW(ptr::null_mut(), IDC_ARROW),
            lpszClassName: menu_cls.as_ptr(),
            ..std::mem::zeroed()
        };
        RegisterClassW(&wc_menu);

        let hwnd = CreateWindowExW(
            0,
            host_cls.as_ptr(),
            to_wide("STORM CONNECT Tray").as_ptr(),
            0,
            0,
            0,
            0,
            0,
            ptr::null_mut(),
            ptr::null_mut(),
            hinst,
            ptr::null(),
        );

        let menu_hwnd = CreateWindowExW(
            WS_EX_TOPMOST | WS_EX_TOOLWINDOW,
            menu_cls.as_ptr(),
            to_wide("").as_ptr(),
            WS_POPUP | WS_CLIPSIBLINGS,
            CW_USEDEFAULT,
            CW_USEDEFAULT,
            MENU_WIDTH,
            MENU_HEIGHT,
            hwnd,
            ptr::null_mut(),
            hinst,
            ptr::null(),
        );

        // Load embedded resource icon (ID 1 from winres) or fallback AppIcon.ico
        let mut hicon: HICON = LoadIconW(hinst, 1 as *const u16);
        if hicon.is_null() {
            let ico_path = std::env::current_exe()
                .ok()
                .and_then(|p| p.parent().map(|d| d.join("AppIcon.ico")))
                .unwrap_or_default();
            if ico_path.exists() {
                let w = to_wide(&ico_path.to_string_lossy());
                hicon = LoadImageW(ptr::null_mut(), w.as_ptr(), IMAGE_ICON, 0, 0, LR_LOADFROMFILE | LR_DEFAULTSIZE) as HICON;
            }
        }
        if hicon.is_null() {
            hicon = LoadIconW(ptr::null_mut(), IDI_APPLICATION);
        }

        let mut nid: NOTIFYICONDATAW = std::mem::zeroed();
        nid.cbSize = std::mem::size_of::<NOTIFYICONDATAW>() as u32;
        nid.hWnd = hwnd;
        nid.uID = 101;
        nid.uFlags = NIF_ICON | NIF_MESSAGE | NIF_TIP;
        nid.uCallbackMessage = WM_TRAY_ICON;
        nid.hIcon = hicon;
        let tip_w = to_wide("STORM CONNECT");
        let n = tip_w.len().min(nid.szTip.len());
        nid.szTip[..n].copy_from_slice(&tip_w[..n]);

        Shell_NotifyIconW(NIM_ADD, &nid);

        let ctx = Box::new(ThreadCtx {
            on_action: Box::new(on_action),
            shared: shared_t,
            nid,
            menu_hwnd,
            hovered_idx: -1,
        });
        let ctx_ptr = Box::into_raw(ctx);
        SetWindowLongPtrW(hwnd, GWLP_USERDATA, ctx_ptr as isize);
        SetWindowLongPtrW(menu_hwnd, GWLP_USERDATA, ctx_ptr as isize);

        let _ = tx.send(hwnd as isize);

        let mut msg: MSG = std::mem::zeroed();
        while GetMessageW(&mut msg, ptr::null_mut(), 0, 0) > 0 {
            TranslateMessage(&msg);
            DispatchMessageW(&msg);
        }

        let ctx_box = Box::from_raw(ctx_ptr);
        Shell_NotifyIconW(NIM_DELETE, &ctx_box.nid);
        DestroyWindow(menu_hwnd);
        DestroyWindow(hwnd);
    });

    let hwnd = rx.recv().unwrap_or(0);
    TrayHandle { hwnd, shared }
}

unsafe extern "system" fn host_wnd_proc(hwnd: HWND, msg: u32, wparam: WPARAM, lparam: LPARAM) -> LRESULT {
    let ctx_ptr = GetWindowLongPtrW(hwnd, GWLP_USERDATA) as *mut ThreadCtx;
    if ctx_ptr.is_null() {
        return DefWindowProcW(hwnd, msg, wparam, lparam);
    }
    let ctx = &mut *ctx_ptr;

    match msg {
        WM_TRAY_ICON => {
            let ev = (lparam & 0xFFFF) as u32;
            if ev == WM_LBUTTONDBLCLK || ev == WM_LBUTTONUP {
                (ctx.on_action)(TrayAction::ShowWindow);
            } else if ev == WM_RBUTTONUP || ev == WM_CONTEXTMENU {
                let mut pt: POINT = std::mem::zeroed();
                GetCursorPos(&mut pt);
                let mon = MonitorFromPoint(pt, MONITOR_DEFAULTTONEAREST);
                let mut mi: MONITORINFO = std::mem::zeroed();
                mi.cbSize = std::mem::size_of::<MONITORINFO>() as u32;
                let mut x = pt.x;
                let mut y = pt.y - MENU_HEIGHT;
                if GetMonitorInfoW(mon, &mut mi) != 0 {
                    let wa = mi.rcWork;
                    if x + MENU_WIDTH > wa.right { x = wa.right - MENU_WIDTH - 4; }
                    if x < wa.left { x = wa.left + 4; }
                    if y < wa.top { y = pt.y; }
                    if y + MENU_HEIGHT > wa.bottom { y = wa.bottom - MENU_HEIGHT - 4; }
                }
                ctx.hovered_idx = -1;
                SetWindowPos(ctx.menu_hwnd, HWND_TOPMOST, x, y, MENU_WIDTH, MENU_HEIGHT, SWP_SHOWWINDOW);
                SetForegroundWindow(ctx.menu_hwnd);
                InvalidateRect(ctx.menu_hwnd, ptr::null(), 1);
            }
            0
        }
        WM_REFRESH_MENU => {
            InvalidateRect(ctx.menu_hwnd, ptr::null(), 1);
            0
        }
        WM_UPDATE_TOOLTIP => {
            if let Ok(s) = ctx.shared.lock() {
                let w = to_wide(&s.tooltip);
                let n = w.len().min(ctx.nid.szTip.len());
                ctx.nid.szTip.fill(0);
                ctx.nid.szTip[..n].copy_from_slice(&w[..n]);
                Shell_NotifyIconW(NIM_MODIFY, &ctx.nid);
            }
            0
        }
        WM_EXIT_TRAY_THREAD => {
            PostQuitMessage(0);
            0
        }
        WM_DESTROY => {
            PostQuitMessage(0);
            0
        }
        _ => DefWindowProcW(hwnd, msg, wparam, lparam),
    }
}

unsafe extern "system" fn menu_wnd_proc(hwnd: HWND, msg: u32, wparam: WPARAM, lparam: LPARAM) -> LRESULT {
    let ctx_ptr = GetWindowLongPtrW(hwnd, GWLP_USERDATA) as *mut ThreadCtx;
    if ctx_ptr.is_null() {
        return DefWindowProcW(hwnd, msg, wparam, lparam);
    }
    let ctx = &mut *ctx_ptr;

    match msg {
        WM_ERASEBKGND => 1,
        WM_MOUSEMOVE => {
            let y = ((lparam >> 16) & 0xFFFF) as i16 as i32;
            let idx = hit_test(y);
            if idx != ctx.hovered_idx {
                ctx.hovered_idx = idx;
                InvalidateRect(hwnd, ptr::null(), 0);
            }
            0
        }
        WM_LBUTTONUP => {
            let y = ((lparam >> 16) & 0xFFFF) as i16 as i32;
            let idx = hit_test(y);
            ShowWindow(hwnd, SW_HIDE);
            match idx {
                0 => (ctx.on_action)(TrayAction::ShowWindow),
                1 => (ctx.on_action)(TrayAction::About),
                2 => (ctx.on_action)(TrayAction::Exit),
                _ => {}
            }
            0
        }
        WM_KEYDOWN => {
            if (wparam as u16) == VK_ESCAPE {
                ShowWindow(hwnd, SW_HIDE);
            }
            0
        }
        WM_KILLFOCUS => {
            ShowWindow(hwnd, SW_HIDE);
            0
        }
        WM_ACTIVATE => {
            if (wparam & 0xFFFF) as u32 == WA_INACTIVE {
                ShowWindow(hwnd, SW_HIDE);
            }
            0
        }
        WM_PAINT => {
            let mut ps: PAINTSTRUCT = std::mem::zeroed();
            let hdc = BeginPaint(hwnd, &mut ps);
            let mut rc: RECT = std::mem::zeroed();
            GetClientRect(hwnd, &mut rc);
            let st = ctx.shared.lock().map(|g| g.clone()).unwrap_or_else(|_| TrayShared {
                colors: theme_tray_colors("MIDNIGHT", "#8B5CF6"),
                lang: "en".into(),
                tooltip: "STORM CONNECT".into(),
            });

            let bg_brush = CreateSolidBrush(st.colors.bg);
            FillRect(hdc, &rc, bg_brush);
            DeleteObject(bg_brush as *mut _);

            // Outer 1px border
            let pen = CreatePen(PS_SOLID, 1, st.colors.border);
            let old_pen = SelectObject(hdc, pen as *mut _);
            MoveToEx(hdc, 0, 0, ptr::null_mut());
            LineTo(hdc, rc.right - 1, 0);
            LineTo(hdc, rc.right - 1, rc.bottom - 1);
            LineTo(hdc, 0, rc.bottom - 1);
            LineTo(hdc, 0, 0);
            SelectObject(hdc, old_pen);
            DeleteObject(pen as *mut _);

            // Separator above Exit
            let sep_y = PAD_V + ITEM_HEIGHT * 2 + SEP_HEIGHT / 2;
            let sep_pen = CreatePen(PS_SOLID, 1, st.colors.sep);
            let op2 = SelectObject(hdc, sep_pen as *mut _);
            MoveToEx(hdc, 10, sep_y, ptr::null_mut());
            LineTo(hdc, rc.right - 10, sep_y);
            SelectObject(hdc, op2);
            DeleteObject(sep_pen as *mut _);

            let (l0, l1, l2) = menu_labels(&st.lang);
            let items = [l0, l1, l2];
            let font_name = to_wide("Segoe UI");
            SetBkMode(hdc, TRANSPARENT as i32);

            for (i, label) in items.iter().enumerate() {
                let mut ir = item_rect(i as i32);
                if ctx.hovered_idx == i as i32 {
                    let hb = CreateSolidBrush(st.colors.hover);
                    FillRect(hdc, &ir, hb);
                    DeleteObject(hb as *mut _);
                }
                let weight = if i == 0 { FW_BOLD } else { FW_NORMAL };
                let hfont = CreateFontW(
                    -13, 0, 0, 0, weight as i32, 0, 0, 0,
                    DEFAULT_CHARSET as u32, OUT_DEFAULT_PRECIS as u32, CLIP_DEFAULT_PRECIS as u32,
                    CLEARTYPE_QUALITY as u32, (DEFAULT_PITCH | FF_SWISS) as u32, font_name.as_ptr(),
                );
                let old_font = SelectObject(hdc, hfont as *mut _);
                SetTextColor(hdc, if i == 0 { st.colors.accent } else { st.colors.text });
                ir.left += 12;
                let w = to_wide(label);
                DrawTextW(hdc, w.as_ptr(), -1, &mut ir, DT_LEFT | DT_VCENTER | DT_SINGLELINE);
                SelectObject(hdc, old_font);
                DeleteObject(hfont as *mut _);
            }

            EndPaint(hwnd, &ps);
            0
        }
        _ => DefWindowProcW(hwnd, msg, wparam, lparam),
    }
}
