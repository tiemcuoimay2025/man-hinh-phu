#![windows_subsystem = "windows"]
mod avoid;
mod data;
mod notices;
mod panels;
mod pet;
mod telegram;
mod win;
use chrono::{Datelike, Local, Timelike, Utc};
use serde_json::{Value, json};
use slint::{Color, ComponentHandle, Model, ModelRc, SharedString as S, Timer, TimerMode};
use std::{
    cell::RefCell,
    fs,
    io::{BufRead, Write},
    os::windows::process::CommandExt,
    path::PathBuf,
    process::{Child, Command, Stdio},
    time::{Duration, Instant},
};
slint::include_modules!();
fn wide(s: &str) -> Vec<u16> {
    s.encode_utf16().chain([0]).collect()
}
fn color(x: u32) -> Color {
    Color::from_argb_encoded(0xff000000 | x)
}
fn model<T: 'static + Clone>(v: Vec<T>) -> ModelRc<T> {
    std::rc::Rc::new(slint::VecModel::from(v)).into()
}
fn strings(v: Vec<&str>) -> ModelRc<S> {
    model(v.into_iter().map(S::from).collect())
}
fn txt<'a>(c: &'a Value, k: &str) -> &'a str {
    c[k].as_str().unwrap_or_default()
}
fn num(c: &Value, k: &str, d: i64) -> i64 {
    c[k].as_i64().unwrap_or(d)
}
fn flag(c: &Value, k: &str, d: bool) -> bool {
    c[k].as_bool().unwrap_or(d)
}
fn on(c: &Value, k: &str) -> bool {
    !c["DisabledFeatures"]
        .as_array()
        .is_some_and(|a| a.iter().any(|x| x == k))
}
fn ticks() -> i64 {
    Utc::now().timestamp_millis() * 10000 + 621355968000000000
}
fn root() -> PathBuf {
    std::env::current_exe()
        .unwrap()
        .parent()
        .unwrap()
        .to_path_buf()
}
fn base() -> PathBuf {
    // Keep the Windows AppsFolder registry available when testing with an isolated profile.
    if let Some(path) = std::env::var_os("MPH_QA_PROFILE") {
        if std::env::args().any(|s| s == "--qa") {
            return PathBuf::from(path);
        }
    }
    PathBuf::from(std::env::var_os("LOCALAPPDATA").unwrap())
}
fn profile() -> PathBuf {
    base().join("ManHinhPhu.Native")
}
fn read(path: PathBuf) -> Option<Value> {
    let s = fs::read_to_string(path).ok()?;
    serde_json::from_str(s.trim_start_matches('\u{feff}')).ok()
}
fn claude_left(sources: &[&Value], week: bool, now: i64) -> Option<f64> {
    let (percent, reset, span) = if week {
        ("week_percent", "week_reset", 7 * 86400)
    } else {
        ("five_percent", "five_reset", 5 * 3600)
    };
    let (time, value, reset) = sources
        .iter()
        .filter_map(|s| {
            let time = s["time"].as_i64()?;
            let value = s[percent].as_f64()?;
            (time <= now && (0.0..=100.0).contains(&value)).then_some((
                time,
                value,
                num(s, reset, i64::MAX),
            ))
        })
        .max_by_key(|v| v.0)?;
    (now < time.saturating_add(span) && now < reset).then_some(value)
}
fn load() -> Result<Value, String> {
    let dir = profile();
    fs::create_dir_all(&dir).map_err(|e| e.to_string())?;
    for file in [
        "settings.json",
        "settings.json.welcomed",
        "music.json",
        "claude-quota.json",
    ] {
        let old = base().join("ManHinhPhu").join(file);
        let new = dir.join(file);
        if !new.exists() && old.exists() {
            fs::copy(old, new).map_err(|e| e.to_string())?;
        }
    }
    let p = dir.join("settings.json");
    if !p.exists() {
        return Ok(json!({}));
    }
    let pins = dir.join("Clipboard");
    if !pins.exists() {
        let orig = base().join("ManHinhPhu/Clipboard");
        if let Ok(files) = fs::read_dir(orig) {
            let _ = fs::create_dir(&pins);
            for f in files
                .flatten()
                .filter(|f| f.path().extension().is_some_and(|x| x == "pin"))
                .take(12)
            {
                let _ = fs::copy(f.path(), pins.join(f.file_name()));
            }
        }
    }
    read(p)
        .filter(Value::is_object)
        .ok_or("Không đọc được bản sao cấu hình. Dữ liệu gốc vẫn được giữ nguyên.".into())
}
fn update(c: &mut Value, key: &str, v: Value) {
    let path = profile().join("settings.json");
    let tmp = profile().join("native.tmp");
    if path.exists() {
        if let Some(d) = read(path.clone()).filter(Value::is_object) {
            *c = d
        } else {
            return;
        }
    }
    c[key] = v;
    if fs::write(&tmp, serde_json::to_vec(c).unwrap())
        .and_then(|_| fs::rename(tmp, path))
        .is_err()
    {
        post("save-error")
    }
}
fn helper(cmd: &str) -> Command {
    let mut p = Command::new(root().join(r"components\Man-hinh-phu.exe"));
    p.args(["--native", cmd, &std::process::id().to_string()])
        .creation_flags(0x08000000);
    p
}
fn task(cmd: &str) -> Option<Value> {
    let r = helper(cmd).output().ok()?;
    serde_json::from_slice(&r.stdout).ok()
}
thread_local! {static APP:RefCell<Option<App>>=const{RefCell::new(None)};}
fn with(f: impl FnOnce(&mut App)) {
    APP.with(|slot| {
        if let Ok(mut slot) = slot.try_borrow_mut() {
            if let Some(a) = slot.as_mut() {
                f(a)
            }
        }
    })
}
fn post<K: Into<String>>(cmd: K) {
    let cmd = cmd.into();
    let _ = slint::invoke_from_event_loop(move || with(|a| a.action(&cmd)));
}
fn lunar(d: chrono::NaiveDate) -> String {
    let days = (d - chrono::NaiveDate::from_ymd_opt(1976, 1, 1).unwrap()).num_days();
    let data = include_bytes!("../ui/calendar.bin");
    if days < 0 || days as usize * 2 + 1 >= data.len() {
        return "Âm lịch · —".into();
    }
    let day = data[days as usize * 2];
    let m = data[days as usize * 2 + 1];
    let month = m & 127;
    let y = d.year() as usize - usize::from(d.month() <= 2 && month >= 11);
    format!(
        "Âm lịch  ·  {day:02}/{month:02}{}  ·  {} {}",
        if m > 127 { " nhuận" } else { "" },
        [
            "Giáp", "Ất", "Bính", "Đinh", "Mậu", "Kỷ", "Canh", "Tân", "Nhâm", "Quý"
        ][(y + 6) % 10],
        [
            "Tý", "Sửu", "Dần", "Mão", "Thìn", "Tỵ", "Ngọ", "Mùi", "Thân", "Dậu", "Tuất", "Hợi"
        ][(y + 8) % 12]
    )
}
const PREFS: [(&str, bool); 10] = [
    ("DashboardEnabled", true),
    ("NotchEnabled", true),
    ("UseLightTheme", false),
    ("NotchAttached", false),
    ("NotchSlim", false),
    ("NotchEdgeLight", true),
    ("NotchAvoidBrowserTabs", true),
    ("PetMotion", true),
    ("NotchWindowsNotifications", false),
    ("ManualAiRefresh", false),
];
// Based on PUW Notch's MIT spring (erikpuw, src/anim.rs). Integrate in small
// steps so retargeting on mouse re-entry never loses the current velocity.
#[derive(Default, Clone, Copy)]
struct Spring {
    position: f32,
    velocity: f32,
}
impl Spring {
    fn snap(&mut self, x: f32) {
        self.position = x;
        self.velocity = 0.;
    }
    fn step(&mut self, goal: f32, mut dt: f32, page: bool) -> bool {
        let (k, c) = if page { (3025., 110.) } else { (320., 28.) };
        if page && self.velocity * (self.position - goal) > 0. {
            self.velocity = 0.;
        }
        while dt > 0. {
            let slice = dt.min(0.004);
            self.velocity += (k * (goal - self.position) - c * self.velocity) * slice;
            self.position += self.velocity * slice;
            dt -= slice;
        }
        if (self.position - goal).abs() < 0.1 && self.velocity.abs() < 1.5 {
            self.snap(goal);
            return false;
        }
        true
    }
}
struct App {
    prefs: Preferences,
    b: Board,
    i: Island,
    about: About,
    c: Value,
    screens: Vec<win::Screen>,
    display: usize,
    full: bool,
    visible: bool,
    off: bool,
    tick: Timer,
    pet_timer: Timer,
    motion: Timer,
    precision: Option<win::MotionClock>,
    leave: Timer,
    notice: Timer,
    spring: [Spring; 2],
    target: (i32, i32),
    canvas: (i32, i32),
    duration_sec: f64,
    cover_id: String,
    secs: u64,
    machine: data::Machine,
    tunnel: Option<data::Tunnel>,
    player: Option<Child>,
    dialog: Option<Child>,
    panel: panels::Panel,
    quota: Value,
    ai_busy: bool,
    alert: Instant,
    avoid: bool,
    avoid_near: bool,
    guard: Option<avoid::Watch>,
    notices: Option<notices::Listener>,
    telegram: telegram::History,
    sender: Option<String>,
    pending: std::collections::VecDeque<(Instant, notices::Alert)>,
    held: bool,
}
impl App {
    fn apply(&mut self) {
        self.rest_pet();
        let b = &self.b;
        let i = &self.i;
        let c = &self.c;
        let dark = flag(c, "UseLightTheme", false);
        self.prefs
            .set_toggles(model(PREFS.iter().map(|(k, d)| flag(c, k, *d)).collect()));
        self.prefs.global::<Skin>().set_light(dark);
        self.about.global::<Skin>().set_light(dark);
        win::drop_files(i.window(), on(c, "NotchDrop"));
        b.global::<Skin>().set_light(dark);
        b.set_show_clock(on(c, "Clock"));
        b.set_progress(on(c, "DayProgress"));
        b.set_show_weather(on(c, "Weather"));
        b.set_show_timer(on(c, "Timer"));
        b.set_show_computer(on(c, "Computer"));
        b.set_show_ai(on(c, "Ai"));
        b.set_show_vps(on(c, "Vps"));
        b.set_show_player(on(c, "YouTube"));
        b.set_show_footer(on(c, "Footer"));
        let city = c["City"].as_str().unwrap_or("Hà Nội");
        b.set_city(city.into());
        b.set_zone(format!("{city}  ·  Việt Nam").into());
        b.set_vname(txt(c, "VpsName").into());
        b.set_vstatus(
            if txt(c, "VpsUrl").is_empty() {
                "Chưa kết nối"
            } else {
                "Đang kết nối"
            }
            .into(),
        );
        i.set_attached(flag(c, "NotchAttached", false));
        i.set_edge(flag(c, "NotchEdgeLight", true));
        let pet = num(c, "NotchPet", 1).clamp(0, 3) as i32;
        if i.get_pet() != pet {
            i.set_pet(pet);
            i.set_pet_strip(pet::sprites(pet));
        }
        let colors = [
            [0x49dcf2, 0x8b74fc, 0xf66cb7],
            [0xffc26b, 0xf57379, 0xea5db3],
            [0x6ff5c4, 0x38cfe7, 0x6c95ff],
        ][num(c, "NotchPalette", 0).rem_euclid(3) as usize];
        i.set_start_color(color(colors[0]));
        i.set_accent(color(colors[1]));
        i.set_end_color(color(colors[2]));
        i.global::<Skin>().set_light(dark);
        i.set_show_music(on(c, "NotchMusic") && on(c, "YouTube"));
        i.set_show_timer(on(c, "NotchTimer"));
        i.set_show_ai(on(c, "NotchAi"));
        let mut actions = vec![];
        for (enabled, key) in [
            (on(c, "Gemini"), "gemini"),
            (on(c, "Controls"), "controls"),
            (flag(c, "NotchWindowsNotifications", false), "notices"),
            (
                on(c, "NotchDrop") || on(c, "Screenshot") || on(c, "Recording"),
                "tools",
            ),
            (on(c, "DisplayPicker"), "display"),
            (on(c, "ClipboardHistory"), "clipboard"),
            (on(c, "YouTube") && on(c, "MusicSearch"), "video"),
            (on(c, "NotchDrop"), "drop"),
        ] {
            if enabled {
                actions.push(key)
            }
        }
        i.set_commands(strings(actions));
        let mut names = vec![];
        let mut keys = vec![];
        if on(c, "QuickLaunch") {
            for (n, k) in [
                ("Explorer", "explorer"),
                ("Trình duyệt", "browser"),
                ("ChatGPT", "chatgpt"),
                ("VS Code", "code"),
                ("Cài đặt", "settings"),
            ] {
                if !c["QuickLaunchHidden"]
                    .as_array()
                    .is_some_and(|a| a.iter().any(|v| v == k))
                {
                    names.push(n);
                    keys.push(format!("quick-{k}").into())
                }
            }
            if !txt(c, "QuickLaunchTarget").is_empty() {
                names.push(txt(c, "QuickLaunchName"));
                keys.push("quick-custom".into())
            }
        }
        i.set_quick(strings(names));
        i.set_quick_actions(model(keys));
        win::hotkeys(win::hwnd(b.window()), c);
        self.visible = flag(c, "DashboardEnabled", true);
        win::visible(b.window(), self.visible);
        win::visible(i.window(), flag(c, "NotchEnabled", true));
        if !self.off && flag(c, "NotchEnabled", true) && flag(c, "NotchWindowsNotifications", false)
        {
            if self.notices.is_none() {
                self.notices = notices::listen();
            }
        } else {
            self.notices = None;
            self.telegram = Default::default();
            self.pending.clear();
            if self.sender.is_some() {
                self.reset_notice();
            }
        }
        if !on(&self.c, "YouTube") {
            self.stop()
        }
        self.position();
        self.secs = 0;
        self.refresh_ai(false);
        self.clock();
        self.instruments();
    }
    fn screen(&self) -> &win::Screen {
        self.screens
            .iter()
            .find(|s| s.name == txt(&self.c, "NotchDisplay"))
            .unwrap_or(&self.screens[self.display])
    }
    fn position(&mut self) {
        let s = &self.screens[self.display];
        self.b.set_screen_label(
            format!(
                "{}   ·   {} × {}",
                if s.primary {
                    "Màn hình chính"
                } else {
                    "Màn hình phụ"
                },
                s.w,
                s.h
            )
            .into(),
        );
        win::board(self.b.window(), s, self.full, self.off);
        self.resize(false)
    }
    fn draw_notch(&self) {
        self.i.set_body_w(self.spring[0].position.clamp(94., 500.));
        self.i.set_body_h(self.spring[1].position.max(3.));
    }
    fn resize(&mut self, animate: bool) {
        self.sync_avoid();
        let i = &self.i;
        let open = i.get_opened();
        let yielding = self.avoid && !open && (i.get_notice().is_empty() || self.avoid_near);
        win::pass_through(i.window(), yielding);
        let pet = if i.get_pet() > 0 { 34 } else { 0 };
        let (w, h) = if open {
            (490, i.get_open_height().ceil() as i32)
        } else if yielding {
            (94, 3)
        } else if self.sender.is_some() {
            (402, 80)
        } else if !i.get_notice().is_empty() {
            (278 + pet, 54)
        } else if flag(&self.c, "NotchSlim", false) && !i.get_timing() {
            (164, if i.get_attached() { 6 } else { 8 })
        } else {
            (206 + pet, 36)
        };
        let dock = i.get_attached() || yielding;
        let dpi = i.window().scale_factor();
        let px = |n: i32| (n as f32 * dpi).round() as i32;
        // An invisible margin is click-through. Grow for tall tools, retaining that
        // space during the return spring so the lower corners are never clipped.
        let base =
            (i.get_home_height().ceil() as i32 + 10).max(74 + 43 * self.screens.len() as i32);
        let needed = px(base.max(h + 6));
        let canvas = (
            px(530),
            if animate {
                needed.max(self.canvas.1)
            } else {
                needed
            },
        );
        if !animate || self.canvas != canvas || i.get_docked() != dock {
            i.set_docked(dock);
            win::notch(i.window(), self.screen(), dock, canvas, self.off);
            self.canvas = canvas;
            self.place_panel();
        }
        let dest = (w, h);
        if animate && self.target == dest {
            return;
        }
        self.target = dest;
        self.motion.stop();
        self.precision = None;
        if !animate {
            self.spring[0].snap(w as f32);
            self.spring[1].snap(h as f32);
            self.draw_notch();
            self.i.window().request_redraw();
            self.reveal_panel();
            return;
        }
        let page = open && (self.spring[0].position - w as f32).abs() < 0.5;
        let last = std::cell::Cell::new(Instant::now());
        self.precision = Some(win::MotionClock::start());
        self.motion
            .start(TimerMode::Repeated, Duration::from_millis(8), move || {
                with(|a| {
                    let now = Instant::now();
                    let dt = now
                        .duration_since(last.replace(now))
                        .as_secs_f32()
                        .min(0.05);
                    let running =
                        a.spring[0].step(w as f32, dt, page) | a.spring[1].step(h as f32, dt, page);
                    a.draw_notch();
                    a.reveal_panel();
                    if !running {
                        a.motion.stop();
                        a.precision = None;
                        if !a.i.get_opened() && a.canvas.1 > needed {
                            a.resize(false);
                        }
                    }
                });
            });
    }
    fn reset_notice(&mut self) {
        self.notice.stop();
        self.held = false;
        self.sender = None;
        self.i.set_notice("".into());
        self.i.set_alert_app("".into());
        self.i.set_alert_body("".into());
        self.i.set_alert_logo(Default::default());
        self.i.set_alert_icon(false);
        self.i.set_alert_chat(false);
    }
    fn expire_after(&self, delay: u64) {
        self.notice
            .start(TimerMode::SingleShot, Duration::from_millis(delay), || {
                with(|a| {
                    if a.sender.is_some() && ((a.off && a.held) || win::inside(a.i.window())) {
                        a.held = true;
                        // The banner may have grown under a stationary mouse, before WM_MOUSEMOVE.
                        a.expire_after(750);
                        return;
                    }
                    a.dismiss_notice();
                })
            })
    }
    fn dismiss_notice(&mut self) {
        self.reset_notice();
        self.next_alert();
        if self.sender.is_none() {
            self.resize(true);
        }
    }
    fn receive_alert(&mut self, alert: notices::Alert) {
        if !alert.private_popup
            && (alert.id.eq_ignore_ascii_case(telegram::ID)
                || alert.app.eq_ignore_ascii_case("Telegram"))
        {
            self.telegram.native = Some(Instant::now());
            if self
                .telegram
                .entries
                .back()
                .is_some_and(|t| (ticks() - t).abs() < 20_000_000)
            {
                self.telegram.entries.pop_back();
                self.pending.retain(|(_, a)| !a.private_popup);
                if self.sender.as_deref() == Some(telegram::ID) && !self.i.get_alert_chat() {
                    self.reset_notice();
                }
            }
        }
        if self.i.get_panel_title() == "Thông báo" {
            return;
        }
        if self.pending.len() >= 5 {
            self.pending.pop_front();
        }
        self.pending.push_back((Instant::now(), alert));
        self.next_alert();
    }
    fn next_alert(&mut self) {
        if !self.i.get_notice().is_empty()
            || !self.i.get_panel_title().is_empty()
            || self.i.get_picking()
        {
            return;
        }
        while let Some((time, a)) = self.pending.pop_front() {
            if time.elapsed() > Duration::from_secs(25) {
                continue;
            }
            if !self.i.get_opened() {
                self.rest_pet();
            }
            let source = format!("{} {}", a.app, a.id).to_lowercase();
            self.i.set_alert_chat(
                !a.private_popup
                    && [
                        "zalo",
                        "messenger",
                        "telegram",
                        "whatsapp",
                        "teams",
                        "slack",
                        "discord",
                        "viber",
                        "signal",
                        "skype",
                        "wechat",
                        "outlook",
                        "gmail",
                    ]
                    .iter()
                    .any(|k| source.contains(k)),
            );
            self.sender = Some(a.id);
            self.i.set_notice(a.title.into());
            self.i.set_alert_app(a.app.into());
            self.i.set_alert_body(a.body.into());
            if a.icon.len() == 4096 {
                self.i
                    .set_alert_logo(slint::Image::from_rgba8_premultiplied(
                        slint::SharedPixelBuffer::<slint::Rgba8Pixel>::clone_from_slice(
                            &a.icon, 32, 32,
                        ),
                    ));
                self.i.set_alert_icon(true);
            }
            self.resize(true);
            self.expire_after(5000);
            break;
        }
    }
    fn publish(&mut self, s: &str) {
        if !flag(&self.c, "NotchEnabled", true) {
            return;
        }
        if !self.i.get_opened() {
            self.rest_pet();
        }
        self.reset_notice();
        self.i.set_notice(s.into());
        self.resize(true);
        self.expire_after(5000);
    }
    fn duration(&self) -> i64 {
        let t = &self.c["Timer"];
        let (k, d) = if !flag(t, "OnBreak", false) {
            ("FocusMinutes", 25)
        } else if t["Completed"] == 4 {
            ("LongBreakMinutes", 15)
        } else {
            ("BreakMinutes", 5)
        };
        num(&self.c, k, d).clamp(1, 240) * 60
    }
    fn remaining(&self) -> i64 {
        let t = &self.c["Timer"];
        let end = num(t, "EndUtcTicks", 0);
        if end > 0 {
            ((end - ticks() + 9999999) / 10000000).max(0)
        } else {
            num(t, "Seconds", self.duration()).clamp(1, 14400)
        }
    }
    fn timer_action(&mut self, cmd: &str) {
        let mut t = self.c["Timer"].clone();
        if !t.is_object() {
            t = json!({})
        }
        let left = self.remaining();
        let rest = flag(&t, "OnBreak", false);
        let done = num(&t, "Completed", 0);
        let running = num(&t, "EndUtcTicks", 0) > 0;
        t["EndUtcTicks"] = json!(0);
        if cmd == "timer" {
            t["Seconds"] = json!(left);
            if !running {
                t["EndUtcTicks"] = json!(ticks() + left * 10000000)
            }
        } else {
            if cmd != "reset" {
                t["OnBreak"] = json!(!rest);
                t["Completed"] = json!(if rest && done >= 4 {
                    0
                } else if !rest && cmd == "done" {
                    done + 1
                } else {
                    done
                })
            }
            self.c["Timer"] = t.clone();
            t["Seconds"] = json!(self.duration())
        }
        update(&mut self.c, "Timer", t);
        if cmd == "done" {
            if on(&self.c, "TimerSound") {
                win::sound()
            }
            if on(&self.c, "TimerAlert") {
                self.publish(if rest {
                    "Đã hết giờ nghỉ"
                } else {
                    "Đã hết giờ tập trung"
                })
            }
        }
        self.clock()
    }
    fn clock(&mut self) {
        let now = Local::now();
        let d = now.date_naive();
        let left = self.remaining();
        if left == 0 {
            self.timer_action("done");
            return;
        }
        let c = &self.c;
        let t = &c["Timer"];
        let run = num(t, "EndUtcTicks", 0) > 0;
        let rest = flag(t, "OnBreak", false);
        let done = num(t, "Completed", 0);

        let b = &self.b;
        let i = &self.i;
        let hour = now.format("%H:%M").to_string();
        let mut header = vec![];
        if on(c, "NotchDate") {
            header.push(d.format("%d/%m").to_string());
        }
        if on(c, "NotchTime") {
            header.push(hour.clone());
        }
        i.set_header_time(header.join("   ·   ").into());
        let count = format!("{:02}:{:02}", left / 60, left % 60);
        let phase = if rest {
            if done == 4 {
                "Nghỉ dài"
            } else {
                "Nghỉ ngắn"
            }
        } else {
            "Tập trung"
        };
        let play = if run {
            "Tạm dừng"
        } else if left == self.duration() {
            "Bắt đầu"
        } else {
            "Tiếp tục"
        };
        b.set_hour(hour.clone().into());
        b.set_second(now.format(":%S").to_string().into());
        b.set_date(d.format("Ngày %d tháng %m năm %Y").to_string().into());
        b.set_weekday(
            [
                "Thứ Hai",
                "Thứ Ba",
                "Thứ Tư",
                "Thứ Năm",
                "Thứ Sáu",
                "Thứ Bảy",
                "Chủ nhật",
            ][d.weekday().num_days_from_monday() as usize]
                .into(),
        );
        b.set_day((now.num_seconds_from_midnight() / 864) as i32);
        b.set_part(
            match now.hour() {
                0..=4 => "Đêm",
                5..=10 => "Buổi sáng",
                11..=13 => "Buổi trưa",
                14..=17 => "Buổi chiều",
                _ => "Buổi tối",
            }
            .into(),
        );
        b.set_lunar(
            if on(c, "Lunar") {
                lunar(d)
            } else {
                String::new()
            }
            .into(),
        );
        b.set_round(format!("{}/4", (done + i64::from(!rest)).clamp(1, 4)).into());
        b.set_countdown(count.clone().into());
        b.set_phase(phase.into());
        b.set_play(play.into());
        i.set_countdown(count.clone().into());
        i.set_phase(phase.into());
        i.set_play(play.into());
        let tomato = (run || left != self.duration()) && on(c, "NotchTimer");
        let changed = i.get_timing() != tomato;
        i.set_timing(tomato);
        i.set_timer_percent(100. * (1. - left as f32 / self.duration() as f32).clamp(0., 1.));
        i.set_time(
            if tomato {
                count
            } else if on(c, "NotchTime") {
                hour
            } else {
                String::new()
            }
            .into(),
        );
        i.set_today(if tomato {
            phase.into()
        } else if on(c, "NotchDate") {
            d.format("%d/%m/%Y").to_string().into()
        } else {
            "".into()
        });
        if changed {
            self.resize(true);
        }
    }
    fn instruments(&mut self) {
        let n = self.secs;
        let c = &self.c;
        let notch = flag(c, "NotchEnabled", true);
        let board = self.visible;
        if n % 900 == 0 && board && on(c, "Weather") {
            data::weather(self.b.as_weak(), c.clone())
        }
        if !(board && on(c, "Vps") || notch && on(c, "VpsAlert")) {
            self.tunnel = None
        }
        if (board && on(c, "Vps") || notch && on(c, "VpsAlert")) && !txt(c, "VpsUrl").is_empty() {
            if n % 30 == 0
                && self
                    .tunnel
                    .as_mut()
                    .is_none_or(|p| p.0.try_wait().ok().flatten().is_some())
            {
                self.tunnel = data::tunnel(c)
            }
            if n % 20 == 2 {
                data::vps(self.b.as_weak(), txt(c, "VpsUrl").to_owned())
            }
        }
        if !self.pending.is_empty() {
            self.next_alert();
        }
        self.pet_tick();
        let c = &self.c;
        if n % (if board { 2 } else { 5 }) == 0
            && ((board && on(c, "Computer"))
                || (notch && (on(c, "GpuAlert") || on(c, "RamAlert") || on(c, "CpuAlert"))))
        {
            let (cpu, ram, temp) = self.machine.sample(&self.b, c);
            if self.alert.elapsed().as_secs() > 90 {
                let text = if temp >= 85. && on(c, "GpuAlert") {
                    "Nhiệt độ GPU cao"
                } else if ram >= 90. && on(c, "RamAlert") {
                    "RAM gần đầy"
                } else if cpu >= 95. && on(c, "CpuAlert") {
                    "CPU đang tải cao"
                } else if self.b.get_vstatus() == "Mất kết nối" && on(c, "VpsAlert") {
                    "VPS mất kết nối"
                } else {
                    ""
                };
                if !text.is_empty() {
                    self.alert = Instant::now();
                    self.publish(text)
                }
            }
        }
        if n > 0 && n % 45 == 0 {
            self.refresh_ai(false)
        }
    }
    fn refresh_ai(&mut self, manual: bool) {
        if !flag(&self.c, "DashboardEnabled", true)
            && !on(&self.c, "NotchAi")
            && !on(&self.c, "AiAlert")
        {
            return;
        }
        if self.ai_busy {
            return;
        }
        self.ai_busy = true;
        self.b.set_refreshing(manual);
        let run = manual || (!flag(&self.c, "ManualAiRefresh", false) && self.secs % 900 == 0);
        let codex = on(&self.c, "Codex");
        std::thread::spawn(move || {
            let extra = if run { task("refresh") } else { None };
            let limits = if codex { data::codex() } else { None };
            let legacy = read(base().join("ManHinhPhu/claude-quota.json")).unwrap_or_default();
            let cached = read(profile().join("claude-quota.json")).unwrap_or_default();
            let _ = slint::invoke_from_event_loop(move || {
                with(|a| {
                    a.ai_busy = false;
                    a.b.set_refreshing(false);
                    if let Some(ex) = extra {
                        a.quota = ex
                    } else if run {
                        a.quota["ClaudeStatus"] = json!("Chưa đọc được hạn mức · Thử làm mới.");
                    }
                    let c = &a.c;
                    let now = Utc::now().timestamp();
                    let mut items = vec![];

                    for (name, feature, logo, tint) in [
                        ("Claude Code", "Claude", "C", 0xe29778),
                        ("Codex", "Codex", "O", 0x83beaa),
                        ("Antigravity", "Antigravity", "A", 0x91aed9),
                    ] {
                        if !on(c, feature) {
                            continue;
                        }
                        let get = |week: bool| {
                            if feature == "Codex" {
                                let obj =
                                    &limits.as_ref()?[if week { "secondary" } else { "primary" }];
                                return (obj["window_minutes"] == if week { 10080 } else { 300 })
                                    .then(|| 100. - obj["used_percent"].as_f64().unwrap_or(101.));
                            }
                            let k = format!(
                                "{}{}",
                                if feature == "Claude" {
                                    "Claude"
                                } else {
                                    "Gemini"
                                },
                                if week { "Week" } else { "Five" }
                            );
                            if feature == "Claude" {
                                return claude_left(
                                    &[&legacy, &cached, &a.quota["Claude"]],
                                    week,
                                    now,
                                )
                                .or_else(|| c[&k].as_f64());
                            }
                            a.quota[&k].as_f64().or_else(|| c[k].as_f64())
                        };
                        let val = |w| {
                            get(w)
                                .filter(|v| (0.0..=100.).contains(v))
                                .map_or(-1, |v| v.round() as i32)
                        };
                        let five = val(false);
                        let week = val(true);
                        let status = txt(&a.quota, "ClaudeStatus");
                        let hint = if feature == "Claude" && !status.is_empty() {
                            if five >= 0 || week >= 0 {
                                "Làm mới lỗi · Đang dùng số liệu đã lưu"
                            } else {
                                status
                            }
                        } else if feature == "Claude"
                            && five < 0
                            && week < 0
                            && !flag(c, "ClaudeCliEnabled", false)
                        {
                            "Bật Claude Code CLI trong Cài đặt"
                        } else if five < 0 && week < 0 {
                            "Chưa có hạn mức · Làm mới"
                        } else if feature == "Codex" {
                            "Phiên Codex gần nhất"
                        } else {
                            "Hạn mức còn lại"
                        };
                        items.push(QuotaData {
                            name: name.into(),
                            logo: logo.into(),
                            five,
                            week,
                            tint: color(tint),
                            hint: hint.into(),
                        });
                    }
                    let old = a.i.get_open_height();
                    let data = model(items);
                    a.b.set_quotas(data.clone());
                    a.i.set_limits(data);
                    if old != a.i.get_open_height() {
                        a.resize(true);
                    }
                })
            });
        });
    }

    fn stop(&mut self) {
        if let Some(mut p) = self.player.take() {
            if let Some(mut pipe) = p.stdin.take() {
                let _ = writeln!(pipe, "stop");
            }
            std::thread::spawn(move || {
                for _ in 0..50 {
                    if p.try_wait().ok().flatten().is_some() {
                        return;
                    }
                    std::thread::sleep(Duration::from_millis(100));
                }
                let _ = p.kill();
                let _ = p.wait();
            });
        }
        self.media(&Value::Null)
    }
    fn media(&mut self, v: &Value) {
        let title = if txt(v, "Title").is_empty() {
            "YouTube Video"
        } else {
            txt(v, "Title")
        };
        let playing = v["State"] == 1;
        let pos = v["Position"].as_f64().unwrap_or_default();
        let dur = v["Duration"].as_f64().unwrap_or_default();
        let elapsed = if dur > 0. {
            (100. * pos / dur) as f32
        } else {
            0.
        };
        self.b.set_title_video(title.into());
        self.b.set_video_note(
            if v.is_null() {
                "Chọn video để bắt đầu"
            } else {
                txt(v, "Artist")
            }
            .into(),
        );
        self.b.set_playing(playing);
        self.b.set_elapsed(elapsed);
        self.duration_sec = dur;
        let mmss = |secs: f64| {
            let s = secs.max(0.) as u64;
            format!("{}:{:02}", s / 60, s % 60)
        };
        self.i.set_elapsed_text(if dur > 0. {
            mmss(pos).into()
        } else {
            "".into()
        });
        self.i.set_remain_text(if dur > 0. {
            format!("−{}", mmss(dur - pos)).into()
        } else {
            "".into()
        });
        let id = txt(v, "VideoId");
        if id != self.cover_id {
            self.cover_id = id.to_owned();
            self.i.set_has_cover(false);
            self.i.set_cover(slint::Image::default());
            if !id.is_empty() && on(&self.c, "NotchMusic") {
                data::cover(self.cover_id.clone());
            }
        }
        self.i
            .set_has_media(!v.is_null() && !txt(v, "Title").is_empty());
        self.i.set_artist(txt(v, "Artist").into());
        self.i.set_volume(num(v, "Volume", 0) as f32);
        self.i.set_muted(flag(v, "Muted", false));
        self.i.set_video(title.into());
        self.i.set_playing(playing);
        self.i.set_progress(elapsed);
    }
    fn music(&mut self, cmd: &str) {
        if !on(&self.c, "YouTube") {
            return;
        }
        if let Some(p) = &mut self.player {
            if p.try_wait().ok().flatten().is_none() {
                if let Some(pipe) = &mut p.stdin {
                    let _ = writeln!(pipe, "{cmd}");
                }
                return;
            }
        }
        let mut proc = helper("player");
        proc.arg(cmd).stdin(Stdio::piped()).stdout(Stdio::piped());
        proc.arg((win::hwnd(self.b.window()) as usize).to_string());
        if self.b.get_big() {
            proc.arg("--large");
        }
        if self.off || cmd == "cycle" {
            proc.arg("--test");
        }
        match proc.spawn() {
            Ok(mut p) => {
                let out = p.stdout.take().unwrap();
                let id = p.id();
                self.player = Some(p);
                std::thread::spawn(move || {
                    for line in std::io::BufReader::new(out).lines().map_while(Result::ok) {
                        if let Ok(v) = serde_json::from_str::<Value>(&line) {
                            if std::env::args().any(|x| x == "--bench" || x == "--qa") {
                                println!(
                                    "event {} {:.2}",
                                    num(&v, "State", -2),
                                    v["Position"].as_f64().unwrap_or(0.)
                                );
                            }
                            let _ = slint::invoke_from_event_loop(move || {
                                with(|a| {
                                    if a.player.as_ref().is_some_and(|p| p.id() == id) {
                                        a.media(&v)
                                    }
                                })
                            });
                        }
                    }
                    let _ = slint::invoke_from_event_loop(move || {
                        with(|a| {
                            if a.player.as_ref().is_some_and(|p| p.id() == id) {
                                a.player.take();
                                a.media(&Value::Null)
                            }
                        })
                    });
                });
            }
            Err(_) => self.publish("Thiếu thành phần phát YouTube"),
        }
    }
    fn dialog(&mut self, cmd: &str) {
        self.dialog_files(cmd, &[])
    }
    fn dialog_files(&mut self, cmd: &str, files: &[String]) {
        if self.open_panel(cmd, files) {
            return;
        }
        if self.dialog.is_some() {
            return;
        }
        let mut child = helper(cmd);
        child.stdout(Stdio::piped()).args(files);
        if self.off {
            child.arg("--test");
        }
        match child.spawn() {
            Ok(mut p) => {
                let output = p.stdout.take().unwrap();
                let child_id = p.id();
                std::thread::spawn(move || {
                    for line in std::io::BufReader::new(output)
                        .lines()
                        .map_while(Result::ok)
                    {
                        if matches!(
                            line.as_str(),
                            "toggle"
                                | "play"
                                | "pause"
                                | "restart"
                                | "like"
                                | "previous"
                                | "next"
                                | "timer"
                                | "video"
                                | "queue"
                                | "theme"
                        ) || line.starts_with("play-id:")
                            || line.starts_with("volume:")
                        {
                            post(line)
                        }
                    }
                    let _ = slint::invoke_from_event_loop(move || {
                        with(|a| {
                            if a.dialog.as_ref().is_some_and(|p| p.id() == child_id) {
                                win::visible(a.i.window(), flag(&a.c, "NotchEnabled", true));
                                a.check_dialog();
                            }
                        })
                    });
                });
                self.dialog = Some(p);
                self.action("fold");
            }
            Err(_) => self.publish("Không mở được tiện ích. Kiểm tra thư mục components."),
        }
    }
    fn action(&mut self, cmd: &str) {
        match cmd {
            "quit" => {
                self.stop();
                self.tunnel = None;
                win::remove(win::hwnd(self.b.window()));
                let _ = slint::quit_event_loop();
            }
            "dashboard" | "hide" => {
                self.visible = cmd != "hide" && !self.visible;
                win::visible(self.b.window(), self.visible);
                if self.visible {
                    self.position()
                }
            }
            "notch" => {
                self.hide_panel();
                let v = !flag(&self.c, "NotchEnabled", true);
                update(&mut self.c, "NotchEnabled", json!(v));
                self.apply()
            }
            "about" => {
                let _ = self.about.show();
            }
            "notch-dpi" => self.resize(false),
            "warm-tools" => self.warm_panel(),
            "hover"
                if self.avoid
                    && !self.i.get_opened()
                    && (self.avoid_near || self.i.get_notice().is_empty()) => {}
            "edge-open" => {
                self.action("open");
                // A stationary pointer might not send WM_MOUSEMOVE on reveal.
                self.leave
                    .start(TimerMode::SingleShot, Duration::from_millis(600), || {
                        with(|a| {
                            if a.i.get_opened()
                                && !win::inside(a.i.window())
                                && a.i.get_panel_title().is_empty()
                            {
                                a.action("fold");
                            }
                        })
                    });
            }
            "hover" if self.sender.is_some() => {
                self.leave.stop();
                self.held = true;
            }
            "hover"
                if self.guard.is_some()
                    && !self.i.get_opened()
                    && self.i.get_notice().is_empty() =>
            {
                self.leave.stop();
                if let Some(g) = &self.guard {
                    g.check_hover();
                }
            }
            "alert-dismiss" => self.dismiss_notice(),
            "alert-open" | "alert-reply" => {
                if let Some(id) = self.sender.take() {
                    self.reset_notice();
                    self.action("fold");
                    if self.off {
                        eprintln!("qa-action={cmd}");
                    } else if cmd == "alert-reply" || !win::open_sender(&id) {
                        win::launch("ms-actioncenter:");
                    }
                }
            }
            "hover" | "open" | "home" => {
                self.leave.stop();
                if cmd == "home" {
                    self.hide_panel();
                    self.i.set_picking(false);
                    self.resize(true);
                }
                if !self.i.get_opened() {
                    self.i.set_opened(true);
                    self.play_pet(pet::Motion::Hop);
                    self.resize(true)
                }
            }
            "leave" => self
                .leave
                .start(TimerMode::SingleShot, Duration::from_millis(170), || {
                    with(|a| {
                        if !win::inside(a.i.window()) {
                            if a.held {
                                a.held = false;
                                if !a.notice.running() {
                                    a.expire_after(750);
                                }
                            }
                            if a.i.get_opened() {
                                a.outside_panel()
                            }
                        }
                    })
                }),
            "fold" => {
                self.hide_panel();
                self.leave.stop();
                self.rest_pet();
                self.i.set_picking(false);
                self.i.set_opened(false);
                self.resize(true)
            }
            "full" | "window" => {
                self.full = cmd == "full" && !self.full;
                self.position()
            }
            "screen" => {
                self.display = (self.display + 1) % self.screens.len();
                self.position()
            }
            "displays" => {
                self.screens = win::screens();
                self.display = 0;
                self.position()
            }
            "display" => {
                self.hide_panel();
                self.i.set_screens(model(
                    self.screens
                        .iter()
                        .enumerate()
                        .map(|(n, s)| {
                            format!(
                                "{}Màn hình {}   ·   {} × {}{}",
                                if self.screen().name == s.name {
                                    "✓   "
                                } else {
                                    ""
                                },
                                n + 1,
                                s.w,
                                s.h,
                                if s.primary { "   ·   Chính" } else { "" }
                            )
                            .into()
                        })
                        .collect(),
                ));
                self.i.set_picking(!self.i.get_picking());
                self.resize(true);
            }
            s if s.starts_with("choose-") && self.i.get_picking() => {
                if let Some(screen) = s[7..]
                    .parse::<usize>()
                    .ok()
                    .and_then(|k| self.screens.get(k))
                {
                    let name = screen.name.clone();
                    update(&mut self.c, "NotchDisplay", json!(name));
                    self.i.set_picking(false);
                    self.i.set_opened(false);
                    self.resize(false);
                }
            }
            "theme" => {
                let v = !flag(&self.c, "UseLightTheme", false);
                update(&mut self.c, "UseLightTheme", json!(v));
                self.i.global::<Skin>().set_light(v);
                self.prefs.global::<Skin>().set_light(v);
                self.b.global::<Skin>().set_light(v)
            }
            "expand" => {
                self.b.set_big(!self.b.get_big());
                if self.player.is_some() {
                    self.music(if self.b.get_big() { "large" } else { "small" })
                }
            }
            "timer" | "reset" | "skip" => self.timer_action(cmd),
            "refresh" => self.refresh_ai(true),
            "feed" => {
                let mut reaction = pet::Motion::Hop;
                if flag(&self.c, "PetMeals", true) {
                    let now = Local::now();
                    let slot = match now.hour() {
                        0..=6 => 0,
                        7..=11 => 7,
                        12..=17 => 12,
                        _ => 18,
                    };
                    let meal = now
                        .date_naive()
                        .and_hms_opt(slot, 0, 0)
                        .unwrap()
                        .and_utc()
                        .timestamp()
                        * 10000000
                        + 621355968000000000;
                    if slot > 0 && meal > num(&self.c, "LastPetMeal", 0) {
                        reaction = pet::Motion::Eat;
                        update(&mut self.c, "LastPetMeal", json!(meal));
                        self.publish("Cảm ơn anh, ngon quá!")
                    } else {
                        self.publish("Bé vẫn còn no")
                    }
                }
                self.play_pet(reaction);
            }
            "stop" => self.stop(),
            "notice" => self.dialog("notices"),
            "save-error" => self.publish("Chưa lưu được cài đặt"),
            "video" | "library" | "queue" | "like" | "toggle" | "previous" | "next" | "louder"
            | "quieter" | "repeat" | "shuffle" | "minimize" | "cycle" => self.music(cmd),
            "settings" => {
                self.action("fold");
                let _ = self.prefs.show();
                if self.off {
                    self.prefs
                        .window()
                        .set_position(slint::PhysicalPosition::new(-15000, 0))
                }
            }
            "prefs-close" => {
                let _ = self.prefs.hide();
            }
            s if s.starts_with("pref-") => {
                if let Some(&(k, d)) = s[5..].parse::<usize>().ok().and_then(|i| PREFS.get(i)) {
                    let v = !flag(&self.c, k, d);
                    update(&mut self.c, k, json!(v));
                    self.apply()
                }
            }
            "clipboard" | "drop" | "tools" | "gemini" | "controls" | "advanced" | "guide"
            | "location" | "vps" | "notices" | "voice" | "claude" => {
                let _ = self.prefs.hide();
                self.dialog(cmd)
            }
            s if s.starts_with("play-id:")
                && s.len() == 19
                && s[8..]
                    .bytes()
                    .all(|v| v.is_ascii_alphanumeric() || v == b'_' || v == b'-') =>
            {
                self.music(s)
            }
            s if s.starts_with("volume:") && s[7..].parse::<u8>().is_ok_and(|v| v <= 100) => {
                self.music(s)
            }
            s if s.starts_with("seek-percent:") && self.player.is_some() => {
                if let Ok(n @ 0..=100) = s[13..].parse::<u8>() {
                    self.music(&format!(
                        "seek:{}",
                        (self.duration_sec * n as f64 / 100.).round() as u32
                    ))
                }
            }
            "mute" | "pause" | "play" | "restart" => {
                if self.player.is_some() {
                    self.music(cmd)
                }
            }
            "quick-explorer" => win::launch("explorer.exe"),
            "quick-browser" => win::launch("https://www.google.com"),
            "quick-chatgpt" => win::launch("https://chatgpt.com"),
            "quick-code" => win::launch("vscode://"),
            "quick-settings" => win::launch("ms-settings:"),
            "quick-custom" => {
                let t = txt(&self.c, "QuickLaunchTarget");
                let p = std::path::Path::new(t);
                if t.starts_with("https://")
                    || t.starts_with("http://")
                    || (p.is_absolute() && p.exists())
                {
                    win::launch(t)
                }
            }
            "qa-notice" if self.off => self.receive_alert(notices::Alert {
                app: "Zalo".into(),
                id: "com.vng.zalo".into(),
                title: "Nhóm thiết kế".into(),
                body: "Đã cập nhật lịch họp chiều nay.".into(),
                icon: win::sender_icon("com.vng.zalo"),
                private_popup: false,
            }),
            "qa-telegram" if self.off => self.on_telegram_popup(1),
            s if s.starts_with("toast:") => self.publish(&s[6..]),
            "snapshot" if self.off => {
                snapshot(self.b.window(), "board");
                snapshot(self.i.window(), "notch");
                if self.prefs.window().is_visible() {
                    snapshot(self.prefs.window(), "prefs")
                }
            }
            _ => {}
        }
    }
    fn check_dialog(&mut self) {
        if self
            .dialog
            .as_mut()
            .is_some_and(|p| p.try_wait().ok().flatten().is_some())
        {
            self.dialog = None;
            win::visible(self.i.window(), flag(&self.c, "NotchEnabled", true));
            self.reload_settings();
        }
    }
    fn reload_settings(&mut self) {
        if let Ok(c) = load() {
            if c != self.c {
                if c["Oracle"] != self.c["Oracle"] || c["VpsUrl"] != self.c["VpsUrl"] {
                    self.tunnel = None
                }
                self.c = c;
                self.apply();
            }
        }
    }
    fn beat(&mut self) {
        self.secs += 1;
        if self.dialog.is_some() {
            self.check_dialog();
        }
        self.clock();
        self.instruments();
    }
}
fn snapshot(w: &slint::Window, name: &str) {
    if let Ok(img) = w.take_snapshot() {
        let _ = image::save_buffer(
            root().join(format!("{name}.png")),
            img.as_bytes(),
            img.width(),
            img.height(),
            image::ColorType::Rgba8,
        );
    }
}
fn run() -> Result<(), Box<dyn std::error::Error>> {
    let off = std::env::args().any(|s| s == "--qa");
    let startup = match std::env::args().nth(1).as_deref() {
        Some("--claude-setup") => Some("claude"),
        Some("--vps-setup") => Some("vps"),
        Some("--guide") => Some("guide"),
        _ => None,
    };
    if !off && !win::single() {
        if let Some(page) = startup {
            win::request_page(page);
        }
        return Ok(());
    }
    slint::BackendSelector::new()
        .backend_name("winit".into())
        .renderer_name("software".into())
        .select()?;
    let b = Board::new()?;
    let i = Island::new()?;
    let about = About::new()?;
    let screens = win::screens();
    let s = screens.first().ok_or("Windows không tìm thấy màn hình")?;
    let full = screens.len() > 1;
    // Place both windows only after the borderless styles and user's DPI are known.
    let x = -15000;
    b.window()
        .set_position(slint::PhysicalPosition::new(x, s.y));
    i.window()
        .set_position(slint::PhysicalPosition::new(x + s.w / 2 - 126, s.y));
    b.global::<Skin>().on_action(|s| post(s.as_str()));
    i.global::<Skin>().on_action(|s| post(s.as_str()));
    i.on_action(|s| post(s.as_str()));
    b.show()?;
    i.show()?;
    let prefs = Preferences::new()?;
    prefs.global::<Skin>().on_action(|s| post(s.as_str()));
    prefs.on_change(|idx| post(format!("pref-{idx}")));
    let mut app = App {
        prefs,
        b,
        i,
        about,
        c: load()?,
        screens,
        display: 0,
        full,
        visible: true,
        off,
        tick: Timer::default(),
        pet_timer: Timer::default(),
        motion: Timer::default(),
        precision: None,
        leave: Timer::default(),
        notice: Timer::default(),
        spring: Default::default(),
        target: (0, 0),
        canvas: (0, 0),
        duration_sec: 0.,
        cover_id: String::new(),
        secs: 0,
        machine: Default::default(),
        tunnel: None,
        player: None,
        dialog: None,
        panel: Default::default(),
        quota: Value::Null,
        ai_busy: false,
        alert: Instant::now(),
        avoid: false,
        avoid_near: false,
        guard: None,
        notices: None,
        telegram: Default::default(),
        sender: None,
        pending: Default::default(),
        held: false,
    };
    app.media(&Value::Null);
    Timer::single_shot(Duration::from_millis(60), move || {
        win::setup(win::hwnd(app.b.window()), 1);
        win::setup(win::hwnd(app.i.window()), 2);
        app.apply();
        if !off {
            if let Some(page) = startup {
                app.dialog(page);
            } else if !profile().join("settings.json.welcomed").exists()
                && !std::env::args().any(|x| x == "--bench")
            {
                app.dialog("guide");
            }
        }
        app.tick
            .start(TimerMode::Repeated, Duration::from_secs(1), || {
                with(App::beat)
            });
        APP.with(|slot| *slot.borrow_mut() = Some(app));
    });
    if off || std::env::args().any(|s| s == "--bench") {
        std::thread::spawn(|| {
            for s in std::io::stdin().lock().lines().map_while(Result::ok) {
                post(s)
            }
        });
    }
    slint::run_event_loop_until_quit()?;
    APP.with(|slot| slot.borrow_mut().take());
    Ok(())
}
fn main() {
    if std::env::args().nth(1).as_deref() == Some("--claude-statusline") {
        let _ = Command::new(root().join(r"components\Man-hinh-phu.exe"))
            .arg("--claude-statusline")
            .creation_flags(0x08000000)
            .status();
        return;
    }
    // Shell AppsFolder needs COM on the same thread that resolves and opens senders.
    use windows::Win32::System::Com::{COINIT_APARTMENTTHREADED, CoInitializeEx, CoUninitialize};
    let com = unsafe { CoInitializeEx(None, COINIT_APARTMENTTHREADED) }.is_ok();
    if let Err(e) = run() {
        let _ = fs::write(profile().join("native-error.log"), e.to_string());
        if !std::env::args().any(|s| s == "--qa") {
            win::error(&e.to_string())
        }
    }
    if com {
        unsafe { CoUninitialize() };
    }
}
#[cfg(test)]
mod tests {
    use super::*;
    #[test]
    fn claude_quota_uses_latest_unexpired_measurement_per_window() {
        let old = json!({"time":100, "five_percent":70, "week_percent":85});
        let new = json!({"time":180, "five_percent":0, "five_reset":240, "week_percent":66});
        let sources = [&new, &old];
        assert_eq!(claude_left(&sources, false, 230), Some(0.));
        assert_eq!(claude_left(&sources, false, 240), None);
        assert_eq!(claude_left(&sources, true, 240), Some(66.));
        assert_eq!(claude_left(&sources, false, 19000), None);
        assert_eq!(claude_left(&sources, true, 605000), None);
    }
    #[test]
    fn spring_reversal_and_settling() {
        for hz in [30, 60, 120, 144] {
            let mut x = Spring::default();
            x.snap(240.);
            for _ in 0..hz {
                x.step(490., 1. / hz as f32, false);
                assert!(x.position <= 495.);
            }
            assert_eq!(x.position, 490.);
            for _ in 0..3 {
                x.step(240., 1. / hz as f32, false);
            }
            let mid = x.position;
            assert!(mid < 490. && x.velocity < 0.);
            for _ in 0..hz {
                x.step(490., 1. / hz as f32, false);
            }
            assert_eq!(x.position, 490.);
            assert_eq!(x.velocity, 0.);
        }
    }
    #[test]
    fn tet() {
        assert_eq!(
            lunar(chrono::NaiveDate::from_ymd_opt(2026, 2, 17).unwrap()),
            "Âm lịch  ·  01/01  ·  Bính Ngọ"
        );
    }
    #[test]
    fn flags() {
        let c = json!({"DisabledFeatures":["NotchAi"]});
        assert!(!on(&c, "NotchAi"));
        assert!(on(&c, "Ai"));
    }
    #[test]
    fn ssh_injection() {
        let c = json!({"Oracle":{"Port":22,"LocalPort":1800,"Host":"-oProxyCommand=foo","User":"x"},"VpsUrl":"http://127.0.0.1:1800/metrics"});
        assert!(data::tunnel(&c).is_none());
    }
}
