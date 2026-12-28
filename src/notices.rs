use windows::{
    Foundation::TypedEventHandler,
    UI::Notifications::{
        Management::{
            UserNotificationListener as L, UserNotificationListenerAccessStatus as Access,
        },
        UserNotificationChangedEventArgs as Args, UserNotificationChangedKind as Kind,
    },
};
pub struct Listener(L, i64);
impl Drop for Listener {
    fn drop(&mut self) {
        let _ = self.0.RemoveNotificationChanged(self.1);
    }
}
pub fn listen() -> Option<Listener> {
    let l = L::Current().ok()?;
    if l.GetAccessStatus().ok()? != Access::Allowed {
        return None;
    }
    let token = l
        .NotificationChanged(&TypedEventHandler::<L, Args>::new(|source, args| {
            if let (Some(s), Some(a)) = (source.as_ref(), args.as_ref()) {
                if a.ChangeKind()? == Kind::Added {
                    let n = s.GetNotification(a.UserNotificationId()?)?;
                    let name = n.AppInfo()?.DisplayInfo()?.DisplayName()?.to_string();
                    let title = n
                        .Notification()?
                        .Visual()?
                        .GetBinding(&"ToastGeneric".into())
                        .and_then(|v| v.GetTextElements())
                        .and_then(|x| x.GetAt(0))
                        .and_then(|v| v.Text())
                        .unwrap_or_default();
                    super::post(format!("toast:{name}  ·  {title}"))
                }
            }
            Ok(())
        }))
        .ok()?;
    Some(Listener(l, token))
}
