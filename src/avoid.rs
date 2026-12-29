//! Yield the compact island to controls directly below it, even on an inactive display.
use super::*;
use std::sync::mpsc;
use windows_sys::Win32::{
    Foundation::{HWND, POINT, RECT},
    UI::{
        Input::KeyboardAndMouse::{GetAsyncKeyState, VK_LBUTTON, VK_MBUTTON, VK_RBUTTON},
        WindowsAndMessaging::*,
    },
};

#[link(name = "dwmapi")]
unsafe extern "system" {
    fn DwmGetWindowAttribute(h: HWND, key: u32, value: *mut std::ffi::c_void, size: u32) -> i32;
}

#[derive(Clone, Copy, PartialEq, Debug)]
pub struct Zone {
    anchor: usize,
    center: i32,
    edge: i32,
    top: i32,
    half: i32,
    height: i32,
    scale: f32,
}
impl Zone {
    pub fn new(s: &win::Screen, window: &slint::Window, attached: bool, pet: bool) -> Self {
        let scale = window.scale_factor();
        let px = |v: f32| (v * scale).round() as i32;
        Self {
            anchor: win::hwnd(window) as usize,
            center: s.x + s.w / 2,
            edge: s.y,
            top: s.y + if attached { 0 } else { px(9.) },
            half: px(if pet { 120. } else { 103. }),
            height: px(36.),
            scale,
        }
    }
    fn near(self, p: POINT) -> bool {
        (p.x - self.center).abs() < self.half + self.height * 2
            && p.y >= self.edge
            && p.y < self.top + self.height * 3
    }
    fn at_edge(self, p: POINT) -> bool {
        (p.x - self.center).abs() <= (47. * self.scale).round() as i32
            && p.y >= self.edge
            && p.y < self.edge + (3. * self.scale).ceil() as i32
    }
}
fn interactive(hit: i32) -> bool {
    // An empty draggable caption (HTCAPTION) should leave the clock alone.
    !matches!(hit, -1 | 0 | 2 | 18) // HTTRANSPARENT, HTNOWHERE, HTCAPTION, HTBORDER
}
fn hit(h: HWND, x: i32, y: i32) -> bool {
    let mut result = 0;
    let point = ((y as u16 as u32) << 16) | x as u16 as u32;
    // No click is sent. A hung or elevated window must not stall the UI or block its own controls.
    unsafe {
        SendMessageTimeoutW(
            h,
            WM_NCHITTEST,
            0,
            point as isize,
            SMTO_ABORTIFHUNG | SMTO_BLOCK,
            12,
            &mut result,
        ) == 0
            || interactive(result as i32)
    }
}
fn overlap(z: Zone, mouse: POINT) -> bool {
    // Sample the normal footprint, never the collapsed strip. Resolve each point
    // in Z order, so a maximized window behind a blank caption cannot win.
    let mut points = Vec::with_capacity(32);
    if (mouse.x - z.center).abs() <= z.half && (z.top..z.top + z.height).contains(&mouse.y) {
        points.push((mouse.x, mouse.y));
    }
    for y in [z.height / 2, z.height / 5, z.height - 2] {
        let margin = if y > z.height * 3 / 4 {
            z.height / 3
        } else {
            2
        };
        for factor in [0, -8, 8, -4, 4, -6, 6, -2, 2] {
            points.push((z.center + factor * (z.half - margin) / 8, z.top + y));
        }
    }
    unsafe {
        let mut h = z.anchor as HWND;
        for _ in 0..256 {
            h = GetWindow(h, GW_HWNDNEXT);
            if h.is_null() || points.is_empty() {
                break;
            }
            if IsWindowVisible(h) == 0
                || IsIconic(h) != 0
                || GetWindowLongW(h, GWL_EXSTYLE) as u32 & WS_EX_TRANSPARENT != 0
            {
                continue;
            }
            let mut r = RECT::default();
            if GetWindowRect(h, &mut r) == 0
                || !points
                    .iter()
                    .any(|&(x, y)| x >= r.left && x < r.right && y >= r.top && y < r.bottom)
            {
                continue;
            }
            let mut hidden = 0u32;
            if DwmGetWindowAttribute(h, 14, (&mut hidden as *mut u32).cast(), 4) == 0 && hidden != 0
            {
                continue;
            }
            let mut frame = RECT::default();
            if DwmGetWindowAttribute(h, 9, (&mut frame as *mut RECT).cast(), 16) == 0
                && frame.right > frame.left
                && frame.bottom > frame.top
            {
                r = frame
            }
            let mut pid = 0;
            GetWindowThreadProcessId(h, &mut pid);
            let mut class = [0u16; 96];
            let n = GetClassNameW(h, class.as_mut_ptr(), 96);
            let name = String::from_utf16_lossy(&class[..n as usize]);
            if matches!(name.as_str(), "SysShadow" | "tooltips_class32" | "#32768") {
                continue;
            }
            let ignore = pid == std::process::id()
                || matches!(
                    name.as_str(),
                    "Progman" | "WorkerW" | "Shell_TrayWnd" | "Shell_SecondaryTrayWnd"
                );
            let mut blocked = false;
            points.retain(|&(x, y)| {
                if x < r.left || x >= r.right || y < r.top || y >= r.bottom {
                    return true;
                }
                if !blocked && !ignore && hit(h, x, y) {
                    blocked = true
                }
                false
            });
            if blocked {
                return true;
            }
        }
    }
    false
}

pub struct Watch {
    pub zone: Zone,
    wake: mpsc::SyncSender<()>,
}
impl Watch {
    pub fn check_hover(&self) {
        let _ = self.wake.try_send(());
    }
    fn start(zone: Zone) -> Option<Self> {
        let (tx, rx) = mpsc::sync_channel(1);
        std::thread::Builder::new()
            .name("Notch hit test".into())
            .spawn(move || watch(zone, rx))
            .ok()?;
        Some(Self { zone, wake: tx })
    }
}
fn watch(z: Zone, stop: mpsc::Receiver<()>) {
    let mut last = None;
    let mut checked = None::<Instant>;
    let mut fore = 0;
    let mut edge = None::<(i32, Instant)>;
    let mut armed = true;
    let mut near = false;
    let mut blocked = false;
    let mut hover = false;
    loop {
        let mut mouse = POINT::default();
        let current = unsafe {
            GetCursorPos(&mut mouse);
            GetForegroundWindow() as usize
        };
        let close = z.near(mouse);
        let interval = if close { 160 } else { 1200 };
        if hover
            || current != fore
            || close != near
            || checked.is_none_or(|t| t.elapsed() >= Duration::from_millis(interval))
        {
            blocked = overlap(z, mouse);
            checked = Some(Instant::now());
            fore = current;
        }
        near = close;
        let state = (blocked, blocked && close);
        if last != Some(state) || hover {
            last = Some(state);
            let _ = slint::invoke_from_event_loop(move || {
                with(|a| {
                    if a.guard.as_ref().is_some_and(|g| g.zone == z) {
                        a.avoid = state.0;
                        a.avoid_near = state.1;
                        if !a.i.get_opened() {
                            a.resize(true);
                            if hover
                                && !state.0
                                && a.i.get_notice().is_empty()
                                && win::inside(a.i.window())
                            {
                                a.action("open");
                            }
                        }
                    }
                })
            });
        }
        if !blocked || !z.at_edge(mouse) {
            edge = None;
            armed = true;
        } else if unsafe {
            [VK_LBUTTON, VK_MBUTTON, VK_RBUTTON]
                .iter()
                .any(|k| GetAsyncKeyState(*k as i32) < 0)
        } {
            edge = None;
            armed = false;
        } else if armed {
            let (x, since) = *edge.get_or_insert((mouse.x, Instant::now()));
            if (mouse.x - x).abs() > (5. * z.scale) as i32 {
                edge = None
            } else if since.elapsed() >= Duration::from_millis(460) {
                armed = false;
                let _ = slint::invoke_from_event_loop(move || {
                    with(|a| {
                        if a.guard.as_ref().is_some_and(|g| g.zone == z)
                            && a.avoid
                            && !a.i.get_opened()
                        {
                            a.action("edge-open");
                        }
                    })
                });
            }
        }
        match stop.recv_timeout(Duration::from_millis(if close { 54 } else { 145 })) {
            Err(mpsc::RecvTimeoutError::Disconnected) => return,
            Err(mpsc::RecvTimeoutError::Timeout) => hover = false,
            Ok(()) => hover = true,
        }
    }
}
impl App {
    pub(super) fn sync_avoid(&mut self) {
        let enabled = (!self.off || std::env::var_os("MPH_QA_AVOID").is_some())
            && flag(&self.c, "NotchEnabled", true)
            && flag(&self.c, "NotchAvoidBrowserTabs", true);
        let zone = enabled.then(|| {
            let mut z = Zone::new(
                self.screen(),
                self.i.window(),
                self.i.get_attached(),
                self.i.get_pet() > 0,
            );
            if self.off {
                z.center = -15000 + (530. * z.scale).round() as i32 / 2;
            }
            z
        });
        if self.guard.as_ref().map(|g| g.zone) != zone {
            self.guard = zone.and_then(Watch::start);
            self.avoid = false;
            self.avoid_near = false;
        }
    }
}
#[test]
fn scaled_edge() {
    let z = Zone {
        anchor: 0,
        center: -1920,
        edge: -120,
        top: -106,
        half: 180,
        height: 54,
        scale: 1.5,
    };
    assert!(z.at_edge(POINT { x: -1989, y: -116 }));
    assert!(!z.at_edge(POINT { x: -1920, y: -115 }));
    assert!(!z.at_edge(POINT { x: -1848, y: -120 }));
    assert!(z.near(POINT { x: -1743, y: -53 }));
    assert!(!interactive(HTCAPTION as i32));
    for code in [HTCLIENT, HTCLOSE, HTMINBUTTON, HTMAXBUTTON, HTMENU] {
        assert!(interactive(code as i32))
    }
}
