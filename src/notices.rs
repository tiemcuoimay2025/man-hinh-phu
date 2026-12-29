use std::{
    collections::{HashSet, VecDeque},
    sync::{
        Arc,
        atomic::{AtomicBool, Ordering},
        mpsc,
    },
    time::Duration,
};
use windows::{
    Foundation::TypedEventHandler,
    UI::Notifications::{
        Management::{
            UserNotificationListener as L, UserNotificationListenerAccessStatus as Access,
        },
        NotificationKinds, UserNotification, UserNotificationChangedEventArgs as Args,
    },
    Win32::System::WinRT::{RO_INIT_MULTITHREADED, RoInitialize, RoUninitialize},
};

pub struct Alert {
    pub app: String,
    pub id: String,
    pub title: String,
    pub body: String,
    pub icon: Vec<u8>,
    pub private_popup: bool,
}
pub struct Listener {
    _stop: mpsc::Sender<()>,
    generation: Arc<AtomicBool>,
    _popup_watch: Option<super::telegram::Watch>,
}
impl Listener {
    pub fn allowed(&self) -> bool {
        self.generation.load(Ordering::Relaxed)
    }
}
pub fn listen() -> Option<Listener> {
    let (tx, rx) = mpsc::channel();
    let generation = Arc::new(AtomicBool::new(false));
    let ticket = generation.clone();
    std::thread::Builder::new()
        .name("Windows notices".into())
        .spawn(move || {
            if unsafe { RoInitialize(RO_INIT_MULTITHREADED) }.is_ok() {
                watch(rx, ticket);
                unsafe { RoUninitialize() };
            }
        })
        .ok()?;
    Some(Listener {
        _stop: tx,
        generation,
        _popup_watch: super::telegram::watch(),
    })
}
fn clean(s: &str) -> String {
    s.split_whitespace()
        .collect::<Vec<_>>()
        .join(" ")
        .chars()
        .filter(|c| !c.is_control())
        .take(300)
        .collect()
}
fn content(n: &UserNotification) -> windows::core::Result<Alert> {
    let v = n.Notification()?.Visual()?;
    let binding = v
        .GetBinding(&"ToastGeneric".into())
        .or_else(|_| v.Bindings()?.GetAt(0))?;
    let mut lines = binding
        .GetTextElements()?
        .into_iter()
        .filter_map(|t| t.Text().ok())
        .map(|s| clean(&s.to_string()))
        .filter(|s| !s.is_empty());
    let info = n.AppInfo().ok();
    let app = info
        .as_ref()
        .and_then(|a| a.DisplayInfo().ok()?.DisplayName().ok())
        .map(|s| clean(&s.to_string()))
        .filter(|s| !s.is_empty())
        .unwrap_or_else(|| "Windows".into());
    let mut id = info
        .and_then(|a| a.AppUserModelId().ok())
        .unwrap_or_default()
        .to_string();
    if id.is_empty() && app.eq_ignore_ascii_case("Zalo") {
        id = "com.vng.zalo".into()
    }
    Ok(Alert {
        app,
        id,
        title: lines.next().unwrap_or_else(|| "Thông báo mới".into()),
        body: lines.take(4).collect::<Vec<_>>().join(" · "),
        icon: vec![],
        private_popup: false,
    })
}
fn now() -> i64 {
    super::ticks() - 504911232000000000
} // WinRT DateTime starts in 1601.
fn fresh(key: (u32, i64), since: i64, previous: &HashSet<(u32, i64)>) -> bool {
    key.1 >= since && !previous.contains(&key)
}
fn watch(stop: mpsc::Receiver<()>, ticket: Arc<AtomicBool>) {
    let mut icons: VecDeque<(String, Vec<u8>)> = VecDeque::new();
    let mut seen = HashSet::new();
    let mut since = now();
    loop {
        let Ok(l) = L::Current().and_then(|l| {
            if l.GetAccessStatus()? == Access::Allowed {
                Ok(l)
            } else {
                Err(windows::core::Error::empty())
            }
        }) else {
            ticket.store(false, Ordering::Relaxed);
            if stop.recv_timeout(Duration::from_secs(5)) != Err(mpsc::RecvTimeoutError::Timeout) {
                return;
            }
            since = now();
            continue;
        };
        // Win32 may allow snapshots but reject NotificationChanged (0x80070490).
        let (wake, events) = mpsc::sync_channel(1);
        let token = l
            .NotificationChanged(&TypedEventHandler::<L, Args>::new(move |_, _| {
                let _ = wake.try_send(());
                Ok(())
            }))
            .ok();
        let mut done = false;
        loop {
            if l.GetAccessStatus().ok() != Some(Access::Allowed) {
                break;
            }
            let Ok(list) = l
                .GetNotificationsAsync(NotificationKinds::Toast)
                .and_then(|op| op.join())
            else {
                break;
            };
            ticket.store(true, Ordering::Relaxed);
            let mut next = HashSet::new();
            let mut incoming = Vec::new();
            let cutoff = since.max(now() - 100_000_000);
            for n in list {
                let (Ok(id), Ok(date)) = (n.Id(), n.CreationTime()) else {
                    continue;
                };
                let key = (id, date.UniversalTime);
                if next.insert(key) && fresh(key, cutoff, &seen) {
                    incoming.push((key.1, n));
                }
            }
            seen = next;
            incoming.sort_by_key(|x| x.0);
            for (_, n) in incoming.into_iter().rev().take(5).rev() {
                let Ok(mut alert) = content(&n) else { continue };
                if let Some((_, image)) = icons.iter().find(|x| x.0 == alert.id) {
                    alert.icon = image.clone()
                } else {
                    alert.icon = super::win::sender_icon(&alert.id);
                    if icons.len() >= 8 {
                        icons.pop_front();
                    }
                    icons.push_back((alert.id.clone(), alert.icon.clone()));
                }
                let t = ticket.clone();
                let _ = slint::invoke_from_event_loop(move || {
                    super::with(|a| {
                        if a.notices
                            .as_ref()
                            .is_some_and(|s| Arc::ptr_eq(&s.generation, &t))
                        {
                            a.receive_alert(alert);
                        }
                    })
                });
            }
            if token.is_some() {
                if stop
                    .try_recv()
                    .is_err_and(|e| e == mpsc::TryRecvError::Disconnected)
                {
                    done = true;
                    break;
                }
                if events.recv_timeout(Duration::from_secs(3))
                    == Err(mpsc::RecvTimeoutError::Disconnected)
                {
                    break;
                }
            } else if stop.recv_timeout(Duration::from_millis(1050))
                != Err(mpsc::RecvTimeoutError::Timeout)
            {
                done = true;
                break;
            }
        }
        ticket.store(false, Ordering::Relaxed);
        if let Some(token) = token {
            let _ = l.RemoveNotificationChanged(token);
        }
        if done || stop.recv_timeout(Duration::from_secs(4)) != Err(mpsc::RecvTimeoutError::Timeout)
        {
            return;
        }
        since = now();
    }
}
#[cfg(test)]
mod tests {
    use super::*;
    #[test]
    fn no_replay() {
        let old = HashSet::from([(9, 101)]);
        assert!(!fresh((9, 101), 100, &old));
        assert!(!fresh((10, 99), 100, &old));
        assert!(fresh((9, 102), 100, &old));
        assert!(fresh((10, 101), 100, &old));
    }
    #[test]
    fn bounded_text() {
        assert_eq!(clean("  Anh \r\n  Tâm  "), "Anh Tâm");
        assert_eq!(clean(&"ắ".repeat(400)).chars().count(), 300);
    }
}
