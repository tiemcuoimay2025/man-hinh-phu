using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace SecondScreen
{
    // The listener provides sender identity, but no activation arguments for the original toast.
    // Only resolve registered shell apps. Never interpret the title or body as a link or command.
    internal static class NoticeActions
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct ShellInfo
        {
            internal int Size, Mask;
            internal IntPtr Window, Verb, File, Arguments, Directory;
            internal int Show;
            internal IntPtr Instance, Item, Class, Key;
            internal uint Hotkey;
            internal IntPtr Icon, Process;
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern int SHParseDisplayName(string name, IntPtr context, out IntPtr item, uint attributes, out uint result);
        [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern bool ShellExecuteExW(ref ShellInfo info);

        internal static string Sender(WindowsNotice notice)
        {
            if (notice == null) return null;
            string id = notice.AppId;
            if (string.IsNullOrWhiteSpace(id))
                return string.Equals(notice.App, "Zalo", StringComparison.OrdinalIgnoreCase) ? "com.vng.zalo" : null;
            if (id.Length > 128 || id != id.Trim() || id == "." || id == "..") return null;
            foreach (char c in id)
                if (!char.IsLetterOrDigit(c) && ".-_!{} ()".IndexOf(c) == -1) return null;
            return id;
        }

        internal static bool IsMessaging(WindowsNotice notice)
        {
            string source = (notice.App + " " + notice.AppId).ToLowerInvariant();
            foreach (string name in new[] { "zalo", "messenger", "telegram", "whatsapp", "teams", "slack", "discord", "viber", "signal", "skype", "wechat", "outlook", "gmail" })
                if (source.Contains(name)) return true;
            return false;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct FileInfo
        {
            internal IntPtr Icon;
            internal int Index;
            internal uint Attributes;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] internal string Name;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] internal string Type;
        }
        [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern IntPtr SHGetFileInfoW(IntPtr item, uint attributes, out FileInfo info, uint size, uint flags);
        [DllImport("user32.dll")]
        private static extern bool DestroyIcon(IntPtr icon);

        internal static System.Windows.Media.ImageSource ReadIcon(string id)
        {
            IntPtr item;
            uint ignored;
            if (id == null || SHParseDisplayName(@"shell:AppsFolder\" + id, IntPtr.Zero, out item, 0, out ignored) < 0 || item == IntPtr.Zero)
                return null;
            try
            {
                FileInfo file;
                if (SHGetFileInfoW(item, 0, out file, (uint)Marshal.SizeOf(typeof(FileInfo)), 0x108) == IntPtr.Zero || file.Icon == IntPtr.Zero)
                    return null;
                try
                {
                    var image = System.Windows.Interop.Imaging.CreateBitmapSourceFromHIcon(file.Icon,
                        System.Windows.Int32Rect.Empty, System.Windows.Media.Imaging.BitmapSizeOptions.FromEmptyOptions());
                    image.Freeze();
                    return image;
                }
                finally { DestroyIcon(file.Icon); }
            }
            finally { Marshal.FreeCoTaskMem(item); }
        }

        internal static bool OpenSender(WindowsNotice notice)
        {
            string id = Sender(notice);
            if (id == null) return false;
            IntPtr item;
            uint ignored;
            if (SHParseDisplayName(@"shell:AppsFolder\" + id, IntPtr.Zero, out item, 0, out ignored) < 0 || item == IntPtr.Zero)
                return false;
            try
            {
                // SEE_MASK_IDLIST | SEE_MASK_FLAG_NO_UI, SW_SHOWNORMAL
                var info = new ShellInfo { Size = Marshal.SizeOf(typeof(ShellInfo)), Mask = 0x404, Item = item, Show = 1 };
                return ShellExecuteExW(ref info);
            }
            finally { Marshal.FreeCoTaskMem(item); }
        }

        internal static bool OpenCenter()
        {
            try
            {
                using (Process.Start(new ProcessStartInfo("ms-actioncenter:") { UseShellExecute = true })) { }
                return true;
            }
            catch (Win32Exception) { return false; }
            catch (InvalidOperationException) { return false; }
        }
    }
}
