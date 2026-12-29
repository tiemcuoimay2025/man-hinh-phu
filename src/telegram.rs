//! Telegram Desktop can draw its own notification cards outside Windows Action Center.
//! Only match the shape and owner of those cards. Never inspect chat text or pixels.
use super::*;
use std::ptr::null_mut;
use windows_sys::Win32::{
    Foundation::{CloseHandle, HWND, RECT},
    Graphics::Gdi::{GetMonitorInfoW, MONITOR_DEFAULTTONEAREST, MONITORINFO, MonitorFromWindow},
    System::Threading::{
        OpenProcess, PROCESS_QUERY_LIMITED_INFORMATION, QueryFullProcessImageNameW,
    },
    UI::{
        Accessibility::{HWINEVENTHOOK, SetWinEventHook, UnhookWinEvent},
        WindowsAndMessaging::*,
    },
};

pub const ID: &str = "Telegram.TelegramDesktop";
pub struct Watch(HWINEVENTHOOK);
impl Drop for Watch {
    fn drop(&mut self) {
        unsafe {
            UnhookWinEvent(self.0);
        }
    }
}
pub fn watch() -> Option<Watch> {
    let hook = unsafe {
        SetWinEventHook(
            EVENT_OBJECT_SHOW,
            EVENT_OBJECT_SHOW,
            null_mut(),
            Some(shown),
            0,
            0,
            WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS,
        )
    };
    (!hook.is_null()).then_some(Watch(hook))
}
fn qt_window(h: HWND) -> bool {
    unsafe {
        let mut name = [0u16; 64];
        let n = GetClassNameW(h, name.as_mut_ptr(), name.len() as i32);
        if n < 8 {
            return false;
        }
        let name = String::from_utf16_lossy(&name[..n as usize]);
        name.starts_with("Qt") && name.contains("QWindow")
    }
}
unsafe extern "system" fn shown(
    _: HWINEVENTHOOK,
    _: u32,
    h: HWND,
    obj: i32,
    child: i32,
    _: u32,
    _: u32,
) {
    if obj != OBJID_WINDOW || child != 0 || h.is_null() {
        return;
    }
    unsafe {
        if GetWindowLongW(h, GWL_STYLE) as u32 & WS_POPUP == 0 || !qt_window(h) {
            return;
        }
    }
    let raw = h as usize;
    // Windows can report SHOW before Qt positions the popup and sets TOPMOST.
    let _ = slint::invoke_from_event_loop(move || {
        Timer::single_shot(Duration::from_millis(220), move || {
            if is_popup(raw as HWND) {
                with(|a| {
                    if !a.off && a.notices.as_ref().is_some_and(|n| n.allowed()) {
                        a.on_telegram_popup(raw);
                    }
                });
            }
        });
    });
}
fn shape(w: i32, h: i32, edge: i32) -> bool {
    // Default 320x80, scaled by Telegram's own zoom. Exclude its 320x36
    // "hide all" strip, menus, ordinary chat windows and media viewers.
    (200..=1600).contains(&w) && (w - 4 * h).abs() <= w / 6 && edge <= w / 8
}
fn is_popup(hwnd: HWND) -> bool {
    unsafe {
        let ex = GetWindowLongW(hwnd, GWL_EXSTYLE) as u32;
        if ex & WS_EX_TOPMOST == 0
            || ex & WS_EX_TOOLWINDOW == 0
            || IsWindowVisible(hwnd) == 0
            || !qt_window(hwnd)
        {
            return false;
        }
        let mut bounds = RECT::default();
        let mut mi = MONITORINFO {
            cbSize: std::mem::size_of::<MONITORINFO>() as u32,
            ..Default::default()
        };
        if GetWindowRect(hwnd, &mut bounds) == 0
            || GetMonitorInfoW(MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST), &mut mi) == 0
        {
            return false;
        }
        let edge = (mi.rcWork.left - bounds.left)
            .abs()
            .min((mi.rcWork.right - bounds.right).abs());
        if !shape(bounds.right - bounds.left, bounds.bottom - bounds.top, edge) {
            return false;
        }
        let mut pid = 0;
        GetWindowThreadProcessId(hwnd, &mut pid);
        let process = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, 0, pid);
        if process.is_null() {
            return false;
        }
        let mut buf = [0u16; 1024];
        let mut size = buf.len() as u32;
        let ok = QueryFullProcessImageNameW(process, 0, buf.as_mut_ptr(), &mut size);
        CloseHandle(process);
        ok != 0
            && String::from_utf16_lossy(&buf[..size as usize])
                .rsplit('\\')
                .next()
                .is_some_and(|s| s.eq_ignore_ascii_case("Telegram.exe"))
    }
}

#[derive(Default)]
pub struct History {
    pub entries: std::collections::VecDeque<i64>,
    last: Option<(usize, Instant)>,
    pub native: Option<Instant>,
    icon: Vec<u8>,
}
impl App {
    pub(super) fn on_telegram_popup(&mut self, hwnd: usize) {
        let history = &mut self.telegram;
        if history
            .last
            .is_some_and(|(h, t)| h == hwnd && t.elapsed() < Duration::from_secs(2))
            || history
                .native
                .is_some_and(|t| t.elapsed() < Duration::from_secs(2))
        {
            return;
        }
        history.last = Some((hwnd, Instant::now()));
        let time = ticks();
        if history.entries.len() >= 8 {
            history.entries.pop_front();
        }
        history.entries.push_back(time);
        if history.icon.is_empty() {
            history.icon = win::sender_icon(ID);
        }
        let icon = history.icon.clone();
        self.send_telegram_history();
        self.receive_alert(notices::Alert {
            app: "Telegram".into(),
            id: ID.into(),
            title: "Có thông báo mới".into(),
            body: "Bấm để mở Telegram".into(),
            icon,
            private_popup: true,
        });
    }
}

#[test]
fn telegram_geometry() {
    for scale in [1, 2, 3, 4] {
        assert!(shape(320 * scale, 80 * scale, 6 * scale));
        assert!(!shape(320 * scale, 36 * scale, 6 * scale));
    }
    assert!(shape(480, 120, 9));
    assert!(!shape(480, 120, 950));
    assert!(!shape(1000, 800, 0));
}
