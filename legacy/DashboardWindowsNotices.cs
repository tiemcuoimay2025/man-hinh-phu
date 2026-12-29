using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Threading;
using Windows.Foundation.Metadata;
using Windows.UI.Notifications;
using Windows.UI.Notifications.Management;

namespace SecondScreen
{
    internal sealed class WindowsNotice
    {
        public uint Id;
        public DateTimeOffset Time;
        public string App, AppId, Title, Body;
        public bool PrivatePopup;
    }

    internal sealed class WindowsNotices : IDisposable
    {
        private readonly DispatcherTimer poll = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(1.2) };
        private readonly Action<WindowsNotice, bool> deliver;
        private readonly Action<string> updateStatus;
        private readonly Func<long> readClearedThrough;
        private Dictionary<uint, DateTimeOffset> previous;
        private UserNotificationListener listener;
        private int generation;
        private bool wanted, busy;

        public WindowsNotices(Action<WindowsNotice, bool> deliver, Action<string> updateStatus, Func<long> readClearedThrough = null)
        {
            this.deliver = deliver;
            this.updateStatus = updateStatus;
            this.readClearedThrough = readClearedThrough;
            poll.Tick += async (sender, args) => await ReadAsync();
        }

        public async Task StartAsync(bool requestAccess)
        {
            if (wanted && poll.IsEnabled) return;
            wanted = true;
            int version = ++generation;
            previous = null;
            try
            {
                if (!ApiInformation.IsTypePresent("Windows.UI.Notifications.Management.UserNotificationListener"))
                { updateStatus("Phiên bản Windows này chưa có API thông báo."); return; }
                listener = UserNotificationListener.Current;
                var access = listener.GetAccessStatus();
                if (requestAccess && access == UserNotificationListenerAccessStatus.Unspecified)
                    access = await listener.RequestAccessAsync();
                if (!wanted || version != generation) return;
                if (access != UserNotificationListenerAccessStatus.Allowed)
                { updateStatus("Cần cấp quyền đọc thông báo trong Windows."); return; }
                updateStatus("");
                poll.Start();
                await ReadAsync();
            }
            catch (Exception error)
            {
                if (!IsWindowsError(error)) throw;
                if (wanted && version == generation) updateStatus("Windows chưa cho phép đọc thông báo.");
            }
        }

        private async Task ReadAsync()
        {
            if (!wanted || busy || listener == null) return;
            busy = true;
            int version = generation;
            try
            {
                if (listener.GetAccessStatus() != UserNotificationListenerAccessStatus.Allowed)
                {
                    poll.Stop(); previous = null;
                    updateStatus("Quyền đọc thông báo Windows đã tắt.");
                    return;
                }
                var snapshot = await listener.GetNotificationsAsync(NotificationKinds.Toast);
                if (!wanted || version != generation || snapshot == null) return;
                var old = previous;
                previous = new Dictionary<uint, DateTimeOffset>();
                foreach (var item in snapshot) previous[item.Id] = item.CreationTime;
                long clearedThrough = readClearedThrough == null ? 0 : readClearedThrough();
                var selected = old == null ? snapshot.Where(item => item.CreationTime.UtcTicks > clearedThrough)
                    .OrderByDescending(item => item.CreationTime).Take(8).Reverse() :
                    snapshot.Where(item => !old.ContainsKey(item.Id) || old[item.Id] != item.CreationTime).OrderBy(item => item.CreationTime);
                updateStatus("");
                poll.Interval = TimeSpan.FromSeconds(1.2);
                foreach (var item in selected)
                {
                    WindowsNotice content = ReadContent(item);
                    if (content != null) deliver(content, old != null);
                }
            }
            catch (Exception error)
            {
                if (!IsWindowsError(error)) throw;
                if (wanted && version == generation)
                {
                    poll.Interval = TimeSpan.FromSeconds(5);
                    updateStatus("Chưa đọc được thông báo Windows.");
                }
            }
            finally { busy = false; }
        }

        private static WindowsNotice ReadContent(UserNotification item)
        {
            try
            {
                var visual = item.Notification == null ? null : item.Notification.Visual;
                if (visual == null) return null;
                var binding = visual.GetBinding(KnownNotificationBindings.ToastGeneric) ?? visual.Bindings.FirstOrDefault();
                if (binding == null) return null;
                var text = binding.GetTextElements().Select(line => Clean(line.Text, 300)).Where(line => line.Length != 0).ToArray();
                string name = ReadAppName(item);
                return new WindowsNotice { Id = item.Id, Time = item.CreationTime, App = name, AppId = ReadAppId(item),
                    Title = text.Length == 0 ? name : text[0], Body = Clean(string.Join(" · ", text.Skip(1)), 400) };
            }
            catch (Exception error) { if (!IsWindowsError(error)) throw; return null; }
        }

        private static string ReadAppId(UserNotification notification)
        {
            try
            {
                var info = notification.AppInfo;
                return info == null ? null : info.AppUserModelId;
            }
            catch (Exception error)
            {
                if (!(error is NotImplementedException) && !IsWindowsError(error)) throw;
                return null;
            }
        }

        private static string ReadAppName(UserNotification notification)
        {
            try
            {
                var app = notification.AppInfo;
                string name = Clean(app == null || app.DisplayInfo == null ? null : app.DisplayInfo.DisplayName, 70);
                if (name.Length != 0) return name;
            }
            catch (Exception error)
            {
                if (!(error is NotImplementedException) && !IsWindowsError(error)) throw;
            }
            return "Windows";
        }

        private static string Clean(string text, int max)
        {
            if (string.IsNullOrWhiteSpace(text)) return "";
            text = text.Replace('\r', ' ').Replace('\n', ' ').Trim();
            return text.Length <= max ? text : text.Substring(0, max - 1) + "…";
        }

        private static bool IsWindowsError(Exception error)
        {
            return error is COMException || error is UnauthorizedAccessException || error is InvalidOperationException ||
                error is TypeLoadException || error is System.IO.FileNotFoundException || error is NotSupportedException || error is ArgumentException;
        }

        public void Stop()
        {
            wanted = false;
            generation++;
            poll.Stop();
            previous = null;
            listener = null;
        }

        public void Dispose() { Stop(); }
    }
}
