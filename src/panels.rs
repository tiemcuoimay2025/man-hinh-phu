use super::*;

// The worker provides controls only. Its owner is the live Slint island HWND,
// so the worker never reads a second display preference or opens its own Notch.
#[derive(Default)]
pub(super) struct Panel {
    process: Option<Child>,
    serial: u64,
    requested: bool,
    reveal: bool,
    capture: bool,
}
fn title(key: &str) -> Option<&'static str> {
    Some(match key {
        "Gemini" | "gemini" | "voice" => "Gemini",
        "Controls" | "controls" => "Điều khiển",
        "Notifications" | "notices" => "Thông báo",
        "Tools" | "tools" => "Công cụ",
        "Clipboard" | "clipboard" => "Clipboard",
        "Drop" | "drop" => "Notch Drop",
        _ => return None,
    })
}
impl Panel {
    fn send(&mut self, command: &str) -> bool {
        self.process
            .as_mut()
            .and_then(|p| p.stdin.as_mut())
            .is_some_and(|pipe| writeln!(pipe, "{}\t{}", self.serial, command).is_ok())
    }
    fn connect(&mut self, anchor: usize, off: bool) -> std::io::Result<()> {
        let mut command = helper("panel");
        command
            .arg(anchor.to_string())
            .stdin(Stdio::piped())
            .stdout(Stdio::piped());
        if off {
            command.arg("--test");
        }
        let mut child = command.spawn()?;
        let output = child.stdout.take().unwrap();
        let pid = child.id();
        self.process = Some(child);
        std::thread::spawn(move || {
            for line in std::io::BufReader::new(output)
                .lines()
                .map_while(Result::ok)
            {
                let _ = slint::invoke_from_event_loop(move || {
                    with(|app| {
                        if app.panel.process.as_ref().is_some_and(|p| p.id() == pid) {
                            app.panel_event(&line)
                        }
                    })
                });
            }
            let _ = slint::invoke_from_event_loop(move || {
                with(|app| {
                    if app.panel.process.as_ref().is_some_and(|p| p.id() == pid) {
                        app.panel.process = None;
                        if app.panel.requested {
                            app.hide_panel();
                            app.resize(true);
                            app.publish("Không mở được tiện ích");
                        }
                    }
                })
            });
        });
        Ok(())
    }
}
impl App {
    pub(super) fn send_telegram_history(&mut self) {
        if self.panel.requested && self.i.get_panel_title() == "Thông báo" {
            for stamp in &self.telegram.entries {
                self.panel.send(&format!("telegram\t{stamp}"));
            }
        }
    }
    pub(super) fn warm_panel(&mut self) {
        if !self.i.get_opened() || self.panel.requested || self.panel.process.is_some() {
            return;
        }
        let anchor = win::hwnd(self.i.window()) as usize;
        if self.panel.connect(anchor, self.off).is_ok() {
            self.panel.send("warm");
        }
    }
    pub(super) fn open_panel(&mut self, cmd: &str, files: &[String]) -> bool {
        let Some(label) = title(cmd) else {
            return false;
        };
        if !flag(&self.c, "NotchEnabled", true) {
            return true;
        }
        self.leave.stop();
        if self.panel.requested
            && self.i.get_panel_title() == label
            && files.is_empty()
            && cmd != "voice"
        {
            return true;
        }
        self.panel.serial += 1;
        let mut message = format!("open\t{}\t{cmd}", self.i.get_panel_top() as i32);
        for file in files.iter().filter(|s| !s.contains(['\r', '\n', '\t'])) {
            message.push('\t');
            message.push_str(file);
        }
        if !self.panel.send(&message) {
            let handle = win::hwnd(self.i.window()) as usize;
            if self.panel.connect(handle, self.off).is_err() || !self.panel.send(&message) {
                self.hide_panel();
                self.publish("Không mở được tiện ích");
                return true;
            }
        }
        self.panel.requested = true;
        self.panel.reveal = false;
        self.i.set_picking(false);
        // Keep the current height until the next page has measured. Avoid a
        // shrink-then-grow transition on every switch between utilities.
        self.i.set_panel_ready(false);
        self.i.set_panel_title(label.into());
        self.send_telegram_history();
        self.i.set_opened(true);
        self.resize(true);
        true
    }
    pub(super) fn hide_panel(&mut self) {
        if !self.panel.requested {
            return;
        }
        self.panel.serial += 1;
        self.panel.requested = false;
        self.panel.reveal = false;
        self.panel.send("hide");
        if self.panel.capture {
            self.panel.capture = false;
            win::visible(self.i.window(), flag(&self.c, "NotchEnabled", true));
        }
        self.i.set_panel_title("".into());
        self.i.set_panel_ready(false);
        self.i.set_panel_height(0);
    }
    pub(super) fn place_panel(&mut self) {
        if self.panel.requested {
            self.panel.send("place");
        }
    }
    pub(super) fn reveal_panel(&mut self) {
        if self.panel.reveal
            && self.i.get_body_h() >= self.i.get_panel_top() + 32.
            && self.i.get_body_w() >= 487.
        {
            self.panel.reveal = false;
            let available = (self.i.get_body_h() - self.i.get_panel_top() - 18.).max(0.) as i32;
            self.panel.send(&format!("show\t{available}"));
        }
    }
    pub(super) fn outside_panel(&mut self) {
        if !self.panel.requested || (!self.panel.capture && !self.panel.send("leave")) {
            self.action("fold")
        }
    }
    fn panel_event(&mut self, line: &str) {
        if line == "history-cleared" {
            self.telegram.entries.clear();
            self.pending.clear();
            if self.sender.is_some() {
                self.dismiss_notice();
            }
            return;
        }
        if !line.starts_with("panel:") {
            if matches!(
                line,
                "toggle"
                    | "play"
                    | "pause"
                    | "restart"
                    | "like"
                    | "previous"
                    | "next"
                    | "timer"
                    | "skip"
                    | "video"
                    | "queue"
                    | "theme"
            ) || line.starts_with("play-id:")
                || line.starts_with("volume:")
            {
                self.action(line)
            }
            return;
        }
        let Some((generation, event)) = line[6..].split_once(':') else {
            return;
        };
        if generation.parse::<u64>().ok() != Some(self.panel.serial) {
            return;
        }
        if !self.panel.requested {
            if event == "idle" {
                // Closing the pipe releases the worker after its recording/transfers finish.
                if let Some(mut p) = self.panel.process.take() {
                    drop(p.stdin.take());
                    std::thread::spawn(move || {
                        let _ = p.wait();
                    });
                }
                self.reload_settings();
            }
            return;
        }
        match event {
            "enter" => self.leave.stop(),
            "leave" => {
                if !self.off {
                    self.action("leave")
                }
            }
            "outside" => {
                if !win::inside(self.i.window()) && !self.panel.capture {
                    self.action("fold")
                }
            }
            "fold" => self.action("fold"),
            "capture" => {
                self.panel.capture = true;
                self.leave.stop();
                win::visible(self.i.window(), false);
            }
            "restore" => {
                self.panel.capture = false;
                win::visible(self.i.window(), flag(&self.c, "NotchEnabled", true));
            }
            "shown" => {
                self.i.set_panel_ready(true);
                if self.off {
                    println!("shown {} {}", self.panel.serial, self.i.get_panel_height());
                }
            }
            s if s.starts_with("size:") => {
                let Some((page, h)) = s[5..].split_once(':') else {
                    return;
                };
                let (Some(label), Ok(height)) = (title(page), h.parse::<i32>()) else {
                    return;
                };
                self.i.set_panel_title(label.into());
                self.i.set_panel_height(height.clamp(1, 600));
                self.panel.reveal = !self.i.get_panel_ready();
                self.resize(true);
                self.reveal_panel();
            }
            _ => {}
        }
    }
}
