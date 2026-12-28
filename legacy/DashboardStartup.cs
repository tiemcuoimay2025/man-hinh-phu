using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security;
using Microsoft.Win32;

namespace SecondScreen
{
    internal sealed class StartupRegistration
    {
        private const string ShortcutName = "Man hinh phu.lnk";
        private const string Description = "Man hinh phu";
        private const string ApprovalKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\StartupFolder";
        private readonly string directory, executable;
        private readonly bool useWindowsApproval;

        internal static string Launcher
        {
            get
            {
                string dir=Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, ".."));
                string installed=Path.Combine(dir,"Man-hinh-phu.exe");
                return File.Exists(installed) ? installed : Path.Combine(dir,"Man-hinh-phu-Native.exe");
            }
        }
        public StartupRegistration() : this(Environment.GetFolderPath(Environment.SpecialFolder.Startup), Launcher, true) { }

        internal StartupRegistration(string directory, string executable, bool useWindowsApproval)
        {
            this.directory = directory;
            this.executable = executable;
            this.useWindowsApproval = useWindowsApproval;
        }

        private string ShortcutPath
        {
            get
            {
                if (string.IsNullOrWhiteSpace(directory)) throw new IOException("Windows Startup folder unavailable.");
                return Path.Combine(directory, ShortcutName);
            }
        }

        internal void RemoveIfOwned()
        {
            if (File.Exists(ShortcutPath) && WithShortcut(link => Matches((string)link.TargetPath, executable)))
                File.Delete(ShortcutPath);
        }

        public bool IsEnabled()
        {
            if (!File.Exists(ShortcutPath)) return false;
            bool pointsToDashboard = WithShortcut(link => Matches((string)link.TargetPath, executable));
            return pointsToDashboard && !WindowsDisabled();
        }

        public void SetEnabled(bool enabled)
        {
            string shortcut = ShortcutPath;
            if (File.Exists(shortcut) && !WithShortcut(IsDashboardShortcut))
                throw new IOException("Another shortcut uses this filename.");
            if (!enabled) { File.Delete(shortcut); return; }

            Directory.CreateDirectory(directory);
            WithShortcut(link =>
            {
                link.TargetPath = executable;
                link.WorkingDirectory = Path.GetDirectoryName(executable);
                link.Arguments = "";
                link.Description = Description;
                link.Save();
                return true;
            });
            if (WindowsDisabled())
            {
                using (RegistryKey approval = Registry.CurrentUser.OpenSubKey(ApprovalKey, true))
                    if (approval != null) approval.DeleteValue(ShortcutName, false);
            }
            if (!IsEnabled()) throw new IOException("Windows did not enable the shortcut.");
        }

        private bool IsDashboardShortcut(dynamic link)
        {
            string target = link.TargetPath;
            string description = link.Description;
            return Matches(target, executable) ||
                (description == Description && Matches(Path.GetFileName(target), Path.GetFileName(executable)));
        }

        private bool WindowsDisabled()
        {
            if (!useWindowsApproval) return false;
            using (RegistryKey approval = Registry.CurrentUser.OpenSubKey(ApprovalKey))
            {
                byte[] state = approval == null ? null : approval.GetValue(ShortcutName) as byte[];
                return state != null && state.Length > 0 && (state[0] & 1) != 0;
            }
        }

        private T WithShortcut<T>(Func<dynamic, T> readOrWrite)
        {
            Type shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType == null) throw new IOException("Windows shortcut support is unavailable.");
            object shell = Activator.CreateInstance(shellType), link = null;
            try
            {
                link = ((dynamic)shell).CreateShortcut(ShortcutPath);
                return readOrWrite(link);
            }
            finally
            {
                if (link != null) Marshal.FinalReleaseComObject(link);
                Marshal.FinalReleaseComObject(shell);
            }
        }

        private static bool Matches(string left, string right) { return string.Equals(left, right, StringComparison.OrdinalIgnoreCase); }

        public static bool IsAccessError(Exception error)
        {
            return error is IOException || error is UnauthorizedAccessException || error is SecurityException || error is COMException;
        }
    }
}
