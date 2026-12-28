use super::*;
use raw_window_handle::{HasWindowHandle, RawWindowHandle};
use std::ptr::{null, null_mut};
use windows_sys::Win32::{
    Foundation::*,
    Graphics::Gdi::*,
    System::LibraryLoader::*,
    UI::{Input::KeyboardAndMouse::*, Shell::*, WindowsAndMessaging::*},
};
pub fn hwnd(w: &slint::Window) -> HWND {
    match w.window_handle().window_handle().unwrap().as_raw() {
        RawWindowHandle::Win32(h) => h.hwnd.get() as HWND,
        _ => unreachable!(),
    }
}
#[derive(Clone, Default)]
pub struct Screen {
    pub name: String,
    pub x: i32,
    pub y: i32,
    pub w: i32,
    pub h: i32,
    pub primary: bool,
}
unsafe extern "system" fn enumerate(m: HMONITOR, _: HDC, _: *mut RECT, p: LPARAM) -> i32 {
    unsafe {
        let mut info = MONITORINFOEXW::default();
        info.monitorInfo.cbSize = std::mem::size_of_val(&info) as u32;
        if GetMonitorInfoW(m, &mut info.monitorInfo) != 0 {
            let r = info.monitorInfo.rcMonitor;
            (*(p as *mut Vec<Screen>)).push(Screen {
                name: String::from_utf16_lossy(&info.szDevice)
                    .trim_end_matches('\0')
                    .into(),
                x: r.left,
                y: r.top,
                w: r.right - r.left,
                h: r.bottom - r.top,
                primary: info.monitorInfo.dwFlags & 1 != 0,
            });
        }
        1
    }
}
pub fn screens() -> Vec<Screen> {
    unsafe {
        let mut v = vec![];
        EnumDisplayMonitors(
            null_mut(),
            null(),
            Some(enumerate),
            &mut v as *mut _ as isize,
        );
        v.sort_by_key(|s: &Screen| (s.primary, s.w >= s.h));
        v
    }
}
pub fn board(w: &slint::Window, s: &Screen, full: bool, off: bool) {
    unsafe {
        let h = hwnd(w);
        let height = if full {
            s.h
        } else {
            (s.h as f64 * 0.84) as i32
        };
        let width = if full {
            s.w
        } else {
            (height * 9 / 16).min(s.w)
        };
        let x = if off { -15000 } else { s.x + (s.w - width) / 2 };
        SetWindowPos(
            h,
            null_mut(),
            x,
            s.y + (s.h - height) / 2,
            width,
            height,
            SWP_NOACTIVATE | SWP_NOZORDER,
        );
    }
}
#[link(name = "winmm")]
unsafe extern "system" {
    fn timeBeginPeriod(period: u32) -> u32;
    fn timeEndPeriod(period: u32) -> u32;
}
// Only hold the high resolution timer during a transition.
pub struct MotionClock(bool);
impl MotionClock {
    pub fn start() -> Self {
        Self(unsafe { timeBeginPeriod(1) == 0 })
    }
}
impl Drop for MotionClock {
    fn drop(&mut self) {
        if self.0 {
            unsafe {
                timeEndPeriod(1);
            }
        }
    }
}
pub fn notch(w: &slint::Window, s: &Screen, dock: bool, canvas: (i32, i32), off: bool) {
    unsafe {
        SetWindowPos(
            hwnd(w),
            HWND_TOPMOST,
            if off {
                -15000
            } else {
                s.x + (s.w - canvas.0) / 2
            },
            s.y + if dock {
                0
            } else {
                (9. * w.scale_factor()).round() as i32
            },
            canvas.0,
            canvas.1,
            SWP_NOACTIVATE | SWP_NOCOPYBITS,
        );
    }
}
pub fn inside(w: &slint::Window) -> bool {
    unsafe {
        let mut p = POINT::default();
        GetCursorPos(&mut p);
        let mut r = RECT::default();
        GetWindowRect(hwnd(w), &mut r);
        p.x >= r.left
            && p.x < r.right
            && p.y >= r.top
            && p.y < r.bottom
            && WindowFromPoint(p) == hwnd(w)
    }
}
pub fn overlap(s: &Screen) -> bool {
    unsafe {
        let h = GetForegroundWindow();
        if h.is_null() || IsIconic(h) != 0 {
            return false;
        }
        let mut pid = 0;
        GetWindowThreadProcessId(h, &mut pid);
        if pid == std::process::id() {
            return false;
        }
        let mut r = RECT::default();
        GetWindowRect(h, &mut r);
        let mut class = [0u16; 128];
        let len = GetClassNameW(h, class.as_mut_ptr(), 128);
        let name = String::from_utf16_lossy(&class[..len as usize]);
        if matches!(
            name.as_str(),
            "Progman" | "WorkerW" | "Shell_TrayWnd" | "Shell_SecondaryTrayWnd"
        ) {
            return false;
        }
        r.left < s.x + s.w / 2 + 118
            && r.right > s.x + s.w / 2 - 118
            && r.top < s.y + 40
            && r.bottom > s.y + 5
    }
}
const TRAY: u32 = WM_APP + 35;
const OPEN_PAGE: u32 = WM_APP + 36;
pub fn request_page(page: &str) {
    unsafe {
        let h = FindWindowW(null(), wide("Màn hình phụ · Native").as_ptr());
        if !h.is_null() {
            PostMessageW(
                h,
                OPEN_PAGE,
                match page {
                    "vps" => 1,
                    "claude" => 2,
                    _ => 3,
                },
                0,
            );
        }
    }
}
fn tray(h: HWND, op: u32) {
    unsafe {
        let mut t = NOTIFYICONDATAW::default();
        t.cbSize = std::mem::size_of_val(&t) as u32;
        t.hWnd = h;
        t.uID = 17;
        t.uFlags = NIF_ICON | NIF_MESSAGE | NIF_TIP;
        t.uCallbackMessage = TRAY;
        t.hIcon = LoadImageW(
            GetModuleHandleW(null()),
            1 as _,
            IMAGE_ICON,
            16,
            16,
            LR_SHARED,
        );
        if t.hIcon.is_null() {
            t.hIcon = LoadIconW(null_mut(), IDI_APPLICATION)
        }
        let tip = wide("Màn hình phụ · Native");
        t.szTip[..tip.len()].copy_from_slice(&tip);
        Shell_NotifyIconW(op, &t);
    }
}
pub fn launch(s: &str) {
    unsafe {
        ShellExecuteW(
            null_mut(),
            null(),
            wide(s).as_ptr(),
            null(),
            null(),
            SW_SHOWNORMAL,
        );
    }
}
pub fn hotkeys(h: HWND, c: &Value) {
    unsafe {
        UnregisterHotKey(h, 1);
        UnregisterHotKey(h, 2);
        if on(c, "MusicShortcut") && on(c, "YouTube") {
            RegisterHotKey(h, 1, MOD_CONTROL | MOD_ALT | MOD_NOREPEAT, 78);
        }
        if on(c, "Gemini") && on(c, "Voice") && flag(c, "NotchEnabled", true) {
            RegisterHotKey(h, 2, MOD_CONTROL | MOD_ALT | MOD_NOREPEAT, 71);
        }
    }
}
// winit may restore a resizable caption on DPI/style changes. With a custom
// window region Windows then paints a classic caption on top of Slint.
fn borderless(index: i32, style: u32, id: usize) -> u32 {
    if index == GWL_STYLE {
        (style & !(WS_CAPTION | WS_THICKFRAME | WS_SYSMENU | WS_MINIMIZEBOX | WS_MAXIMIZEBOX))
            | WS_POPUP
    } else {
        (style
            & !(WS_EX_APPWINDOW
                | WS_EX_WINDOWEDGE
                | WS_EX_CLIENTEDGE
                | WS_EX_DLGMODALFRAME
                | WS_EX_STATICEDGE))
            | WS_EX_TOOLWINDOW
            | if id == 2 { WS_EX_LAYERED } else { 0 }
    }
}
pub fn setup(h: HWND, id: usize) {
    unsafe {
        SetWindowSubclass(h, Some(handler), id, 0);
        for index in [GWL_STYLE, GWL_EXSTYLE] {
            let st = GetWindowLongPtrW(h, index) as u32;
            SetWindowLongPtrW(h, index, borderless(index, st, id) as isize);
        }
        SetWindowPos(
            h,
            null_mut(),
            0,
            0,
            0,
            0,
            SWP_NOMOVE | SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE | SWP_FRAMECHANGED,
        );
        if id == 1 {
            tray(h, NIM_ADD)
        }
    }
}
pub fn remove(h: HWND) {
    unsafe {
        tray(h, NIM_DELETE);
        UnregisterHotKey(h, 1);
        UnregisterHotKey(h, 2);
    }
}
unsafe extern "system" fn handler(
    h: HWND,
    msg: u32,
    w: WPARAM,
    l: LPARAM,
    id: usize,
    _: usize,
) -> LRESULT {
    unsafe {
        match msg {
            WM_STYLECHANGING if l != 0 && matches!(w as i32, GWL_STYLE | GWL_EXSTYLE) => {
                let style = &mut *(l as *mut STYLESTRUCT);
                style.styleNew = borderless(w as i32, style.styleNew, id);
                return 0;
            }
            WM_NCCALCSIZE | WM_NCPAINT => return 0,
            WM_NCACTIVATE => return 1,
            TRAY if l as u32 == WM_RBUTTONUP => {
                let menu = CreatePopupMenu();
                let entries = [
                    ("Hiện / ẩn Dashboard", "dashboard"),
                    ("Hiện / ẩn Notch", "notch"),
                    ("Tìm nhạc YouTube", "video"),
                    ("Dừng và đóng YouTube", "stop"),
                    ("Cài đặt", "settings"),
                    ("Hướng dẫn", "guide"),
                    ("Giới thiệu Slint", "about"),
                    ("Thoát", "quit"),
                ];
                for (i, (label, _)) in entries.iter().enumerate() {
                    AppendMenuW(menu, MF_STRING, i + 1, wide(label).as_ptr());
                }
                let mut pt = POINT::default();
                GetCursorPos(&mut pt);
                SetForegroundWindow(h);
                let result = TrackPopupMenu(
                    menu,
                    TPM_RETURNCMD | TPM_RIGHTBUTTON,
                    pt.x,
                    pt.y,
                    0,
                    h,
                    null(),
                );
                DestroyMenu(menu);
                if result > 0 {
                    post(entries[result as usize - 1].1)
                }
                return 0;
            }
            TRAY if l as u32 == WM_LBUTTONUP => {
                post("dashboard");
                return 0;
            }
            WM_DROPFILES if id == 2 => {
                let drop = w as HDROP;
                let n = DragQueryFileW(drop, u32::MAX, null_mut(), 0);
                let mut files = vec![];
                if n <= 100 {
                    for idx in 0..n {
                        let len = DragQueryFileW(drop, idx, null_mut(), 0);
                        let mut path = vec![0u16; len as usize + 1];
                        DragQueryFileW(drop, idx, path.as_mut_ptr(), len + 1);
                        files.push(String::from_utf16_lossy(&path[..len as usize]));
                    }
                }
                DragFinish(drop);
                if !files.is_empty() {
                    let _ = slint::invoke_from_event_loop(move || {
                        with(|a| a.dialog_files("drop", &files))
                    });
                }
                return 0;
            }
            OPEN_PAGE if id == 1 => {
                post(match w {
                    1 => "vps",
                    2 => "claude",
                    _ => "guide",
                });
                return 0;
            }
            WM_DISPLAYCHANGE if id == 1 => post("displays"),
            WM_DPICHANGED if id == 2 => post("notch-dpi"),
            WM_MOUSEWHEEL if id == 2 => {
                post(if ((w >> 16) as i16) > 0 {
                    "page-prev"
                } else {
                    "page-next"
                });
                return 0;
            }
            WM_HOTKEY => {
                post(if w == 1 { "video" } else { "voice" });
                return 0;
            }
            WM_KEYDOWN => match w as u16 {
                VK_F10 => post("screen"),
                VK_F11 => post("full"),
                VK_ESCAPE => post(if id == 1 { "window" } else { "fold" }),
                VK_F1 => post("guide"),
                _ => {}
            },
            WM_MOUSEMOVE if id == 2 => {
                if HOVER.replace(true) {
                    return DefSubclassProc(h, msg, w, l);
                }
                let mut track = TRACKMOUSEEVENT::default();
                track.cbSize = std::mem::size_of_val(&track) as u32;
                track.dwFlags = TME_LEAVE;
                track.hwndTrack = h;
                TrackMouseEvent(&mut track);
                post("open");
            }
            0x02a3 if id == 2 => {
                HOVER.set(false);
                post("leave")
            }
            WM_CLOSE => {
                post(if id == 1 { "hide" } else { "fold" });
                return 0;
            }
            _ => {}
        }
        DefSubclassProc(h, msg, w, l)
    }
}
thread_local! {static HOVER:std::cell::Cell<bool>=const{std::cell::Cell::new(false)};}
pub fn single() -> bool {
    unsafe {
        let m = windows_sys::Win32::System::Threading::CreateMutexW(
            null(),
            0,
            wide("Local\\ManHinhPhuRustSlint").as_ptr(),
        );
        !m.is_null() && GetLastError() != ERROR_ALREADY_EXISTS
    }
}
pub fn error(s: &str) {
    unsafe {
        MessageBoxW(
            null_mut(),
            wide(s).as_ptr(),
            wide("Màn hình phụ · Native").as_ptr(),
            MB_ICONERROR,
        );
    }
}

pub fn visible(w: &slint::Window, v: bool) {
    unsafe {
        ShowWindow(hwnd(w), if v { SW_SHOWNOACTIVATE } else { SW_HIDE });
    }
}
pub fn sound() {
    unsafe {
        windows_sys::Win32::System::Diagnostics::Debug::MessageBeep(MB_ICONASTERISK);
    }
}

pub fn drop_files(w: &slint::Window, enabled: bool) {
    unsafe {
        DragAcceptFiles(hwnd(w), enabled as i32);
    }
}
